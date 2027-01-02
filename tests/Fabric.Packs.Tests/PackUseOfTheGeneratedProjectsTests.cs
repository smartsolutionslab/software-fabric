namespace Fabric.Packs.Tests;

/// <summary>
/// The generated files of every profile and matrix combination are written once per run and shared, so the generator
/// records its packs only for the class that asked first. Every class that reads them is recorded for every pack (#987,
/// rule 5), or a change to a pack would not select the others.
/// </summary>
public sealed class PackUseOfTheGeneratedProjectsTests
{
    [Fact]
    public void A_class_that_reads_the_shared_generated_files_is_recorded_for_every_pack()
    {
        // Without this test's context, so the files are written for the class whose code the thread runs.
        var another = new Thread(NamedConditionsTests.ReadTheGeneratedFiles);
        another.UnsafeStart();
        another.Join();

        GeneratedProjects.DistinctFiles.ShouldNotBeEmpty();

        PackUse.Log.Recorded(typeof(PackUseOfTheGeneratedProjectsTests).FullName!).ShouldContain(PackUse.Everything);
    }
}
