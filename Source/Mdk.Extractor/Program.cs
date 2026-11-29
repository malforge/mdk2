using System;
using System.IO;
#pragma warning disable CS0028

namespace Mdk.Extractor;

public partial class Program
{
    [Verb, Default]
    public static void Main([Switch] string modWhitelist = null, [Switch] string pbWhitelist = null, [Switch] string pbPrologue = null,
        [Switch] string modPrologue = null, [Switch] string modReplacements = null, [Switch] string modReferences = null, [Switch] string terminal = null,
        [Switch] string sePath = null, [Switch] string instance = null, [Switch] string timeout = null)
    {
        modWhitelist ??= "modwhitelist.dat";
        pbWhitelist ??= "pbwhitelist.dat";
        pbPrologue ??= "pbprologue.dat";
        modPrologue ??= "modprologue.dat";
        modReplacements ??= "modreplacements.dat";
        modReferences ??= "modreferences.dat";
        terminal ??= "terminal.dat";

        modWhitelist = Path.GetFullPath(modWhitelist);
        pbWhitelist = Path.GetFullPath(pbWhitelist);
        pbPrologue = Path.GetFullPath(pbPrologue);
        modPrologue = Path.GetFullPath(modPrologue);
        modReplacements = Path.GetFullPath(modReplacements);
        modReferences = Path.GetFullPath(modReferences);
        terminal = Path.GetFullPath(terminal);

        var se = new SpaceEngineers();
        sePath ??= se.GetDedicatedServerPath();

        if (string.IsNullOrEmpty(sePath) || !Directory.Exists(sePath))
            throw new TerminalException($"Cannot find the Space Engineers dedicated server. Pass -sePath <DedicatedServer64 folder>, or set the {SpaceEngineers.BinPathVariable} environment variable. Looked for: \"{sePath}\"");

        sePath = Path.GetFullPath(sePath);

        // Kept outside the output folder: the server treats this as its own data directory and fills it with
        // saves, caches and logs that have nothing to do with what we are extracting.
        instance ??= Path.Combine(Path.GetTempPath(), "MdkExtractorInstance");
        instance = Path.GetFullPath(instance);

        var timeoutSpan = TimeSpan.FromMinutes(10);
        if (!string.IsNullOrEmpty(timeout))
        {
            if (!int.TryParse(timeout, out var seconds) || seconds <= 0)
                throw new TerminalException($"\"{timeout}\" is not a valid timeout in seconds");
            timeoutSpan = TimeSpan.FromSeconds(seconds);
        }

        var program = new Extractor(modWhitelist, pbWhitelist, pbPrologue, modPrologue, modReplacements, modReferences, terminal, sePath, instance, timeoutSpan);
        program.Run();

        Console.WriteLine(@"Extraction complete:");
        Console.WriteLine($@"  {modWhitelist}");
        Console.WriteLine($@"  {pbWhitelist}");
        Console.WriteLine($@"  {pbPrologue}");
        Console.WriteLine($@"  {modPrologue}");
        Console.WriteLine($@"  {modReplacements}");
        Console.WriteLine($@"  {modReferences}");
        Console.WriteLine($@"  {terminal}");
    }
}
