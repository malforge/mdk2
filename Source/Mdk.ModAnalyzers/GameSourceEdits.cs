// Mdk.ModAnalyzers
//
// Copyright 2023-2026 The MDK² Authors

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;

namespace Mdk2.ModAnalyzers
{
    /// <summary>
    ///     The edits Space Engineers makes to the text of every mod script file before compiling it.
    /// </summary>
    /// <remarks>
    ///     Read from <c>modprologue.dat</c>, <c>modreplacements.dat</c> and <c>modreferences.dat</c>, which Mdk.Extractor takes from the game's
    ///     <c>Sandbox.Game.World.MyScriptManager.UpdateCompatibility</c>. The game puts a <c>using</c> directive for each
    ///     of <see cref="AddedNamespaces" /> in front of the file text, followed by <c>#line 1</c>, then applies
    ///     <see cref="TextReplacements" /> in order with a plain text replace over the whole file.
    /// </remarks>
    static class GameSourceEdits
    {
        // Static because the embedded data is the same for every compilation, so it is read once per process.

        /// <summary>
        ///     The namespaces the game imports into every mod file, in the order it writes them.
        /// </summary>
        public static readonly ImmutableArray<string> AddedNamespaces = ReadLines("modprologue.dat")
            .Select(ReadNamespace)
            .ToImmutableArray();

        /// <summary>
        ///     The text the game replaces in every mod file, wherever it appears, as pairs of the original text and its replacement.
        /// </summary>
        public static readonly ImmutableArray<KeyValuePair<string, string>> TextReplacements = ReadLines("modreplacements.dat")
            .Select(ReadReplacement)
            .ToImmutableArray();

        /// <summary>
        ///     The names of the assemblies the game compiles mods against, from <c>modreferences.dat</c>.
        /// </summary>
        public static readonly ImmutableHashSet<string> CompiledAgainst = ReadLines("modreferences.dat")
            .Select(line => line.Trim())
            .ToImmutableHashSet(StringComparer.OrdinalIgnoreCase);

        static IEnumerable<string> ReadLines(string resourceName)
        {
            using (var stream = typeof(GameSourceEdits).Assembly.GetManifestResourceStream(resourceName))
            {
                using (var reader = new StreamReader(stream ?? throw new InvalidOperationException($"The embedded {resourceName} is missing")))
                {
                    return reader.ReadToEnd()
                        .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                        .Where(line => line.Length > 0)
                        .ToList();
                }
            }
        }

        static string ReadNamespace(string line)
        {
            // Each line is a directive such as "using VRage.Game;".
            var directive = line.Trim();
            if (!directive.StartsWith("using ", StringComparison.Ordinal) || !directive.EndsWith(";", StringComparison.Ordinal))
                throw new InvalidOperationException($"The embedded modprologue.dat holds a line that is not a using directive: {line}");
            return directive.Substring(6, directive.Length - 7).Trim();
        }

        static KeyValuePair<string, string> ReadReplacement(string line)
        {
            // The original text, then a tab and the replacement. A line with no tab is text the game removes.
            var tab = line.IndexOf('\t');
            return tab < 0
                ? new KeyValuePair<string, string>(line, "")
                : new KeyValuePair<string, string>(line.Substring(0, tab), line.Substring(tab + 1));
        }
    }
}
