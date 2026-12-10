namespace Fabric.Packs.Tests;

/// <summary>
/// A test class that reads the repository's files itself, or every pack, can be altered by a change to any pack (#987,
/// rule 5): it is recorded as using <c>*</c>, and a pull request that changes any option's pack runs it.
/// </summary>
public sealed class PackUseOfTheRepositoryTests
{
    private static readonly string Class = typeof(PackUseOfTheRepositoryTests).FullName!;

    [Fact]
    public void The_repository_s_root_is_a_use_of_every_pack()
    {
        Directory.Exists(Repository.Root).ShouldBeTrue();

        PackUse.Log.Recorded(Class).ShouldContain("*");
    }

    [Fact]
    public void Reading_all_the_repository_s_packs_is_a_use_of_every_pack()
    {
        Repository.Packs.Packs.ShouldBeOfType<RecordedPacks>();

        Repository.Packs.Packs.Values.ShouldNotBeEmpty();

        PackUse.Log.Recorded(Class).ShouldContain("*");
    }
}
