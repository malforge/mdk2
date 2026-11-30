// Mdk.ModAnalyzers
//
// Copyright 2023-2026 The MDK² Authors

using System.Collections.Generic;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mdk2.ModAnalyzers
{
    /// <summary>
    ///     The type names the compiler tries for one simple name written in source.
    /// </summary>
    sealed class NameLookup
    {
        /// <summary>
        ///     Describes the lookup of <paramref name="name" />.
        /// </summary>
        public NameLookup(SimpleNameSyntax name)
        {
            Text = name.Identifier.ValueText;
            Arity = name.Arity;
            IsAttribute = name.Parent is AttributeSyntax;

            // An attribute name is tried with the Attribute suffix too, unless it is written verbatim, as in [@Marker].
            Names = IsAttribute && !name.Identifier.IsVerbatimIdentifier()
                ? new[] { Text, Text + "Attribute" }
                : new[] { Text };
        }

        /// <summary>
        ///     The name as written, without a leading @.
        /// </summary>
        public string Text { get; }

        /// <summary>
        ///     The number of type arguments written with the name.
        /// </summary>
        public int Arity { get; }

        /// <summary>
        ///     Returns true if the name is the name of an attribute, and so only matches attribute types.
        /// </summary>
        public bool IsAttribute { get; }

        /// <summary>
        ///     The type names the compiler looks for.
        /// </summary>
        public IReadOnlyList<string> Names { get; }
    }
}
