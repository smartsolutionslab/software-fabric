using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fabric.Core.Codemod;

/// <summary>
/// The global usings of a project, from its MSBuild files and from <c>global using</c> in its code. MSBuild is not run, so
/// two sets are told apart: <see cref="All"/> that may apply to some file, and for each file those that surely do.
/// </summary>
/// <param name="All">Every global using, as directives take them. One with an MSBuild property in it is kept as written.</param>
/// <param name="Files">The files given, each with its certain usings.</param>
public sealed partial record ProjectUsings(IReadOnlyList<string> All, IReadOnlyList<SourceFile> Files)
{
    /// <summary>What the SDK adds where <c>ImplicitUsings</c> is on, whatever the kind of project.</summary>
    internal static readonly string[] Implicit =
    [
        "System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks",
    ];

    public static ProjectUsings Read(IReadOnlyList<(string Path, string Text)> buildFiles, IReadOnlyList<SourceFile> files)
    {
        ArgumentNullException.ThrowIfNull(buildFiles);
        ArgumentNullException.ThrowIfNull(files);

        BuildFile[] builds = [.. buildFiles.Select(file => BuildFile.Parse(file.Path, file.Text)).OfType<BuildFile>()];
        BuildFile[] projects = [.. builds.Where(build => build.IsProject)];
        var written = files.Where(file => GlobalUsing().IsMatch(file.Text)).ToDictionary(file => file.Path, GlobalUsingsIn, StringComparer.Ordinal);
        var certain = projects.ToDictionary(project => project.Path, project => Certain(project, builds, projects, written), StringComparer.Ordinal);
        SortedSet<string> all = new(builds.SelectMany(build => build.Usings).SelectMany(BuildFile.Directives), StringComparer.Ordinal);
        all.UnionWith(written.Values.SelectMany(usings => usings.Certain.Concat(usings.Possible)));
        return new ProjectUsings([.. all], [.. files.Select(file => file with { CertainUsings = OfFile(file.Path, builds, projects, certain) })]);
    }

    /// <summary>What every project that compiles the file has; where none is known to, what every project has.</summary>
    private static string[] OfFile(string path, BuildFile[] builds, BuildFile[] projects, Dictionary<string, SortedSet<string>> certain)
    {
        var owners = projects.Where(project => project.IsAbove(path) || project.Compiles(path)).ToArray();
        if (owners.Length == 0 || builds.Any(build => !build.IsProject && build.Compiles(path)))
        {
            owners = projects;
        }

        return owners.Length == 0 ? [] : [.. owners.Select(owner => certain[owner.Path]).Aggregate(static (one, other) => [.. one.Intersect(other, StringComparer.Ordinal)]).Order(StringComparer.Ordinal)];
    }

    private static SortedSet<string> Certain(BuildFile project, BuildFile[] builds, BuildFile[] projects, Dictionary<string, (string[] Certain, string[] Possible)> written)
    {
        BuildFile[] chain = [project, .. Above(project, builds, "Directory.Build.props"), .. Above(project, builds, "Directory.Build.targets")];
        SortedSet<string> usings = new(chain.SelectMany(build => build.Usings.Where(item => BuildFile.Applies(item, project.Name))).SelectMany(BuildFile.Directives), StringComparer.Ordinal);
        if (chain.SelectMany(build => build.Properties("ImplicitUsings").Select(property => BuildFile.Applies(property, project.Name) && property.Value.Trim() is "enable" or "true")).DefaultIfEmpty(false).All(isOn => isOn))
        {
            usings.UnionWith(Implicit);
        }

        if (!builds.Any(build => build.ChoosesItsFiles))
        {
            usings.UnionWith(written.Where(file => Nearest(file.Key, projects) == project).SelectMany(file => file.Value.Certain));
        }

        string[] removed = [.. builds.SelectMany(build => build.Removed)];
        usings.RemoveWhere(name => BuildFile.IsComputed(name) || removed.Any(gone => BuildFile.IsComputed(gone) || gone.Contains('*', StringComparison.Ordinal) || name.EndsWith(gone, StringComparison.Ordinal)));
        return usings;
    }

    /// <summary>The nearest file of the name above the project, which MSBuild imports, and those further up that it imports in turn.</summary>
    private static IEnumerable<BuildFile> Above(BuildFile project, BuildFile[] builds, string name)
    {
        if (builds.Any(build => build.Properties("ImportDirectoryBuildProps").Concat(build.Properties("ImportDirectoryBuildTargets")).Any()))
        {
            yield break;
        }

        BuildFile[] above = [.. builds.Where(build => build.Path.Split('/')[^1] == name && build.IsAbove(project.Path)).OrderByDescending(build => build.Folder.Length)];
        for (var index = 0; index < above.Length && (index == 0 || above[index - 1].Imports(above[index], name)); index++)
        {
            yield return above[index];
        }
    }

    private static BuildFile? Nearest(string path, BuildFile[] projects) =>
        projects.Where(project => project.IsAbove(path)).MaxBy(project => project.Folder.Length);

    private static (string[] Certain, string[] Possible) GlobalUsingsIn(SourceFile file)
    {
        var root = CSharpSyntaxTree.ParseText(file.Text).GetCompilationUnitRoot();
        var active = Directives(root);
        var inactive = Syntax.Inactive(root.SyntaxTree).SelectMany(trivia => Directives(SyntaxFactory.ParseCompilationUnit(trivia.ToFullString())));
        return Syntax.DependsOnSymbols(root) ? ([], [.. active, .. inactive]) : (active, []);
    }

    private static string[] Directives(CompilationUnitSyntax root) => [.. root.Usings.Where(directive => directive.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)).Select(Syntax.Directive)];

    [GeneratedRegex(@"\bglobal\s+using\b")]
    private static partial Regex GlobalUsing();

    /// <summary>An MSBuild file, read for its usings and for what it compiles.</summary>
    private sealed partial class BuildFile
    {
        private readonly XDocument document;

        private readonly Regex[] compiled;

        private BuildFile(string path, XDocument document)
        {
            Path = path;
            this.document = document;
            Folder = path.Contains('/', StringComparison.Ordinal) ? path[..(path.LastIndexOf('/') + 1)] : string.Empty;
            compiled = [.. Items("Compile", "Include").Select(pattern => Files(Folder, pattern))];
        }

        public string Path { get; }

        /// <summary>The folder the file is in, with a <c>/</c> behind it, or nothing for the project's root.</summary>
        public string Folder { get; }

        public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

        public bool IsProject => Path.EndsWith(".csproj", StringComparison.Ordinal);

        public IEnumerable<XElement> Usings => Elements("Using").Where(item => item.Attribute("Include") is not null);

        public IEnumerable<string> Removed => Items("Using", "Remove");

        public bool ChoosesItsFiles => Items("Compile", "Remove").Any() || Properties("EnableDefaultCompileItems").Concat(Properties("EnableDefaultItems")).Any();

        public static BuildFile? Parse(string path, string text)
        {
            try
            {
                return new BuildFile(path, XDocument.Parse(text));
            }
            catch (XmlException)
            {
                return null;
            }
        }

        public static bool IsComputed(string name) => name.AsSpan().ContainsAny('$', '@', '%');

        public static IEnumerable<string> Directives(XElement item)
        {
            var isStatic = string.Equals(item.Attribute("Static")?.Value, "true", StringComparison.OrdinalIgnoreCase);
            var before = item.Attribute("Alias")?.Value is { Length: > 0 } alias ? $"{alias} = " : isStatic ? "static " : string.Empty;
            return Split(item.Attribute("Include")!.Value).Select(name => before + name);
        }

        public bool IsAbove(string path) => path.StartsWith(Folder, StringComparison.Ordinal);

        public bool Compiles(string path) => compiled.Any(pattern => pattern.IsMatch(path));

        public IEnumerable<XElement> Properties(string name) => Elements(name).Where(element => element.Parent?.Name.LocalName == "PropertyGroup");

        /// <summary>Whether the file surely imports the next one of the name above it: by its path, or by asking MSBuild for that name.</summary>
        public bool Imports(BuildFile next, string name) =>
            Elements("Import").Any(import => import.Attribute("Condition") is null && import.Parent == document.Root && Names(import.Attribute("Project")?.Value.Trim().Replace('\\', '/') ?? string.Empty, next, name));

        private bool Names(string imported, BuildFile next, string name)
        {
            if (AskedFor().Match(imported) is { Success: true } asked)
            {
                return asked.Groups[1].Value == name || (asked.Groups[2].Value == name && asked.Groups[3].Value == name);
            }

            var folders = Folder.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var up = UpTo().Match(imported) is { Success: true } path && path.Groups[2].Value == name ? path.Groups[1].Length / 3 : 0;
            return up > 0 && up <= folders.Length && next.Folder == string.Concat(folders[..^up].Select(folder => folder + "/"));
        }

        /// <summary>Whether an element surely takes effect for the project: nothing but its name decides it.</summary>
        public static bool Applies(XElement element, string project) =>
            element.AncestorsAndSelf().All(part => part == element || part.Name.LocalName is "ItemGroup" or "PropertyGroup" or "Project") &&
            element.AncestorsAndSelf().All(part => Holds(part.Attribute("Condition")?.Value, project));

        private static bool Holds(string? condition, string project) =>
            string.IsNullOrWhiteSpace(condition) || And().Split(condition).All(part =>
                NameCondition().Match(part) is { Success: true } match &&
                string.Equals(match.Groups[2].Value, project, StringComparison.OrdinalIgnoreCase) == (match.Groups[1].Value == "=="));

        private static IEnumerable<string> Split(string names) => names.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        /// <summary>The files a <c>Compile</c> item may name; a property in it may be anything.</summary>
        private static Regex Files(string folder, string pattern)
        {
            var written = Property().Replace(pattern.Replace('\\', '/'), "**");
            Stack<string> parts = [];
            foreach (var part in (written.StartsWith("**", StringComparison.Ordinal) ? written : folder + written).Split('/', StringSplitOptions.RemoveEmptyEntries).Where(part => part != "."))
            {
                if (part == ".." && parts.TryPeek(out var last) && !last.Contains("**", StringComparison.Ordinal))
                {
                    parts.Pop();
                }
                else if (part != "..")
                {
                    parts.Push(part);
                }
            }

            var path = Regex.Escape(string.Join('/', parts.Reverse())).Replace(@"\*\*/", "(.*/)?", StringComparison.Ordinal).Replace(@"\*\*", ".*", StringComparison.Ordinal);
            return new Regex($"^{path.Replace(@"\*", "[^/]*", StringComparison.Ordinal).Replace(@"\?", ".", StringComparison.Ordinal)}$", RegexOptions.CultureInvariant);
        }

        private IEnumerable<XElement> Elements(string name) => document.Descendants().Where(element => element.Name.LocalName == name);

        private IEnumerable<string> Items(string name, string attribute) => Elements(name).Select(item => item.Attribute(attribute)?.Value).OfType<string>().SelectMany(Split);

        [GeneratedRegex(@"^\$\(\[MSBuild\]::Get(?:PathOfFileAbove\(\s*'?([\w.]+)'?\s*,.*\)\)|DirectoryNameOfFileAbove\(.*,\s*'?([\w.]+)'?\s*\)\)/([\w.]+))$")]
        private static partial Regex AskedFor();

        [GeneratedRegex(@"^(?:\$\(MSBuildThisFileDirectory\))?((?:\.\./)+)([\w.]+)$")]
        private static partial Regex UpTo();

        [GeneratedRegex(@"\s+and\s+", RegexOptions.IgnoreCase)]
        private static partial Regex And();

        [GeneratedRegex(@"^\s*'\$\(MSBuildProjectName\)'\s*(==|!=)\s*'([^'$%@]*)'\s*$")]
        private static partial Regex NameCondition();

        [GeneratedRegex(@"[$@%]\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)")]
        private static partial Regex Property();
    }
}
