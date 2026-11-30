using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Mdk2.ModAnalyzers.Tests.Harness;

/// <summary>
///     A library compiled from source that holds a few type names in the namespaces the game imports into mod files.
/// </summary>
/// <remarks>
///     It carries names only. It reproduces nothing of the game's API beyond a type existing under a name in a namespace,
///     which is all the analyzer looks at.
/// </remarks>
static class StandInNamespaces
{
    const string Source = """
                          namespace VRage.Game.ModAPI
                          {
                              public interface IMyCubeBlock { }
                              public interface IMySlimBlock { }
                              public interface IMyHolder<T> { }
                          }

                          namespace VRage.Game.ModAPI.Ingame
                          {
                              public interface IMyCubeBlock { }
                              public interface IMyHolder { }
                              public interface IMyOutsideGame { }
                          }

                          namespace Sandbox.ModAPI
                          {
                              public interface IMyTerminalBlock { }
                              public class MarkerAttribute : System.Attribute { }
                          }

                          namespace Sandbox.ModAPI.Ingame
                          {
                              public interface IMyTerminalBlock { }
                              public class MarkerAttribute : System.Attribute { }
                          }

                          namespace VRage.Game.Components
                          {
                              public class MySessionComponentBase { }
                              class InternalOnly { }
                          }

                          namespace Hidden
                          {
                              public class InternalOnly { }
                          }

                          namespace Other
                          {
                              public interface IMyTwinA { }
                              public interface IMyTwinB { }
                              public interface IMyCubeBlock<T> { }
                              public interface IMyHolder<T> { }
                          }

                          namespace VRage.Game.ModAPI.Ingame
                          {
                              public static class ValueExtensions
                              {
                                  public static void Ping(this object value) { }
                                  public static void Pong(this object value, int count) { }
                                  public static void Mark(this object value, string text = null) { }
                                  public static object Tag(this object value) { return value; }
                                  public static void Log<T>(this System.Collections.Generic.IEnumerable<T> items) { }
                              }
                          }

                          namespace VRage.Game.ModAPI
                          {
                              public static class ValueExtensions
                              {
                                  public static void Ping(this object value) { }
                                  public static void Pong(this object value, string text) { }
                                  public static void Mark(this object value, object text = null) { }
                                  public static object Tag(this object value) { return value; }
                                  public static void Log<T>(this System.Collections.Generic.IEnumerable<T> items) { }
                                  public static void Scale(this double value) { }
                                  public static void Poke(this string value) { }
                                  public static void Nudge(this object value, int amount) { }
                                  public static void Twin(this Other.IMyTwinA value) { }
                                  public static void Twin(this Other.IMyTwinB value) { }
                              }
                          }
                          """;

    /// <summary>
    ///     Types in a namespace the game imports, in an assembly a mod project references but the game does not compile mods against.
    /// </summary>
    const string OutsideGameSource = """
                                     namespace VRage.Game.ModAPI
                                     {
                                         public interface IMyOutsideGame { }
                                     }
                                     """;

    /// <summary>
    ///     The name of the stand-in library, the one assembly the analyzer is told the game compiles mods against.
    /// </summary>
    public const string GameAssemblyName = "StandIn";

    static readonly Lazy<(ImmutableArray<MetadataReference> Game, ImmutableArray<MetadataReference> Project)> LazyReferences = new(Build);

    /// <summary>
    ///     The references a mod project compiles against: the runtime, the stand-in library, and a library the game does not use.
    /// </summary>
    public static ImmutableArray<MetadataReference> References => LazyReferences.Value.Project;

    /// <summary>
    ///     The references the game compiles mods against: the runtime and the stand-in library.
    /// </summary>
    public static ImmutableArray<MetadataReference> GameReferences => LazyReferences.Value.Game;

    static (ImmutableArray<MetadataReference> Game, ImmutableArray<MetadataReference> Project) Build()
    {
        var trustedPlatformAssemblies = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var required = new[] { "System.Runtime.dll", "System.Private.CoreLib.dll", "netstandard.dll" };
        var runtime = trustedPlatformAssemblies
            .Where(p => required.Contains(Path.GetFileName(p)))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToImmutableArray();

        var game = runtime.Add(Emit(GameAssemblyName, Source, runtime));
        return (game, game.Add(Emit("OutsideGame", OutsideGameSource, runtime)));
    }

    static MetadataReference Emit(string assemblyName, string source, ImmutableArray<MetadataReference> references)
    {
        var compilation = CSharpCompilation.Create(
            assemblyName,
            [CSharpSyntaxTree.ParseText(source)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success)
            throw new InvalidOperationException($"The stand-in library {assemblyName} failed to compile:" + Environment.NewLine
                                                + string.Join(Environment.NewLine, result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));

        stream.Position = 0;
        return MetadataReference.CreateFromStream(stream);
    }
}
