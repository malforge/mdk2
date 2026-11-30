using Mod.Tools;
using Relation = VRage.Game.MyRelationsBetweenPlayerAndBlock;

namespace Mod
{
    public class Probe
    {
        public string Describe(Relation relation)
        {
            string text = relation.IsFriendly();
            return text;
        }
    }
}
