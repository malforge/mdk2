using System.Collections.Immutable;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Mdk2.ModAnalyzers.Tests.Harness;

/// <summary>
///     The file Mdk.Extractor writes with -modcompile: the game's result for each test mod and the files it compiled them against.
/// </summary>
/// <param name="Cases">Each mod's result, keyed by the mod's folder name.</param>
/// <param name="References">The full paths of the assemblies the game compiled the mods against.</param>
record GameCompileOutput(ImmutableDictionary<string, GameCompileResult> Cases, ImmutableArray<string> References)
{
    /// <summary>
    ///     Reads the file at <paramref name="path" />.
    /// </summary>
    public static GameCompileOutput Load(string path)
    {
        var root = XDocument.Load(path).Root!;
        return new GameCompileOutput(
            root.Elements("case").Select(GameCompileResult.From).ToImmutableDictionary(result => result.Name, StringComparer.Ordinal),
            root.Elements("reference").Select(element => (string)element.Attribute("path")!).ToImmutableArray());
    }

    /// <summary>
    ///     Loads <see cref="References" /> for a compilation.
    /// </summary>
    /// <remarks>
    ///     The files must still be where the game loaded them from, so this runs on the machine that ran the extractor.
    /// </remarks>
    public ImmutableArray<MetadataReference> LoadReferences()
        => References.Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)).ToImmutableArray();
}
