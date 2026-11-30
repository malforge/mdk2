// Game: fails
using Sandbox.ModAPI.Ingame;

namespace Mod
{
    public class Probe
    {
        public IMyTerminalBlock Block;

        public string Describe(IMyTerminalBlock block) => block.CustomName;
    }
}
