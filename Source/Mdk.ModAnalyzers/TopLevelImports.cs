// Mdk.ModAnalyzers
//
// Copyright 2023-2026 The MDK² Authors

using System.Collections.Generic;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mdk2.ModAnalyzers
{
    /// <summary>
    ///     What a file imports with using directives at its top, outside any namespace declaration.
    /// </summary>
    sealed class TopLevelImports
    {
        TopLevelImports(HashSet<string> namespaces, HashSet<string> staticTypes)
        {
            Namespaces = namespaces;
            StaticTypes = staticTypes;
        }

        /// <summary>
        ///     The full names of the namespaces imported with <c>using</c>.
        /// </summary>
        public HashSet<string> Namespaces { get; }

        /// <summary>
        ///     The full names of the types imported with <c>using static</c>.
        /// </summary>
        public HashSet<string> StaticTypes { get; }

        /// <summary>
        ///     Reads the top-level imports of the file of <paramref name="root" />.
        /// </summary>
        public static TopLevelImports Read(CompilationUnitSyntax root, SemanticModel model, CancellationToken cancellationToken)
        {
            var namespaces = new HashSet<string>();
            var staticTypes = new HashSet<string>();
            foreach (var directive in root.Usings)
            {
                if (directive.Alias != null)
                    continue;
                var symbol = model.GetSymbolInfo(directive.Name, cancellationToken).Symbol;
                if (!directive.StaticKeyword.IsKind(SyntaxKind.None))
                {
                    if (symbol is INamedTypeSymbol type)
                        staticTypes.Add(type.OriginalDefinition.ToDisplayString());
                }
                else if (symbol is INamespaceSymbol ns)
                    namespaces.Add(ns.ToDisplayString());
            }

            return new TopLevelImports(namespaces, staticTypes);
        }
    }
}
