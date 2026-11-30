// Mdk.ModAnalyzers
//
// Copyright 2023-2026 The MDK² Authors

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Mdk2.ModAnalyzers
{
    /// <summary>
    ///     Reports code that the game's own edits to every mod file, made before it compiles the mod, break or change.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    [SuppressMessage("MicrosoftCodeAnalysisReleaseTracking", "RS2008:Enable analyzer release tracking")]
    public class GameSourceEditAnalyzer : DiagnosticAnalyzer
    {
        /// <summary>
        ///     A type name that compiles in the project but is ambiguous once the game adds its using directives to the file.
        /// </summary>
        internal static readonly DiagnosticDescriptor AmbiguousInGameRule
            = new DiagnosticDescriptor("MDK07", "Name Is Ambiguous In Game",
                "'{0}' is ambiguous in the game, which adds 'using {1};' to every mod file: it can mean '{2}' or '{3}'. Write the full name, add a using alias, or move the using directives inside the namespace declaration.",
                "Game Compatibility", DiagnosticSeverity.Error, true);

        /// <summary>
        ///     Text that the game replaces in every mod file before compiling it, wherever it appears.
        /// </summary>
        internal static readonly DiagnosticDescriptor ReplacedInGameRule
            = new DiagnosticDescriptor("MDK08", "Text Is Replaced In Game",
                "The game replaces '{0}' with {1} in every mod file before compiling it, including inside strings and comments",
                "Game Compatibility", DiagnosticSeverity.Warning, true);

        /// <summary>
        ///     An extension method call for which a namespace the game adds to the file offers a second method that fits.
        /// </summary>
        internal static readonly DiagnosticDescriptor ExtensionChoiceInGameRule
            = new DiagnosticDescriptor("MDK09", "Extension Method Call May Change In Game",
                "In the game, the added 'using {1};' also offers '{2}' for this call to '{0}', so the call may be ambiguous or call that method instead",
                "Game Compatibility", DiagnosticSeverity.Warning, true);

        /// <summary>
        ///     An extern alias, which the game cannot resolve because it compiles mods without reference aliases.
        /// </summary>
        internal static readonly DiagnosticDescriptor ExternAliasInGameRule
            = new DiagnosticDescriptor("MDK10", "Extern Alias Fails In Game",
                "The game compiles mods without reference aliases, so it cannot resolve this extern alias and will not compile the mod",
                "Game Compatibility", DiagnosticSeverity.Error, true);

        readonly ImmutableHashSet<string> _gameAssemblies;

        /// <summary>
        ///     Creates the analyzer for the assemblies the game compiles mods against, as Mdk.Extractor last read them.
        /// </summary>
        public GameSourceEditAnalyzer() : this(GameSourceEdits.CompiledAgainst) { }

        /// <summary>
        ///     Creates the analyzer for the given names of the assemblies the game compiles mods against.
        /// </summary>
        internal GameSourceEditAnalyzer(ImmutableHashSet<string> gameAssemblies)
        {
            _gameAssemblies = gameAssemblies;
        }

        /// <inheritdoc />
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }
            = ImmutableArray.Create(AmbiguousInGameRule, ReplacedInGameRule, ExtensionChoiceInGameRule, ExternAliasInGameRule);

        /// <inheritdoc />
        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
            context.RegisterCompilationStartAction(RegisterActions);
        }

        void RegisterActions(CompilationStartAnalysisContext context)
        {
            var ignoredPaths = IgnoredPaths.Load(context.Options, context.Compilation, context.CancellationToken);

            context.RegisterSyntaxTreeAction(treeContext =>
            {
                if (ignoredPaths.IsIgnored(treeContext.Tree))
                    return;
                ReportReplacedText(treeContext);
                ReportExternAliases(treeContext);
            });

            var gameTypes = GameImportedTypes.Find(context.Compilation, _gameAssemblies, ignoredPaths.IsIgnored);
            if (gameTypes.IsEmpty)
                return;

            var ambiguousNames = new AmbiguousNameCheck(gameTypes);
            var ambiguousExtensions = new AmbiguousExtensionCheck(gameTypes, context.Compilation);
            context.RegisterSemanticModelAction(modelContext =>
            {
                var model = modelContext.SemanticModel;
                if (ignoredPaths.IsIgnored(model.SyntaxTree))
                    return;

                var root = (CompilationUnitSyntax)model.SyntaxTree.GetRoot(modelContext.CancellationToken);
                var imports = TopLevelImports.Read(root, model, modelContext.CancellationToken);
                ambiguousNames.Analyze(modelContext, imports);
                if (!ambiguousExtensions.IsEmpty)
                    ambiguousExtensions.Analyze(modelContext, imports);
            });
        }

        static void ReportExternAliases(SyntaxTreeAnalysisContext context)
        {
            var root = (CompilationUnitSyntax)context.Tree.GetRoot(context.CancellationToken);
            // Extern aliases sit only in the compilation unit or a namespace, so member bodies are never walked.
            foreach (var alias in root.DescendantNodes(node => node is CompilationUnitSyntax || node is BaseNamespaceDeclarationSyntax).OfType<ExternAliasDirectiveSyntax>())
                context.ReportDiagnostic(Diagnostic.Create(ExternAliasInGameRule, alias.GetLocation()));
        }

        static void ReportReplacedText(SyntaxTreeAnalysisContext context)
        {
            var text = context.Tree.GetText(context.CancellationToken).ToString();
            var reported = new List<TextSpan>();
            // The packer removes code in inactive #if blocks (Mdk.CommandLine, PreprocessorConditionals), so the game never sees it.
            var disabled = context.Tree.GetRoot(context.CancellationToken).DescendantTrivia()
                .Where(trivia => trivia.IsKind(SyntaxKind.DisabledTextTrivia))
                .Select(trivia => trivia.Span)
                .ToList();
            foreach (var replacement in GameSourceEdits.TextReplacements)
            {
                for (var index = text.IndexOf(replacement.Key, StringComparison.Ordinal); index >= 0; index = text.IndexOf(replacement.Key, index + replacement.Key.Length, StringComparison.Ordinal))
                {
                    var span = new TextSpan(index, replacement.Key.Length);
                    if (disabled.Exists(other => other.Contains(span)))
                        continue;
                    if (reported.Exists(other => other.OverlapsWith(span)))
                        continue;
                    reported.Add(span);
                    var replacementText = replacement.Value.Length == 0 ? "nothing" : $"'{replacement.Value}'";
                    context.ReportDiagnostic(Diagnostic.Create(ReplacedInGameRule, Location.Create(context.Tree, span), replacement.Key, replacementText));
                }
            }
        }
    }
}
