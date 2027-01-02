using CatanRoguelike.Core.Hex;

namespace CatanRoguelike.Core.Match
{
    /// <summary>Robber tile shading. The occupied tile stays dark for everyone; hover dark is local to the mover.</summary>
    public static class RobberTileShade
    {
        public static bool Dark(MatchController match, HexCoord hex, HexCoord? hover, bool localMover)
        {
            if (match.State.Board.RobberTile == hex)
                return true;
            return localMover
                   && match.State.Phase == MatchPhase.MoveRobber
                   && hover.HasValue
                   && hover.Value.Equals(hex)
                   && match.CanPlaceRobber(hex);
        }
    }
}
