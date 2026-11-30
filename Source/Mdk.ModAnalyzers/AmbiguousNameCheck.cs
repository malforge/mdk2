// Mdk.ModAnalyzers
//
// Copyright 2023-2026 The MDK² Authors

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Mdk2.ModAnalyzers
{
    /// <summary>
    ///     Finds the type names in a mod file that become ambiguous once the game adds its own using directives to the file.
    /// </summary>
    sealed class AmbiguousNameCheck
    {
        readonly GameImportedTypes _gameTypes;

        /// <summary>
        ///     Creates a check against the types the game imports into the compilation being analyzed.
        /// </summary>
        public AmbiguousNameCheck(GameImportedTypes gameTypes)
        {
            _gameTypes = gameTypes;
        }

        /// <summary>
        ///     Reports every name in the file of <paramref name="context" /> that is ambiguous in the game.
        /// </summary>
        /// <param name="context">The file being analyzed.</param>
        /// <param name="imports">What the file imports with using directives at its top.</param>
        public void Analyze(SemanticModelAnalysisContext context, TopLevelImports imports)
        {
            var model = context.SemanticModel;
            var cancellationToken = context.CancellationToken;
            var root = (CompilationUnitSyntax)model.SyntaxTree.GetRoot(cancellationToken);
            var addedNamespaces = _gameTypes.Namespaces.Select(ns => ns.ToDisplayString()).Where(ns => !imports.Namespaces.Contains(ns)).ToList();
            if (addedNamespaces.Count == 0)
                return;

            foreach (var name in root.DescendantNodes().OfType<SimpleNameSyntax>())
            {
                // Runs for every name in the file on every analysis pass, so a name no imported type has is passed over
                // before anything is allocated for it.
                if (!(name.Parent is AttributeSyntax) && !_gameTypes.HasName(name.Identifier.ValueText))
                    continue;

                var lookup = new NameLookup(name);
                if (!lookup.Names.Any(_gameTypes.HasName))
                    continue;
                if (!IsLookedUpBySimpleName(name, root))
                    continue;
                if (model.GetAliasInfo(name, cancellationToken) != null)
                    continue;

                var type = BoundType(model.GetSymbolInfo(name, cancellationToken).Symbol);
                if (type == null || !IsReachedThroughTopLevelImports(name, type, imports, model, cancellationToken))
                    continue;
                if (IsFoundInsideNamespaceDeclaration(name, lookup, model, cancellationToken))
                    continue;

                var conflict = Candidates(lookup)
                    .FirstOrDefault(candidate => addedNamespaces.Contains(candidate.ContainingNamespace.ToDisplayString())
                                                 && !SymbolEqualityComparer.Default.Equals(candidate, type));
                if (conflict == null)
                    continue;

                context.ReportDiagnostic(Diagnostic.Create(
                    GameSourceEditAnalyzer.AmbiguousInGameRule,
                    name.GetLocation(),
                    name.ToString(),
                    conflict.ContainingNamespace.ToDisplayString(),
                    type.ToDisplayString(),
                    conflict.ToDisplayString()));
            }
        }

        IEnumerable<INamedTypeSymbol> Candidates(NameLookup lookup)
        {
            var types = lookup.Names.SelectMany(n => _gameTypes.Named(n, lookup.Arity));
            return lookup.IsAttribute ? types.Where(IsAttributeType) : types;
        }

        static bool IsLookedUpBySimpleName(SimpleNameSyntax name, CompilationUnitSyntax root)
        {
            switch (name.Parent)
            {
                case QualifiedNameSyntax qualified when qualified.Right == name:
                case MemberAccessExpressionSyntax memberAccess when memberAccess.Name == name:
                case MemberBindingExpressionSyntax _:
                case AliasQualifiedNameSyntax _:
                case NameColonSyntax _:
                case NameEqualsSyntax _:
                    return false;
            }

            // The game's directives join the file's top-level ones, which do not see each other. A directive inside a
            // namespace declaration resolves through the top-level ones, so its names are checked.
            var directive = name.FirstAncestorOrSelf<UsingDirectiveSyntax>();
            return directive == null || directive.Parent != root;
        }

        static INamedTypeSymbol BoundType(ISymbol symbol)
        {
            if (symbol is IMethodSymbol method && method.MethodKind == MethodKind.Constructor)
                return method.ContainingType.OriginalDefinition;
            return (symbol as INamedTypeSymbol)?.OriginalDefinition;
        }

        static bool IsReachedThroughTopLevelImports(SyntaxNode node, INamedTypeSymbol type, TopLevelImports imports, SemanticModel model, CancellationToken cancellationToken)
        {
            if (type.ContainingType == null)
            {
                var typeNamespace = type.ContainingNamespace.ToDisplayString();
                return imports.Namespaces.Contains(typeNamespace) && !IsInEnclosingNamespace(node, typeNamespace, model, cancellationToken);
            }

            // A nested type reaches the file's top-level scope only through a top-level using static, and is found
            // earlier when the name is used inside its containing type or a type derived from it.
            var containingType = type.ContainingType.OriginalDefinition;
            if (!imports.StaticTypes.Contains(containingType.ToDisplayString()))
                return false;
            foreach (var declaration in node.Ancestors().OfType<TypeDeclarationSyntax>())
            {
                for (var current = model.GetDeclaredSymbol(declaration, cancellationToken) as INamedTypeSymbol; current != null; current = current.BaseType)
                {
                    if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, containingType))
                        return false;
                }
            }

            return true;
        }

        static bool IsInEnclosingNamespace(SyntaxNode node, string typeNamespace, SemanticModel model, CancellationToken cancellationToken)
        {
            var declaration = node.FirstAncestorOrSelf<BaseNamespaceDeclarationSyntax>();
            if (declaration == null)
                return false;

            var ns = model.GetDeclaredSymbol(declaration, cancellationToken) as INamespaceSymbol;
            for (; ns != null && !ns.IsGlobalNamespace; ns = ns.ContainingNamespace)
            {
                if (ns.ToDisplayString() == typeNamespace)
                    return true;
            }

            return false;
        }

        static bool IsFoundInsideNamespaceDeclaration(SyntaxNode node, NameLookup lookup, SemanticModel model, CancellationToken cancellationToken)
        {
            var compilation = model.Compilation;
            var ownDirective = node.FirstAncestorOrSelf<UsingDirectiveSyntax>();
            foreach (var declaration in node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>())
            {
                // The directives of one declaration do not see each other.
                if (ownDirective != null && ownDirective.Parent == declaration)
                    continue;

                foreach (var directive in declaration.Usings)
                {
                    if (directive.Alias != null)
                    {
                        // An alias never matches a name written with type arguments.
                        if (lookup.Arity == 0 && lookup.Names.Contains(directive.Alias.Name.Identifier.ValueText))
                            return true;
                        continue;
                    }

                    // A using static imports the nested types of its type, and a using imports the types of its namespace.
                    if (!(model.GetSymbolInfo(directive.Name, cancellationToken).Symbol is INamespaceOrTypeSymbol container))
                        continue;
                    if (directive.StaticKeyword.IsKind(SyntaxKind.None) != container.IsNamespace)
                        continue;
                    var found = lookup.Names
                        .SelectMany(n => container.GetTypeMembers(n, lookup.Arity))
                        .Any(t => compilation.IsSymbolAccessibleWithin(t, compilation.Assembly) && (!lookup.IsAttribute || IsAttributeType(t)));
                    if (found)
                        return true;
                }
            }

            return false;
        }

        static bool IsAttributeType(INamedTypeSymbol type)
        {
            for (var current = type.BaseType; current != null; current = current.BaseType)
            {
                if (current.ToDisplayString() == "System.Attribute")
                    return true;
            }

            return false;
        }
    }
}
