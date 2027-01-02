using System.Globalization;
using System.Text;
using Fabric.Core.Generation;
using Fabric.Core.Packs;

namespace Fabric.Core.Upgrade;

/// <summary>
/// What an upgrade prints (ADR-0016 E4, D1): the agent's brief for finishing it. Which files were taken from the new
/// generator, which were merged with the project's edits, which conflict, and what D1 does not guarantee where it
/// applies. Deterministic: paths in order, nothing from the machine.
/// </summary>
public static class UpgradeSummary
{
    /// <summary>The committed copy of the host's OpenAPI document, written by every frontend api-client pack.</summary>
    public const string OpenApiDocument = "web/app/openapi.json";

    /// <summary>The module the client code a frontend api-client pack generates imports, written by every one of them.</summary>
    public const string BaseApi = "web/app/src/api/baseApi.ts";

    /// <summary>The base types whose identities are strongly typed: the ddd style's aggregate root and the event-sourced one.</summary>
    public static readonly IReadOnlyList<string> AggregateRoots =
        ["src/BuildingBlocks.Domain/AggregateRoot.cs", "src/BuildingBlocks.EventSourcing/EventSourcedAggregate.cs"];

    private const string WebSource = "web/app/src/";

    private const string AdrDirectory = "docs/adr/";

    /// <summary>The release whose packs name a strongly typed identity <c>…Identifier</c> (ADR-0031).</summary>
    private const string IdentifierNames = "0.14.0";

    /// <summary>The marten pack's unit of work, which from 0.14.0 refuses a commit no one transaction can hold (#1045).</summary>
    public const string MartenUnitOfWork = "src/BuildingBlocks/EventStore/MartenUnitOfWork.cs";

    /// <summary>The release whose <see cref="MartenUnitOfWork"/> refuses that commit.</summary>
    private const string MixedCommitsRefused = "0.14.0";

    private const string MixedCommitNote =
        "- that the project's own use cases avoid the commit a module on Marten refuses: CommitAsync now throws, before it stores anything, " +
        "when a use case saved an aggregate, changed rows through the module's DbContext and published an integration event, since the event " +
        "could be sent without the rows. Look for a use case or consumer that does all three; write the rows in a projection, or publish in a " +
        "commit of the events or of the rows alone (docs/adr/fabric/, the event store's ADR). A commit also ends a transaction the use case " +
        "opened on the DbContext, where before its rows were lost.";

    /// <summary>The test the shadcn-vue pack writes beside its useFocusAfter; React's packs write a <c>.tsx</c>.</summary>
    public const string VueFocusAfterTest = "web/app/src/lib/useFocusAfter.test.ts";

    /// <summary>The release whose Vue <c>useFocusAfter</c> moves no focus once the component that called it has gone (#1047).</summary>
    private const string FocusAfterNeedsItsComponent = "0.14.0";

    private const string FocusAfterNote =
        "- that the project's own components call useFocusAfter where they stay: once the component that called it has gone it now moves no " +
        "focus, without an error, where before it still did. Look for a dialog or row that calls it and is then removed (v-if, v-for); call it " +
        "in the component that stays, the list or the one with the dialog's opener, when the dialog or row says it is done.";

    /// <summary>The result style whose results, from 0.14.0, refuse to be matched when nobody set them (#1054).</summary>
    public const string UnionResultStyle = "union";

    /// <summary>The release whose union results refuse it.</summary>
    private const string UnsetResultsRefused = "0.14.0";

    private const string UnsetResultNote =
        "- that the project's own code and tests match no result nobody set: a default one, an array element or a field never assigned, what an " +
        "unstubbed substitute or a loose mock answers. Matching it now throws InvalidOperationException, \"The result was never set\", where " +
        "result is ApiError and IsFailure took it for a success. In src/, look for a result that starts as default and may stay so, such as " +
        "one a loop over an empty list never assigns: its request answers 500 now; start it with a value. In tests, stub the call with a " +
        "value or an error (docs/adr/fabric/, the result style's ADR).";

    /// <summary>The ef-core pack's rule that fails on a store registered by hand and by AddModuleAdapters (#845).</summary>
    private const string RegisteredOnceRule = "tests/Architecture.Tests/Rules/EveryModuleServiceIsRegisteredOnce.cs";

    /// <summary>
    /// The auth packs' <c>RequireAPerson()</c>, which every module's group calls. From <see cref="PersonRequired"/> until
    /// <see cref="DefaultPolicyKept"/> it left the project's own default authorization policy out (#1046).
    /// </summary>
    private const string PersonEndpoints = "src/BuildingBlocks/Identity/Wiring/PersonEndpoints.cs";

    /// <summary>
    /// The metadata of <c>AllowApplications()</c>, new with <see cref="ApplicationsRefused"/>: until then an application's
    /// own token passed for a person's on every module route (#1061).
    /// </summary>
    private const string ApplicationsAllowed = "src/BuildingBlocks/Identity/ApplicationsAllowed.cs";

    private const string ApplicationsRefused = "0.14.0";

    private const string ApplicationsNote =
        "- that applications which call the API as themselves (the client-credentials grant) still get in: every module route refuses their " +
        "own tokens now with 403 and <module>.identity-incomplete, where an application's id passed for a person's before. Map each endpoint " +
        "one calls with .AllowApplications(); its policies still apply. How such a token is told is in docs/adr/fabric/, authentication: a " +
        "generic OpenID Connect provider has to mark it (idtyp app), and with Entra ID a user's token has to carry its scope (scp), a test's " +
        "too (fabric #1061).";

    /// <summary>
    /// The test the realtime packs add for a project with sign-in, together with a browsers' hub or event stream that an
    /// application's own token no longer opens (#1086).
    /// </summary>
    private const string StreamAccessTests = "tests/Realtime.Tests/StreamAccessTests.cs";

    private const string BrowserStreamForPeople = "0.15.0";

    private const string BrowserStreamNote =
        "- that no application listens to the browsers' stream (/hubs/events or /server-events) with a token of its own: it is refused there " +
        "now with 403, as on a module route. If one has to listen, map the stream in ServerEventsEndpoints.cs with .AllowApplications(); it " +
        "then receives every event a browser of its tenant would, or every event without tenancy (fabric #1086).";

    private const string PersonRequired = "0.12.0";

    private const string DefaultPolicyKept = "0.14.0";

    /// <summary>What a change affects, which the generated CI asks from <see cref="CiFollowsTheChange"/> on (#980).</summary>
    private const string AffectedScript = ".github/scripts/affected.sh";

    private const string CiFollowsTheChange = "0.14.0";

    /// <summary>
    /// Writes the summary. <paramref name="hasOpenApiDocument"/> and <paramref name="hasBaseApi"/> say whether the
    /// project's choices write <see cref="OpenApiDocument"/> and <see cref="BaseApi"/>, so the summary names each only
    /// for a project that has it. <paramref name="skippedProbeTests"/> are the probe tests the upgrade left out beside a
    /// page the project rewrote (#676). <paramref name="legacyAspireCode"/> are the project's own AppHost and test files
    /// that use the API for .NET projects Aspire 17 drops (#900), each named with what it uses. <paramref name="reportOnlyRules"/>
    /// are the rules the upgraded project's packs ship report-only at the new version (ADR-0021).
    /// <paramref name="hasIdentities"/> says whether the project's choices write strongly typed identities (ADR-0031).
    /// <paramref name="hasMartenUnitOfWork"/> says whether they write <see cref="MartenUnitOfWork"/>,
    /// <paramref name="hasVueFocusAfter"/> whether they write <see cref="VueFocusAfterTest"/>,
    /// and <paramref name="hasUnionResults"/> whether the project's results are unions (<see cref="UnionResultStyle"/>).
    /// <paramref name="skippedCallers"/> are the module callers the upgrade left out beside the project's own (ADR-0030).
    /// </summary>
    public static string Write(
        string name,
        string oldVersion,
        string newVersion,
        UpgradeOutcome outcome,
        bool hasOpenApiDocument,
        bool hasBaseApi,
        IReadOnlyList<string> skippedProbeTests,
        IReadOnlyList<LegacyAspireFile> legacyAspireCode,
        IReadOnlyList<ReportOnlyRule> reportOnlyRules,
        bool hasIdentities = false,
        bool hasMartenUnitOfWork = false,
        bool hasVueFocusAfter = false,
        bool hasUnionResults = false,
        IReadOnlyList<string>? skippedCallers = null)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(skippedProbeTests);
        ArgumentNullException.ThrowIfNull(legacyAspireCode);
        ArgumentNullException.ThrowIfNull(reportOnlyRules);

        var summary = Write(
            $"upgraded {name} from fabric {oldVersion} to fabric {newVersion}; nothing is committed.",
            $"fabric {newVersion}",
            outcome,
            hasOpenApiDocument,
            hasBaseApi,
            [.. skippedProbeTests.Select(path =>
                $"- that {path} is added: the project's page beside it differs from what fabric {oldVersion} wrote, and the test asserts " +
                "the generated page; generate it with fabric and add it by hand if the page keeps a Manage section."),
                .. DefaultPolicyNotes(oldVersion, outcome),
                .. BringsApplicationsAllowed(oldVersion, outcome) ? (string[])[ApplicationsNote] : [],
                .. Releases.IsBefore(oldVersion, BrowserStreamForPeople) && Writes(outcome, StreamAccessTests) ? (string[])[BrowserStreamNote] : [],
                .. ScopedCiNotes(oldVersion, outcome),
                .. LegacyAspireNotes(legacyAspireCode),
                .. hasIdentities && Releases.IsBefore(oldVersion, IdentifierNames) ? IdentityNotes(outcome) : [],
                .. hasMartenUnitOfWork && Releases.IsBefore(oldVersion, MixedCommitsRefused) ? (string[])[MixedCommitNote] : [],
                .. hasVueFocusAfter && Releases.IsBefore(oldVersion, FocusAfterNeedsItsComponent) ? (string[])[FocusAfterNote] : [],
                .. hasUnionResults && Releases.IsBefore(oldVersion, UnsetResultsRefused) ? (string[])[UnsetResultNote] : [],
                .. OldApiNotes(oldVersion, outcome),
                .. CallerNotes(outcome, skippedCallers ?? [])]);
        return WithReportOnlyRules(summary, reportOnlyRules);
    }

    /// <summary>The summary, then the rules that only report yet and the command that lists what they find; it counts nothing itself.</summary>
    private static string WithReportOnlyRules(string summary, IReadOnlyList<ReportOnlyRule> rules)
    {
        var text = new StringBuilder(summary);
        Section(
            text,
            "rules report-only until a later release, which fails on their findings; dotnet test --project tests/Architecture.Tests " +
            "lists them, each as a skipped test (ADR-0021)",
            [.. rules.Select(rule => $"{rule.Name}: fails from fabric {rule.Release}")]);
        return text.ToString();
    }

    /// <summary>
    /// The note that the module routes of a project written by fabric 0.12.0 or 0.13.0 did not enforce a default policy
    /// of its own (#1046), where the upgrade brings the fix; nothing for any other project.
    /// </summary>
    private static IEnumerable<string> DefaultPolicyNotes(string oldVersion, UpgradeOutcome outcome)
    {
        var ignoredTheDefaultPolicy = !Releases.IsBefore(oldVersion, PersonRequired) && Releases.IsBefore(oldVersion, DefaultPolicyKept);
        if (!ignoredTheDefaultPolicy || !Writes(outcome, PersonEndpoints))
        {
            yield break;
        }

        yield return "- that a token your default authorization policy refuses was refused until now: with RequireAPerson() as fabric 0.12.0 and " +
            "0.13.0 wrote it, the module routes did not enforce a DefaultPolicy of the project's own (an audience, scope or claim it asks for), " +
            "nor the default of an IAuthorizationPolicyProvider of its own, only that the token names a person and the endpoint's named policy; " +
            $"the host's GET /tenants, where there is one, asked for its named policy alone. {PersonEndpoints} and src/Host/Program.cs enforce " +
            "the default now: keep that when you resolve a conflict there, and check what such tokens could reach. A project whose default " +
            "policy is ASP.NET Core's own, a signed-in user, was not affected (fabric #1046).";
    }

    private static bool BringsApplicationsAllowed(string oldVersion, UpgradeOutcome outcome) =>
        Releases.IsBefore(oldVersion, ApplicationsRefused)
        && Writes(outcome, ApplicationsAllowed);

    /// <summary>The note on what a project sets itself once its CI skips the jobs a change does not reach (#980), where the upgrade brings that.</summary>
    private static IEnumerable<string> ScopedCiNotes(string oldVersion, UpgradeOutcome outcome)
    {
        if (!Writes(outcome, AffectedScript) || !Releases.IsBefore(oldVersion, CiFollowsTheChange))
        {
            yield break;
        }

        yield return "- that the branch protection requires the check backend: CI now skips frontend and e2e for a pull request that does not reach " +
            "them, and GitHub counts a skipped check as passed; backend always runs and fails when what the change affects is unknown " +
            $"({AffectedScript}). A CI job of the project's own that needs one of them runs under if: ${{{{ always() }}}} and reads its result, " +
            "and a step of its own in backend takes if: needs.changes.outputs.backend == 'true'. Create the label ci:full, which asks for a " +
            "full run (fabric #980).";
    }

    /// <summary>Whether the upgrade brings a file: taken, merged or left as a conflict.</summary>
    private static bool Writes(UpgradeOutcome outcome, string path) =>
        outcome.Taken.Concat(outcome.Merged).Select(file => file.Path)
            .Concat(outcome.Conflicts.Select(conflict => conflict.Path))
            .Contains(path, StringComparer.Ordinal);

    /// <summary>
    /// The note on the project's own code that uses the API for .NET projects Aspire 17 drops (#900), then one line per
    /// file with what it uses; nothing when there is none. The generated code moved with #899; the project's own does not.
    /// </summary>
    private static IEnumerable<string> LegacyAspireNotes(IReadOnlyList<LegacyAspireFile> files)
    {
        if (files.Count == 0)
        {
            yield break;
        }

        yield return "- that the project's own code uses Aspire 17's API for .NET projects: AddProject and AddCSharpApp are obsolete (CS0618), " +
            "AddBuiltProject and the Projects types of the AppHost's project references are gone, and a ProjectResource builder or model query " +
            "matches nothing AddDotnetProject adds; add projects with AddDotnetProject(name, path), use DotnetProjectResource (namespace " +
            "Aspire.Hosting.Dotnet) for builders and model queries, and assert such a query is not empty. Files:";
        foreach (var file in files)
        {
            yield return $"    {file.Path}: {string.Join(", ", file.Usages)}";
        }
    }

    /// <summary>
    /// The note on code that still uses the old API of <c>typed-outcomes</c> and <c>option</c>, where the upgrade deletes it
    /// (ADR-0016 C5): only the fabric that wrote the API can tell what a use of it means, so the code moves before the upgrade.
    /// </summary>
    private static IEnumerable<string> OldApiNotes(string oldVersion, UpgradeOutcome outcome)
    {
        var deleted = outcome.Taken.Where(file => file.Status == 'D').Select(file => file.Path)
            .Concat(outcome.Conflicts.Where(conflict => conflict.Kind == ConflictKind.DeletedByGenerator).Select(conflict => conflict.Path));
        if (!Releases.IsBefore(oldVersion, OldApi.RemovedIn) || !deleted.Any(path => path is OldApi.Results or OldApi.Absence))
        {
            yield break;
        }

        yield return "- that the project's own code, tests included, no longer uses the old API of typed-outcomes and option, which fabric 0.13.0 kept " +
            "for code moved to union and nullable and fabric 0.14.0 removes: Success, Failure, IsSuccess, IsFailure, Error, Match and MapError on " +
            "a result, Option<T>, and HasValue, Value, Match, Map and GetOrDefault on a T?. What still does no longer compiles. Go back to the " +
            "commit before this upgrade, run the codemod of fabric 0.13.0, rewrite what it names, and upgrade again (ADR-0016 C5).";
    }

    /// <summary>
    /// The notes on the identities fabric renamed from <c>…Id</c> to <c>…Identifier</c> (ADR-0031): what the project's
    /// code now calls fabric's own, when the upgrade renamed any, and that the project's are its own to rename.
    /// </summary>
    private static IEnumerable<string> IdentityNotes(UpgradeOutcome outcome)
    {
        var added = outcome.Taken.Where(file => file.Status == 'A').Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        List<string> renamed =
        [
            .. outcome.Taken.Where(file => file.Status == 'D').Select(file => file.Path)
                .Concat(outcome.Conflicts.Where(conflict => conflict.Kind == ConflictKind.DeletedByGenerator).Select(conflict => conflict.Path))
                .Where(path => path.EndsWith("Id.cs", StringComparison.Ordinal) && added.Contains(path[..^"Id.cs".Length] + "Identifier.cs"))
                .Select(path => System.IO.Path.GetFileNameWithoutExtension(path))
                .Distinct()
                .Order(StringComparer.Ordinal),
        ];
        if (renamed.Count > 0)
        {
            yield return "- that the project's own code names fabric's identity types as they are called now: " +
                $"{string.Join(", ", renamed.Select(name => $"{name} is {name[..^2]}Identifier"))}; the compiler names each place that uses an old name.";
        }

        yield return "- that the project's own identity types are renamed: fabric renames none of them, whether and when to call InvoiceId " +
            "InvoiceIdentifier is up to the project (ADR-0031). In a project with strict depth the rule IdentitiesAreNamedIdentifier lists those " +
            "left, report-only at first. Rename the type only: members of DTOs and events, columns and stored events keep their names.";
    }

    /// <summary>
    /// The notes on the callers fabric writes for every module from 0.14.0 (ADR-0030 D4): what the project's endpoints do
    /// with a new one, and each left out because the module has a type of that name.
    /// </summary>
    private static IEnumerable<string> CallerNotes(UpgradeOutcome outcome, IReadOnlyList<string> skippedCallers)
    {
        if (outcome.Taken.Any(file => file.Status == 'A' && ModuleCallers.IsCaller(file.Path)))
        {
            yield return "- that the project's endpoints take the caller fabric now writes for every module, <Module>Caller(Guid Person) in its Api " +
                "project: fabric changes none of them, and code that reads the person from the token by hand keeps working. Move an endpoint by " +
                "taking the caller as a parameter and making the module's identifier of caller.Person in the request's mapping (ADR-0030). Where a " +
                "module binds its caller with a type of its own under another name, keep one of the two; a " +
                "<Module>Caller deleted with its test stays deleted until a release changes fabric's, when the upgrade asks.";
        }

        foreach (var path in skippedCallers)
        {
            yield return $"- that {path} is added: the project's module has a type of that name, which stays as it is; keep yours, or rename it " +
                $"and add fabric's as a new project has it, with {ModuleCallers.TestOf(path)} (ADR-0030).";
        }
    }

    /// <summary>
    /// Writes the summary of <c>fabric change</c> (ADR-0016 C1): the same sections as an upgrade's, with the changed
    /// choices, <c>dimension=option</c>, standing where an upgrade names the new generator.
    /// <paramref name="reportOnlyRules"/> are the rules the change brings that only report yet (C5, ADR-0021).
    /// </summary>
    public static string WriteChange(
        string name,
        IReadOnlyList<ChoiceChange> changes,
        UpgradeOutcome outcome,
        bool hasOpenApiDocument,
        bool hasBaseApi,
        IReadOnlyList<ReportOnlyRule> reportOnlyRules)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(reportOnlyRules);

        var described = string.Join(", ", changes.Select(change => $"{change.Dimension} from {change.From} to {change.To}"));
        var summary = Write(
            $"changed {name}'s {described}; nothing is committed.",
            string.Join(' ', changes.Select(change => $"{change.Dimension}={change.To}")),
            outcome,
            hasOpenApiDocument,
            hasBaseApi,
            []);
        return WithReportOnlyRules(summary, reportOnlyRules);
    }

    /// <summary>
    /// Writes the summary of <c>fabric change --module</c> (ADR-0016 C4): the same sections as <see cref="WriteChange"/>,
    /// and what the project migrates itself, since the module's own code was written for its old choices.
    /// </summary>
    public static string WriteModuleChange(
        string name,
        string module,
        IReadOnlyList<ChoiceChange> changes,
        UpgradeOutcome outcome,
        bool hasOpenApiDocument,
        bool hasBaseApi)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(outcome);

        var described = string.Join(", ", changes.Select(change => $"{change.Dimension} from {change.From} to {change.To}"));
        return Write(
            $"changed {name}'s module {module}: {described}; nothing is committed.",
            string.Join(' ', changes.Select(change => $"{change.Dimension}={change.To}")),
            outcome,
            hasOpenApiDocument,
            hasBaseApi,
            [
                $"- that the code of module {module} is migrated to its new choices (ADR-0016 C4): its entities to aggregates and value objects,",
                "  its mappings, and its migrations (add the module's EF Core migration for the changed persistence model);",
                $"- that module {module} complies with the rules the new style brings: they fail until its code does.",
            ]);
    }

    /// <summary>
    /// Writes the summary of <c>add-module</c> for a module that selects packs new to the project (ADR-0005, amended
    /// 2026-11-20): the same sections as an upgrade's, with <c>add-module &lt;module&gt;</c> standing where an upgrade names
    /// the new generator.
    /// </summary>
    public static string WriteModule(
        string name,
        string module,
        IReadOnlyList<string> newPacks,
        UpgradeOutcome outcome,
        bool hasOpenApiDocument,
        bool hasBaseApi)
    {
        ArgumentNullException.ThrowIfNull(newPacks);
        ArgumentNullException.ThrowIfNull(outcome);

        return Write(
            $"added module {module} to {name}, merging in what its packs new to the project write ({string.Join(", ", newPacks)}); nothing is committed.",
            $"add-module {module}",
            outcome,
            hasOpenApiDocument,
            hasBaseApi,
            []);
    }

    /// <summary>
    /// Writes the summary of <c>fabric remove-sample</c> (ADR-0029): the same sections as an upgrade's, with
    /// <c>remove-sample &lt;module&gt; &lt;sample&gt;</c> standing where an upgrade names the new generator, and what the
    /// project does about the sample's table when the sample has one.
    /// </summary>
    /// <param name="migrationNotes">Why the sample's migration was deleted or kept, and what follows from it; empty for a sample without one.</param>
    public static string WriteRemovedSample(
        string name,
        string module,
        string sample,
        UpgradeOutcome outcome,
        bool hasOpenApiDocument,
        bool hasBaseApi,
        IReadOnlyList<string> migrationNotes)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ArgumentNullException.ThrowIfNull(migrationNotes);

        return Write(
            $"removed the sample {sample} from {name}'s module {module}; nothing is committed.",
            $"remove-sample {module} {sample}",
            outcome,
            hasOpenApiDocument,
            hasBaseApi,
            migrationNotes);
    }

    /// <param name="theirs">What wrote the merged-in tree, as the sections name it.</param>
    private static string Write(
        string headline,
        string theirs,
        UpgradeOutcome outcome,
        bool hasOpenApiDocument,
        bool hasBaseApi,
        IReadOnlyList<string> extraNotes)
    {
        var text = new StringBuilder().AppendLine(headline);
        if (outcome.Taken.Count + outcome.Merged.Count + outcome.Conflicts.Count + outcome.LeftOut.Count == 0)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"nothing changed: the project already has what {theirs} writes.");
        }

        Section(text, $"taken from {theirs}", outcome.Taken.Select(file => $"{file.Status} {file.Path}").ToList());
        Section(text, "merged with the project's edits", outcome.Merged.Select(file => $"{file.Status} {file.Path}").ToList());
        Section(
            text,
            "conflicts to resolve, then git add and commit",
            outcome.Conflicts.Select(conflict => $"{Describe(conflict, theirs)}: {conflict.Path}").ToList());
        Section(
            text,
            "packages the merge lists twice; keep one entry of each, then git add",
            outcome.DuplicatePackages.Select(Describe).ToList());
        Section(
            text,
            "project files the merge left as no XML; repair them, and look for packages listed twice",
            [.. outcome.UnreadableProjectFiles]);
        Section(
            text,
            "left out, since the project had deleted them under their old names",
            outcome.LeftOut.Select(rename => $"{rename.To}, once {rename.From}").ToList());
        Section(
            text,
            "added beside files the project had deleted; git rm those that belong to what it deleted",
            outcome.BesideDeleted.Select(file => $"{file.Path}: the project deleted {DeletedBeside(file, theirs)}").ToList());
        var moves = MovedPackAdrs(outcome);
        Section(text, $"pack ADRs moved under {Composer.PackAdrDirectory}", moves.Select(move => $"{move.From} -> {move.To}").ToList());
        var notes = NotGuaranteed(outcome, hasOpenApiDocument, hasBaseApi);
        notes.AddRange(MoveNotes(moves));
        notes.AddRange(extraNotes);
        if (notes.Count > 0)
        {
            text.AppendLine("not guaranteed (ADR-0016 D1):");
            notes.ForEach(note => text.AppendLine(CultureInfo.InvariantCulture, $"  {note}"));
        }

        return text.ToString();
    }

    private static void Section(StringBuilder text, string heading, List<string> lines)
    {
        if (lines.Count == 0)
        {
            return;
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"{heading} ({lines.Count}):");
        foreach (var line in lines)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {line}");
        }
    }

    private static string DeletedBeside(BesideDeleted file, string theirs) => file.EmptiedFolder is { } folder
        ? $"every file of {folder}"
        : $"{string.Join(", ", file.Deleted)}, which {theirs} no longer writes";

    private static string Describe(DuplicatePackage duplicate)
    {
        var entries = duplicate.Entries;
        List<string> described = [.. entries.Select(Describe)];
        var same = entries.All(entry => entry.Metadata == entries[0].Metadata && entry.Conditions.SequenceEqual(entries[0].Conditions));
        var alone = entries.All(entry => entry.ListedWith.Count == 0);
        var advice = (same, alone) switch
        {
            (true, true) => "the same, so either goes",
            (true, false) => "the same, but take out this package alone, not those listed with it",
            _ => "they differ, so the project decides",
        };
        return $"{duplicate.Path}: {entries[0].Item} {entries[0].Package}, {string.Join(", ", described[..^1])} and {described[^1]}; {advice}";
    }

    private static string Describe(PackageEntry entry)
    {
        var metadata = entry.Metadata.Length == 0 ? "no version" : entry.Metadata;
        var condition = entry.Conditions.Count == 0 ? string.Empty : $", when {string.Join(" and ", entry.Conditions)}";
        var others = entry.ListedWith.Count == 0 ? string.Empty : $", with {string.Join(", ", entry.ListedWith)}";
        return $"line {entry.Line} ({metadata}{others}{condition}{(entry.Conflict == 0 ? string.Empty : ", in a conflict")})";
    }

    private static string Describe(UpgradeConflict conflict, string theirs) => conflict.Kind switch
    {
        ConflictKind.DeletedByProject when conflict.RenamedFrom is { } old => $"deleted by the project as {old}, renamed and changed by {theirs}",
        ConflictKind.BothChanged => "both changed",
        ConflictKind.BothAdded => "both added",
        ConflictKind.DeletedByProject => $"deleted by the project, changed by {theirs}",
        ConflictKind.DeletedByGenerator => $"changed by the project, deleted by {theirs}",
        _ => throw new ArgumentOutOfRangeException(nameof(conflict), conflict.Kind, null),
    };

    /// <summary>
    /// The pack ADRs fabric 0.7.0 and earlier numbered by their place among the selected packs,
    /// <c>docs/adr/NNNN-&lt;dimension&gt;-&lt;option&gt;.md</c>, that this merge removes while it adds the same name under
    /// <see cref="Composer.PackAdrDirectory"/> (ADR-0018). <c>Edited</c>: the project had changed the old file, so its
    /// removal is a conflict.
    /// </summary>
    private static List<(string From, string To, bool Edited)> MovedPackAdrs(UpgradeOutcome outcome)
    {
        var added = outcome.Taken.Where(file => file.Status == 'A').Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        return [.. outcome.Taken.Where(file => file.Status == 'D').Select(file => (file.Path, Edited: false))
            .Concat(outcome.Conflicts.Where(conflict => conflict.Kind == ConflictKind.DeletedByGenerator).Select(conflict => (conflict.Path, Edited: true)))
            .Select(removed => (From: removed.Path, To: Composer.PackAdrDirectory + UnnumberedName(removed.Path), removed.Edited))
            .Where(move => move.To != Composer.PackAdrDirectory && added.Contains(move.To))
            .OrderBy(move => move.From, StringComparer.Ordinal)];
    }

    /// <summary><c>base-core.md</c> for <c>docs/adr/0001-base-core.md</c>; empty for any other path.</summary>
    private static string UnnumberedName(string path)
    {
        if (!path.StartsWith(AdrDirectory, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        var name = path[AdrDirectory.Length..];
        return name.Length > 5 && !name.Contains('/', StringComparison.Ordinal) && name[..4].All(char.IsAsciiDigit) && name[4] == '-'
            ? name[5..]
            : string.Empty;
    }

    private static IEnumerable<string> MoveNotes(List<(string From, string To, bool Edited)> moves)
    {
        if (moves.Count == 0)
        {
            yield break;
        }

        yield return "- that the project's own ADRs, docs and code cite the moved pack ADRs by their new names: search for each old file name " +
            $"and its number (ADR-NNNN) and point them at the new name under {Composer.PackAdrDirectory}.";
        foreach (var move in moves.Where(move => move.Edited))
        {
            yield return $"- that the project's edits of a moved pack ADR reach its new name: carry them from {move.From} to {move.To}, then git rm the old file.";
        }
    }

    /// <summary>D1's list, each only where the upgrade touched what it is about.</summary>
    private static List<string> NotGuaranteed(UpgradeOutcome outcome, bool hasOpenApiDocument, bool hasBaseApi)
    {
        var paths = outcome.Taken.Select(file => file.Path)
            .Concat(outcome.Merged.Select(file => file.Path))
            .Concat(outcome.Conflicts.Select(conflict => conflict.Path))
            .ToList();

        List<string> notes = [];
        if (outcome.ProjectEdited)
        {
            notes.Add("- that the project builds and passes its tests: it has edits of its own; build and test it.");
        }

        if (paths.Any(path => System.IO.Path.GetFileName(path) == "package.json"))
        {
            notes.Add("- that pnpm-lock.yaml matches a changed package.json: install again and commit the lockfile.");
        }

        if (paths.Any(path => path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            notes.Add("- that a changed persistence model has its EF Core migration: C# files changed; add a migration if a model did.");
        }

        // The host serves the document from its C#, all of which is under src/; which change alters it cannot be told
        // from a path (a Kernel enum's JSON converter is enough), so any C# file there counts.
        var changesTheHost = paths.Any(path => path.StartsWith("src/", StringComparison.Ordinal) && path.EndsWith(".cs", StringComparison.Ordinal));
        if (hasOpenApiDocument && changesTheHost)
        {
            notes.Add($"- that {OpenApiDocument} and the client generated from it match what the host serves: C# under src/ changed; " +
                "run the integration tests, which rewrite the document, commit it, then run pnpm codegen in web/app and adapt the screens.");
        }

        // Client code a pack generates is written against the stock base API (its exports, and with RTK Query the
        // FetchBaseQueryError its base query reports); a project's own wrapper may not give them. A change to the base
        // API alone brings no new code that relies on it, and is listed as taken, merged or a conflict anyway.
        var changesItsCallers = paths.Any(path => path.StartsWith(WebSource, StringComparison.Ordinal) && path != BaseApi);
        if (hasBaseApi && changesItsCallers)
        {
            notes.Add($"- that generated client code under {WebSource} works with the project's {BaseApi}: it relies on that file's " +
                "exports and its base query's error type as fabric writes them (FetchBaseQueryError with RTK Query); keep them, then run pnpm build in web/app.");
        }

        // A project generated before AddModuleAdapters (0.8.0) registers its stores by hand. Which registrations are
        // its own cannot be told from the generated trees, so the rule names them and the summary only says so.
        if (paths.Contains(RegisteredOnceRule, StringComparer.Ordinal))
        {
            notes.Add("- that no module registers by hand a store AddModuleAdapters registers by convention: the architecture rule " +
                "EveryModuleServiceIsRegisteredOnce fails on such a second registration, naming it; delete the hand registration.");
        }

        if (paths.Any(path => path.StartsWith("docs/adr/", StringComparison.Ordinal)))
        {
            notes.Add("- that the project's own ADRs and code agree with a changed pack ADR under docs/adr/.");
        }

        return notes;
    }
}
