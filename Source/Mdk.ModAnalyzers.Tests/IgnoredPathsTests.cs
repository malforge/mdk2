using Mdk2.ModAnalyzers.Tests.Harness;
using NUnit.Framework;

namespace Mdk2.ModAnalyzers.Tests;

/// <summary>
///     The files a mod project's ignore patterns leave out of analysis.
/// </summary>
[TestFixture]
public class IgnoredPathsTests
{
    // MDK08 fires on this file wherever it is analyzed.
    const string ReplacedText = """
                                namespace Mod
                                {
                                    // Sandbox.Common.MyMath
                                    class Tool { }
                                }
                                """;

    [TestCase("ignores=Tools/**/*")]
    [TestCase("ignores = Tools/**/*")]
    [TestCase("Ignores= obj/**/*, Tools/**/*")]
    public void FileMatchingAnIniPattern_IsNotReported(string ignoresLine)
    {
        var result = ModAnalyzerRunner.Run([new SourceFile("Tools/Tool.cs", ReplacedText)], "[mdk]\r\n" + ignoresLine + "\r\n");

        Assert.That(result.Analyzer, Is.Empty, result.Describe());
    }

    [Test]
    public void FileMatchingNoPattern_IsReported()
    {
        var result = ModAnalyzerRunner.Run([new SourceFile("Scripts/Tool.cs", ReplacedText)], "[mdk]\r\nignores=Tools/**/*\r\n");

        Assert.That(result.OfRule("MDK08"), Is.Not.Empty, result.Describe());
    }

    [Test]
    public void FileInAFolderWithASpace_IsMatched()
    {
        var result = ModAnalyzerRunner.Run([new SourceFile("My Tools/Tool.cs", ReplacedText)], "[mdk]\r\nignores=My Tools/**/*\r\n");

        Assert.That(result.Analyzer, Is.Empty, result.Describe());
    }

    [TestCase("Tools%41/**/*", true)]
    [TestCase("ToolsA/**/*", false)]
    public void FolderNameLookingLikeAnEscape_IsMatchedAsWritten(string pattern, bool ignored)
    {
        var result = ModAnalyzerRunner.Run([new SourceFile("Tools%41/Tool.cs", ReplacedText)], "[mdk]\r\nignores=" + pattern + "\r\n");

        Assert.That(result.OfRule("MDK08"), ignored ? Is.Empty : Is.Not.Empty, result.Describe());
    }

    [Test]
    public void ProjectDirInAnotherCase_StillMatches()
    {
        var result = ModAnalyzerRunner.Run([new SourceFile("Tools/Tool.cs", ReplacedText)], "[mdk]\r\nignores=Tools/**/*\r\n", ModAnalyzerRunner.ProjectDir.ToUpperInvariant());

        Assert.That(result.Analyzer, Is.Empty, result.Describe());
    }

    [Test]
    public void SiblingFolderStartingWithTheProjectName_IsReported()
    {
        // The file is in "MdkModAnalyzerTests2", next to the project directory rather than in it.
        var sibling = ModAnalyzerRunner.ProjectDir.TrimEnd(Path.DirectorySeparatorChar) + "2" + Path.DirectorySeparatorChar + "Tools" + Path.DirectorySeparatorChar + "Tool.cs";

        var result = ModAnalyzerRunner.Run([new SourceFile(sibling, ReplacedText)], "[mdk]\r\nignores=**/*\r\n");

        Assert.That(result.OfRule("MDK08"), Is.Not.Empty, result.Describe());
    }

    [Test]
    public void ProjectDirWithoutATrailingSeparator_StillMatches()
    {
        var projectDir = ModAnalyzerRunner.ProjectDir.TrimEnd(Path.DirectorySeparatorChar);

        var result = ModAnalyzerRunner.Run([new SourceFile("Tools/Tool.cs", ReplacedText)], "[mdk]\r\nignores=Tools/**/*\r\n", projectDir);

        Assert.That(result.Analyzer, Is.Empty, result.Describe());
    }

    [Test]
    public void IgnorePathsProperty_IsNotUsedWhenTheIniHasPatterns()
    {
        // The packer reads only the ini, so a file the property names is still packed and compiled by the game.
        var result = ModAnalyzerRunner.Run(
            [new SourceFile("Tools/Tool.cs", ReplacedText)],
            "[mdk]\r\nignores=Scripts/**/*\r\n",
            ignorePathsProperty: "|Tools/**/*");

        Assert.That(result.OfRule("MDK08"), Is.Not.Empty, result.Describe());
    }

    [Test]
    public void IgnorePathsProperty_IsUsedWithoutAnIni()
    {
        var result = ModAnalyzerRunner.Run([new SourceFile("Tools/Tool.cs", ReplacedText)], ignorePathsProperty: "|Tools/**/*");

        Assert.That(result.Analyzer, Is.Empty, result.Describe());
    }

    [Test]
    public void GeneratedFile_IsReported()
    {
        // The packer puts source-generated files into the mod, so the game compiles them. A build places them under obj.
        var result = ModAnalyzerRunner.Run(
            [new SourceFile("Session.cs", "namespace Mod { class Session { } }"), new SourceFile("obj/Debug/net48/Gen/Gen.ToolGenerator/Tool.g.cs", ReplacedText, IsGenerated: true)],
            "[mdk]\r\nignores=obj/**/*\r\n");

        Assert.That(result.OfRule("MDK08"), Is.Not.Empty, result.Describe());
    }

    [TestCase("**/*.g.cs")]
    [TestCase("MdkGenerated/**/*")]
    public void GeneratedFileMatchingAPattern_IsNotReported(string pattern)
    {
        // The packer filters source generator output as MdkGenerated/<hint name>.
        var result = ModAnalyzerRunner.Run(
            [new SourceFile("Session.cs", "namespace Mod { class Session { } }"), new SourceFile("obj/Debug/net48/Gen/Gen.ToolGenerator/Tool.g.cs", ReplacedText, IsGenerated: true)],
            "[mdk]\r\nignores=obj/**/*," + pattern + "\r\n");

        Assert.That(result.Analyzer, Is.Empty, result.Describe());
    }

    [Test]
    public void ProjectFileUnderObj_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run([new SourceFile("obj/Debug/net48/Tool.cs", ReplacedText)], "[mdk]\r\nignores=obj/**/*\r\n");

        Assert.That(result.Analyzer, Is.Empty, result.Describe());
    }

    [Test]
    public void FileUnderObj_IsNotReportedWithoutTheProps()
    {
        // Without the metadata the props set, no file can be told apart from generated output, so the path decides.
        var result = ModAnalyzerRunner.Run([new SourceFile("obj/Debug/net48/Gen/Gen.ToolGenerator/Tool.g.cs", ReplacedText, IsGenerated: true)], "[mdk]\r\nignores=obj/**/*\r\n", marksProjectFiles: false);

        Assert.That(result.Analyzer, Is.Empty, result.Describe());
    }

    [Test]
    public void FileOnAnotherDrive_IsReported()
    {
        // A file linked into the project from another drive.
        Assume.That(OperatingSystem.IsWindows(), "only Windows paths have drives");
        var drive = ModAnalyzerRunner.ProjectDir.StartsWith("Z:", StringComparison.OrdinalIgnoreCase) ? "Y:" : "Z:";
        var outside = drive + @"\MdkShared\Tool.cs";

        var result = ModAnalyzerRunner.Run([new SourceFile(outside, ReplacedText)], "[mdk]\r\nignores=**/*.debug.cs\r\n");

        Assert.That(result.OfRule("MDK08"), Is.Not.Empty, result.Describe());
    }

    [Test]
    public void IgnoresGivenTwice_KeepsTheLastLine()
    {
        // The packer's ini reader keeps the last value of a key, so only Tools is left out of the mod.
        var result = ModAnalyzerRunner.Run(
            [new SourceFile("Tools/Tool.cs", ReplacedText), new SourceFile("Scripts/Tool.cs", ReplacedText)],
            "[mdk]\r\nignores=Scripts/**/*\r\nignores=Tools/**/*\r\n");

        Assert.That(result.OfRule("MDK08").Select(d => Path.GetFileName(Path.GetDirectoryName(d.Location.SourceTree!.FilePath))), Is.EqualTo(new[] { "Scripts" }), result.Describe());
    }

    [Test]
    public void PatternOutsideTheMdkSection_IsNotUsed()
    {
        var result = ModAnalyzerRunner.Run([new SourceFile("Tools/Tool.cs", ReplacedText)], "[other]\r\nignores=Tools/**/*\r\n");

        Assert.That(result.OfRule("MDK08"), Is.Not.Empty, result.Describe());
    }
}
