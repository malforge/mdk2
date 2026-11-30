using Relation = VRage.Game.MyRelationsBetweenPlayerAndBlock;

namespace Mod
{
    using Mod.Tools;

    public class Probe
    {
        public string Describe(Relation relation)
        {
            string text = relation.IsFriendly();
            return text;
        }
    }
}
