using System.Collections.Generic;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Buildings;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Core.Yield
{
    public static class FishProductionCalculator
    {
        /// <summary>
        /// Official production for one player on the given rolls (settlement 1 token, city 2).
        /// Tokens are added to that player's hand. Returns the number of fish tokens received
        /// (the boot does not count). Used by tests and by <see cref="ProduceAll"/>.
        /// </summary>
        public static int CalculateForPlayer(GameState state, PlayerId player, IReadOnlyList<int> diceRolls)
        {
            if (!FishermenRules.IsEnabled(state) || diceRolls == null || diceRolls.Count == 0)
                return 0;

            FishTokenBag.EnsureInitialized(state, state.FishermenRunSeed);
            int before = state.FishTokenCount(player);
            foreach (int roll in diceRolls)
                DrainRoll(state, roll, only: player, first: player);
            return state.FishTokenCount(player) - before;
        }

        /// <summary>
        /// Produce for both players, one token at a time, starting with the human (the day's actor),
        /// then apply Sea Folk's +1-fish bonus as an extra 1-token when they caught anything.
        /// </summary>
        public static void ProduceAll(GameState state, IReadOnlyList<int> diceRolls)
        {
            if (!FishermenRules.IsEnabled(state) || diceRolls == null || diceRolls.Count == 0)
                return;

            FishTokenBag.EnsureInitialized(state, state.FishermenRunSeed);
            int humanBefore = state.FishTokenCount(PlayerId.Human);
            int aiBefore = state.FishTokenCount(PlayerId.Ai);
            foreach (int roll in diceRolls)
                DrainRoll(state, roll, only: null, first: PlayerId.Human);

            TryCatchBonus(state, PlayerId.Human, state.FishTokenCount(PlayerId.Human) - humanBefore);
            TryCatchBonus(state, PlayerId.Ai, state.FishTokenCount(PlayerId.Ai) - aiBefore);
        }

        private static void TryCatchBonus(GameState state, PlayerId player, int caughtTokens)
        {
            if (CivilizationRules.FishCatchBonus(state, player, caughtTokens) <= 0)
                return;
            if (state.FishTokenCount(player) >= FishermenTokens.MaxHeld)
                return;
            var hand = state.FishTokensFor(player);
            hand.Add(1);
        }

        private static void DrainRoll(GameState state, int roll, PlayerId? only, PlayerId first)
        {
            var owed = new Dictionary<PlayerId, int>();
            AddOwed(owed, state, roll);
            var order = first == PlayerId.Human
                ? new[] { PlayerId.Human, PlayerId.Ai }
                : new[] { PlayerId.Ai, PlayerId.Human };
            foreach (var player in order)
            {
                if (only.HasValue && player != only.Value)
                    continue;
                if (!owed.TryGetValue(player, out int n))
                    continue;
                for (int i = 0; i < n; i++)
                {
                    int before = state.FishTokenCount(player);
                    FishTokenBag.TryGiveToken(state, player, state.FishermenRunSeed, allowReplace: true);
                    // Already at 7 when this token was owed: optional replace (or decline) then stop.
                    if (before >= FishermenTokens.MaxHeld)
                        break;
                }
            }
        }

        private static void AddOwed(Dictionary<PlayerId, int> owed, GameState state, int roll)
        {
            var board = state.Board;
            if (board.LakeHex.HasValue
                && System.Array.IndexOf(FishermenTokens.LakeNumbers, roll) >= 0
                && board.RobberTile != board.LakeHex)
            {
                CountBuildings(owed, board, LakeCorners(board));
            }

            foreach (var seaKvp in board.SeaFishGrounds)
            {
                var tile = seaKvp.Value;
                if (!tile.IsFishTile || !tile.NumberToken.HasValue || tile.NumberToken.Value != roll)
                    continue;
                if (!SeaFrameSlotLayout.TryGetFishShoalPlacement(board, seaKvp.Key, 1f, out var placement))
                    continue;
                CountBuildings(owed, board, new[]
                {
                    VertexGraph.Canonicalize(placement.BorderVertexInland),
                    VertexGraph.Canonicalize(placement.BorderVertexLeft),
                    VertexGraph.Canonicalize(placement.BorderVertexRight)
                });
            }
        }

        private static void CountBuildings(Dictionary<PlayerId, int> owed, BoardState board, IEnumerable<Vertex> corners)
        {
            var seen = new HashSet<Vertex>();
            foreach (var raw in corners)
            {
                var v = VertexGraph.Canonicalize(raw);
                if (!seen.Add(v))
                    continue;
                if (!board.VertexBuildings.TryGetValue(v, out var building))
                    continue;
                if (building.Item1 == BuildingType.None)
                    continue;
                int tokens = building.Item1 == BuildingType.City ? 2 : 1;
                owed.TryGetValue(building.Item2, out int cur);
                owed[building.Item2] = cur + tokens;
            }
        }

        public static Vertex[] LakeCorners(BoardState board)
        {
            if (board == null || !board.LakeHex.HasValue)
                return System.Array.Empty<Vertex>();
            var lake = board.LakeHex.Value;
            var list = new List<Vertex>(6);
            for (int c = 0; c < 6; c++)
            {
                var v = VertexGraph.Canonicalize(new Vertex(lake, c));
                if (!list.Contains(v))
                    list.Add(v);
            }

            return list.ToArray();
        }

        public static bool VertexTouchesFish(BoardState board, Vertex v)
        {
            v = VertexGraph.Canonicalize(v);
            if (System.Array.IndexOf(LakeCorners(board), v) >= 0)
                return true;
            foreach (var g in board.SeaFishGrounds.Keys)
            {
                if (!SeaFrameSlotLayout.TryGetFishShoalPlacement(board, g, 1f, out var p))
                    continue;
                if (VertexGraph.Canonicalize(p.BorderVertexInland) == v
                    || VertexGraph.Canonicalize(p.BorderVertexLeft) == v
                    || VertexGraph.Canonicalize(p.BorderVertexRight) == v)
                    return true;
            }

            return false;
        }
    }
}
