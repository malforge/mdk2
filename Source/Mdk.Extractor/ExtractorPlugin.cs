// Mdk.Extractor
//
// Copyright 2023-2026 The MDK² Authors

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using Digi.BuildInfo.Features.LiveData;
using Sandbox;
using Sandbox.Definitions;
using Sandbox.Game.World;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Interfaces;
using VRage;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ObjectBuilders;
using VRage.Plugins;
using VRage.Scripting;
using VRage.Utils;
using VRageMath;

namespace Mdk.Extractor;

/// <summary>
///     Runs inside a headless Space Engineers dedicated server and writes out everything MDK needs from the game.
/// </summary>
/// <remarks>
///     Started by <see cref="Extractor" />, which names this assembly in the server's plugin list and passes the
///     output paths through environment variables, since the server runs as a separate process.
/// </remarks>
[SuppressMessage("ReSharper", "UnusedType.Global")]
public class ExtractorPlugin : IPlugin
{
    const string ObjectBuilderPrefix = "MyObjectBuilder_";

    readonly Dictionary<MyObjectBuilderType, List<string>> _subtypesByTypeId = new();

    string _modWhitelist;
    string _pbWhitelist;
    string _pbPrologue;
    string _modPrologue;
    string _modReplacements;
    string _modReferences;
    string _terminal;
    string _modCompileCases;
    string _modCompile;
    DateTime _serverDeadline;
    bool _started;

    public void Dispose() { }

    public void Init(object gameInstance)
    {
        _modWhitelist = ReadPath(Extractor.ModWhitelistVariable);
        _pbWhitelist = ReadPath(Extractor.PbWhitelistVariable);
        _pbPrologue = ReadPath(Extractor.PbPrologueVariable);
        _modPrologue = ReadPath(Extractor.ModPrologueVariable);
        _modReplacements = ReadPath(Extractor.ModReplacementsVariable);
        _modReferences = ReadPath(Extractor.ModReferencesVariable);
        _terminal = ReadPath(Extractor.TerminalVariable);
        _modCompileCases = ReadPath(Extractor.ModCompileCasesVariable);
        _modCompile = ReadPath(Extractor.ModCompileVariable);
        _serverDeadline = long.TryParse(ReadPath(Extractor.DeadlineVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            ? new DateTime(ticks, DateTimeKind.Utc)
            : DateTime.MaxValue;

        MyLog.Default.WriteLineAndConsole("MDK2 Extractor: Plugin loaded");
    }

    static void RunStep(string what, Action step)
    {
        try
        {
            step();
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: ERROR: extracting {what} failed: {e}");
        }
    }

    static async Task RunStepAsync(string what, Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: ERROR: extracting {what} failed: {e}");
        }
    }

    static string ReadPath(string variable)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    /// <summary>
    ///     Waits for the session to come up, then extracts once.
    /// </summary>
    /// <remarks>
    ///     A dedicated server never raises <see cref="MySession.AfterLoading" />, which is what the extractor
    ///     originally hung this off when it drove the game's own user interface. The session's own readiness flag
    ///     is the signal that does work in both cases.
    /// </remarks>
    public void Update()
    {
        if (_started)
            return;
        if (MySession.Static == null || !MySession.Static.Ready)
            return;

        _started = true;
        ExtractAsync();
    }

    async void ExtractAsync()
    {
        try
        {
            await GameThread.SwitchToGameThread();
            MySandboxGame.Config.ExperimentalMode = true;

            // Each step writes its own files, so one that fails leaves the others to run.
            RunStep("the whitelists", () => WriteWhitelists(_modWhitelist, _pbWhitelist));
            RunStep("the pb prologue", () => WritePrologue(_pbPrologue));
            RunStep("the mod source edits", () => WriteModSourceEdits(_modPrologue, _modReplacements));
            RunStep("the mod references", () => WriteModReferences(_modReferences));
            await GrabTerminalAsync();
            // Last, so a compile that never finishes cannot hold back the data.
            await GameThread.SwitchToGameThread();
            await RunStepAsync("the mod compile check", () => WriteModCompileAsync(_modCompileCases, _modCompile));
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: ERROR: extraction failed: {e}");
        }
        finally
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
            await GameThread.SwitchToGameThread();
            MySandboxGame.ExitThreadSafe();
        }
    }

    void WriteWhitelists(string modWhitelist, string pbWhitelist)
    {
        var modTypes = string.IsNullOrEmpty(modWhitelist) ? null : new List<string>();
        var pbTypes = string.IsNullOrEmpty(pbWhitelist) ? null : new List<string>();

        if (modTypes == null && pbTypes == null)
            return;

        MyLog.Default.WriteLineAndConsole("MDK2 Extractor: Retrieving whitelist(s)");

        foreach (var item in MyScriptCompiler.Static.Whitelist.GetWhitelist())
        {
            if (modTypes != null && (item.Value & MyWhitelistTarget.ModApi) == MyWhitelistTarget.ModApi)
                modTypes.Add(item.Key);

            if (pbTypes != null && (item.Value & MyWhitelistTarget.Ingame) == MyWhitelistTarget.Ingame)
                pbTypes.Add(item.Key);
        }

        if (modTypes != null)
        {
            MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: Writing mod whitelist {modTypes.Count} {modWhitelist}");
            File.WriteAllText(modWhitelist, string.Join(Environment.NewLine, modTypes));
        }

        if (pbTypes != null)
        {
            MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: Writing pb whitelist {pbTypes.Count} {pbWhitelist}");
            File.WriteAllText(pbWhitelist, string.Join(Environment.NewLine, pbTypes));
        }
    }

    /// <summary>
    ///     Dumps the using directives the programmable block puts in front of every script.
    /// </summary>
    /// <remarks>
    ///     Taken from the wrapper the game generates around a script rather than from the fields that feed it. Those
    ///     fields turned out to be two separate mechanisms, plain namespace imports and type aliases, and there is no
    ///     guarantee a future version will not add a third. The generated source is where they all end up, so reading it
    ///     keeps this correct without anyone having to notice the change.
    ///     If the game stops producing something recognisable, this complains loudly and writes nothing
    ///     rather than writing a short list that would make the analyzer flag correct code.
    /// </remarks>
    void WritePrologue(string pbPrologue)
    {
        if (string.IsNullOrEmpty(pbPrologue))
            return;

        MyLog.Default.WriteLineAndConsole("MDK2 Extractor: Retrieving the ingame script prologue");

        var method = typeof(MyScriptCompiler).GetMethod("GetInGameScript", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (method == null)
        {
            MyLog.Default.WriteLineAndConsole("MDK2 Extractor: ERROR: MyScriptCompiler no longer has GetInGameScript. The prologue was NOT written.");
            return;
        }

        object script;
        try
        {
            script = method.Invoke(MyScriptCompiler.Static, new object[] { "", "Program", "MyGridProgram", "public" });
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: ERROR: GetInGameScript threw {e.GetType().Name}. The prologue was NOT written.");
            return;
        }

        const BindingFlags anyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var code = script?.GetType().GetProperty("Code", anyInstance)?.GetValue(script) as string
                   ?? script?.GetType().GetField("Code", anyInstance)?.GetValue(script) as string;
        if (string.IsNullOrWhiteSpace(code))
        {
            MyLog.Default.WriteLineAndConsole("MDK2 Extractor: ERROR: GetInGameScript produced no code. The prologue was NOT written.");
            return;
        }

        // The prologue is the run of using directives the generated file opens with; everything after that is the
        // wrapper class and the script's own code.
        var prologue = new List<string>();
        foreach (var rawLine in code.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
                continue;
            if (!line.StartsWith("using ", StringComparison.Ordinal) || !line.EndsWith(";", StringComparison.Ordinal))
                break;
            prologue.Add(line);
        }

        if (prologue.Count == 0)
        {
            MyLog.Default.WriteLineAndConsole("MDK2 Extractor: ERROR: the generated script opens with no using directives. The prologue was NOT written.");
            return;
        }

        MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: Writing pb prologue {prologue.Count} directives {pbPrologue}");
        File.WriteAllText(pbPrologue, string.Join(Environment.NewLine, prologue));
    }

    /// <summary>
    ///     Dumps the using directives the game puts in front of every mod script file, and the text it replaces in it.
    /// </summary>
    /// <remarks>
    ///     The directives are taken from what <c>MyScriptManager.UpdateCompatibility</c> returns for a probe file, and the
    ///     replacements from the dictionary it applies. The probe holds the original text of every replacement, so the
    ///     method's output also shows whether the game edits the file in any way the two files cannot describe. If it
    ///     does, this complains loudly and writes neither file, which Extractor.VerifyOutput then reports.
    /// </remarks>
    void WriteModSourceEdits(string modPrologue, string modReplacements)
    {
        if (string.IsNullOrEmpty(modPrologue) && string.IsNullOrEmpty(modReplacements))
            return;

        MyLog.Default.WriteLineAndConsole("MDK2 Extractor: Retrieving the edits the game makes to mod script files");

        var update = FindUpdateCompatibility();
        var changes = ScriptManager?.GetField("m_compatibilityChanges", AnyStatic)?.GetValue(null) as IEnumerable<KeyValuePair<string, string>>;
        if (update == null || changes == null)
        {
            MyLog.Default.WriteLineAndConsole("MDK2 Extractor: ERROR: MyScriptManager no longer has UpdateCompatibility and m_compatibilityChanges. The mod source edits were NOT written.");
            return;
        }

        var replacements = changes.ToList();
        if (replacements.Any(r => r.Key.Length == 0 || r.Key.IndexOfAny(LineBreaksAndTab) >= 0 || (r.Value ?? "").IndexOfAny(LineBreaksAndTab) >= 0))
        {
            MyLog.Default.WriteLineAndConsole("MDK2 Extractor: ERROR: a replacement is empty or holds a tab or line break. The mod source edits were NOT written.");
            return;
        }

        // The analyzer looks for each original text in the file as written, which misses text a later replacement
        // finds in what an earlier one put there.
        if (replacements.Where((r, index) => replacements.Skip(index + 1).Any(later => (r.Value ?? "").Contains(later.Key))).Any())
        {
            MyLog.Default.WriteLineAndConsole("MDK2 Extractor: ERROR: a replacement produces text a later replacement replaces again. The mod source edits were NOT written.");
            return;
        }

        const string marker = "MDK2_EXTRACTOR_PROBE";
        var probe = marker + "\r\n" + string.Join("\r\n", replacements.Select(r => r.Key));
        var probePath = Path.Combine(Path.GetTempPath(), "mdk2-extractor-probe-" + Guid.NewGuid().ToString("N") + ".cs");
        string edited;
        try
        {
            File.WriteAllText(probePath, probe);
            edited = update.Invoke(null, new object[] { probePath }) as string;
        }
        catch (Exception e)
        {
            MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: ERROR: UpdateCompatibility threw {(e.InnerException ?? e).GetType().Name}. The mod source edits were NOT written.");
            return;
        }
        finally
        {
            try
            {
                File.Delete(probePath);
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: could not delete the probe file {probePath}: {e.GetType().Name}");
            }
        }

        var markerIndex = edited?.IndexOf(marker, StringComparison.Ordinal) ?? -1;
        var expected = replacements.Aggregate(probe, (text, r) => text.Replace(r.Key, r.Value ?? ""));
        if (markerIndex < 0 || edited.Substring(markerIndex) != expected)
        {
            MyLog.Default.WriteLineAndConsole("MDK2 Extractor: ERROR: UpdateCompatibility edits the file in a way its replacements do not explain. The mod source edits were NOT written.");
            return;
        }

        // The analyzer expects exactly a run of namespace imports followed by #line 1.
        var lines = edited.Substring(0, markerIndex).Split(new[] { "\r\n" }, StringSplitOptions.None);
        var directives = lines.Take(lines.Length - 2).ToList();
        if (lines.Length < 2 || lines[lines.Length - 2] != "#line 1" || lines[lines.Length - 1] != ""
            || directives.Any(line => !Regex.IsMatch(line, @"^using [A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*;$")))
        {
            MyLog.Default.WriteLineAndConsole("MDK2 Extractor: ERROR: UpdateCompatibility puts something other than namespace imports and #line 1 in front of the file. The mod source edits were NOT written.");
            return;
        }

        if (!string.IsNullOrEmpty(modPrologue))
        {
            MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: Writing mod prologue {directives.Count} directives {modPrologue}");
            File.WriteAllText(modPrologue, string.Join(Environment.NewLine, directives));
        }

        if (!string.IsNullOrEmpty(modReplacements))
        {
            MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: Writing mod replacements {replacements.Count} {modReplacements}");
            File.WriteAllText(modReplacements, string.Join(Environment.NewLine, replacements.Select(r => string.IsNullOrEmpty(r.Value) ? r.Key : r.Key + "\t" + r.Value)));
        }
    }

    static readonly char[] LineBreaksAndTab = { '\r', '\n', '\t' };

    const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static Type ScriptManager => typeof(MySession).Assembly.GetType("Sandbox.Game.World.MyScriptManager");

    // MyScriptManager.UpdateCompatibility(string path) reads a mod file and returns its text with the game's edits made.
    static MethodInfo FindUpdateCompatibility() => ScriptManager?.GetMethod("UpdateCompatibility", AnyStatic, null, new[] { typeof(string) }, null);

    // The compiler's message text, "path(line,column): Severity: text", as MyScriptCompiler.AnalyzeDiagnostics writes it.
    static readonly Regex CompilerMessage = new(@"^(?<path>.*?)\((?<line>\d+),(?<column>\d+)\): (?<severity>\w+): (?<text>.*)$", RegexOptions.Singleline);

    /// <summary>
    ///     Compiles each subfolder of <paramref name="casesPath" /> as one mod, the way the game compiles a mod, and writes
    ///     whether it compiled, what the compiler said, and the files it compiled against.
    /// </summary>
    /// <remarks>
    ///     Each file goes through <c>MyScriptManager.UpdateCompatibility</c> and the mods are compiled with
    ///     <c>MyVRage.Platform.Scripting.CompileAsync</c> for <see cref="MyApiTarget.Mod" />, as <c>MyScriptManager.Compile</c>
    ///     does. A message's file is written relative to its mod's folder. A mod that cannot be compiled at all is written
    ///     as failed, with the exception as its message. Writes nothing if the game no longer has UpdateCompatibility or
    ///     lists no referenced assemblies; the other outputs are still published, and the missing file fails the game check.
    /// </remarks>
    async Task WriteModCompileAsync(string casesPath, string output)
    {
        if (string.IsNullOrEmpty(casesPath) || string.IsNullOrEmpty(output))
            return;

        MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: Compiling the test mods in {casesPath}");

        var update = FindUpdateCompatibility();
        var locations = ReferencedLocations()?.ToList();
        if (update == null || locations == null || locations.Count == 0)
        {
            MyLog.Default.WriteLineAndConsole("MDK2 Extractor: ERROR: MyScriptManager no longer has UpdateCompatibility, or MyScriptCompiler lists no referenced assemblies. The mod compile check was NOT written.");
            return;
        }

        var root = new XElement("modcompile");
        foreach (var location in locations.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.Ordinal))
            root.Add(new XElement("reference", new XAttribute("path", location)));

        // The server exits only once this returns, and a server killed at the extractor's timeout publishes nothing,
        // so the check gives up in time for the server to exit by itself. The part of a compile that runs before its
        // first await cannot be cut short.
        var serverLimit = _serverDeadline == DateTime.MaxValue ? DateTime.MaxValue : _serverDeadline - ExitMargin;
        Task unfinished = null;
        foreach (var casePath in Directory.GetDirectories(casesPath).OrderBy(p => p, StringComparer.Ordinal))
        {
            var deadline = new DateTime(Math.Min((DateTime.UtcNow + CaseTimeLimit).Ticks, serverLimit.Ticks), DateTimeKind.Utc);
            XElement element;
            // A compile that ran out of time is still running, and two compiles at once share the game's compiler.
            if (unfinished != null && !await FinishesByAsync(unfinished, deadline))
            {
                element = FailedCase(Path.GetFileName(casePath), new TimeoutException("an earlier mod's compile was still running"));
            }
            else
            {
                (element, unfinished) = await CompileCaseAsync(casePath, update, deadline);
            }

            // The game compiles mods on its own thread, and a compile may finish on another.
            await GameThread.SwitchToGameThread();
            root.Add(element);
        }

        MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: Writing the mod compile check {output}");
        new XDocument(root).Save(output);
    }

    // Each test mod compiles in well under a second once the compiler is warm.
    static readonly TimeSpan CaseTimeLimit = TimeSpan.FromMinutes(2);

    // Time left for writing the file and shutting the server down before the extractor kills it.
    static readonly TimeSpan ExitMargin = TimeSpan.FromMinutes(1);

    // Returns the case's element, and the compile if it was started and has not finished.
    static async Task<(XElement Element, Task Unfinished)> CompileCaseAsync(string casePath, MethodInfo update, DateTime deadline)
    {
        var name = Path.GetFileName(casePath);
        Task compile = null;
        try
        {
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException("the compile check ran out of time before this mod");

            var files = Directory.GetFiles(casePath, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).ToList();
            var scripts = files.Select(file => new Script(file, (string)update.Invoke(null, new object[] { file }))).ToList();

            var compiling = MyVRage.Platform.Scripting.CompileAsync(MyApiTarget.Mod, name + ".dll", scripts, out var messages, name);
            compile = compiling;
            if (!await FinishesByAsync(compiling, deadline))
                throw new TimeoutException("the compile did not finish in the time the compile check has");
            var assembly = await compiling;

            var element = new XElement("case", new XAttribute("name", name), new XAttribute("compiled", assembly != null));
            foreach (var message in messages)
                element.Add(DescribeMessage(message, casePath));
            MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: {name} {(assembly != null ? "compiled" : "failed")} with {messages.Count} messages");
            return (element, null);
        }
        catch (Exception e)
        {
            return (FailedCase(name, e is TargetInvocationException { InnerException: not null } ? e.InnerException : e), compile is { IsCompleted: false } ? compile : null);
        }
    }

    static async Task<bool> FinishesByAsync(Task task, DateTime deadline)
    {
        var remaining = deadline - DateTime.UtcNow;
        return task.IsCompleted || remaining > TimeSpan.Zero && await Task.WhenAny(task, Task.Delay(remaining)) == task;
    }

    static XElement FailedCase(string name, Exception error)
    {
        MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: ERROR: compiling {name} threw {error}");
        return new XElement("case", new XAttribute("name", name), new XAttribute("compiled", false),
            new XElement("message", new XAttribute("error", true), new XText(XmlSafe($"Mdk.Extractor could not compile the mod: {error.GetType().Name}: {error.Message}"))));
    }

    // A compiler message can quote characters from a string literal that XML cannot hold, and the file must still save.
    static string XmlSafe(string text)
    {
        var safe = new System.Text.StringBuilder(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            if (XmlConvert.IsXmlChar(text[index]))
                safe.Append(text[index]);
            else if (index + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[index + 1], text[index]))
                safe.Append(text, index++, 2);
        }

        return safe.ToString();
    }

    static XElement DescribeMessage(Message message, string casePath)
    {
        var element = new XElement("message", new XAttribute("error", message.IsError));
        var match = CompilerMessage.Match(message.Text ?? "");
        // A message with an empty path, such as a missing reference, belongs to no file.
        if (match.Success && match.Groups["path"].Length > 0)
        {
            var path = match.Groups["path"].Value;
            var prefix = casePath + Path.DirectorySeparatorChar;
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                path = path.Substring(prefix.Length);
            element.Add(new XAttribute("file", path.Replace('\\', '/')), new XAttribute("line", match.Groups["line"].Value));
        }

        element.Add(new XText(XmlSafe(message.Text ?? "")));
        return element;
    }

    // The files MyScriptCompiler was given through AddReferencedAssemblies, which every script is compiled against.
    static IEnumerable<string> ReferencedLocations()
        => typeof(MyScriptCompiler).GetField("m_assemblyLocations", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.GetValue(MyScriptCompiler.Static) as IEnumerable<string>;

    static string AssemblyNameOf(string location)
    {
        // The analyzer matches assemblies by their own name, which a file name need not equal.
        try
        {
            return AssemblyName.GetAssemblyName(location).Name;
        }
        catch (Exception)
        {
            return Path.GetFileNameWithoutExtension(location);
        }
    }

    /// <summary>
    ///     Dumps the names of the assemblies the game compiles scripts against.
    /// </summary>
    /// <remarks>
    ///     Read from the locations <c>MyScriptCompiler</c> was given through <c>AddReferencedAssemblies</c>. If there are
    ///     none, this complains loudly and writes nothing, which Extractor.VerifyOutput then reports.
    /// </remarks>
    void WriteModReferences(string modReferences)
    {
        if (string.IsNullOrEmpty(modReferences))
            return;

        MyLog.Default.WriteLineAndConsole("MDK2 Extractor: Retrieving the assemblies scripts are compiled against");

        var locations = ReferencedLocations();
        var names = locations?.Select(AssemblyNameOf).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.Ordinal).ToList();
        if (names == null || names.Count == 0)
        {
            MyLog.Default.WriteLineAndConsole("MDK2 Extractor: ERROR: MyScriptCompiler lists no referenced assemblies. The mod references were NOT written.");
            return;
        }

        MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: Writing mod references {names.Count} {modReferences}");
        File.WriteAllText(modReferences, string.Join(Environment.NewLine, names));
    }

    async Task GrabTerminalAsync()
    {
        if (string.IsNullOrEmpty(_terminal))
            return;

        var result = await SpawnBlocksForAnalysisAsync();
        await Task.Delay(TimeSpan.FromSeconds(1));
        await GameThread.SwitchToGameThread();

        GrabTerminalActions(_terminal, result);
    }

    async Task<List<(MyCubeBlockDefinition, IMyTerminalBlock)>> SpawnBlocksForAnalysisAsync()
    {
        try
        {
            var byTypeId = new Dictionary<MyObjectBuilderType, MyCubeBlockDefinition>();
            _subtypesByTypeId.Clear();

            // The definition manager hands definitions back in the order they finished loading, which is not
            // stable between runs. Sampling straight from it meant the subtype chosen for a type id - and so
            // the actions and properties recorded for every block sharing that id - could differ from one
            // extraction to the next with nothing having changed in the game. Ordering the candidates first
            // makes a given game build always produce the same sample, and keeps a re-extraction free of diffs
            // that mean nothing.
            //
            // Large sorts ahead of small so the existing preference is kept, then subtype name ordinally so
            // the choice never depends on culture or load order.
            var candidates = MyDefinitionManager.Static.GetAllDefinitions()
                .OfType<MyCubeBlockDefinition>()
                // Blocks the game hides from the build menu. Debug spheres are the obvious case, but this also
                // keeps the sampled subtype of a mixed type honest: most wheel definitions are hidden, and
                // documenting a block from one of those would describe something nobody can place.
                .Where(cbd => cbd.Public)
                .OrderBy(cbd => cbd.CubeSize == MyCubeSize.Large ? 0 : 1)
                // A definition with no subtype name would otherwise sort to the front and be sampled, which
                // records an empty sampledsubtype and tells a reader nothing. Take a named one when there is
                // one, and fall back to the unnamed definition only when it is all a type id has.
                .ThenBy(cbd => string.IsNullOrEmpty(cbd.Id.SubtypeName) ? 1 : 0)
                .ThenBy(cbd => cbd.Id.SubtypeName ?? string.Empty, StringComparer.Ordinal)
                .ToList();

            foreach (var cbd in candidates)
            {
                // Every subtype sharing a type id, because only one of them is spawned and the actions and
                // properties read off it apply to all of them. Without this a consumer cannot tell which blocks
                // an entry actually covers.
                if (!_subtypesByTypeId.TryGetValue(cbd.Id.TypeId, out var subtypes))
                {
                    subtypes = new List<string>();
                    _subtypesByTypeId[cbd.Id.TypeId] = subtypes;
                }
                if (!string.IsNullOrEmpty(cbd.Id.SubtypeName))
                    subtypes.Add(cbd.Id.SubtypeName);

                // First one wins: the ordering above already put the preferred candidate in front.
                if (!byTypeId.ContainsKey(cbd.Id.TypeId))
                    byTypeId[cbd.Id.TypeId] = cbd;
            }

            var largeDefs = new List<MyCubeBlockDefinition>();
            var smallDefs = new List<MyCubeBlockDefinition>();
            foreach (var def in byTypeId.Values)
            {
                if (def.CubeSize == MyCubeSize.Large)
                    largeDefs.Add(def);
                else
                    smallDefs.Add(def);
            }

            var blocks = new List<(MyCubeBlockDefinition, IMyTerminalBlock)>();
            if (largeDefs.Count > 0)
                blocks.AddRange(await SpawnGridAsync(largeDefs, MyCubeSize.Large, new Vector3D(100000, 0, 0)));
            if (smallDefs.Count > 0)
                blocks.AddRange(await SpawnGridAsync(smallDefs, MyCubeSize.Small, new Vector3D(100000, 0, 1000)));

            return blocks;
        }
        catch (ReflectionTypeLoadException e)
        {
            foreach (var loaderException in e.LoaderExceptions) MyLog.Default.Error(loaderException.ToString());
            throw;
        }
    }

    async Task<List<(MyCubeBlockDefinition, IMyTerminalBlock)>> SpawnGridAsync(
        List<MyCubeBlockDefinition> definitions,
        MyCubeSize gridSize,
        Vector3D spawnPos)
    {
        const int spacing = 16;
        var positioned = new List<(MyCubeBlockDefinition Definition, Vector3I Position)>(definitions.Count);
        for (var i = 0; i < definitions.Count; i++)
            positioned.Add((definitions[i], new Vector3I(i * spacing, 0, 0)));

        await GameThread.SwitchToGameThread();
        var tcs = new TaskCompletionSource<IMyCubeGrid>();
        TempBlockSpawn.Spawn(positioned, gridSize, spawnPos, grid => tcs.SetResult(grid));
        var spawnedGrid = await tcs.Task;

        var results = new List<(MyCubeBlockDefinition, IMyTerminalBlock)>();
        foreach (var (def, pos) in positioned)
        {
            var slim = spawnedGrid.GetCubeBlock(pos);
            if (slim?.FatBlock is IMyTerminalBlock terminal)
                results.Add((def, terminal));
        }
        return results;
    }

    void GrabTerminalActions(string terminalFileName, List<(MyCubeBlockDefinition, IMyTerminalBlock)> blocks)
    {
        try
        {
            MyLog.Default.WriteLineAndConsole("MDK2 Extractor: Extracting terminal actions and properties");

            var blockInfos = new List<BlockInfo>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var (cbd, block) in blocks)
            {
                var typeDefinition = StripObjectBuilderPrefix(cbd.Id.TypeId.ToString());

                // One definition is sampled per type id, so a repeat would mean the game changed under us.
                if (!seen.Add(typeDefinition))
                {
                    MyLog.Default.Info($"Skipping a second definition for {typeDefinition}");
                    continue;
                }

                var actions = new List<ITerminalAction>();
                var properties = new List<ITerminalProperty>();
                block.GetActions(actions);
                block.GetProperties(properties);

                MyLog.Default.Info($"Got {actions.Count} actions and {properties.Count} properties from {cbd.Id}");

                _subtypesByTypeId.TryGetValue(cbd.Id.TypeId, out var subtypes);
                blockInfos.Add(new BlockInfo(
                    typeDefinition,
                    cbd.Id.SubtypeName,
                    subtypes ?? new List<string>(),
                    block.GetType(),
                    FindDeclaredInterface(block.GetType()),
                    FindIngameInterfaces(block.GetType()),
                    actions,
                    properties));
            }

            MyLog.Default.WriteLineAndConsole($"MDK2 Extractor: Writing terminal cache {blockInfos.Count} blocks {terminalFileName}");
            WriteTerminals(blockInfos, terminalFileName);
        }
        catch (ReflectionTypeLoadException e)
        {
            foreach (var loaderException in e.LoaderExceptions) MyLog.Default.Error(loaderException.ToString());
            throw;
        }
    }

    static string StripObjectBuilderPrefix(string name) =>
        name.StartsWith(ObjectBuilderPrefix, StringComparison.Ordinal) ? name.Substring(ObjectBuilderPrefix.Length) : name;

    /// <summary>
    ///     The ingame interface the game itself declares for a block, where it declares one.
    /// </summary>
    /// <remarks>
    ///     Kept for consumers that want the game's own opinion, but it is not load bearing: thirteen block classes
    ///     have no <c>MyTerminalInterfaceAttribute</c> at all, among them the rotor and the missile turret, and the
    ///     attribute is declared with <c>Inherited = false</c> so a base class never supplies one. Blocks are keyed
    ///     by type definition instead, and every interface they implement is listed separately.
    /// </remarks>
    static Type FindDeclaredInterface(Type blockType)
    {
        var attribute = blockType.GetCustomAttribute<MyTerminalInterfaceAttribute>();
        return attribute?.LinkedTypes.FirstOrDefault(t => t.Namespace?.EndsWith(".Ingame") ?? false);
    }

    /// <summary>
    ///     Every ingame interface a block implements, so a consumer can list a block under all of them.
    /// </summary>
    /// <remarks>
    ///     No attempt is made to pick a "primary" interface. A script can fetch a block through any interface it
    ///     implements, marker interfaces such as <c>IMyTextSurfaceProvider</c> included, so all of them are equally
    ///     real and choosing between them would be guesswork.
    /// </remarks>
    static List<Type> FindIngameInterfaces(Type blockType) =>
        blockType.GetInterfaces()
            .Where(i => i.Namespace?.EndsWith(".Ingame") ?? false)
            .OrderBy(i => i.FullName, StringComparer.Ordinal)
            .ToList();

    void WriteTerminals(List<BlockInfo> blocks, string fileName)
    {
        var document = new XDocument(new XElement("terminals"));
        foreach (var blockInfo in blocks)
            // ReSharper disable once PossibleNullReferenceException
            document.Root.Add(blockInfo.ToXElement());

        document.Save(fileName);
    }
}

public class BlockInfo(
    string typeDefinition,
    string subtypeName,
    List<string> subtypes,
    Type blockType,
    Type declaredInterfaceType,
    List<Type> ingameInterfaces,
    List<ITerminalAction> actions,
    List<ITerminalProperty> properties)
{
    /// <summary>
    ///     Whether an interface descends from this is what tells a consumer it can fetch a block through it.
    ///     Recorded here rather than left to be worked out later, because this is the only place the actual
    ///     type hierarchy is available.
    /// </summary>
    static readonly Type TerminalBlockInterface = typeof(Sandbox.ModAPI.Ingame.IMyTerminalBlock);

    /// <summary>
    ///     The block's object builder type without its prefix, and the key a block is listed under.
    /// </summary>
    public string TypeDefinition { get; } = typeDefinition;

    /// <summary>
    ///     Which subtype was sampled. One definition per type definition is spawned and which one wins depends on
    ///     the order the game returns them in, so this records what the numbers below actually came from.
    /// </summary>
    public string SubtypeName { get; } = subtypeName;

    /// <summary>
    ///     Every subtype sharing this type definition. The actions and properties apply to all of them, not only
    ///     to <see cref="SubtypeName" />.
    /// </summary>
    public ReadOnlyCollection<string> Subtypes { get; } = new(subtypes.Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList());

    public Type BlockType { get; } = blockType;

    /// <summary>
    ///     The interface the game declares for this block, if it declares one at all.
    /// </summary>
    public Type DeclaredInterfaceType { get; } = declaredInterfaceType;

    public ReadOnlyCollection<Type> IngameInterfaces { get; } = new(ingameInterfaces);

    public ReadOnlyCollection<ITerminalProperty> Properties { get; } = new(properties);

    public ReadOnlyCollection<ITerminalAction> Actions { get; } = new(actions);

    public XElement ToXElement()
    {
        var root = new XElement("block",
            new XAttribute("typedefinition", TypeDefinition ?? ""),
            new XAttribute("sampledsubtype", SubtypeName ?? ""),
            new XAttribute("class", BlockType.FullName ?? ""),
            new XAttribute("type", DeclaredInterfaceType?.FullName ?? ""));

        foreach (var subtype in Subtypes)
            root.Add(new XElement("subtype", new XAttribute("name", subtype)));
        foreach (var ingameInterface in IngameInterfaces)
            root.Add(new XElement("interface",
                new XAttribute("name", ingameInterface.FullName ?? ""),
                new XAttribute("terminal", TerminalBlockInterface.IsAssignableFrom(ingameInterface) ? "true" : "false")));
        foreach (var action in Actions)
            root.Add(new XElement("action", new XAttribute("name", action.Id), new XAttribute("text", action.Name)));
        foreach (var property in Properties)
            root.Add(new XElement("property", new XAttribute("name", property.Id), new XAttribute("type", property.TypeName)));
        return root;
    }
}
