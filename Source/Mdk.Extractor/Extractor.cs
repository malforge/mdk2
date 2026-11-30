// Mdk.Extractor
//
// Copyright 2023-2026 The MDK² Authors

using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace Mdk.Extractor;

/// <summary>
///     Drives a headless Space Engineers dedicated server through one extraction run.
/// </summary>
/// <remarks>
///     The dedicated server creates its world from the configuration file alone, so there is no user interface to
///     drive: write an instance configuration that names a premade world and lists this assembly as a plugin, start
///     the server, and wait for <see cref="ExtractorPlugin" /> to write the files and shut the server down.
///     The plugin runs inside the server process rather than this one, so the output paths are handed over through
///     environment variables the child process inherits.
/// </remarks>
public class Extractor
{
    public const string ModWhitelistVariable = "MDK_EXTRACT_MOD_WHITELIST";
    public const string PbWhitelistVariable = "MDK_EXTRACT_PB_WHITELIST";
    public const string PbPrologueVariable = "MDK_EXTRACT_PB_PROLOGUE";
    public const string ModPrologueVariable = "MDK_EXTRACT_MOD_PROLOGUE";
    public const string ModReplacementsVariable = "MDK_EXTRACT_MOD_REPLACEMENTS";
    public const string ModReferencesVariable = "MDK_EXTRACT_MOD_REFERENCES";
    public const string TerminalVariable = "MDK_EXTRACT_TERMINAL";
    public const string ModCompileCasesVariable = "MDK_EXTRACT_MOD_COMPILE_CASES";
    public const string ModCompileVariable = "MDK_EXTRACT_MOD_COMPILE";
    public const string DeadlineVariable = "MDK_EXTRACT_DEADLINE";

    const string PremadeWorld = "Empty World";
    const string ServerPort = "27019";
    const string SteamPort = "26019";

    public Extractor(string modWhitelist, string pbWhitelist, string pbPrologue, string modPrologue, string modReplacements, string modReferences, string terminal,
        string modCompileCases, string modCompile, string seBinPath, string instancePath, TimeSpan timeout)
    {
        ModWhitelist = modWhitelist;
        PbWhitelist = pbWhitelist;
        PbPrologue = pbPrologue;
        ModPrologue = modPrologue;
        ModReplacements = modReplacements;
        ModReferences = modReferences;
        Terminal = terminal;
        ModCompileCases = modCompileCases;
        ModCompile = modCompile;
        SeBinPath = seBinPath;
        InstancePath = instancePath;
        Timeout = timeout;
    }

    public string ModWhitelist { get; }
    public string PbWhitelist { get; }
    public string PbPrologue { get; }
    public string ModPrologue { get; }
    public string ModReplacements { get; }
    public string ModReferences { get; }
    public string Terminal { get; }

    /// <summary>
    ///     The folder of test mods to compile the way the game does, one mod per subfolder, or null for none.
    /// </summary>
    public string ModCompileCases { get; }

    /// <summary>
    ///     The file the game's compiler output for <see cref="ModCompileCases" /> goes to, or null for none.
    /// </summary>
    public string ModCompile { get; }

    public string SeBinPath { get; }
    public string InstancePath { get; }
    public TimeSpan Timeout { get; }

    public void Run()
    {
        var executable = Path.Combine(SeBinPath, "SpaceEngineersDedicated.exe");
        if (!File.Exists(executable))
            throw new TerminalException($"Cannot find the dedicated server executable at \"{executable}\"");

        var premade = Path.GetFullPath(Path.Combine(SeBinPath, "..", "Content", "CustomWorlds", PremadeWorld));
        if (!Directory.Exists(premade))
            throw new TerminalException($"Cannot find the premade world the extractor starts from: \"{premade}\"");

        PrepareInstance();
        ClearStaging();
        DeleteModCompile();
        WriteConfiguration(premade);

        Console.WriteLine($@"Starting the dedicated server from {SeBinPath}");
        var exitCode = RunServer(executable);

        // The server exits on its own once the plugin is done, so a non-zero code is worth reporting, but the
        // files are the real verdict: the server also logs and exits when it cannot create a world at all.
        if (exitCode != 0)
            Console.WriteLine($@"The dedicated server exited with code {exitCode}");

        VerifyOutput();
        PublishOutput();
    }

    string[] OutputFiles => new[] { ModWhitelist, PbWhitelist, PbPrologue, ModPrologue, ModReplacements, ModReferences, Terminal, ModCompile };

    // The server writes into the instance folder, and the files are copied to their outputs only once all of them
    // exist, so a failed server run leaves the existing outputs as they were.
    string StagingPath => Path.Combine(InstancePath, "Output");

    string Staged(string output)
    {
        if (string.IsNullOrEmpty(output))
            return "";
        return Path.Combine(StagingPath, Array.IndexOf(OutputFiles, output) + "-" + Path.GetFileName(output));
    }

    void ClearStaging()
    {
        // A staged file left from an earlier run would pass for this run's output, so the run stops if one stays.
        try
        {
            if (Directory.Exists(StagingPath))
                Directory.Delete(StagingPath, true);
            Directory.CreateDirectory(StagingPath);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            throw new TerminalException($"Cannot clear the staging folder \"{StagingPath}\": {e.Message}");
        }
    }

    void DeleteModCompile()
    {
        // The game check reads this file, so one from an earlier run must not survive a run that fails or writes none.
        if (string.IsNullOrEmpty(ModCompile) || !File.Exists(ModCompile))
            return;
        try
        {
            File.Delete(ModCompile);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            throw new TerminalException($"Cannot delete the earlier mod compile check \"{ModCompile}\": {e.Message}");
        }
    }

    void PublishOutput()
    {
        foreach (var file in OutputFiles)
        {
            if (string.IsNullOrEmpty(file))
                continue;

            // The compile check does not hold back the data. Run deleted any older result, so none passes for this run's.
            if (file == ModCompile && !File.Exists(Staged(file)))
            {
                Console.WriteLine($@"The dedicated server did not write the mod compile check {file}");
                continue;
            }

            File.Copy(Staged(file), file, true);
        }
    }

    void PrepareInstance()
    {
        var directory = new DirectoryInfo(InstancePath);
        if (directory.Exists)
        {
            // The server resumes the previous session if one is left lying around, which would extract from a
            // stale world rather than a freshly created one.
            Cleanup(directory);
        }
        else
            directory.Create();
    }

    void WriteConfiguration(string premadeWorldPath)
    {
        // The plugin has to be loaded from a path the server can see. This assembly is both the driver and the
        // plugin, so it points at itself.
        var pluginPath = new Uri(typeof(Extractor).Assembly.Location).LocalPath;

        // Everything that could spawn something into the world is turned off: the terminal pass spawns its own
        // grids and anything else the world generates is wasted loading time at best.
        var configuration = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<MyConfigDedicated xmlns:xsi=""http://www.w3.org/2001/XMLSchema-instance"" xmlns:xsd=""http://www.w3.org/2001/XMLSchema"">
  <SessionSettings>
    <GameMode>Creative</GameMode>
    <OnlineMode>PRIVATE</OnlineMode>
    <MaxPlayers>4</MaxPlayers>
    <MaxFloatingObjects>0</MaxFloatingObjects>
    <AutoSaveInMinutes>0</AutoSaveInMinutes>
    <EnableSaving>true</EnableSaving>
    <EnableIngameScripts>true</EnableIngameScripts>
    <ProceduralDensity>0</ProceduralDensity>
    <CargoShipsEnabled>false</CargoShipsEnabled>
    <EnableEncounters>false</EnableEncounters>
    <EnableRespawnShips>false</EnableRespawnShips>
    <EnableDrones>false</EnableDrones>
    <MaxDrones>0</MaxDrones>
    <EnableWolfs>false</EnableWolfs>
    <EnableSpiders>false</EnableSpiders>
    <EnableContainerDrops>false</EnableContainerDrops>
    <EnableSunRotation>false</EnableSunRotation>
    <EnableVoxelDestruction>false</EnableVoxelDestruction>
    <FloraDensityMultiplier>0</FloraDensityMultiplier>
  </SessionSettings>
  <LoadWorld />
  <PremadeCheckpointPath>{SecurityElementEscape(premadeWorldPath)}</PremadeCheckpointPath>
  <WorldName>MdkExtract</WorldName>
  <ServerName>MdkExtract</ServerName>
  <IgnoreLastSession>true</IgnoreLastSession>
  <AsteroidAmount>0</AsteroidAmount>
  <PauseGameWhenEmpty>false</PauseGameWhenEmpty>
  <AutoRestartEnabled>false</AutoRestartEnabled>
  <AutoUpdateEnabled>false</AutoUpdateEnabled>
  <RemoteApiEnabled>false</RemoteApiEnabled>
  <IP>0.0.0.0</IP>
  <ServerPort>{ServerPort}</ServerPort>
  <SteamPort>{SteamPort}</SteamPort>
  <Plugins>
    <string>{SecurityElementEscape(pluginPath)}</string>
  </Plugins>
</MyConfigDedicated>
";

        File.WriteAllText(Path.Combine(InstancePath, "SpaceEngineers-Dedicated.cfg"), configuration);
    }

    int RunServer(string executable)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            // -console keeps the server headless; without it the server opens its configuration window when the
            // session is interactive.
            Arguments = $"-console -path \"{InstancePath}\" -ignorelastsession",
            WorkingDirectory = SeBinPath,
            UseShellExecute = false,

            // All three streams have to be redirected. The server finishes with a "press any key to close this
            // window" prompt which it only skips when its input is redirected, so inheriting a real console leaves
            // it sitting there forever after the extraction is already done.
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        startInfo.EnvironmentVariables[ModWhitelistVariable] = Staged(ModWhitelist);
        startInfo.EnvironmentVariables[PbWhitelistVariable] = Staged(PbWhitelist);
        startInfo.EnvironmentVariables[PbPrologueVariable] = Staged(PbPrologue);
        startInfo.EnvironmentVariables[ModPrologueVariable] = Staged(ModPrologue);
        startInfo.EnvironmentVariables[ModReplacementsVariable] = Staged(ModReplacements);
        startInfo.EnvironmentVariables[ModReferencesVariable] = Staged(ModReferences);
        startInfo.EnvironmentVariables[TerminalVariable] = Staged(Terminal);
        startInfo.EnvironmentVariables[ModCompileCasesVariable] = ModCompileCases ?? "";
        startInfo.EnvironmentVariables[ModCompileVariable] = Staged(ModCompile);
        // When the server is killed below, as UTC ticks, so the plugin can stop optional work in time to exit by itself.
        startInfo.EnvironmentVariables[DeadlineVariable] = (DateTime.UtcNow + Timeout).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);

        using (var process = Process.Start(startInfo))
        {
            if (process == null)
                throw new TerminalException("Could not start the dedicated server");

            // Relayed rather than swallowed: when a run fails, the server's own log is the only thing that says why.
            process.OutputDataReceived += (_, e) => { if (e.Data != null) Console.WriteLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data != null) Console.Error.WriteLine(e.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            process.StandardInput.Close();

            if (process.WaitForExit((int)Timeout.TotalMilliseconds))
            {
                // Lets the redirected streams drain before the caller reports anything.
                process.WaitForExit();
                return process.ExitCode;
            }

            Console.WriteLine($@"The dedicated server did not finish within {Timeout}, terminating it");
            try
            {
                process.Kill();
                process.WaitForExit(30000);
            }
            catch (Exception e)
            {
                Console.WriteLine($@"Could not terminate the dedicated server: {e.Message}");
            }

            throw new TerminalException($"The dedicated server did not complete the extraction within {Timeout}");
        }
    }

    void VerifyOutput()
    {
        var missing = new System.Collections.Generic.List<string>();
        foreach (var file in OutputFiles)
        {
            if (string.IsNullOrEmpty(file) || file == ModCompile)
                continue;
            if (!File.Exists(Staged(file)))
                missing.Add(file);
        }

        if (missing.Count > 0)
            throw new TerminalException($"The dedicated server finished without writing: {string.Join(", ", missing)}");
    }

    static string SecurityElementEscape(string value) => System.Security.SecurityElement.Escape(value) ?? "";

    void Cleanup(DirectoryInfo directory)
    {
        foreach (var subdirectory in directory.GetDirectories())
        {
            Cleanup(subdirectory);
            try
            {
                subdirectory.Delete();
            }
            catch (Exception)
            {
                Console.WriteLine($@"Unable to clean up {subdirectory.FullName}");
            }
        }

        foreach (var file in directory.GetFiles())
        {
            try
            {
                file.Delete();
            }
            catch (Exception)
            {
                Console.WriteLine($@"Unable to clean up {file.FullName}");
            }
        }
    }
}
