namespace Fabric.Packs.Tests;

/// <summary>
/// Theory data is built while the tests are discovered, before any test of the class runs: a pack asked for in a test
/// class's static initializer is still recorded for that class (#987, rule 5), not as used outside any class, which
/// would select every class whenever that pack changes.
/// </summary>
public sealed class PackUseInTheoryDataTests
{
    public static TheoryData<bool> Found { get; } = new() { Repository.Packs.Packs.ContainsKey("backend.llm.ollama") };

    [Theory]
    [MemberData(nameof(Found))]
    public void A_pack_asked_for_while_the_class_s_theory_data_is_built_is_recorded_for_the_class(bool found)
    {
        found.ShouldBeTrue();

        PackUse.Log.Recorded(typeof(PackUseInTheoryDataTests).FullName!).ShouldBe(["backend.llm.ollama"]);
    }
}
