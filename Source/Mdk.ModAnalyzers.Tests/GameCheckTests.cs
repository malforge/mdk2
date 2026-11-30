using System.Collections.Immutable;
using System.Reflection;
using System.Text.RegularExpressions;
using Mdk2.ModAnalyzers.Tests.Harness;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;

namespace Mdk2.ModAnalyzers.Tests;

/// <summary>
///     The analyzer's findings on the test mods in GameCheckCases, compared with what the game's own compiler said about them.
/// </summary>
/// <remarks>
///     Runs only after Mdk.Extractor has compiled the same mods in a dedicated server on this machine:
///     MDK_GAME_CHECK_RESULTS names the file it wrote with -modcompile. Otherwise every test is ignored.
/// </remarks>
[TestFixture]
[Category("GameCheck")]
public class GameCheckTests
{
    const string ResultsVariable = "MDK_GAME_CHECK_RESULTS";

    static readonly string CasesPath = typeof(GameCheckTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "GameCheckCases").Value!;

    static readonly ImmutableHashSet<string> GameRules = ImmutableHashSet.Create("MDK07", "MDK08", "MDK09", "MDK10");

    // The first line of one file in each case: "// Game: compiles" or "// Game: fails".
    static readonly Regex Expectation = new(@"\A// Game: (?<outcome>compiles|fails)[ \t]*\r?$", RegexOptions.Multiline);

    ImmutableDictionary<string, GameCompileResult> _results = ImmutableDictionary<string, GameCompileResult>.Empty;
    ImmutableArray<MetadataReference> _references;

    // Read when the tests are discovered, before LoadTheGameResults can ignore them, so a missing folder gives no cases.
    static IEnumerable<string> Cases() => !Directory.Exists(CasesPath) ? [] : Directory.GetDirectories(CasesPath).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal);

    [OneTimeSetUp]
    public void LoadTheGameResults()
    {
        var results = Environment.GetEnvironmentVariable(ResultsVariable);
        if (string.IsNullOrEmpty(results))
            Assert.Ignore($"Set {ResultsVariable} to compare with the game; the extract-game-data workflow does.");

        var output = GameCompileOutput.Load(results);
        Assert.That(output.References, Is.Not.Empty, "the game's results list no assemblies it compiled against");
        _results = output.Cases;
        _references = output.LoadReferences();
    }

    [Test]
    public void EveryCaseTheGameCompiled_IsHere()
    {
        Assert.That(_results.Keys.Order(StringComparer.Ordinal), Is.EqualTo(Cases()), "the game compiled a different set of mods than GameCheckCases holds");
    }

    [TestCaseSource(nameof(Cases))]
    public void Analyzer_AgreesWithTheGame(string caseName)
    {
        Assert.That(_results.TryGetValue(caseName, out var game), Is.True, $"the game has no result for {caseName}");
        var sources = Directory.GetFiles(Path.Combine(CasesPath, caseName), "*.cs", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path => new SourceFile(Path.GetRelativePath(Path.Combine(CasesPath, caseName), path), File.ReadAllText(path)))
            .ToList();
        var expectations = sources.Select(s => Expectation.Match(s.Content)).Where(m => m.Success).ToList();
        Assert.That(expectations, Has.Count.EqualTo(1), "one file of the case must say \"// Game: compiles\" or \"// Game: fails\"");

        var analysis = ModAnalyzerRunner.RunAsShipped(sources, WithAliasesOf(sources, _references));
        var findings = analysis.Analyzer.Where(d => GameRules.Contains(d.Id)).ToList();
        var report = Environment.NewLine + "Analyzer:" + Environment.NewLine + analysis.Describe() + Environment.NewLine + "Game:" + Environment.NewLine
                     + (game!.Messages.IsEmpty ? "  (none)" : string.Join(Environment.NewLine, game.Messages.Select(m => "  " + m.Text)));

        Assert.That(analysis.CompilerErrors, Is.Empty, "the case does not compile as a mod project, so the game's errors say nothing about the analyzer" + report);
        Assert.Multiple(() =>
        {
            Assert.That(game.Compiled, Is.EqualTo(expectations[0].Groups["outcome"].Value == "compiles"), "the game's outcome differs from the case's own" + report);
            if (!game.Compiled)
                Assert.That(game.Messages.Any(m => m.IsError), Is.True, "the game failed without an error" + report);

            // Any finding on the line counts, warnings included: MDK08 and MDK09 are warnings because the edit breaks
            // the build only sometimes, and the check is that the analyzer points at every line the game fails on.
            foreach (var error in game.Messages.Where(m => m.IsError))
            {
                if (error.File == null)
                    Assert.Fail($"the game reports an error the extractor could not read a file and line from: {error.Text}" + report);
                else
                    Assert.That(findings.Any(f => IsAt(f, error)), Is.True, $"the analyzer reports nothing where the game fails: {error.Text}" + report);
            }

            foreach (var finding in findings.Where(f => f.Severity == DiagnosticSeverity.Error))
                Assert.That(game.Messages.Any(m => m.IsError && IsAt(finding, m)), Is.True, $"the analyzer reports an error where the game compiles: {finding.Id} {finding.GetMessage()}" + report);
        });
    }

    // A mod project that declares an extern alias has a reference with that alias, which the game never gives.
    static ImmutableArray<MetadataReference> WithAliasesOf(IEnumerable<SourceFile> sources, ImmutableArray<MetadataReference> references)
    {
        var aliases = sources
            .SelectMany(s => CSharpSyntaxTree.ParseText(s.Content).GetRoot().DescendantNodes().OfType<ExternAliasDirectiveSyntax>())
            .Select(directive => directive.Identifier.ValueText)
            .Distinct(StringComparer.Ordinal)
            .ToImmutableArray();
        return aliases.IsEmpty ? references : references.Select(r => r.WithAliases(aliases.Insert(0, "global"))).ToImmutableArray();
    }

    static bool IsAt(Diagnostic finding, GameMessage message)
    {
        if (message.File == null)
            return false;
        var span = finding.Location.GetLineSpan();
        var file = Path.GetRelativePath(ModAnalyzerRunner.ProjectDir, span.Path).Replace('\\', '/');
        return string.Equals(file, message.File, StringComparison.OrdinalIgnoreCase) && span.StartLinePosition.Line + 1 == message.Line;
    }
}
