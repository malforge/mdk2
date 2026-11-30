using Mdk2.ModAnalyzers.Tests.Harness;
using NUnit.Framework;

namespace Mdk2.ModAnalyzers.Tests;

/// <summary>
///     MDK07, MDK08 and MDK09: the game adds using directives to every mod file and replaces some text in it before compiling.
/// </summary>
[TestFixture]
public class GameSourceEditTests
{
    const string ModExtensions = """
                                 namespace Ext
                                 {
                                     public class Thing { }

                                     public static class ModExtensions
                                     {
                                         public static void Scale(this int value) { }
                                         public static void Ping(this Thing thing) { }
                                         public static void Poke(this object value) { }
                                     }

                                     public static class Holder
                                     {
                                         public interface IMyCubeBlock { }
                                     }
                                 }
                                 """;

    [Test]
    public void ConditionalExtensionCall_IsReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Dashboard
                                               {
                                                   void Update(object value) { value?.Ping(); }
                                               }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(new[] { 7 }), result.Describe());
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(result.GameCallAmbiguityLines), result.Describe());
    }

    [TestCase("new[] { new { Name = \"a\" } }.Log();")]
    [TestCase("new System.Collections.Generic.List<int>().Log();")]
    [TestCase("new[] { 1 }?.Log();")]
    public void GenericExtensionCall_IsReported(string statement)
    {
        var result = ModAnalyzerRunner.Run($$"""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Dashboard
                                               {
                                                   void Update() { {{statement}} }
                                               }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(new[] { 7 }), result.Describe());
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(result.GameCallAmbiguityLines), result.Describe());
    }

    [Test]
    public void GameMethodWithATyingOverload_IsReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using Mod.Extensions;

                                           namespace Mod.Extensions
                                           {
                                               static class TwinExtensions { public static void Twin(this Other.IMyTwinA value) { } }
                                           }

                                           namespace Mod
                                           {
                                               class Both : Other.IMyTwinA, Other.IMyTwinB { }

                                               class Dashboard { void Update() { new Both().Twin(); } }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(new[] { 12 }), result.Describe());
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(result.GameCallAmbiguityLines), result.Describe());
    }

    [Test]
    public void TypeFromAnAssemblyTheGameDoesNotCompileAgainst_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Dashboard { IMyOutsideGame _thing; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07"), Is.Empty, result.Describe());
    }

    [TestCase("value.Mark();", 7)]
    [TestCase("value.Mark(\"text\");", 0)]
    public void ModMethodMoreSpecificOnlyInAnOmittedParameter_IsReported(string statement, int line)
    {
        var result = ModAnalyzerRunner.Run($$"""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Dashboard
                                               {
                                                   void Update(object value) { {{statement}} }
                                               }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(line == 0 ? new int[0] : new[] { line }), result.Describe());
    }

    [TestCase("value?.Tag().ToString();")]
    [TestCase("var text = value?.Tag()?.ToString();")]
    [TestCase("value?.ToString().Tag();")]
    public void ExtensionCallWithinALongerConditionalChain_IsReported(string statement)
    {
        var result = ModAnalyzerRunner.Run($$"""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Dashboard
                                               {
                                                   void Update(object value) { {{statement}} }
                                               }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(new[] { 7 }), result.Describe());
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(result.GameCallAmbiguityLines), result.Describe());
    }

    [Test]
    public void ExtensionCallInAConditionalChain_IsReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Node { public Node Child; }

                                               class Dashboard
                                               {
                                                   void Update(Node node)
                                                   {
                                                       node?.Child.Ping();
                                                   }
                                               }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(new[] { 11 }), result.Describe());
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(result.GameCallAmbiguityLines), result.Describe());
    }

    [Test]
    public void ExtensionClassInTheGlobalNamespace_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           public static class GlobalExtensions
                                           {
                                               public static void Ping(this object value) { }
                                           }

                                           namespace Mod
                                           {
                                               class Dashboard { void Update(object value) { value.Ping(); } }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK09"), Is.Empty, result.Describe());
        Assert.That(result.GameCallAmbiguityLines, Is.Empty, result.Describe());
    }

    [Test]
    public void ConditionalExtensionCallOnNullableValue_IsReported()
    {
        var result = ModAnalyzerRunner.Run([
            new SourceFile("Ext.cs", """
                                     namespace Ext
                                     {
                                         public static class NumberExtensions { public static void Scale(this double value) { } }
                                     }
                                     """),
            new SourceFile("Dashboard.cs", """
                                           using Ext;

                                           namespace Mod
                                           {
                                               class Dashboard { void Update(double? value) { value?.Scale(); } }
                                           }
                                           """)
        ]);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(new[] { 5 }), result.Describe());
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(result.GameCallAmbiguityLines), result.Describe());
    }

    [Test]
    public void GameMethodNeedingANumericConversionOfTheReceiver_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run([
            new SourceFile("Ext.cs", ModExtensions),
            new SourceFile("Dashboard.cs", """
                                           using Ext;

                                           namespace Mod
                                           {
                                               class Dashboard { void Update() { 5.Scale(); } }
                                           }
                                           """)
        ]);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK09"), Is.Empty, result.Describe());
        Assert.That(result.GameCallAmbiguityLines, Is.Empty, result.Describe());
    }

    [Test]
    public void ModMethodMoreSpecificThanTheGames_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run([
            new SourceFile("Ext.cs", ModExtensions),
            new SourceFile("Dashboard.cs", """
                                           using Ext;

                                           namespace Mod
                                           {
                                               class Dashboard { void Update(Thing thing) { thing.Ping(); } }
                                           }
                                           """)
        ]);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK09"), Is.Empty, result.Describe());
        Assert.That(result.GameCallAmbiguityLines, Is.Empty, result.Describe());
    }

    [Test]
    public void GameMethodMoreSpecificThanTheMods_IsReported()
    {
        // The game compiles this call without error, but to the game's own Poke(this string).
        var result = ModAnalyzerRunner.Run([
            new SourceFile("Ext.cs", ModExtensions),
            new SourceFile("Dashboard.cs", """
                                           using Ext;

                                           namespace Mod
                                           {
                                               class Dashboard { void Update() { "text".Poke(); } }
                                           }
                                           """)
        ]);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(new[] { 5 }), result.Describe());
    }

    [Test]
    public void ModTypeInAGameNamespaceDeclaredOnlyInAnIgnoredFile_IsNotCounted()
    {
        // The packer leaves the debug file out, so the game sees no VRage.Game.Logger.
        var result = ModAnalyzerRunner.Run([
            new SourceFile("Util.cs", "namespace MyMod.Util { class Logger { } }"),
            new SourceFile("Tools/Debug.debug.cs", "namespace VRage.Game { class Logger { } }"),
            new SourceFile("Session.cs", """
                                         using MyMod.Util;

                                         namespace Mod
                                         {
                                             class Session { Logger _logger; }
                                         }
                                         """)
        ]);

        AssertCompiles(result);
        Assert.That(result.AmbiguityLines, Is.Empty, result.Describe());
    }

    [TestCase("#define LOGGING")]
    [TestCase("#undef LOGGING")]
    public void SymbolDirectiveAtTheTop_IsNotReported(string directive)
    {
        // The packer applies and removes #define and #undef (Mdk.CommandLine, PreprocessorConditionals), so the game never sees them.
        var result = ModAnalyzerRunner.Run(directive + """

                                                       namespace Mod
                                                       {
                                                           class Dashboard { }
                                                       }
                                                       """);

        AssertCompiles(result);
        Assert.That(result.OfRule("MDK10"), Is.Empty, result.Describe());
    }

    [Test]
    public void ReplacedTextInAnInactiveBlock_IsNotReported()
    {
        // The packer removes inactive code, so the game never replaces anything in it.
        var result = ModAnalyzerRunner.Run("""
                                           namespace Mod
                                           {
                                           #if NEVER_DEFINED
                                               // Sandbox.Common.MyMath
                                           #endif
                                               // Sandbox.Common.MyMath
                                               class Dashboard { }
                                           }
                                           """);

        Assert.That(result.OfRule("MDK08").Select(d => d.Location.GetLineSpan().StartLinePosition.Line + 1), Is.EqualTo(new[] { 6 }), result.Describe());
    }

    [Test]
    public void ExternAlias_IsReported()
    {
        // The alias has no reference behind it here, so only the analyzer's report is checked.
        var result = ModAnalyzerRunner.Run("""
                                           extern alias Shared;

                                           namespace Mod
                                           {
                                               class Dashboard { }
                                           }
                                           """);

        Assert.That(result.OfRule("MDK10").Select(d => d.Location.GetLineSpan().StartLinePosition.Line + 1), Is.EqualTo(new[] { 1 }), result.Describe());
    }

    [Test]
    public void ExternAliasInsideTheNamespace_IsReported()
    {
        // The alias has no reference behind it here, so only the analyzer's report is checked.
        var result = ModAnalyzerRunner.Run("""
                                           namespace Mod
                                           {
                                               extern alias Shared;

                                               class Dashboard { }
                                           }
                                           """);

        Assert.That(result.OfRule("MDK10").Select(d => d.Location.GetLineSpan().StartLinePosition.Line + 1), Is.EqualTo(new[] { 3 }), result.Describe());
    }

    [Test]
    public void FileWithoutDirectives_HasNoMdk10()
    {
        var result = ModAnalyzerRunner.Run("""
                                           #if DEBUG
                                           namespace Mod { class Dashboard { } }
                                           #endif
                                           """);

        Assert.That(result.OfRule("MDK10"), Is.Empty, result.Describe());
    }

    [Test]
    public void GameMethodMatchingALiteralExactly_IsReported()
    {
        // The literal is an int, so the game picks its own Nudge(this object, int) over the mod's byte overload.
        var result = ModAnalyzerRunner.Run([
            new SourceFile("Narrow.cs", """
                                        namespace Narrow
                                        {
                                            public static class NarrowExtensions { public static void Nudge(this object value, byte amount) { } }
                                        }
                                        """),
            new SourceFile("Dashboard.cs", """
                                           using Narrow;

                                           namespace Mod
                                           {
                                               class Dashboard { void Update() { new object().Nudge(5); } }
                                           }
                                           """)
        ]);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(new[] { 5 }), result.Describe());
    }

    [Test]
    public void ExtensionClassImportedWithUsingStaticInsideNamespace_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           namespace Mod
                                           {
                                               using static VRage.Game.ModAPI.Ingame.ValueExtensions;

                                               class Dashboard
                                               {
                                                   void Update(object value) { value.Ping(); }
                                               }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK09"), Is.Empty, result.Describe());
        Assert.That(result.GameCallAmbiguityLines, Is.Empty, result.Describe());
    }

    [Test]
    public void NestedTypeImportedWithTopLevelUsingStatic_IsReported()
    {
        var result = ModAnalyzerRunner.Run([
            new SourceFile("Ext.cs", ModExtensions),
            new SourceFile("Dashboard.cs", """
                                           using static Ext.Holder;

                                           namespace Mod
                                           {
                                               class Dashboard { IMyCubeBlock _block; }
                                           }
                                           """)
        ]);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.AmbiguityLines, Is.EqualTo(new[] { 5 }), result.Describe());
    }

    [Test]
    public void GenericNameNextToANamespaceAliasOfTheSameName_IsReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using Other;

                                           namespace Mod
                                           {
                                               using IMyHolder = System.Object;

                                               class Dashboard { IMyHolder<int> _holder; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.AmbiguityLines, Is.EqualTo(new[] { 7 }), result.Describe());
    }

    [Test]
    public void ExtensionCallWithASecondFittingMethodInGame_IsReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Dashboard
                                               {
                                                   void Update(object value)
                                                   {
                                                       value.Ping();
                                                       value.Pong(3);
                                                   }
                                               }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(new[] { 9 }), result.Describe());
        Assert.That(result.ExtensionChoiceLines, Is.EqualTo(result.GameCallAmbiguityLines), result.Describe());
    }

    [Test]
    public void ExtensionCallFoundInsideNamespaceDeclaration_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           namespace Mod
                                           {
                                               using VRage.Game.ModAPI.Ingame;

                                               class Dashboard
                                               {
                                                   void Update(object value) { value.Ping(); }
                                               }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK09"), Is.Empty, result.Describe());
        Assert.That(result.GameCallAmbiguityLines, Is.Empty, result.Describe());
    }

    [Test]
    public void AliasTargetInsideNamespaceDeclaration_IsReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               using VRage.Game.ModAPI.Ingame;
                                               using Block = IMyCubeBlock;

                                               class Dashboard { Block _block; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.AmbiguityLines, Is.EqualTo(new[] { 6 }), result.Describe());
    }

    [Test]
    public void NamespaceUsingWithTheSameNameAtAnotherArity_IsReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               using Other;

                                               class Dashboard { IMyCubeBlock _block; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.AmbiguityLines, Is.EqualTo(new[] { 7 }), result.Describe());
    }

    [Test]
    public void AttributeWithoutSuffix_MatchingGameAttributeWithSuffix_IsReported()
    {
        var result = ModAnalyzerRunner.Run([
            new SourceFile("Marker.cs", "namespace Tags { public class Marker : System.Attribute { } }"),
            new SourceFile("Dashboard.cs", """
                                           using Tags;

                                           namespace Mod
                                           {
                                               [Marker]
                                               class Dashboard { }
                                           }
                                           """)
        ]);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.AmbiguityLines, Is.EqualTo(new[] { 5 }), result.Describe());
    }

    [Test]
    public void VerbatimAttributeName_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run([
            new SourceFile("Marker.cs", "namespace Tags { public class Marker : System.Attribute { } }"),
            new SourceFile("Dashboard.cs", """
                                           using Tags;

                                           namespace Mod
                                           {
                                               [@Marker]
                                               class Dashboard { }
                                           }
                                           """)
        ]);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07"), Is.Empty, result.Describe());
    }

    [Test]
    public void IngameUsingAtTopOfFile_NameAlsoInGameNamespace_IsReportedAtEveryUse()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Dashboard
                                               {
                                                   IMyCubeBlock _block;
                                                   void Attach(IMyCubeBlock block) { }
                                               }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        var reported = result.OfRule("MDK07").ToList();
        Assert.That(reported, Has.Count.EqualTo(2), result.Describe());
        Assert.That(reported[0].GetMessage(), Does.Contain("using VRage.Game.ModAPI;"));
        Assert.That(reported[0].GetMessage(), Does.Contain("VRage.Game.ModAPI.Ingame.IMyCubeBlock"));
    }

    [Test]
    public void NameInEveryKindOfPosition_IsReportedWhereTheGameFails()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using System.Collections.Generic;
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Dashboard
                                               {
                                                   readonly List<IMyCubeBlock> _blocks = new List<IMyCubeBlock>();
                                                   IMyCubeBlock[] _array;

                                                   object Check(object value)
                                                   {
                                                       var type = typeof(IMyCubeBlock);
                                                       var name = nameof(IMyCubeBlock);
                                                       if (value is IMyCubeBlock)
                                                           return (IMyCubeBlock)value;
                                                       return value as IMyCubeBlock;
                                                   }

                                                   T First<T>() where T : IMyCubeBlock => default(T);
                                               }

                                               class Other
                                               {
                                                   VRage.Game.ModAPI.Ingame.IMyCubeBlock _qualified;
                                                   VRage.Game.ModAPI.IMySlimBlock _slim;
                                               }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.AmbiguityLines, Is.Not.Empty, result.Describe());
    }

    [Test]
    public void SecondFileWithoutTheIngameUsing_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run([
            new SourceFile("Dashboard.cs", """
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Dashboard { IMyCubeBlock _block; }
                                           }
                                           """),
            new SourceFile("Session.cs", """
                                         using VRage.Game.ModAPI;

                                         namespace Mod
                                         {
                                             class Session { IMyCubeBlock _block; }
                                         }
                                         """)
        ]);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07").Select(d => Path.GetFileName(d.Location.SourceTree!.FilePath)), Is.EqualTo(new[] { "Dashboard.cs" }), result.Describe());
    }

    [Test]
    public void FileWithoutNamespaceDeclaration_IsReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           class Dashboard
                                           {
                                               IMyCubeBlock _block;
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07"), Has.Exactly(1).Items, result.Describe());
    }

    [Test]
    public void AttributeNameAlsoInGameNamespace_IsReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using Sandbox.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               [Marker]
                                               class Dashboard { }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07"), Has.Exactly(1).Items, result.Describe());
    }

    [Test]
    public void FileAlreadyImportsTheGameNamespace_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI;

                                           namespace Mod
                                           {
                                               class Dashboard { IMyCubeBlock _block; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07"), Is.Empty, result.Describe());
    }

    [Test]
    public void UsingInsideNamespaceDeclaration_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           namespace Mod
                                           {
                                               using VRage.Game.ModAPI.Ingame;

                                               class Dashboard { IMyCubeBlock _block; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07"), Is.Empty, result.Describe());
    }

    [Test]
    public void UsingAlias_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using IMyCubeBlock = VRage.Game.ModAPI.Ingame.IMyCubeBlock;

                                           namespace Mod
                                           {
                                               class Dashboard { IMyCubeBlock _block; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07"), Is.Empty, result.Describe());
    }

    [Test]
    public void FullName_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Dashboard { VRage.Game.ModAPI.Ingame.IMyCubeBlock _block; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07"), Is.Empty, result.Describe());
    }

    [Test]
    public void TypeDeclaredInTheModsOwnNamespace_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               interface IMyCubeBlock { }
                                               class Dashboard { IMyCubeBlock _block; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07"), Is.Empty, result.Describe());
    }

    [Test]
    public void SameNameWithDifferentTypeParameterCount_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               class Dashboard { IMyHolder _holder; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07"), Is.Empty, result.Describe());
    }

    [Test]
    public void GameTypeTheModCannotAccess_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using Hidden;

                                           namespace Mod
                                           {
                                               class Dashboard { InternalOnly _value; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.OfRule("MDK07"), Is.Empty, result.Describe());
    }

    [Test]
    public void IgnoredFile_IsNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.ModAPI.Ingame;

                                           namespace Mod
                                           {
                                               // Sandbox.Common.MyMath
                                               class Dashboard { IMyCubeBlock _block; }
                                           }
                                           """, "Dashboard.debug.cs");

        // The game never sees an ignored file, because it is left out of the packed mod.
        AssertCompiles(result);
        Assert.That(result.Analyzer, Is.Empty, result.Describe());
    }

    [Test]
    public void ReplacedTextInsideString_IsReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           namespace Mod
                                           {
                                               class Dashboard { const string Name = "Sandbox.Common.MyMath"; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        var reported = result.OfRule("MDK08").ToList();
        Assert.That(reported, Has.Count.EqualTo(1), result.Describe());
        Assert.That(reported[0].GetMessage(), Does.Contain("'VRageMath.MyMath'"));
    }

    [Test]
    public void RemovedTextInsideComment_IsReportedAsRemoved()
    {
        var result = ModAnalyzerRunner.Run("""
                                           // using Sandbox.Common.Input;
                                           namespace Mod
                                           {
                                               class Dashboard { }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        var reported = result.OfRule("MDK08").ToList();
        Assert.That(reported, Has.Count.EqualTo(1), result.Describe());
        Assert.That(reported[0].GetMessage(), Does.Contain("with nothing"));
    }

    [Test]
    public void ModernNames_AreNotReported()
    {
        var result = ModAnalyzerRunner.Run("""
                                           using VRage.Game.Components;

                                           namespace Mod
                                           {
                                               class Session : MySessionComponentBase { const string Name = "VRage.Game.Components"; }
                                           }
                                           """);

        AssertCompiles(result);
        AssertMatchesGame(result);
        Assert.That(result.Analyzer, Is.Empty, result.Describe());
    }

    static void AssertMatchesGame(AnalysisResult result)
        => Assert.That(result.AmbiguityLines, Is.EqualTo(result.GameAmbiguityLines),
            $"MDK07 must fire on exactly the lines the compiler reports as ambiguous in the game's edited text:\n{result.Describe()}");

    static void AssertCompiles(AnalysisResult result)
        => Assert.That(result.CompilerErrors, Is.Empty, $"the test source must compile, or the analyzer result proves nothing:\n{result.Describe()}");
}
