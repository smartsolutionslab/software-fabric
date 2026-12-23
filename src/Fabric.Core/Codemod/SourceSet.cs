using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Fabric.Core.Codemod;

/// <summary>
/// The project's sources compiled as one assembly, against the running runtime only. Every type the project declares
/// resolves; a type of one of its packages does not.
/// </summary>
internal sealed class SourceSet
{
    private static readonly SymbolDisplayFormat Full = SymbolDisplayFormat.CSharpErrorMessageFormat.RemoveMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private static readonly Lazy<ImmutableArray<MetadataReference>> Runtime = new(ReadRuntime);

    /// <summary>As the SDK sets it for the latest language: above every version the compiler has warnings for.</summary>
    private const int AllWarnings = 9999;

    private readonly CSharpCompilation compilation;

    private IReadOnlyList<string> computedStatics = [];

    private readonly IReadOnlyList<SourceFile> files;

    private Action<string> entering = _ => { };

    private SourceSet(CSharpCompilation compilation, IReadOnlyList<SourceFile> files, string kernel)
    {
        this.compilation = compilation;
        this.files = files;
        Kernel = new KernelTypes(compilation, kernel);
        Trees = [.. compilation.SyntaxTrees.Skip(1)];
    }

    public KernelTypes Kernel { get; }

    /// <summary>The library the tests assert with, as the catalog names it.</summary>
    public string? Assertions { get; private init; }

    /// <summary>The sources' trees, ordered by path.</summary>
    public IReadOnlyList<SyntaxTree> Trees { get; }

    public static SourceSet Compile(RewriteRequest request, Action<string> entering)
    {
        SourceFile[] files = [.. request.Files.OrderBy(file => file.Path, StringComparer.Ordinal)];
        SyntaxTree[] trees = [.. files.Select(file => Parse(file.Text, file.Path))];
        var computed = request.GlobalUsings.Where(name => name.AsSpan().ContainsAny('$', '@', '%')).ToArray();
        string[] usings = [.. ProjectUsings.Implicit.Concat(request.GlobalUsings).Except(computed, StringComparer.Ordinal)];
        var sources = Compile(usings, trees);
        if (computed.Length > 0)
        {
            sources = Compile([.. usings, .. UsingScopes.Computed(computed, sources.compilation)], trees);
        }

        var packageTypes = computed.Where(name => name.StartsWith("static ", StringComparison.Ordinal)).ToArray();
        return new SourceSet(sources.compilation, files, sources.Kernel.Namespace) { Unread = UsingScopes.Unread(sources, files, Compile), computedStatics = packageTypes, Assertions = request.Assertions, entering = entering };

        SourceSet Compile(IEnumerable<string> names, IEnumerable<SyntaxTree> parsed)
        {
            var directives = string.Concat(names.Distinct(StringComparer.Ordinal).Select(name => $"global using {name};\n"));
            var compilation = CSharpCompilation.Create(
                "Sources",
                [Parse(directives + AssertionLibrary.Source(request.Assertions), "GlobalUsings"), .. parsed],
                Runtime.Value,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, allowUnsafe: true, warningLevel: AllWarnings));
            return new SourceSet(compilation, files, request.RootNamespace + ".Kernel");
        }
    }

    /// <summary>The files that are not read, since what a name means there is in doubt, and why.</summary>
    public IReadOnlyDictionary<string, OldUse> Unread { get; private init; } = new Dictionary<string, OldUse>();

    /// <summary>The global usings of something the sources or the runtime declare, as directives take them.</summary>
    public IReadOnlySet<string> ReadGlobalUsings =>
        compilation.SyntaxTrees
            .SelectMany(tree => tree.GetCompilationUnitRoot().Usings)
            .Where(directive => directive.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword) && IsRead(directive))
            .Select(Syntax.Directive)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>A static using of a type that is not read, which may have a member of any name, that the file may have.</summary>
    public string? UnreadStatic(SyntaxTree tree) =>
        computedStatics.Concat(new[] { compilation.SyntaxTrees[0], tree }
            .SelectMany(file => file.GetRoot().DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<UsingDirectiveSyntax>())
            .Where(directive => directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) && !IsRead(directive))
            .Select(directive => directive.NamespaceOrType.ToString())).FirstOrDefault();

    private bool IsRead(UsingDirectiveSyntax directive) => Model(directive.SyntaxTree).GetSymbolInfo(directive.NamespaceOrType).Symbol is not null;

    public SyntaxTree Tree(string path) => Trees[Index(path)];

    /// <summary>Reads a file, or says why it is left where reading it fails: one file must not end the run.</summary>
    public OldUse? Attempt(string path, Action read) => Guarded(path, () =>
    {
        entering(path);
        read();
        return null;
    });

    /// <summary>What <paramref name="read"/> finds in a file, or that it failed there.</summary>
    public static OldUse? Guarded(string path, Func<OldUse?> read)
    {
        try
        {
            return read();
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            return new OldUse(path, 1, $"this command failed on this file ({failure.GetType().Name}: {failure.Message}), so it stays as it is.");
        }
    }

    public SemanticModel Model(SyntaxTree tree) => compilation.GetSemanticModel(tree);

    public bool IsEditable(SyntaxTree tree) => files[Index(tree.FilePath)].Editable && !Unread.ContainsKey(tree.FilePath);

    public bool IsWrittenByFabric(SyntaxTree tree) => files[Index(tree.FilePath)].WrittenByFabric;

    /// <summary>Whether a value of one type is one of the other without a conversion the project defines: the same, a base or an interface.</summary>
    public bool IsOne(ITypeSymbol type, ITypeSymbol of)
    {
        var conversion = compilation.ClassifyConversion(type, of);
        return conversion.IsImplicit && (conversion.IsIdentity || conversion.IsReference || conversion.IsBoxing);
    }

    /// <summary>
    /// Whether no object can be both a value and an error, so that <c>is</c> tells the two apart as the result does. Two
    /// types that a third may derive from, an interface and another type that is not sealed, do not count, nor does what a
    /// package's base may bring.
    /// </summary>
    public bool AreApart(ITypeSymbol value, ITypeSymbol error) =>
        AreDistinct(value, error) && !MayMeet(value, error) && !MayMeet(error, value) && !MayInherit(value, error) && !MayInherit(error, value);

    /// <summary>Whether an expression of either type converts to that case of a result alone: both known, neither the other's base.</summary>
    public bool AreDistinct(ITypeSymbol value, ITypeSymbol error) =>
        value.TypeKind is not (TypeKind.Error or TypeKind.TypeParameter) && error.TypeKind is not (TypeKind.Error or TypeKind.TypeParameter) &&
        !IsOne(value, error) && !IsOne(error, value);

    /// <summary>Whether two distinct types may have an object in common: arrays and delegates of one kind may through their variance.</summary>
    private static bool MayMeet(ITypeSymbol type, ITypeSymbol other) => type.TypeKind switch
    {
        TypeKind.Interface => other is IArrayTypeSymbol || !(other.IsValueType || other.IsSealed),
        TypeKind.Array => other is IArrayTypeSymbol,
        TypeKind.Delegate => SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, other.OriginalDefinition),
        _ => false,
    };

    /// <summary>Whether a base that is not read may make the type one of the other, which a package cannot do with a type of the sources.</summary>
    private static bool MayInherit(ITypeSymbol type, ITypeSymbol other) =>
        !other.Locations.Any(location => location.IsInSource) &&
        (KernelTypes.HasUnknownBase(type) || type.AllInterfaces.Any(contract => contract.TypeKind == TypeKind.Error));

    /// <summary>The namespaces whose types surely need no qualifier at a place: its own, and those of the usings that surely apply there.</summary>
    private HashSet<string> NamespacesIn(SyntaxTree tree, int position)
    {
        HashSet<string> names = [.. files[Index(tree.FilePath)].CertainUsings ?? compilation.SyntaxTrees[0].GetCompilationUnitRoot().Usings.Select(Syntax.Directive)];
        var root = tree.GetCompilationUnitRoot();
        var blocks = root.FindToken(position).Parent!.AncestorsAndSelf().OfType<BaseNamespaceDeclarationSyntax>();
        names.UnionWith(root.Usings.Concat(blocks.SelectMany(block => block.Usings)).Select(Syntax.Directive));
        for (var space = Model(tree).GetEnclosingSymbol(position)?.ContainingNamespace; space is { IsGlobalNamespace: false }; space = space.ContainingNamespace)
        {
            names.Add(space.ToDisplayString());
        }

        return names;
    }

    /// <summary>The type as short as the usings that surely apply to the file allow.</summary>
    public string Name(SemanticModel model, ITypeSymbol type, int position)
    {
        var usings = NamespacesIn(model.SyntaxTree, position);
        return Spaces(type).All(usings.Contains) ? type.ToMinimalDisplayString(model, position) : type.ToDisplayString(Full);
    }

    private static IEnumerable<string> Spaces(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => Spaces(array.ElementType),
        INamedTypeSymbol { SpecialType: SpecialType.None } named => named.TypeArguments.SelectMany(Spaces).Prepend(named.ContainingNamespace.ToDisplayString()),
        _ => [],
    };

    /// <summary>These sources with the units' edits made.</summary>
    public SourceSet With(IReadOnlyList<RewriteUnit> units)
    {
        var edited = compilation;
        var changed = files.ToArray();
        foreach (var edits in units.SelectMany(unit => unit.Edits).GroupBy(edit => edit.Path, edit => edit.Change, StringComparer.Ordinal))
        {
            var index = Index(edits.Key);
            var text = SourceText.From(files[index].Text).WithChanges(edits.OrderBy(change => change.Span)).ToString();
            changed[index] = files[index] with { Text = text };
            edited = edited.ReplaceSyntaxTree(Trees[index], Parse(text, edits.Key));
        }

        return new SourceSet(edited, changed, Kernel.Namespace) { Unread = Unread, computedStatics = computedStatics, Assertions = Assertions, entering = entering };
    }

    public IReadOnlyList<SourceFile> ChangedSince(SourceSet before) =>
        [.. files.Where((file, index) => file.Text != before.files[index].Text)];

    /// <summary>
    /// The compiler's errors and warnings, which a project's build fails on alike, in the order of the files.
    /// </summary>
    public IReadOnlyList<Diagnostic> Problems() => Problems(compilation.GetDiagnostics());

    /// <summary>Those of one file's own code.</summary>
    public IReadOnlyList<Diagnostic> Problems(string path) => Problems(Model(Tree(path)).GetDiagnostics());

    private static IReadOnlyList<Diagnostic> Problems(IEnumerable<Diagnostic> diagnostics) =>
    [
        .. diagnostics
            .Where(diagnostic => diagnostic.Location.SourceTree is not null &&
                diagnostic.Severity >= DiagnosticSeverity.Warning)
            .OrderBy(diagnostic => diagnostic.Location.SourceTree!.FilePath, StringComparer.Ordinal)
            .ThenBy(diagnostic => diagnostic.Location.SourceSpan)
            .ThenBy(diagnostic => diagnostic.Id, StringComparer.Ordinal),
    ];

    public static SyntaxTree Parse(string text, string path) => CSharpSyntaxTree.ParseText(text, ParseOptions, path);

    /// <summary>The runtime's own assemblies, not the tool's, which the host also lists as trusted.</summary>
    private static ImmutableArray<MetadataReference> ReadRuntime()
    {
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        return
        [
            .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator)
                .Where(path => Path.GetDirectoryName(path) == runtime)
                .Order(StringComparer.Ordinal)
                .Select(path => MetadataReference.CreateFromFile(path)),
        ];
    }

    private int Index(string path)
    {
        var (low, high) = (0, files.Count - 1);
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var order = string.CompareOrdinal(files[middle].Path, path);
            if (order == 0)
            {
                return middle;
            }

            (low, high) = order < 0 ? (middle + 1, high) : (low, middle - 1);
        }

        throw new ArgumentException($"{path} is not one of the sources.", nameof(path));
    }
}
