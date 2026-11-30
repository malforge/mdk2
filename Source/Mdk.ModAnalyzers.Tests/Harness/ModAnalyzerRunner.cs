using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Mdk2.ModAnalyzers.Tests.Harness;

/// <summary>
///     Runs <see cref="GameSourceEditAnalyzer" /> over in-memory mod sources, compiled against <see cref="StandInNamespaces" /> or given references.
/// </summary>
static class ModAnalyzerRunner
{
    /// <summary>
    ///     A stand-in for the project directory, never touched on disk, used as the prefix of every source file path.
    /// </summary>
    /// <remarks>
    ///     Ends with a directory separator, as MSBuild's ProjectDir does, which ignore patterns are matched relative to.
    /// </remarks>
    public static readonly string ProjectDir = Path.Combine(Path.GetTempPath(), "MdkModAnalyzerTests") + Path.DirectorySeparatorChar;

    /// <summary>
    ///     Compiles one file named <paramref name="fileName" /> and runs the analyzer over it.
    /// </summary>
    public static AnalysisResult Run(string source, string fileName = "Session.cs")
        => Run([new SourceFile(fileName, source)]);

    /// <summary>
    ///     Compiles <paramref name="sources" /> as one mod and runs the analyzer over them.
    /// </summary>
    /// <param name="sources">The mod's files, named relative to <see cref="ProjectDir" />.</param>
    /// <param name="mdkIni">The text of the project's mdk.ini, or null for none.</param>
    /// <param name="projectDirProperty">The ProjectDir build property as the analyzer receives it, or null for <see cref="ProjectDir" />.</param>
    /// <param name="ignorePathsProperty">The Mdk-IgnorePaths build property, or null for none.</param>
    /// <param name="marksProjectFiles">True to give the project's own files the metadata the package props set, as a build does.</param>
    public static AnalysisResult Run(IReadOnlyList<SourceFile> sources, string? mdkIni = null, string? projectDirProperty = null, string? ignorePathsProperty = null, bool marksProjectFiles = true)
    {
        var (analyzer, compiler) = Analyze(sources, StandInNamespaces.References, new GameSourceEditAnalyzer(ImmutableHashSet.Create(StandInNamespaces.GameAssemblyName)),
            mdkIni, projectDirProperty, ignorePathsProperty, marksProjectFiles);
        return new AnalysisResult(analyzer, compiler, CompileAsGame(sources));
    }

    /// <summary>
    ///     Compiles <paramref name="sources" /> as one mod against <paramref name="references" /> and runs the analyzer as
    ///     it ships, with the game data it was built with.
    /// </summary>
    /// <returns>The analyzer's diagnostics and the compiler's; the game's errors are left empty.</returns>
    public static AnalysisResult RunAsShipped(IReadOnlyList<SourceFile> sources, ImmutableArray<MetadataReference> references)
    {
        var (analyzer, compiler) = Analyze(sources, references, new GameSourceEditAnalyzer(), null, null, null, true);
        return new AnalysisResult(analyzer, compiler, ImmutableArray<Diagnostic>.Empty);
    }

    static (ImmutableArray<Diagnostic> Analyzer, ImmutableArray<Diagnostic> Compiler) Analyze(IReadOnlyList<SourceFile> sources, ImmutableArray<MetadataReference> references,
        DiagnosticAnalyzer gameSourceEditAnalyzer, string? mdkIni, string? projectDirProperty, string? ignorePathsProperty, bool marksProjectFiles)
    {
        // Mod projects target C# 6, the language version the game compiles mods with.
        var trees = sources
            .Select(s => CSharpSyntaxTree.ParseText(
                SourceText.From(s.Content),
                new CSharpParseOptions(LanguageVersion.CSharp6),
                s.PathIn(ProjectDir)))
            .ToImmutableArray();
        var additionalFiles = mdkIni == null
            ? ImmutableArray<AdditionalText>.Empty
            : ImmutableArray.Create<AdditionalText>(new TestAdditionalText(Path.Combine(ProjectDir, "mdk.ini"), mdkIni));

        var compilation = CSharpCompilation.Create(
            "Mod",
            trees,
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var options = new AnalyzerOptions(additionalFiles, new TestAnalyzerConfigOptionsProvider(projectDirProperty ?? ProjectDir, ignorePathsProperty, ProjectFiles(sources, trees, marksProjectFiles)));
        var analyzerDiagnostics = compilation.WithAnalyzers([gameSourceEditAnalyzer], options)
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();

        var crash = analyzerDiagnostics.FirstOrDefault(d => d.Id == "AD0001");
        if (crash != null)
            throw new InvalidOperationException($"The analyzer threw an exception: {crash.GetMessage()}");

        return (analyzerDiagnostics, compilation.GetDiagnostics());
    }

    /// <summary>
    ///     Compiles <paramref name="sources" /> after making the edits the game makes, and returns the compiler's errors.
    /// </summary>
    static ImmutableArray<Diagnostic> CompileAsGame(IReadOnlyList<SourceFile> sources)
    {
        var prefix = string.Concat(GameSourceEdits.AddedNamespaces.Select(ns => $"using {ns};\r\n")) + "#line 1\r\n";
        var trees = sources
            .Select(s =>
            {
                var text = prefix + s.Content;
                foreach (var replacement in GameSourceEdits.TextReplacements)
                    text = text.Replace(replacement.Key, replacement.Value);
                return CSharpSyntaxTree.ParseText(
                    SourceText.From(text),
                    new CSharpParseOptions(LanguageVersion.CSharp6),
                    s.PathIn(ProjectDir));
            });

        return CSharpCompilation.Create("GameMod", trees, StandInNamespaces.GameReferences, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToImmutableArray();
    }

    static ImmutableHashSet<SyntaxTree> ProjectFiles(IReadOnlyList<SourceFile> sources, ImmutableArray<SyntaxTree> trees, bool marksProjectFiles)
        => marksProjectFiles
            ? trees.Where((_, index) => !sources[index].IsGenerated).ToImmutableHashSet()
            : ImmutableHashSet<SyntaxTree>.Empty;

    sealed class TestAnalyzerConfigOptionsProvider(string projectDir, string? ignorePaths, ImmutableHashSet<SyntaxTree> projectFiles) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new TestAnalyzerConfigOptions(BuildProperties(projectDir, ignorePaths));

        static Dictionary<string, string> BuildProperties(string projectDir, string? ignorePaths)
        {
            var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["build_property.projectdir"] = projectDir };
            if (ignorePaths != null)
                properties["build_property.mdk-ignorepaths"] = ignorePaths;
            return properties;
        }

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => projectFiles.Contains(tree) ? TestAnalyzerConfigOptions.ProjectFile : TestAnalyzerConfigOptions.Empty;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => TestAnalyzerConfigOptions.Empty;
    }

    sealed class TestAdditionalText(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    sealed class TestAnalyzerConfigOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public static readonly AnalyzerConfigOptions Empty = new TestAnalyzerConfigOptions(new Dictionary<string, string>());

        public static readonly AnalyzerConfigOptions ProjectFile = new TestAnalyzerConfigOptions(new Dictionary<string, string> { ["build_metadata.compile.mdkprojectfile"] = "true" });

        public override IEnumerable<string> Keys => values.Keys;

        public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
    }
}
