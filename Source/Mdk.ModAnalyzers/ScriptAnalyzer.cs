// Mdk.ModAnalyzers
// 
// Copyright 2023-2026 The MDK² Authors

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Mdk2.ModAnalyzers
{
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    [SuppressMessage("MicrosoftCodeAnalysisReleaseTracking", "RS2008:Enable analyzer release tracking")]
    public class ScriptAnalyzer : DiagnosticAnalyzer
    {
        internal static readonly DiagnosticDescriptor ProhibitedMemberRule
            = new DiagnosticDescriptor("MDK01", "Prohibited Type Or Member", "The type or member '{0}' is prohibited in Space Engineers", "Whitelist", DiagnosticSeverity.Error, true);

        internal static readonly DiagnosticDescriptor RuntimeUseOfTrimmedAttributeRule
            = new DiagnosticDescriptor("MDK04", "Runtime Use Of Trimmed Attribute", "Tooling-only attribute type '{0}' is used by runtime code. Attribute trimming removes this type from packed source.", "Attribute Trimming", DiagnosticSeverity.Error, true);

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }
            = ImmutableArray.Create(ProhibitedMemberRule, RuntimeUseOfTrimmedAttributeRule);

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
            context.RegisterCompilationStartAction(RegisterActions);
        }

        static bool TryLoadWhitelist(Whitelist whitelist, IEnumerable<AdditionalText> additionalFiles, CancellationToken cancellationToken)
        {
            var whitelistCache = additionalFiles.FirstOrDefault(file => Path.GetFileName(file.Path).Equals("whitelist.cache", StringComparison.CurrentCultureIgnoreCase));
            var content = whitelistCache?.GetText(cancellationToken);
            if (content == null)
                return false;

            whitelist.IsEnabled = true;
            whitelist.Load(content.Lines.Select(l => l.ToString()).ToArray());
            return true;
        }

        void LoadEmbeddedWhitelist(Whitelist whitelist)
        {
            string[] lines;
            using (var stream = GetType().Assembly.GetManifestResourceStream("modwhitelist.dat"))
            {
                using (var reader = new StreamReader(stream ?? throw new InvalidOperationException("Error loading embedded whitelist cache")))
                    lines = reader.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            }

            whitelist.IsEnabled = true;
            whitelist.Load(lines);
        }

        void RegisterActions(CompilationStartAnalysisContext context)
        {
            // One analyzer instance serves concurrent compilations, so the state of each lives in this scope.
            var ignoredPaths = IgnoredPaths.Load(context.Options, context.Compilation, context.CancellationToken);
            // Decided once per file rather than per node: the answer is the same for every node of a file.
            var ignoredTrees = new ConcurrentDictionary<SyntaxTree, bool>();
            Func<SyntaxTree, bool> isIgnored = tree => ignoredTrees.GetOrAdd(tree, t => ignoredPaths.IsIgnored(t));
            var whitelist = new Whitelist();
            if (!TryLoadWhitelist(whitelist, context.Options.AdditionalFiles, context.CancellationToken))
                LoadEmbeddedWhitelist(whitelist);

            context.RegisterSyntaxNodeAction(nodeContext => Analyze(nodeContext, whitelist, isIgnored),
                SyntaxKind.AliasQualifiedName,
                SyntaxKind.QualifiedName,
                SyntaxKind.GenericName,
                SyntaxKind.IdentifierName,
                SyntaxKind.DestructorDeclaration);
        }
        
        static void Analyze(SyntaxNodeAnalysisContext context, Whitelist whitelist, Func<SyntaxTree, bool> isIgnored)
        {
            var node = context.Node;
            if (IsIgnorableNode(context, whitelist, isIgnored))
                return;

            // We'll check the qualified names on their own.
            if (IsQualifiedName(node.Parent))
                return;

            var info = context.SemanticModel.GetSymbolInfo(node);
            if (info.Symbol == null)
                return;

            if (AttributeContext.IsSourceDefinedAttributeTypeReference(info.Symbol, context.SemanticModel, context.CancellationToken))
            {
                if (!AttributeContext.IsAllowed(node, context.SemanticModel, context.CancellationToken))
                {
                    var runtimeDiagnostic = Diagnostic.Create(
                        RuntimeUseOfTrimmedAttributeRule,
                        node.GetLocation(),
                        info.Symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
                    context.ReportDiagnostic(runtimeDiagnostic);
                }

                return;
            }

            if (AttributeContext.IsAllowed(node, context.SemanticModel, context.CancellationToken))
                return;

            // If they wrote it, they can have it.
            if (info.Symbol.IsInSource())
                return;

            if (whitelist.IsWhitelisted(info.Symbol))
                return;

            var diagnostic = Diagnostic.Create(ProhibitedMemberRule, node.GetLocation(), info.Symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
            context.ReportDiagnostic(diagnostic);
        }

        static bool IsIgnorableNode(SyntaxNodeAnalysisContext context, Whitelist whitelist, Func<SyntaxTree, bool> isIgnored)
        {
            if (!whitelist.IsEnabled || whitelist.IsEmpty())
                return true;

            return isIgnored(context.Node.SyntaxTree);
        }

        static bool IsQualifiedName(SyntaxNode arg)
        {
            switch (arg.Kind())
            {
                case SyntaxKind.QualifiedName:
                case SyntaxKind.AliasQualifiedName:
                    return true;
            }

            return false;
        }
    }
}
