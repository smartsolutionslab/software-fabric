using System.Diagnostics;

namespace Fabric.Packs.Tests;

internal sealed class RunningHost(Process process, Uri address) : IDisposable
{
    private readonly HttpClient client = new() { BaseAddress = address };

    public async Task<HttpResponseMessage> PostAsync(string path)
    {
        await GetAsync("/alive");
        return await client.PostAsync(new Uri(path, UriKind.Relative), null);
    }

    /// <summary>
    /// A POST as soon as the host listens, for a host outside Development, which maps no /alive to wait for; a host that
    /// exits fails it with its output.
    /// </summary>
    public Task<HttpResponseMessage> PostOnceListeningAsync(string path) =>
        SendOnceListeningAsync(() => new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative)));

    /// <summary>Any request as soon as the host listens, made anew for every attempt; as <see cref="PostOnceListeningAsync"/>.</summary>
    public async Task<HttpResponseMessage> SendOnceListeningAsync(Func<HttpRequestMessage> request)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            try
            {
                using var message = request();
                return await client.SendAsync(message);
            }
            catch (HttpRequestException)
            {
                if (process.HasExited)
                {
                    throw new InvalidOperationException($"The host did not start:\n{await OutputOnceExitedAsync()}");
                }

                await Task.Delay(500);
            }
        }

        throw new InvalidOperationException($"The host did not listen at {address} within 30 seconds.");
    }

    /// <summary>What the host wrote, once it has exited by itself; fails when it is still running after 30 seconds.</summary>
    public async Task<string> OutputOnceExitedAsync()
    {
        if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            throw new InvalidOperationException($"The host at {address} is still running after 30 seconds.");
        }

        return await process.StandardOutput.ReadToEndAsync() + await process.StandardError.ReadToEndAsync();
    }

    /// <summary>The next line the running host writes that contains the text; fails when none comes within 30 seconds.</summary>
    public async Task<string> OutputLineAsync(string text)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while (await process.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
        {
            if (line.Contains(text, StringComparison.Ordinal))
            {
                return line;
            }
        }

        throw new InvalidOperationException($"The host at {address} ended without writing '{text}'.");
    }

    /// <summary>Once the host is alive, a GET that returns as soon as the headers arrive, for a stream that does not end.</summary>
    public async Task<HttpResponseMessage> OpenStreamAsync(string path)
    {
        (await GetAsync("/alive")).Dispose();
        return await client.GetAsync(new Uri(path, UriKind.Relative), HttpCompletionOption.ResponseHeadersRead);
    }

    /// <summary>Waits until /alive answers, or fails with the host's output.</summary>
    public async Task<HttpResponseMessage> GetAsync(string path)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            try
            {
                if ((await client.GetAsync(new Uri("/alive", UriKind.Relative))).IsSuccessStatusCode)
                {
                    return await client.GetAsync(new Uri(path, UriKind.Relative));
                }
            }
            catch (HttpRequestException)
            {
                if (process.HasExited)
                {
                    break;
                }
            }

            await Task.Delay(500);
        }

        throw new InvalidOperationException($"The host did not start:\n{await process.StandardOutput.ReadToEndAsync()}{await process.StandardError.ReadToEndAsync()}");
    }

    public void Dispose()
    {
        client.Dispose();
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
        }

        process.Dispose();
    }
}
