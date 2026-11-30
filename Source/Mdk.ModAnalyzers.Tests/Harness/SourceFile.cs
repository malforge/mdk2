namespace Mdk2.ModAnalyzers.Tests.Harness;

/// <summary>
///     One source file of a test mod.
/// </summary>
/// <param name="Name">The file's path relative to the project directory.</param>
/// <param name="Content">The file's text.</param>
/// <param name="IsGenerated">True for a source generator's output, which has no Compile item and so no MdkProjectFile metadata.</param>
record SourceFile(string Name, string Content, bool IsGenerated = false)
{
    /// <summary>
    ///     The path the compiler gives the file.
    /// </summary>
    public string PathIn(string projectDir) => Path.Combine(projectDir, Name);
}
