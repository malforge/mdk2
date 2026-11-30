// Game: compiles
namespace Mod
{
    using Sandbox.ModAPI.Ingame;

    public class Probe
    {
        public IMyTerminalBlock Block;

        public string Describe(IMyTerminalBlock block) => block.CustomName;
    }
}
