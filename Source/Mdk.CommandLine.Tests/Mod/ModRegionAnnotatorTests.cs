using System.Collections.Immutable;
using FakeItEasy;
using Mdk.CommandLine.CommandLine;
using Mdk.CommandLine.Mod.Pack;
using Mdk.CommandLine.Mod.Pack.DefaultProcessors;
using Mdk.CommandLine.Shared;
using Mdk.CommandLine.Shared.Api;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace MDK.CommandLine.Tests.Mod;

[TestFixture]
public class ModRegionAnnotatorTests
{
    [Test]
    public async Task ProcessAsync_WithMacros_KeepsWhitespaceAroundStringLiterals()
    {
        // Arrange
        const string source =
            """
            class Session
            {
                string[] items =
                {
                    "First", "Second",
                    "Third $TEST$",
                    @"C:\Verbatim"
                };
            }
            """;
        using var workspace = new AdhocWorkspace();
        var project = workspace.AddProject("TestMod", LanguageNames.CSharp);
        var document = project.AddDocument("Session.cs", source);
        var parameters = new Parameters
        {
            Verb = Verb.Pack,
            PackVerb =
            {
                Macros =
                {
                    ["$TEST$"] = "REPLACED"
                }
            }
        };
        var context = new ModPackContext(
            parameters,
            A.Fake<IConsole>(o => o.Strict()),
            A.Fake<IInteraction>(o => o.Strict()),
            A.Fake<IFileFilter>(o => o.Strict()),
            A.Fake<IFileFilter>(o => o.Strict()),
            A.Fake<IFileSystem>(),
            ImmutableHashSet<string>.Empty,
            document.Project,
            [document],
            ImmutableArray<TextDocument>.Empty,
            null);

        // Act
        var result = await new ModRegionAnnotator().ProcessAsync(document, context);
        var text = (await result.GetTextAsync()).ToString();

        // Assert
        Assert.That(text, Is.EqualTo(source.Replace("$TEST$", "REPLACED")));
    }
}
