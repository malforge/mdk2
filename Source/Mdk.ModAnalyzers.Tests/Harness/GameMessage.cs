using System.Xml.Linq;

namespace Mdk2.ModAnalyzers.Tests.Harness;

/// <summary>
///     One error or warning from the game's compiler.
/// </summary>
/// <param name="IsError">True for an error.</param>
/// <param name="File">The file's path relative to the mod's folder, with forward slashes, or null when the message names no file.</param>
/// <param name="Line">The one-based line in the file as written, or 0 when the message names no file.</param>
/// <param name="Text">The message as the game wrote it.</param>
record GameMessage(bool IsError, string? File, int Line, string Text)
{
    /// <summary>
    ///     Reads a message element of Mdk.Extractor's -modcompile file.
    /// </summary>
    public static GameMessage From(XElement element)
        => new((bool)element.Attribute("error")!, (string?)element.Attribute("file"), (int?)element.Attribute("line") ?? 0, element.Value);
}
