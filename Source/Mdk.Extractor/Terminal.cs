// Mdk.Extractor
// 
// Copyright 2023-2026 The MDK² Authors

using System;
using System.Collections.Generic;

// ReSharper disable ConditionIsAlwaysTrueOrFalse
// ReSharper disable UnusedType.Global
// ReSharper disable InvertIf
// ReSharper disable InvocationIsSkipped
// ReSharper disable PartialMethodWithSinglePart
// ReSharper disable HeuristicUnreachableCode

namespace Mdk.Extractor;

/// <summary>
///     An error happened during the execution of a terminal application.
/// </summary>
public class TerminalException : Exception
{
    /// <summary>
    ///     Creates a new <see cref="TerminalException" /> with the given error message.
    /// </summary>
    /// <param name="message"></param>
    public TerminalException(string message) : base(message)
    { }

    /// <summary>
    ///     Creates a new <see cref="TerminalException" /> with the given error message, passing on an originating exception
    ///     that caused the throwing of this one.
    /// </summary>
    /// <param name="message"></param>
    /// <param name="inner"></param>
    public TerminalException(string message, Exception inner) : base(message, inner)
    { }

    /// <summary>
    ///     A predefined exception happening when the application requires the specification of a verb, but did not receive
    ///     one.
    /// </summary>
    public class MissingVerb : TerminalException
    {
        /// <summary>
        ///     Creates a new <see cref="TerminalException.MissingVerb" /> exception.
        /// </summary>
        public MissingVerb() : base("No verb was given")
        { }
    }

    /// <summary>
    ///     A predefined exception happening when the application receives a verb it does not understand.
    /// </summary>
    public class UnknownVerb : TerminalException
    {
        /// <summary>
        ///     Creates a new <see cref="TerminalException.UnknownVerb" /> exception.
        /// </summary>
        /// <param name="verbName"></param>
        public UnknownVerb(string verbName) : base($"The verb '{verbName}' was not recognized")
        {
            VerbName = verbName;
        }

        /// <summary>
        ///     The name of the verb that was not understood.
        /// </summary>
        public string VerbName { get; }
    }

    /// <summary>
    ///     A predefined exception happening when the application finds a switch it cannot resolve.
    /// </summary>
    public class UnknownSwitch : TerminalException
    {
        /// <summary>
        ///     Creates a new <see cref="TerminalException.UnknownSwitch" /> exception.
        /// </summary>
        /// <param name="switchName"></param>
        public UnknownSwitch(string switchName) : base($"The switch '{switchName}' was not recognized")
        {
            SwitchName = switchName;
        }

        /// <summary>
        ///     The name of the switch that was not understood.
        /// </summary>
        public string SwitchName { get; }
    }

    /// <summary>
    ///     A predefined exception happening when a provided switch requires a valid value, but did not receive one.
    /// </summary>
    public class MissingSwitchValue : TerminalException
    {
        /// <summary>
        ///     Creates a new <see cref="TerminalException.MissingSwitchValue" /> exception.
        /// </summary>
        /// <param name="switchName"></param>
        public MissingSwitchValue(string switchName) : base($"The switch '{switchName}' is missing its value")
        {
            SwitchName = switchName;
        }

        /// <summary>
        ///     The name of the switch that did not receive a value.
        /// </summary>
        public string SwitchName { get; }
    }

    /// <summary>
    ///     A predefined exception happening when the value of a provided switch did not match the expected values or value
    ///     types.
    /// </summary>
    public class BadSwitchValue : TerminalException
    {
        /// <summary>
        ///     Creates a new <see cref="TerminalException.BadSwitchValue" /> exception.
        /// </summary>
        /// <param name="switchName"></param>
        /// <param name="switchValue"></param>
        public BadSwitchValue(string switchName, string switchValue) : base($"The switch '{switchName}' has a bad value '{switchValue}'")
        {
            SwitchName = switchName;
            SwitchValue = switchValue;
        }

        /// <summary>
        ///     The name of the switch that received a bad value.
        /// </summary>
        public string SwitchName { get; }

        public string SwitchValue { get; }
    }
}

/// <summary>
///     Mark static methods in your <see cref="Program" /> class to create verbs.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public class VerbAttribute : Attribute
{
    /// <summary>
    ///     Creates a new <see cref="VerbAttribute" />.
    /// </summary>
    /// <param name="name">Use this name instead of the method name</param>
    public VerbAttribute(string name = null)
    {
        Name = name;
    }

    /// <summary>
    ///     If <c>null</c>, use the method name as the verb. Otherwise use the value of this property.
    /// </summary>
    public string Name { get; }
}

/// <summary>
///     Mark a verb method as being default - meaning, it will be called if no verb is given. There must only be one
///     default verb method.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public class DefaultAttribute : Attribute
{ }

/// <summary>
///     Mark a parameter in your verb method as being a console switch.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
public class SwitchAttribute : Attribute
{
    /// <summary>
    ///     Creates a new <see cref="SwitchAttribute" />.
    /// </summary>
    /// <param name="name">Use this name instead of the parameter name</param>
    public SwitchAttribute(string name = null)
    {
        Name = name;
    }

    /// <summary>
    ///     If <c>null</c>, use the parameter name as the switch name. Otherwise use the value of this property.
    /// </summary>
    public string Name { get; }
}

partial class Program
{
    /// <summary>
    ///     This is the primary entry point of the terminal application. It will analyze the provided arguments and route
    ///     the actions accordingly.
    /// </summary>
    /// <param name="args"></param>
    /// <returns>0, or an error code</returns>
    public static int Main(string[] args)
    {
        try
        {
            var switches = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var valueSwitches = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "-modwhitelist",
                "-pbwhitelist",
                "-pbprologue",
                "-modprologue",
                "-modreplacements",
                "-modreferences",
                "-terminal",
                "-modcompilecases",
                "-modcompile",
                "-sepath",
                "-instance",
                "-timeout"
            };
            // var simpleSwitches = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            // {
            //     "-pb",
            //     "-mods"
            // };
            var parameters = new Queue<string>();
            for (int index = 0, n = args.Length; index < n; index++)
            {
                var arg = args[index];
                if (valueSwitches.Contains(arg))
                {
                    index++;
                    if (index >= n)
                        throw new TerminalException.MissingSwitchValue(arg);
                    var value = args[index];
                    switches[arg] = value;
                    continue;
                }

                // if (simpleSwitches.Contains(arg))
                // {
                //     index++;
                //     if (index >= 0)
                //         throw new TerminalException.MissingSwitchValue(arg);
                //     switches[arg] = "true";
                //     continue;
                // }

                if (arg.StartsWith("-"))
                    throw new TerminalException.UnknownSwitch(arg);
                
                parameters.Enqueue(arg);
            }

            var verb = parameters.Count > 0 ? parameters.Dequeue() : "help";
            switches.TryGetValue("-modwhitelist", out var modWhitelist);
            switches.TryGetValue("-pbwhitelist", out var pbWhitelist);
            switches.TryGetValue("-pbprologue", out var pbPrologue);
            switches.TryGetValue("-modprologue", out var modPrologue);
            switches.TryGetValue("-modreplacements", out var modReplacements);
            switches.TryGetValue("-modreferences", out var modReferences);
            switches.TryGetValue("-terminal", out var terminal);
            switches.TryGetValue("-modcompilecases", out var modCompileCases);
            switches.TryGetValue("-modcompile", out var modCompile);
            switches.TryGetValue("-sepath", out var sepath);
            switches.TryGetValue("-instance", out var instance);
            switches.TryGetValue("-timeout", out var timeout);

            // Named arguments on purpose: every parameter here is optional, so a positional call silently shifts its
            // arguments along whenever a new one is added rather than failing to compile.
            Main(modWhitelist: modWhitelist, pbWhitelist: pbWhitelist, pbPrologue: pbPrologue, modPrologue: modPrologue, modReplacements: modReplacements, modReferences: modReferences, terminal: terminal, modCompileCases: modCompileCases, modCompile: modCompile, sePath: sepath, instance: instance, timeout: timeout);
            return 0;
            //
            // if (string.Equals(verb, "help", StringComparison.OrdinalIgnoreCase))
            // {
            //     var what = parameters.Count > 0 ? parameters.Dequeue() : null;
            //     Help(what);
            //     return 0;
            // }
            //
            // throw new TerminalException.UnknownVerb(verb);
        }
        catch (TerminalException e)
        {
            return Error(e);
        }
    }

    public static int Error(Exception e)
    {
        Console.WriteLine(e.Message);
        Console.WriteLine(@"----------");
        Help();
        return -1;
    }

    public static void Help(string verb = null)
    {
        Console.WriteLine(@"Usage:");
        Console.WriteLine(@"mdkx [-modwhitelist file] [-pbwhitelist file] [-pbprologue file] [-modprologue file]");
        Console.WriteLine(@"     [-modreplacements file] [-modreferences file] [-terminal file]");
        Console.WriteLine(@"     [-modcompilecases folder -modcompile file]");
        Console.WriteLine(@"     [-sepath dedicatedserver64] [-instance folder] [-timeout seconds]");
        Console.WriteLine();
        Console.WriteLine(@"Runs a headless Space Engineers dedicated server and writes out the data MDK ships");
        Console.WriteLine(@"with. Any output left unspecified goes to its default file name in the working");
        Console.WriteLine(@"directory.");
        Console.WriteLine();
        Console.WriteLine(@"-sepath   A DedicatedServer64 folder. Defaults to the MDK_SE_DEDICATED_BIN");
        Console.WriteLine(@"          environment variable, then to a Steam-installed dedicated server.");
        Console.WriteLine(@"-instance Where the server keeps its world and logs. Defaults to a temp folder,");
        Console.WriteLine(@"          and is wiped before every run.");
        Console.WriteLine(@"-timeout  How long to wait for the server, in seconds. Defaults to 600.");
        Console.WriteLine(@"-modcompilecases  A folder of test mods, one per subfolder, which the server");
        Console.WriteLine(@"          compiles the way it compiles a mod. What the compiler says is written");
        Console.WriteLine(@"          to the -modcompile file. Runs only when both are given.");
    }
}