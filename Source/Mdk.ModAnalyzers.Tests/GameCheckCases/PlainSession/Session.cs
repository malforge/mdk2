// Game: compiles
using Sandbox.ModAPI;
using VRage.Game.Components;

namespace Mod
{
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class Session : MySessionComponentBase
    {
        public override void LoadData()
        {
            MyAPIGateway.Utilities.ShowMessage("Mod", "Loaded");
        }
    }
}
