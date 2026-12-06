using System.Text;
using System.Text.RegularExpressions;

namespace Fabric.Core.Upgrade;

/// <summary>
/// A project's own AppHost and test code that uses the API for .NET projects Aspire 17 drops (#895, #900):
/// <c>AddProject</c> and <c>AddCSharpApp</c> (obsolete, CS0618), <c>AddBuiltProject</c> and the <c>Projects</c> types of
/// the AppHost's project references (gone), and <c>ProjectResource</c> (matches nothing <c>AddDotnetProject</c> adds).
/// The upgrade summary names each such file (ADR-0016 D1). Comments are not searched.
/// </summary>
public static partial class LegacyAspireCode
{
    private static readonly (string Label, Regex Pattern)[] Labels =
    [
        ("AddProject", AddProject()),
        ("AddCSharpApp", AddCSharpApp()),
        ("AddBuiltProject", AddBuiltProject()),
        ("ProjectResource", ProjectResource()),
        ("Projects.<type>", ProjectsType()),
    ];

    /// <summary>What <paramref name="source"/>, C#, uses of the dropped API outside comments: each label once, in a fixed order.</summary>
    public static IReadOnlyList<string> Usages(string source)
    {
        ArgumentNullException.ThrowIfNull(source);

        // A namespace or using directive names namespaces, never a Projects type: a project named "projects" has the root
        // namespace Projects, and its own namespace lines must not be named (#900).
        var code = Directive().Replace(WithoutComments(source), string.Empty);
        return [.. Labels.Where(label => label.Pattern.IsMatch(code)).Select(label => label.Label)];
    }

    /// <summary>
    /// The regular files in the index after the merge, under <c>src/AppHost/</c> or <c>tests/</c> and ending in
    /// <c>.cs</c>, whose content in the working tree, conflict markers and all, uses the dropped API; ordered by path.
    /// </summary>
    internal static IReadOnlyList<LegacyAspireFile> Find(GitRepository repository, string projectDirectory)
    {
        List<LegacyAspireFile> found = [];
        foreach (var path in repository.IndexedFiles("src/AppHost/", "tests/"))
        {
            if (!path.EndsWith(".cs", StringComparison.Ordinal))
            {
                continue;
            }

            var file = new FileInfo(Path.Combine(projectDirectory, path));
            if (!file.Exists || file.LinkTarget is not null)
            {
                continue;
            }

            var usages = Usages(File.ReadAllText(file.FullName));
            if (usages.Count > 0)
            {
                found.Add(new LegacyAspireFile(path, usages));
            }
        }

        return found;
    }

    /// <summary>
    /// <paramref name="source"/> with its line and block comments and the text of its string and character literals
    /// blanked, line breaks kept; a comment marker inside a literal is not a comment.
    /// </summary>
    private static string WithoutComments(string source)
    {
        var code = new StringBuilder(source.Length);
        var index = 0;
        while (index < source.Length)
        {
            var current = source[index];
            var next = index + 1 < source.Length ? source[index + 1] : '\0';
            if (current == '/' && next == '/')
            {
                while (index < source.Length && source[index] != '\n')
                {
                    index++;
                }
            }
            else if (current == '/' && next == '*')
            {
                var end = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                index = end < 0 ? source.Length : end + 2;
                code.Append(' ');
            }
            else if (current == '"' || current == '\'')
            {
                // Text in a literal is not code: it is blanked too, its line breaks kept, and a comment marker inside it is
                // not a comment.
                var end = LiteralEnd(source, index);
                for (var position = index; position < end; position++)
                {
                    code.Append(source[position] == '\n' ? '\n' : ' ');
                }

                index = end;
            }
            else
            {
                code.Append(current);
                index++;
            }
        }

        return code.ToString();
    }

    /// <summary>The index just past the string or character literal that starts at <paramref name="start"/>.</summary>
    private static int LiteralEnd(string source, int start)
    {
        var quote = source[start];
        var quotes = 0;
        while (quote == '"' && start + quotes < source.Length && source[start + quotes] == '"')
        {
            quotes++;
        }

        if (quotes >= 3)
        {
            var closing = source.IndexOf(new string('"', quotes), start + quotes, StringComparison.Ordinal);
            return closing < 0 ? source.Length : closing + quotes;
        }

        var verbatim = quote == '"' && ((start > 0 && source[start - 1] == '@') || (start > 1 && source[start - 1] == '$' && source[start - 2] == '@'));
        var index = start + 1;
        while (index < source.Length)
        {
            var current = source[index];
            if (verbatim && current == '"')
            {
                if (index + 1 < source.Length && source[index + 1] == '"')
                {
                    index += 2;
                    continue;
                }

                return index + 1;
            }

            if (!verbatim && current == '\\')
            {
                index += 2;
                continue;
            }

            if (current == quote)
            {
                return index + 1;
            }

            if (!verbatim && current == '\n')
            {
                return index;
            }

            index++;
        }

        return source.Length;
    }

    [GeneratedRegex(@"\bAddProject\s*[<(]")]
    private static partial Regex AddProject();

    [GeneratedRegex(@"\bAddCSharpApp\s*[<(]")]
    private static partial Regex AddCSharpApp();

    [GeneratedRegex(@"\bAddBuiltProject\s*\(")]
    private static partial Regex AddBuiltProject();

    [GeneratedRegex(@"\bProjectResource\b")]
    private static partial Regex ProjectResource();

    /// <summary>
    /// A type Aspire generated for a project reference: one name after <c>Projects.</c>, so a project's own qualified
    /// name under a root namespace Projects (<c>Projects.Integration.Tests.AspireFixture</c>) is not one.
    /// </summary>
    [GeneratedRegex(@"(?<![\w.])Projects\.(?!AppHost\b)(?>[A-Za-z_]\w*)(?!\s*\.)")]
    private static partial Regex ProjectsType();

    /// <summary>A namespace declaration, or a using directive (global, static or an alias), up to its end.</summary>
    [GeneratedRegex(@"^[ \t]*(?:namespace[ \t]+[\w.@]+|(?:global[ \t]+)?using[ \t]+(?:static[ \t]+)?(?:@?\w+[ \t]*=[ \t]*)?(?:global::)?[\w.@]+(?:<[^;\r\n]*>)?[ \t]*;)", RegexOptions.Multiline)]
    private static partial Regex Directive();
}
