using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Yield;

namespace CatanRoguelike.Core.Civilizations
{
    /// <summary>
    /// v152: one small civilization ability per leader (human player only; the AI has no civilization).
    /// Legacy runs that picked one of the four archetypes use the matching small ability.
    /// </summary>
    public static class CivilizationRules
    {
        public const int MerchantBankRate = 3;

        public static CivilizationId Effective(GameState state)
        {
            if (state == null) return CivilizationId.None;
            return state.Civilization != CivilizationId.None ? state.Civilization : LeaderAbilities.ForLegacy(state.Leader);
        }

        public static bool Is(GameState state, PlayerId player, CivilizationId id) =>
            state != null && player == PlayerId.Human && state.Civilization == id;

        private static bool Has(GameState state, PlayerId player, CivilizationId id) =>
            state != null && player == PlayerId.Human && Effective(state) == id;

        // v152: the old per-hit and dice production bonuses are gone.
        public static int HexYieldDeltaPerHit(GameState state, PlayerId player, ResourceType resource) => 0;

        public static ResourceBundle DiceBonus(GameState state, PlayerId player, IReadOnlyList<int> diceRolls) =>
            ResourceBundle.Zero;

        /// <summary>Applies the 7-roll civilization effects; returns a log line (or null).</summary>
        public static string OnSevenRolled(GameState state, Random random)
        {
            if (state == null)
                return null;
            if (Has(state, PlayerId.Human, CivilizationId.NorthernRaiders) && state.LeaderProgress < 4)
            {
                var ai = state.AiInventory;
                var owned = ResourceTypes.Productive.Where(r => ai[r] > 0).ToList();
                if (owned.Count == 0)
                    return "Raiders: the opponent had nothing to plunder.";
                var pick = owned[random != null ? random.Next(owned.Count) : 0];
                ai.Set(pick, ai[pick] - 1);
                state.AiInventory = ai;
                var me = state.PlayerInventory;
                me.Add(pick, 1);
                state.PlayerInventory = me;
                state.LeaderProgress++;
                return $"Raiders plundered 1 {Events.EventText.ResourceName(pick)}.";
            }

            return null;
        }

        public static ResourceBundle ApplyCostModifiers(GameState state, PlayerId player, ResourceBundle cost,
            bool isSettlement, bool isCity, bool isRoad)
        {
            if (player != PlayerId.Human || state == null)
                return cost;
            var civ = Effective(state);
            if (isRoad) cost = LeaderAbilities.Road(civ, state.LeaderProgress, cost);
            if (isSettlement) cost = LeaderAbilities.Settlement(civ, state.LeaderProgress, cost);
            if (isCity && civ == CivilizationId.HighlandClans && state.LeaderProgress < 2 && state.Board.CountBuildings(player, BuildingType.City) < 2)
                cost.Stone = Math.Max(0, cost.Stone - 1);
            return cost;
        }

        /// <summary>Advances this leader's counter after a successful post-setup build.</summary>
        public static void RecordBuild(GameState state, PlayerId player, bool isSettlement, bool isRoad)
        {
            if (player != PlayerId.Human || state == null) return;
            var civ = Effective(state);
            if ((isRoad && civ == CivilizationId.ForestFolk)
                || (isSettlement && civ == CivilizationId.SteppeNomads))
                state.LeaderProgress++;
        }

        /// <summary>The no-port bank rate for the player (4:1 unless the civilization changes it).</summary>
        public static int BaseBankRate(GameState state, PlayerId player, int defaultRate) => defaultRate;

        public static int BankRate(GameState state, PlayerId player, ResourceType give, int defaultRate)
        {
            if (state == null || player != PlayerId.Human)
                return defaultRate;
            if (Has(state, player, CivilizationId.MerchantRepublic) && state.Board != null)
            {
                if (state.Board.DayNumber >= 6)
                    return Math.Min(defaultRate, MerchantTradeAvailable(state, player) ? 2 : 3);
                if (MerchantTradeAvailable(state, player))
                    return Math.Min(defaultRate, MerchantBankRate);
            }
            var trade = LeaderAbilities.TradeResource(Effective(state));
            return trade.HasValue && trade.Value == give ? Math.Min(defaultRate, MerchantBankRate) : defaultRate;
        }

        /// <summary>v161: Merchant Republic first bank trade of each day is 3:1 (days 1-5) or 2:1 (from day 6).</summary>
        public static bool MerchantTradeAvailable(GameState state, PlayerId player) =>
            Has(state, player, CivilizationId.MerchantRepublic) && state.Board != null
            && state.MerchantBankTradeDay != state.Board.DayNumber + 1;

        /// <summary>v162: from day 7 (DayNumber >= 6), Merchant Republic's first daily bank trade is 2:1 for any resource.</summary>
        public static bool MerchantFirstTradeTwoToOne(GameState state, PlayerId player) =>
            MerchantTradeAvailable(state, player) && state.Board.DayNumber >= 6;

        /// <summary>v162: Forest Folk with 10+ roads gets one 2:1 Lumber bank trade each day.</summary>
        public static bool ForestFirstWoodAvailable(GameState state, PlayerId player) =>
            Has(state, player, CivilizationId.ForestFolk) && state.Board != null
            && state.ForestWoodTradeDay != state.Board.DayNumber + 1
            && state.Board.Roads.Values.Count(o => o == player) >= 10;

        public static void RecordCityBuild(GameState state, PlayerId player)
        {
            if (player == PlayerId.Human && state != null && Effective(state) == CivilizationId.HighlandClans)
                state.LeaderProgress++;
        }

        /// <summary>v161: removed 2+ harbours -> 2:1 rule; kept as false for legacy callers.</summary>
        public static bool MerchantHasTwoGenericPorts(GameState state, PlayerId player) => false;

        /// <summary>v159: Shepherd Kingdom's first Wool bank trade each day is 2:1.</summary>
        public static bool ShepherdFirstWoolAvailable(GameState state, PlayerId player) =>
            Has(state, player, CivilizationId.ShepherdKingdom) && state.Board != null
            && state.ShepherdWoolTradeDay != state.Board.DayNumber + 1;

        public static void RecordBankTrade(GameState state, PlayerId player, ResourceType give = ResourceType.Wood)
        {
            if (MerchantTradeAvailable(state, player))
                state.MerchantBankTradeDay = state.Board.DayNumber + 1;
            if (give == ResourceType.Sheep && ShepherdFirstWoolAvailable(state, player))
                state.ShepherdWoolTradeDay = state.Board.DayNumber + 1;
            if (give == ResourceType.Wood && ForestFirstWoodAvailable(state, player))
                state.ForestWoodTradeDay = state.Board.DayNumber + 1;
        }

        /// <summary>Academy: one extra card every third night. Called once per night.</summary>
        public static int ExtraNightDraws(GameState state)
        {
            if (state == null || state.Civilization != CivilizationId.Academy)
                return 0;
            state.LeaderProgress++;
            return state.LeaderProgress % 3 == 0 ? 1 : 0;
        }

        public static int FishCost(GameState state, PlayerId player, FishermenSpendAction action) =>
            FishermenRules.GetFishCost(action);

        public static int FishCatchBonus(GameState state, PlayerId player, int caught) => 0;

        /// <summary>No leader ignores the robber completely any more.</summary>
        public static bool IgnoresRobber(GameState state, PlayerId player) => false;

        /// <summary>v152: no civilization starts with extra resources.</summary>
        public static void ApplyStartBonus(GameState state)
        {
            if (state != null)
                state.LeaderProgress = 0;
        }

        internal static int CountBorderedHexes(GameState state, PlayerId player, ResourceType resource)
        {
            var hexes = new HashSet<Hex.HexCoord>();
            foreach (var kvp in state.Board.VertexBuildings)
            {
                if (kvp.Value.owner != player || kvp.Value.type == BuildingType.None)
                    continue;
                foreach (var hex in VertexGraph.GetHexesForVertex(kvp.Key))
                {
                    if (state.Board.TryGetTile(hex, out var tile) && !tile.IsDesert && !tile.IsFishTile
                        && tile.Resource == resource)
                        hexes.Add(hex);
                }
            }

            return hexes.Count;
        }
    }
}
