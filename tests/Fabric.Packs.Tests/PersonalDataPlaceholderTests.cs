namespace Fabric.Packs.Tests;

/// <summary>
/// No [LoggerMessage] names personal data in a placeholder (ADR-0025, owner decision 2 on #923): the ten names,
/// case-insensitively and whole, under src/ only. Report-only until fabric 0.15.0 (ADR-0021).
/// </summary>
public sealed class PersonalDataPlaceholderTests
{
    private const string Rule = "LogPlaceholdersNameNoPersonalData";
    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";
    private const string Refused = "src/Host/Notices/RefusedLog.cs";
    private const string Allowed = "src/Host/Notices/AllowedLog.cs";

    /// <summary>Each refused name once, over the ways a template is written.</summary>
    private const string RefusedLog = """
        namespace Shop.Host.Notices;

        internal static partial class RefusedLog
        {
            [LoggerMessage(Level = LogLevel.Information, Message = "Mailed {Email}")]
            public static partial void Mailed(
                ILogger logger,
                string email);

            [LoggerMessage(LogLevel.Information, "Greeted {name}")]
            public static partial void Greeted(
                ILogger logger,
                string name);

            [Microsoft.Extensions.Logging.LoggerMessageAttribute(Level = LogLevel.Information, Message = "Shipped to {ADDRESS}")]
            public static partial void Shipped(
                ILogger logger,
                string address);

            [LoggerMessage(Level = LogLevel.Information, Message = "Refused {Ip} for " + "{UserName}")]
            public static partial void Refused(
                ILogger logger,
                string ip,
                string userName);

            [LoggerMessage(Level = LogLevel.Information, Message = "Called {Phone:N}, {FirstName,10} {LastName}")]
            public static partial void Called(
                ILogger logger,
                string phone,
                string firstName,
                string lastName);

            [LoggerMessage(
                Level = LogLevel.Information,
                Message = "Signed in with {Password} and {Token}")]
            public static partial void SignedIn(
                ILogger logger,
                string password,
                string token);
        }
        """;

    /// <summary>Names that only hold one of the ten, and one in text or behind doubled braces, which is no placeholder.</summary>
    private const string AllowedLog = """
        namespace Shop.Host.Notices;

        internal static partial class AllowedLog
        {
            [LoggerMessage(Level = LogLevel.Information, Message = "Read {QueueName} of {ModuleName} from {IpAddress}")]
            public static partial void Read(
                ILogger logger,
                string queueName,
                string moduleName,
                string ipAddress);

            [LoggerMessage(Level = LogLevel.Information, Message = "The Email of {Customer} is {{Email}}")]
            public static partial void Wrote(
                ILogger logger,
                string customer);
        }
        """;

    [Fact]
    public void A_placeholder_that_names_personal_data_is_listed_until_0_15_0_and_fails_from_then_on()
    {
        using var project = new GeneratedProject("lean-crud");
        project.Write(Refused, RefusedLog + "\n");
        project.Write(Allowed, AllowedLog + "\n");
        project.Build();

        RecordGenerator(project, "0.14.0");
        var (reportedExitCode, reported) = project.Test(ArchitectureTests);

        reportedExitCode.ShouldBe(0, reported);
        reported.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: reported);
        reported.ShouldContain("Report-only until fabric 0.15.0", customMessage: reported);
        ShouldNameEveryRefusedPlaceholder(reported);

        RecordGenerator(project, "0.15.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: enforced);
        enforced.ShouldContain("failed: 1", customMessage: enforced);
        ShouldNameEveryRefusedPlaceholder(enforced);
    }

    private static void RecordGenerator(GeneratedProject project, string version)
    {
        var fabricYaml = Path.Combine(project.ProjectDirectory, "fabric.yaml");
        File.WriteAllLines(fabricYaml, File.ReadAllLines(fabricYaml).Select(line =>
            line.StartsWith("generator: ", StringComparison.Ordinal) ? $"generator: {version}" : line));
    }

    private static void ShouldNameEveryRefusedPlaceholder(string output)
    {
        (int Line, string Name)[] findings =
        [
            (5, "Email"),
            (10, "name"),
            (15, "ADDRESS"),
            (20, "Ip"),
            (20, "UserName"),
            (26, "Phone"),
            (26, "FirstName"),
            (26, "LastName"),
            (33, "Password"),
            (33, "Token"),
        ];
        foreach (var (line, name) in findings)
        {
            output.ShouldContain($"{Refused}:{line}: the placeholder {{{name}}} names personal data", customMessage: output);
        }

        output.ShouldNotContain($"{Allowed}:");
    }
}
