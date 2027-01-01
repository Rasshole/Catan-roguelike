using System;
using System.Collections.Generic;
using CatanRoguelike.Core.Buildings;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Leaders;
using CatanRoguelike.Core.Map;

namespace CatanRoguelike.Core.Yield
{
    public static class ProductionCalculator
    {
        public static ResourceBundle CalculateForPlayer(
            GameState state,
            PlayerId player,
            Dictionary<ResourceType, int> resourceRolls)
        {
            var board = state.Board;
            var production = ResourceBundle.Zero;
            var diceRolls = state.TodayDiceRolls;

            foreach (var kvp in board.VertexBuildings)
            {
                var (building, owner) = kvp.Value;
                if (owner != player || building == BuildingType.None) continue;

                bool isCity = building == BuildingType.City;

                foreach (var hex in VertexGraph.GetHexesForVertex(kvp.Key))
                {
                    if (!board.TryGetTile(hex, out var tile)) continue;
                    if (tile.IsDesert || tile.IsFishTile || !tile.NumberToken.HasValue) continue;
                    if (IsBlocked(state, hex, player)) continue;
                    if (state.EventStormTile.HasValue && state.EventStormTile.Value.Equals(hex)) continue;
                    if (!resourceRolls.TryGetValue(tile.Resource, out int rollValue)) continue;
                    int hits = CountDiceHits(tile.NumberToken.Value, diceRolls);
                    if (hits <= 0) continue;

                    // Dice match guarantees at least 1 yield; weather roll scales up from there.
                    int effectiveRoll = Math.Max(1, rollValue);
                    int perHit = isCity
                        ? (int)Math.Ceiling(effectiveRoll * 1.5)
                        : effectiveRoll;
                    perHit = Math.Max(0, perHit + CivilizationRules.HexYieldDeltaPerHit(state, player, tile.Resource));
                    if (state.EventBonusResource.HasValue && state.EventBonusResource.Value == tile.Resource)
                        perHit += 1;
                    int amount = perHit * hits;

                    if (state.EventStoneDouble && tile.Resource == ResourceType.Stone)
                        amount *= 2;

                    if (player == PlayerId.Human && state.HasUnique(UniqueBuildingId.Sawmill)
                        && tile.Resource == ResourceType.Wood)
                        amount += 1;

                    if (amount > 0)
                        production.Add(tile.Resource, amount);
                }
            }

            // v166 Sun Kingdom: blocked settlements are 50/50 to yield 1 or 0.
            if (CivilizationRules.Is(state, player, CivilizationId.SunKingdom))
            {
                int n = 0;
                foreach (var kvp in board.VertexBuildings)
                {
                    if (kvp.Value.owner != player || kvp.Value.type != BuildingType.Settlement) continue;
                    foreach (var hex in VertexGraph.GetHexesForVertex(kvp.Key))
                    {
                        if (!board.TryGetTile(hex, out var tile)) continue;
                        if (tile.IsDesert || tile.IsFishTile || !tile.NumberToken.HasValue) continue;
                        if (!IsBlocked(state, hex, player)) continue;
                        if (state.EventStormTile.HasValue && state.EventStormTile.Value.Equals(hex)) continue;
                        if (!resourceRolls.TryGetValue(tile.Resource, out _)) continue;
                        int hits = CountDiceHits(tile.NumberToken.Value, diceRolls);
                        if (hits <= 0) continue;
                        int seed = state.FishermenRunSeed ^ (state.Board.DayNumber * 911) ^ n ^ tile.NumberToken.Value;
                        if (new Random(seed).Next(2) == 0)
                            production.Add(tile.Resource, hits);
                        n++;
                        break;
                    }
                }
            }

            // v165 Sun Kingdom: blocked cities yield 1 resource total per turn. Two resources are 50/50.
            if (CivilizationRules.Is(state, player, CivilizationId.SunKingdom))
            {
                var blocked = new List<ResourceType>();
                foreach (var kvp in board.VertexBuildings)
                {
                    if (kvp.Value.owner != player || kvp.Value.type != BuildingType.City) continue;
                    foreach (var hex in VertexGraph.GetHexesForVertex(kvp.Key))
                    {
                        if (!board.TryGetTile(hex, out var tile)) continue;
                        if (tile.IsDesert || tile.IsFishTile || !tile.NumberToken.HasValue) continue;
                        if (!IsBlocked(state, hex, player)) continue;
                        if (state.EventStormTile.HasValue && state.EventStormTile.Value.Equals(hex)) continue;
                        if (!resourceRolls.TryGetValue(tile.Resource, out _)) continue;
                        if (CountDiceHits(tile.NumberToken.Value, diceRolls) <= 0) continue;
                        if (!blocked.Contains(tile.Resource))
                            blocked.Add(tile.Resource);
                        break;
                    }
                }
                if (blocked.Count == 1)
                    production.Add(blocked[0], 1);
                else if (blocked.Count > 1)
                {
                    int seed = state.FishermenRunSeed ^ (state.Board.DayNumber * 397) ^ ((int)blocked[0] << 4) ^ (int)blocked[1];
                    production.Add(blocked[new Random(seed).Next(blocked.Count)], 1);
                }
            }

            if (player == PlayerId.Human && state.HasPerk(LevelUpPerkId.CityProductionBoost))
            {
                foreach (var kvp in board.VertexBuildings)
                {
                    if (kvp.Value.owner != player || kvp.Value.type != BuildingType.City) continue;
                    ResourceType? best = null;
                    int bestAmt = 0;
                    foreach (var hex in VertexGraph.GetHexesForVertex(kvp.Key))
                    {
                        if (!board.TryGetTile(hex, out var tile)) continue;
                        if (tile.IsDesert || tile.IsFishTile || !tile.NumberToken.HasValue) continue;
                        if (!resourceRolls.TryGetValue(tile.Resource, out int rv) || rv <= 0) continue;
                        if (CountDiceHits(tile.NumberToken.Value, state.TodayDiceRolls) <= 0) continue;
                        int amt = (int)Math.Ceiling(rv * 1.5);
                        if (amt > bestAmt) { bestAmt = amt; best = tile.Resource; }
                    }
                    if (best.HasValue) production.Add(best.Value, 1);
                }
            }

            return ApplyEventModifiers(state, production);
        }

        /// <summary>
        /// Day-wide event scaling (v131): a blighted resource yields nothing, then the production percent
        /// (Double Harvest 200 %, Lean Times 50 % rounded down) scales every resource.
        /// </summary>
        public static ResourceBundle ApplyEventModifiers(GameState state, ResourceBundle production)
        {
            if (state.EventBlockedResource.HasValue)
                production.Set(state.EventBlockedResource.Value, 0);
            int percent = state.EventProductionPercent;
            if (percent != 100)
            {
                foreach (var r in ResourceTypes.Productive)
                    production.Set(r, production[r] * percent / 100);
            }

            return production;
        }

        private static int CountDiceHits(int token, IReadOnlyList<int> diceRolls)
        {
            if (diceRolls == null || diceRolls.Count == 0)
                return 0;

            int hits = 0;
            foreach (var roll in diceRolls)
            {
                if (roll == token)
                    hits++;
            }

            return hits;
        }

        private static bool IsBlocked(GameState state, HexCoord hex, PlayerId player)
        {
            if (!state.Board.TryGetTile(hex, out var tile)) return true;
            return ModifierService.IsRobberBlocking(state, hex, player);
        }
    }
}
