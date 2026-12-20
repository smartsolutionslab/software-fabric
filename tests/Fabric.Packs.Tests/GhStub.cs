using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fabric.Packs.Tests;

/// <summary>
/// A stand-in for the GitHub CLI on <c>PATH</c> for the scripts that ask GitHub's record of runs (#987):
/// build/ci-passed.sh and build/test-packs-fetch.sh. It answers <c>gh api</c> for the runs of ci.yml and for a run's
/// artifacts from files a test writes, with <c>--jq</c> applied as gh applies it, and <c>gh run download</c> by writing
/// a record.tsv that names the run; anything else fails loudly. It is plain bash 3.2, so it also runs on macOS.
/// </summary>
internal sealed class GhStub : IDisposable
{
    public const string RepositoryName = "acme/shop";

    private const string Script = """
        #!/usr/bin/env bash
        set -uo pipefail
        state="$GH_STUB_STATE"
        echo "gh $*" >> "$state/log"
        if [ -e "$state/fail" ]; then
          echo "gh: HTTP 503: Service Unavailable" >&2
          exit 1
        fi
        command="${1:-}"
        shift
        case "$command" in
          api)
            endpoint=""
            filter=""
            while [ $# -gt 0 ]; do
              case "$1" in
                --jq | -q) filter="$2"; shift 2 ;;
                -H | --header | -X | --method) shift 2 ;;
                --paginate) shift ;;
                -*) echo "gh stand-in: api flag $1 is not answered" >&2; exit 2 ;;
                *)
                  if [ -n "$endpoint" ]; then echo "gh stand-in: a second endpoint, $1" >&2; exit 2; fi
                  endpoint="${1#/}"
                  shift
                  ;;
              esac
            done
            case "$endpoint" in
              repos/*/actions/workflows/ci.yml/runs\?*) answer="$state/runs.json" ;;
              repos/*/actions/runs/*/artifacts*)
                run="${endpoint#*/actions/runs/}"
                answer="$state/artifacts-${run%%/*}.json"
                [ -e "$answer" ] || answer="$state/no-artifacts.json"
                ;;
              *) echo "gh stand-in: endpoint $endpoint is not answered" >&2; exit 2 ;;
            esac
            if [ -n "$filter" ]; then jq -r "$filter" "$answer"; else cat "$answer"; fi
            ;;
          run)
            if [ "${1:-}" != download ]; then echo "gh stand-in: run $* is not answered" >&2; exit 2; fi
            shift
            run=""
            name=""
            directory=""
            while [ $# -gt 0 ]; do
              case "$1" in
                --name | -n) name="$2"; shift 2 ;;
                --dir | -D) directory="$2"; shift 2 ;;
                --repo | -R) shift 2 ;;
                -*) echo "gh stand-in: run download flag $1 is not answered" >&2; exit 2 ;;
                *) run="$1"; shift ;;
              esac
            done
            if [ "$name" != test-packs ] || [ -z "$run" ] || [ -z "$directory" ]; then
              echo "gh stand-in: run download of '$name' of run '$run' into '$directory' is not answered" >&2
              exit 2
            fi
            mkdir -p "$directory"
            printf 'record of run %s\n' "$run" > "$directory/record.tsv"
            ;;
          *) echo "gh stand-in: $command is not answered" >&2; exit 2 ;;
        esac
        """;

    private readonly string root = Directory.CreateTempSubdirectory("fabric-gh-").FullName;

    public GhStub()
    {
        var gh = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "bin")).FullName, "gh");
        File.WriteAllText(gh, Script.ReplaceLineEndings("\n") + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(gh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Directory.CreateDirectory(State);
        File.WriteAllText(Path.Combine(State, "no-artifacts.json"), """{"total_count":0,"artifacts":[]}""");
        Runs();
    }

    /// <summary>What a script needs to reach the stand-in: it first on <c>PATH</c>, the repository and a token.</summary>
    public Dictionary<string, string> Environment => new()
    {
        ["PATH"] = Path.Combine(root, "bin") + ":" + System.Environment.GetEnvironmentVariable("PATH"),
        ["GH_STUB_STATE"] = State,
        ["GITHUB_REPOSITORY"] = RepositoryName,
        ["GITHUB_SERVER_URL"] = "https://github.com",
        ["GH_TOKEN"] = "not-a-token",
    };

    /// <summary>Every call made, one per line: <c>gh</c> and its arguments.</summary>
    public string[] Calls => File.Exists(Path.Combine(State, "log")) ? File.ReadAllLines(Path.Combine(State, "log")) : [];

    private string State => Path.Combine(root, "state");

    /// <summary>A run of ci.yml as GitHub lists it; <paramref name="pullRequest"/> null is a run GitHub names no pull request for.</summary>
    public static JsonObject Run(long id, string headSha, int? pullRequest, string repository = RepositoryName) => new()
    {
        ["id"] = id,
        ["head_sha"] = headSha,
        ["status"] = "completed",
        ["conclusion"] = "success",
        ["html_url"] = Url(id),
        ["pull_requests"] = pullRequest is { } number ? new JsonArray(new JsonObject { ["number"] = number }) : [],
        ["head_repository"] = new JsonObject { ["full_name"] = repository },
    };

    /// <summary>The page of a run of the repository, as GitHub names it.</summary>
    public static string Url(long run) => $"https://github.com/{RepositoryName}/actions/runs/{run}";

    /// <summary>The runs GitHub lists, newest first.</summary>
    public void Runs(params JsonObject[] runs) =>
        File.WriteAllText(
            Path.Combine(State, "runs.json"),
            new JsonObject { ["total_count"] = runs.Length, ["workflow_runs"] = new JsonArray([.. runs]) }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    /// <summary>A run's artifacts; a run without any call here has none.</summary>
    public void Artifacts(long run, params (string Name, bool Expired)[] artifacts) =>
        File.WriteAllText(
            Path.Combine(State, $"artifacts-{run}.json"),
            new JsonObject
            {
                ["total_count"] = artifacts.Length,
                ["artifacts"] = new JsonArray([.. artifacts.Select((artifact, index) => new JsonObject { ["id"] = (run * 100) + index, ["name"] = artifact.Name, ["expired"] = artifact.Expired })]),
            }.ToJsonString());

    /// <summary>From now on every call fails, as when GitHub does not answer.</summary>
    public void Fail() => File.WriteAllText(Path.Combine(State, "fail"), string.Empty);

    public void Dispose() => Directory.Delete(root, recursive: true);
}
