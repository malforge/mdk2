// Game: compiles
using VRage.Game;

namespace Mod.Tools
{
    public static class Relations
    {
        public static string IsFriendly(this MyRelationsBetweenPlayerAndBlock relation) => relation.ToString();
    }
}
