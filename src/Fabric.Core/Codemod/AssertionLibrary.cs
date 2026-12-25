using Microsoft.CodeAnalysis;

namespace Fabric.Core.Codemod;

/// <summary>
/// The members of the packs' assertion libraries that <see cref="Assertions"/> reads and writes, declared as the libraries
/// declare them: no package is read, and the compiler checks what is written all the same.
/// </summary>
internal static class AssertionLibrary
{
    private const string Declaring = "FabricAssertions";

    public static string Source(string? name) => name switch
    {
        "shouldly" => """
            namespace Shouldly
            {
                public static class FabricAssertions
                {
                    public static void ShouldBeTrue(this bool actual, string? customMessage = null) { }
                    public static void ShouldBeFalse(this bool actual, string? customMessage = null) { }
                    public static T ShouldBeOfType<T>(this object? actual, string? customMessage = null) => throw null!;
                    public static T ShouldBeAssignableTo<T>(this object? actual, string? customMessage = null) => throw null!;
                }
            }
            """,
        "awesome-assertions" => """
            namespace AwesomeAssertions
            {
                public static class FabricAssertions
                {
                    public static OfBoolean Should(this bool actual) => throw null!;
                    public static OfObject Should(this object? actual) => throw null!;
                    public sealed class OfBoolean
                    {
                        public object BeTrue(string because = "", params object[] becauseArgs) => this;
                        public object BeFalse(string because = "", params object[] becauseArgs) => this;
                    }
                    public sealed class OfObject
                    {
                        public object BeOfType<T>(string because = "", params object[] becauseArgs) => this;
                        public object BeAssignableTo<T>(string because = "", params object[] becauseArgs) => this;
                    }
                }
            }
            """,
        _ => string.Empty,
    };

    public static bool Declares(ISymbol? symbol)
    {
        var type = symbol?.ContainingType;
        return (type?.ContainingType ?? type) is { Name: Declaring, ContainingNamespace.Name: "Shouldly" or "AwesomeAssertions" };
    }
}
