using System.Collections.Immutable;
using System.Xml.Linq;

namespace Mdk2.ModAnalyzers.Tests.Harness;

/// <summary>
///     What the game's compiler said about one test mod, as Mdk.Extractor writes it with -modcompile.
/// </summary>
/// <param name="Name">The name of the mod's folder.</param>
/// <param name="Compiled">True if the game compiled the mod.</param>
/// <param name="Messages">The compiler's errors and warnings.</param>
record GameCompileResult(string Name, bool Compiled, ImmutableArray<GameMessage> Messages)
{
    /// <summary>
    ///     Reads a case element of Mdk.Extractor's -modcompile file.
    /// </summary>
    public static GameCompileResult From(XElement element)
        => new((string)element.Attribute("name")!, (bool)element.Attribute("compiled")!, element.Elements("message").Select(GameMessage.From).ToImmutableArray());
}
