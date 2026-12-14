namespace Fabric.Packs.Tests;

/// <summary>
/// A test class that asks the repository's packs for one option's pack is recorded as using that pack alone (#987,
/// rule 5): reading the catalog is no use of a pack. This class does nothing else, so its record is exact.
/// </summary>
public sealed class PackUseByKeyTests
{
    [Fact]
    public void A_pack_asked_for_by_its_option_is_the_only_one_recorded_for_the_class()
    {
        Repository.Catalog.Profiles.ShouldNotBeEmpty();

        Repository.Packs.Packs["backend.llm.anthropic"].Option.ShouldBe("backend.llm.anthropic");

        PackUse.Log.Recorded(typeof(PackUseByKeyTests).FullName!).ShouldBe(["backend.llm.anthropic"]);
    }
}
