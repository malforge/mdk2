// Mdk.ModAnalyzers
//
// Copyright 2023-2026 The MDK² Authors

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Mdk2.ModAnalyzers
{
    /// <summary>
    ///     The types a mod file can reach through the namespaces the game imports into it, looked up by name.
    /// </summary>
    sealed class GameImportedTypes
    {
        readonly Dictionary<string, List<INamedTypeSymbol>> _typesByName;

        GameImportedTypes(ImmutableArray<INamespaceSymbol> namespaces, Dictionary<string, List<INamedTypeSymbol>> typesByName)
        {
            Namespaces = namespaces;
            _typesByName = typesByName;
        }

        /// <summary>
        ///     The namespaces from <see cref="GameSourceEdits.AddedNamespaces" /> that exist in the compilation.
        /// </summary>
        public ImmutableArray<INamespaceSymbol> Namespaces { get; }

        /// <summary>
        ///     Returns true if no imported namespace holds a type the compilation can use.
        /// </summary>
        public bool IsEmpty => _typesByName.Count == 0;

        /// <summary>
        ///     Every type the game imports into a mod file.
        /// </summary>
        public IEnumerable<INamedTypeSymbol> Types => _typesByName.Values.SelectMany(list => list);

        /// <summary>
        ///     Finds the namespaces and accessible types of the given compilation that the game imports into every mod file.
        /// </summary>
        /// <param name="compilation">The mod being compiled.</param>
        /// <param name="gameAssemblies">The names of the assemblies the game compiles mods against.</param>
        /// <param name="isIgnored">Returns true for a file the packer leaves out of the mod.</param>
        /// <remarks>
        ///     A type counts only when it comes from <paramref name="gameAssemblies" /> or from the mod itself, because a mod
        ///     project references assemblies the game does not compile mods against.
        /// </remarks>
        public static GameImportedTypes Find(Compilation compilation, ImmutableHashSet<string> gameAssemblies, Func<SyntaxTree, bool> isIgnored)
        {
            var namespaces = ImmutableArray.CreateBuilder<INamespaceSymbol>();
            var typesByName = new Dictionary<string, List<INamedTypeSymbol>>();
            foreach (var name in GameSourceEdits.AddedNamespaces)
            {
                var ns = FindNamespace(compilation.GlobalNamespace, name);
                if (ns == null)
                    continue;
                namespaces.Add(ns);
                foreach (var type in ns.GetTypeMembers())
                {
                    if (!compilation.IsSymbolAccessibleWithin(type, compilation.Assembly))
                        continue;
                    if (!SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) && !gameAssemblies.Contains(type.ContainingAssembly.Identity.Name))
                        continue;
                    // A mod type declared only in files the packer leaves out never reaches the game.
                    if (SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) && type.DeclaringSyntaxReferences.All(reference => isIgnored(reference.SyntaxTree)))
                        continue;
                    if (!typesByName.TryGetValue(type.Name, out var list))
                    {
                        list = new List<INamedTypeSymbol>();
                        typesByName.Add(type.Name, list);
                    }

                    list.Add(type);
                }
            }

            return new GameImportedTypes(namespaces.ToImmutable(), typesByName);
        }

        /// <summary>
        ///     Returns true if any imported namespace holds a type named <paramref name="name" />, of any arity.
        /// </summary>
        public bool HasName(string name) => _typesByName.ContainsKey(name);

        /// <summary>
        ///     Returns the imported types named <paramref name="name" /> with <paramref name="arity" /> type parameters.
        /// </summary>
        public IEnumerable<INamedTypeSymbol> Named(string name, int arity)
        {
            if (!_typesByName.TryGetValue(name, out var list))
                yield break;
            foreach (var type in list)
            {
                if (type.Arity == arity)
                    yield return type;
            }
        }

        static INamespaceSymbol FindNamespace(INamespaceSymbol root, string qualifiedName)
        {
            var current = root;
            foreach (var part in qualifiedName.Split('.'))
            {
                INamespaceSymbol next = null;
                foreach (var member in current.GetNamespaceMembers())
                {
                    if (member.Name == part)
                    {
                        next = member;
                        break;
                    }
                }

                if (next == null)
                    return null;
                current = next;
            }

            return current;
        }
    }
}
