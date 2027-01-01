using Fabric.Core.Choices;

namespace Fabric.Packs.Tests;

/// <summary>
/// A class that only reads a generated ci.yml uses the packs that generated it (#987, #1145): without a record of them,
/// a pull request that changes a workflow step in one of those packs would not run the class. A class of its own, since
/// the record is per test class.
/// </summary>
public sealed class PackUseOfTheWorkflowTests
{
    [Fact]
    public void A_generated_workflow_records_exactly_the_options_its_profile_chooses_for_the_class_that_read_it()
    {
        var choices = ChoiceResolver.Resolve(Repository.Catalog, "saas-standard-vue", []).Choices.ShouldNotBeNull();
        string[] chosen = [.. choices.Project.Concat(choices.ModuleDefaults).SelectMany(entry => entry.Value.Select(option => $"{entry.Key}.{option}"))];
        chosen.ShouldContain("frontend.framework.vue");

        CiWorkflow.Of("saas-standard-vue").Jobs.ShouldContain("e2e");

        PackUse.Log.Recorded(typeof(PackUseOfTheWorkflowTests).FullName!).ShouldBe(chosen, ignoreOrder: true, "a change to a pack runs the classes recorded for its option.");
    }
}
