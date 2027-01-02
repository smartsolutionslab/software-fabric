using System.Diagnostics;

namespace Fabric.Packs.Tests;

/// <summary>
/// The process's record of the option packs each test class asked for (#987). A shard of a full run sets
/// <c>FABRIC_PACK_USE</c> to the file it is written to (build/test-shard.sh); without it the record stays in memory.
/// </summary>
internal static class PackUse
{
    /// <summary>The option that stands for every pack, and the class that stands for no test class.</summary>
    public const string Everything = "*";

    public static PackUseLog Log { get; } = new(Environment.GetEnvironmentVariable("FABRIC_PACK_USE") is { Length: > 0 } path ? path : null);

    /// <summary>
    /// The test class a use of a pack belongs to: the class of the running test; else, since theory data and static
    /// members are built while the tests are discovered, the nearest test class whose code is on the stack; else
    /// <see cref="Everything"/>, a use outside any class, which a change to that pack answers by running every class.
    /// </summary>
    public static string TestClass
    {
        get
        {
            if (TestContext.Current.TestClass?.TestClassName is { } running)
            {
                return running;
            }

            foreach (var frame in new StackTrace().GetFrames())
            {
                var type = frame.GetMethod()?.DeclaringType;
                while (type?.DeclaringType is { } outer)
                {
                    type = outer;
                }

                if (type is { FullName: { } name } && IsTestClass(type))
                {
                    return name;
                }
            }

            return Everything;
        }
    }

    /// <summary>Records every pack for the test class that is running.</summary>
    public static void RecordEverything() => Log.Record(TestClass, Everything);

    private static bool IsTestClass(Type type) =>
        type.Assembly == typeof(PackUse).Assembly
        && type.GetMethods().Any(method => method.IsDefined(typeof(FactAttribute), inherit: true));
}
