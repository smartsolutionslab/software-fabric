namespace Fabric.Packs.Tests;

/// <summary>
/// The errors found while the repository's packs were loaded are of every pack: a test class that reads them, to say
/// that all packs load, can be altered by a change to any pack (#987, rule 5), so it is recorded as using <c>*</c>.
/// This class does nothing else, so nothing else can have recorded it.
/// </summary>
public sealed class PackUseOfTheLoadErrorsTests
{
    [Fact]
    public void Reading_the_errors_of_loading_the_repository_s_packs_is_a_use_of_every_pack()
    {
        Repository.Packs.Errors.ShouldBeEmpty();

        PackUse.Log.Recorded(typeof(PackUseOfTheLoadErrorsTests).FullName!).ShouldBe(["*"]);
    }
}
