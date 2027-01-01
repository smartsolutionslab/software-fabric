using Xunit.Sdk;
using Xunit.v3;

[assembly: TestCollectionOrderer(typeof(Fabric.Cli.Tests.LongestFirst))]

namespace Fabric.Cli.Tests;

/// <summary>
/// Starts the classes that take minutes before the others (#1147). A class runs its tests one after another, so one of
/// these started last runs on alone while the other cores idle. A class missing here costs time, nothing else;
/// build/tests-all-ran.sh prints what each takes.
/// </summary>
public sealed class LongestFirst : ITestCollectionOrderer
{
    private static readonly Type[] Longest =
    [
        typeof(ModuleRulesUpgradeTests),
        typeof(ChangeModuleCommandTests),
        typeof(UpgradeCommandTests),
        typeof(RemovedSampleUpgradeTests),
        typeof(IdentityNamesUpgradeTests),
        typeof(FakesLibraryUpgradeTests),
        typeof(ReportOnlyRuleUpgradeTests),
        typeof(ModuleCallerUpgradeTests),
    ];

    public IReadOnlyCollection<TTestCollection> OrderTestCollections<TTestCollection>(IReadOnlyCollection<TTestCollection> testCollections)
        where TTestCollection : ITestCollection =>
        [.. testCollections.OrderBy(Place).ThenBy(collection => collection.TestCollectionDisplayName, StringComparer.Ordinal)];

    private static int Place<TTestCollection>(TTestCollection collection)
        where TTestCollection : ITestCollection
    {
        var place = Array.FindIndex(Longest, type => collection.TestCollectionDisplayName.Contains($" {type.FullName} ", StringComparison.Ordinal));
        return place < 0 ? Longest.Length : place;
    }
}
