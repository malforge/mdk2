using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Mdk2.ModAnalyzers.Tests;

/// <summary>
///     The embedded modprologue.dat and modreplacements.dat that Mdk.Extractor takes from the game.
/// </summary>
[TestFixture]
public class GameSourceEditDataTests
{
    [Test]
    public void AddedNamespaces_AreNamespaceNames()
    {
        Assert.That(GameSourceEdits.AddedNamespaces, Is.Not.Empty);
        Assert.That(GameSourceEdits.AddedNamespaces, Has.All.Matches<string>(ns => Regex.IsMatch(ns, @"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$")));
        Assert.That(GameSourceEdits.AddedNamespaces, Is.Unique);
    }

    [Test]
    public void TextReplacements_HaveOriginalText()
    {
        Assert.That(GameSourceEdits.TextReplacements, Is.Not.Empty);
        Assert.That(GameSourceEdits.TextReplacements.Select(r => r.Key), Has.All.Not.Empty);
        Assert.That(GameSourceEdits.TextReplacements.Select(r => r.Key), Is.Unique);
        Assert.That(GameSourceEdits.TextReplacements.SelectMany(r => new[] { r.Key, r.Value }), Has.None.Contains("\t").And.None.Contains("\r"));
    }

    [Test]
    public void CompiledAgainst_HoldsTheGameAssemblies()
    {
        Assert.That(GameSourceEdits.CompiledAgainst, Does.Contain("Sandbox.Game").And.Contain("VRage.Game"));
    }

    [Test]
    public void TextReplacements_ProduceNoTextALaterOneReplaces()
    {
        var replacements = GameSourceEdits.TextReplacements;
        var chained = replacements
            .SelectMany((r, index) => replacements.Skip(index + 1).Where(later => r.Value.Contains(later.Key)).Select(later => $"{r.Key} -> {later.Key}"));

        Assert.That(chained, Is.Empty);
    }

    [Test]
    public void TextReplacements_KeepRemovalsAndReplacements()
    {
        var replacements = GameSourceEdits.TextReplacements.ToDictionary(r => r.Key, r => r.Value);

        Assert.That(replacements, Does.ContainKey("using VRage.Common.Voxels;").WithValue(""));
        Assert.That(replacements, Does.ContainKey("Sandbox.ModAPI.IMyEntity").WithValue("VRage.ModAPI.IMyEntity"));
    }
}
