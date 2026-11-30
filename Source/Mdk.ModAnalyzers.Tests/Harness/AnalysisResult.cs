using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Mdk2.ModAnalyzers.Tests.Harness;

/// <summary>
///     The analyzer's diagnostics, the compiler's, and the compiler's errors for the same sources edited the way the game edits them.
/// </summary>
record AnalysisResult(ImmutableArray<Diagnostic> Analyzer, ImmutableArray<Diagnostic> Compiler, ImmutableArray<Diagnostic> GameErrors)
{
    /// <summary>
    ///     The lines of the game's ambiguous-name errors (CS0104 and, for attributes, CS1614), one-based.
    /// </summary>
    public IEnumerable<int> GameAmbiguityLines => GameErrors
        .Where(d => d.Id == "CS0104" || d.Id == "CS1614")
        .Select(d => d.Location.GetMappedLineSpan().StartLinePosition.Line + 1)
        .OrderBy(line => line);

    /// <summary>
    ///     The lines of the game's ambiguous-call errors (CS0121), one-based.
    /// </summary>
    public IEnumerable<int> GameCallAmbiguityLines => GameErrors
        .Where(d => d.Id == "CS0121")
        .Select(d => d.Location.GetMappedLineSpan().StartLinePosition.Line + 1)
        .OrderBy(line => line);

    /// <summary>
    ///     The lines MDK09 was reported on, one-based.
    /// </summary>
    public IEnumerable<int> ExtensionChoiceLines => OfRule("MDK09")
        .Select(d => d.Location.GetLineSpan().StartLinePosition.Line + 1)
        .OrderBy(line => line);

    /// <summary>
    ///     The lines MDK07 was reported on, one-based.
    /// </summary>
    public IEnumerable<int> AmbiguityLines => OfRule("MDK07")
        .Select(d => d.Location.GetLineSpan().StartLinePosition.Line + 1)
        .OrderBy(line => line);

    /// <summary>
    ///     The analyzer diagnostics with the id <paramref name="id" />.
    /// </summary>
    public IEnumerable<Diagnostic> OfRule(string id) => Analyzer.Where(d => d.Id == id);

    /// <summary>
    ///     The compiler's errors.
    /// </summary>
    public IEnumerable<Diagnostic> CompilerErrors => Compiler.Where(d => d.Severity == DiagnosticSeverity.Error);

    /// <summary>
    ///     Lists every diagnostic with its line and source text, for assertion messages.
    /// </summary>
    public string Describe()
    {
        var lines = Analyzer.Select(d => $"  [{d.Id}] {d.GetMessage()} @ {Where(d)}")
            .Concat(CompilerErrors.Select(d => $"  [compiler {d.Id}] {d.GetMessage()} @ {Where(d)}"))
            .Concat(GameErrors.Select(d => $"  [game {d.Id}] {d.GetMessage()} @ line {d.Location.GetMappedLineSpan().StartLinePosition.Line + 1}"))
            .ToArray();
        return lines.Length == 0 ? "  (none)" : string.Join(Environment.NewLine, lines);
    }

    static string Where(Diagnostic diagnostic)
    {
        var span = diagnostic.Location.GetLineSpan();
        var tree = diagnostic.Location.SourceTree;
        var text = tree == null ? "?" : tree.GetText().ToString(diagnostic.Location.SourceSpan);
        return $"line {span.StartLinePosition.Line + 1} '{text}'";
    }
}
