using System.Globalization;
using System.Text;

namespace Fabric.Core.Codemod;

/// <summary>What <c>fabric codemod</c> prints: the files it rewrote, and each use of the old API it left, with the reason.</summary>
internal static class CodemodSummary
{
    public static string Write(string name, Rewriting rewriting)
    {
        var summary = new StringBuilder();
        if (rewriting.Changed.Count == 0)
        {
            Line(summary, $"{name} has nothing to rewrite.");
        }
        else
        {
            Line(summary, $"rewrote {Counted(rewriting.Changed.Count, "file")} of {name}; nothing is committed.");
            foreach (var file in rewriting.Changed)
            {
                Line(summary, $"  M {file.Path}");
            }
        }

        if (rewriting.Left.Count > 0)
        {
            Line(summary, string.Empty);
            Line(summary, $"left for you, {Counted(rewriting.Left.Count, "place")}; run the command again after changing one that kept others:");
            foreach (var use in rewriting.Left)
            {
                Line(summary, $"  {use.Path}:{use.Line}: {use.Reason}");
            }
        }

        if (rewriting.Changed.Count > 0)
        {
            Line(summary, string.Empty);
            Line(summary, "next: format (bash .github/scripts/format.sh), build and run the tests, then review and commit the diff on its own.");
        }

        return summary.ToString();
    }

    private static string Counted(int count, string noun) => string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");

    private static void Line(StringBuilder summary, string line) => summary.Append(line).Append('\n');
}
