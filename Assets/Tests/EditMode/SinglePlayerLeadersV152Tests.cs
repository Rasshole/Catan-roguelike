using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Leaders;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Save;
using CatanRoguelike.Core.Trade;
using CatanRoguelike.Core.Turn;
using CatanRoguelike.Core.Yield;
using NUnit.Framework;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;
using Edge = CatanRoguelike.Core.Hex.HexMath.Edge;

namespace CatanRoguelike.Tests
{
    /// <summary>v152 single-player: one small ability per leader, no stacked old passives.</summary>
    public partial class SinglePlayerLeadersV152Tests
    {
        private static readonly ResourceBundle Rich = new() { Wood = 20, Brick = 20, Wheat = 20, Sheep = 20, Stone = 20 };

        private static GameController Game(CivilizationId civ)
        {
            var g = new GameController(152, MapSize.Small);
            var s = g.State;
            s.Civilization = civ;
            if (civ != CivilizationId.None)
                s.Leader = CivilizationLibrary.Get(civ).Leader;
            s.Phase = GamePhase.DayPlayerActions;
            s.Board.VertexBuildings.Clear();
            s.Board.Roads.Clear();
            s.Ports.Clear();
            var h = Tile(s, ResourceType.Wood);
            s.Board.VertexBuildings[V(h, 0)] = (BuildingType.Settlement, PlayerId.Human);
            s.PlayerInventory = Rich;
            s.LeaderProgress = 0;
            return g;
        }

        private static Vertex V(HexCoord h, int c) => VertexGraph.Canonicalize(new Vertex(h, c));

        private static HexCoord Tile(GameState s, ResourceType r) =>
            s.Board.Tiles.Values.First(t => !t.IsDesert && !t.IsFishTile && t.Resource == r).Coord;

        private static IEnumerable<Edge> Edges(GameState s) =>
            s.Board.Tiles.Keys.SelectMany(h => Enumerable.Range(0, 6)
                .Select(c => VertexGraph.GetEdgeBetween(V(h, c), V(h, (c + 1) % 6)))).Distinct();

        private static IEnumerable<Vertex> Vertices(GameState s) =>
            s.Board.Tiles.Keys.SelectMany(h => Enumerable.Range(0, 6).Select(c => V(h, c))).Distinct();

        private static ResourceBundle Paid(GameController g, Func<bool> action)
        {
            g.State.PlayerInventory = Rich;
            Assert.IsTrue(action());
            var a = g.State.PlayerInventory;
            return new ResourceBundle
            {
                Wood = Rich.Wood - a.Wood, Brick = Rich.Brick - a.Brick, Wheat = Rich.Wheat - a.Wheat,
                Sheep = Rich.Sheep - a.Sheep, Stone = Rich.Stone - a.Stone
            };
        }

        private static Edge NextRoad(GameController g)
        {
            var p = new PlacementValidator();
            return Edges(g.State).First(e => p.CanPlaceRoad(g.State.Board, e, PlayerId.Human));
        }

        private static ResourceBundle Road(GameController g)
        {
            var e = NextRoad(g);
            return Paid(g, () => g.PlaceRoad(e, PlayerId.Human));
        }

        private static void Eq(ResourceBundle expected, ResourceBundle actual, string message = null)
        {
            foreach (var r in new[] { ResourceType.Wood, ResourceType.Brick, ResourceType.Wheat, ResourceType.Sheep, ResourceType.Stone })
                Assert.AreEqual(expected[r], actual[r], (message ?? "") + " " + r);
        }

        private static ResourceBundle Produce(GameState s, HexCoord h, BuildingType type, bool robbed = false,
            BuildingType second = BuildingType.None)
        {
            s.Board.VertexBuildings.Clear();
            foreach (var t in s.Board.Tiles.Values)
                if (!t.IsDesert && t.NumberToken.HasValue && t.NumberToken.Value == 8)
                    t.NumberToken = 9;
            s.Board.Tiles[h].NumberToken = 8;
            s.Board.VertexBuildings[V(h, 0)] = (type, PlayerId.Human);
            if (second != BuildingType.None)
                s.Board.VertexBuildings[V(h, 3)] = (second, PlayerId.Human);
            s.Board.PlaceRobber(robbed ? h : s.Board.Tiles.Keys.First(k => !k.Equals(h)));
            s.TodayDiceRolls = new List<int> { 8 };
            var rolls = ResourceTypes.Productive.ToDictionary(r => r, _ => 1);
            return ProductionCalculator.CalculateForPlayer(s, PlayerId.Human, rolls);
        }

        private static void AssertNoFreeGains(GameState s)
        {
            s.PlayerInventory = ResourceBundle.Zero;
            s.AiInventory = new ResourceBundle { Brick = 3 };
            Assert.IsNull(LeaderTraits.OnMorning(s));
            Assert.IsNull(LeaderTraits.OnSevenRolled(s));
            Assert.IsNull(CivilizationRules.OnSevenRolled(s, new Random(1)));
            Assert.AreEqual(0, CivilizationRules.DiceBonus(s, PlayerId.Human, new[] { 2, 12 }).Total);
            Assert.AreEqual(0, LeaderTraits.DiceBonus(s, PlayerId.Human, new[] { 2, 12 }).Total);
            Assert.AreEqual(0, s.PlayerInventory.Total);
        }

        private static void AssertRates(GameController g, ResourceType? cheap)
        {
            foreach (var r in ResourceTypes.Productive)
            {
                Assert.AreEqual(cheap.HasValue && cheap.Value == r ? 3 : 4,
                    BankTradeCalculator.GetGiveRateForResource(g.State, PlayerId.Human, r), r.ToString());
                Assert.AreEqual(4, BankTradeCalculator.GetGiveRateForResource(g.State, PlayerId.Ai, r), "AI " + r);
            }
        }

        [Test]
        public void SeaFolk_NoLongerDrawsFishInTheMorning()
        {
            var g = Game(CivilizationId.SeaFolk);
            var s = g.State;
            s.FishermenOfCatanEnabled = true;
            s.FishBagRemaining = new List<int> { 3, 2 };
            Assert.IsNull(LeaderTraits.OnMorning(s));
            Assert.AreEqual(0, s.PlayerFishTokens.Count);
            Assert.AreEqual(0, CivilizationRules.FishCatchBonus(s, PlayerId.Human, 2), "old extra fish per catch is gone");
            AssertRates(g, null);

            for (int i = 0; i < 7; i++)
                s.PlayerFishTokens.Clear();
            s.PlayerFishTokens.AddRange(new[] { 1, 1, 1, 1, 1, 1, 1 });
            Assert.IsNull(LeaderTraits.OnMorning(s));
            CollectionAssert.AreEqual(new[] { 3, 2 }, s.FishBagRemaining);

            s.FishermenOfCatanEnabled = false;
            s.PlayerFishTokens.Clear();
            Assert.IsNull(LeaderTraits.OnMorning(s));
            Assert.AreEqual(0, s.PlayerFishTokens.Count);
            AssertRates(g, null);
        }

        [Test]
        public void ForestFolk_EverySecondRoadSavesOneLumber_FirstRoadIsNotFree()
        {
            var g = Game(CivilizationId.ForestFolk);
            Eq(BalanceConfig.RoadCost, Road(g));
            Eq(BalanceConfig.RoadCost, Road(g));
            Eq(BalanceConfig.RoadCost, Road(g));
            Eq(new ResourceBundle { Brick = 1 }, Road(g));
            Assert.IsFalse(g.State.PioneerFreeRoadAvailable);
            AssertNoFreeGains(g.State);
        }

        [Test]
        public void MerchantRepublic_FirstDailyTradeIsThreeToOne_NoShopDiscount()
        {
            var g = Game(CivilizationId.MerchantRepublic);
            foreach (var r in ResourceTypes.Productive)
            {
                Assert.AreEqual(3, BankTradeCalculator.GetGiveRateForResource(g.State, PlayerId.Human, r), r.ToString());
                Assert.AreEqual(4, BankTradeCalculator.GetGiveRateForResource(g.State, PlayerId.Ai, r), "AI " + r);
            }
            Assert.IsTrue(g.TryBankTrade(ResourceType.Wood, ResourceType.Stone));
            AssertRates(g, null);
            Assert.AreEqual(4, ModifierService.GetShopGiveAmount(g.State, PlayerId.Human, 4, ResourceType.Wood));
            AssertNoFreeGains(g.State);
        }

        [Test]
        public void SteppeNomads_OnlyFirstTwoSettlementsSaveOneBrick()
        {
            var g = Game(CivilizationId.SteppeNomads);
            var s = g.State;
            foreach (var e in Edges(s).ToList())
                s.Board.Roads[e] = PlayerId.Human;
            var p = new PlacementValidator();
            var cheap = BalanceConfig.SettlementCost;
            cheap.Brick = Math.Max(0, cheap.Brick - 1);
            for (int i = 0; i < 3; i++)
            {
                var v = Vertices(s).First(x => p.CanPlaceSettlement(s.Board, x, PlayerId.Human));
                var expected = i < 2 ? cheap : BalanceConfig.GetSettlementCost(s.Board, PlayerId.Human,
                    ModifierService.GetSettlementThreshold(s));
                Eq(expected, Paid(g, () => g.PlaceSettlement(v, PlayerId.Human)), "settlement " + (i + 1));
            }
            AssertNoFreeGains(s);
        }

        [Test]
        public void HighlandClans_OnlyFirstCitySavesOneOre_NoExtraOreProduction()
        {
            var g = Game(CivilizationId.HighlandClans);
            var s = g.State;
            var h = Tile(s, ResourceType.Stone);
            s.Board.VertexBuildings[V(h, 3)] = (BuildingType.Settlement, PlayerId.Human);
            var spots = s.Board.VertexBuildings.Keys.ToList();
            if (spots.Count < 2)
            {
                var extra = Vertices(s).First(v => !s.Board.VertexBuildings.ContainsKey(v));
                s.Board.VertexBuildings[extra] = (BuildingType.Settlement, PlayerId.Human);
                spots = s.Board.VertexBuildings.Keys.ToList();
            }
            var cheap = BalanceConfig.CityCost;
            cheap.Stone--;
            Eq(cheap, Paid(g, () => g.UpgradeCity(spots[0], PlayerId.Human)));
            Eq(BalanceConfig.GetCityCost(s.Board, PlayerId.Human), Paid(g, () => g.UpgradeCity(spots[1], PlayerId.Human)));

            var plain = Game(CivilizationId.None).State;
            Eq(Produce(plain, h, BuildingType.Settlement), Produce(s, h, BuildingType.Settlement));
            AssertNoFreeGains(s);
        }

        [Test]
        public void ShepherdKingdom_TradesOnlyWoolThreeToOne_NoExtraWool()
        {
            var g = Game(CivilizationId.ShepherdKingdom);
            Assert.AreEqual(2, BankTradeCalculator.GetGiveRateForResource(g.State, PlayerId.Human, ResourceType.Sheep), "v159: first Wool trade is 2:1");
            CivilizationRules.RecordBankTrade(g.State, PlayerId.Human, ResourceType.Sheep);
            AssertRates(g, ResourceType.Sheep);
            var h = Tile(g.State, ResourceType.Sheep);
            Eq(Produce(Game(CivilizationId.None).State, h, BuildingType.Settlement),
                Produce(g.State, h, BuildingType.Settlement));
            CivilizationRules.ApplyStartBonus(g.State);
            AssertNoFreeGains(g.State);
        }

        [Test]
        public void Academy_DrawsAnExtraCardOnlyEveryThirdNight()
        {
            var s = Game(CivilizationId.Academy).State;
            var draws = Enumerable.Range(0, 6).Select(_ => CivilizationRules.ExtraNightDraws(s)).ToArray();
            CollectionAssert.AreEqual(new[] { 0, 0, 1, 0, 0, 1 }, draws);
            AssertNoFreeGains(s);
        }

        [Test]
        public void NorthernRaiders_StealsTwicePerGame_KnightStealsOne()
        {
            var s = Game(CivilizationId.NorthernRaiders).State;
            s.PlayerInventory = ResourceBundle.Zero;
            s.AiInventory = new ResourceBundle { Wheat = 5 };
            for (int i = 0; i < 5; i++)
                CivilizationRules.OnSevenRolled(s, new Random(i));
            Assert.AreEqual(4, s.PlayerInventory.Wheat, "v161: up to 4 raids per run");
            Assert.AreEqual(1, s.AiInventory.Wheat);
            Assert.AreEqual(1, ModifierService.GetKnightStealAmount(s, PlayerId.Human));
        }

        [Test]
        public void SunKingdom_SavesOneResourceFromABlockedCity_SettlementsStayBlocked()
        {
            var s = Game(CivilizationId.SunKingdom).State;
            var h = Tile(s, ResourceType.Brick);
            Assert.AreEqual(0, Produce(s, h, BuildingType.Settlement, robbed: true).Total);
            Assert.IsTrue(ModifierService.IsRobberBlocking(s, h, PlayerId.Human));
            var gained = Produce(s, h, BuildingType.City, robbed: true, second: BuildingType.City);
            Assert.AreEqual(1, gained.Brick);
            Assert.AreEqual(1, gained.Total);
            AssertNoFreeGains(s);

            s.PlayerInventory = new ResourceBundle { Wheat = 2 };
            s.AiInventory = new ResourceBundle();
            CollectionAssert.Contains(RobberSteal.GetVictimsOnHex(s, h, PlayerId.Ai).ToList(), PlayerId.Human);
            Assert.AreEqual(1, RobberSteal.StealFromHex(s, h, PlayerId.Ai, new Random(1)));
            Assert.AreEqual(1, s.PlayerInventory.Total, "Sun Kingdom can be robbed in single-player");
        }

        [Test]
        public void LegacyLeaders_UseOnlyTheirMatchingSmallAbility()
        {
            foreach (LeaderId leader in Enum.GetValues(typeof(LeaderId)))
            {
                var g = Game(CivilizationId.None);
                g.State.Leader = leader;
                var civ = LeaderAbilities.ForLegacy(leader);
                Assert.AreNotEqual(CivilizationId.None, civ);
                Assert.AreEqual(civ, CivilizationRules.Effective(g.State));
                Assert.AreEqual(LeaderAbilities.Describe(civ, true), LeaderLibrary.Get(leader).PassiveDescription);
                Assert.AreEqual(1, ModifierService.GetKnightStealAmount(g.State, PlayerId.Human));
                Assert.AreEqual(4, ModifierService.GetShopGiveAmount(g.State, PlayerId.Human, 4, ResourceType.Brick));
            }

            var pioneer = Game(CivilizationId.None);
            pioneer.State.Leader = LeaderId.Pioneer;
            Eq(BalanceConfig.RoadCost, Road(pioneer));
            Eq(BalanceConfig.RoadCost, Road(pioneer));
            Eq(BalanceConfig.RoadCost, Road(pioneer));
            Eq(new ResourceBundle { Brick = 1 }, Road(pioneer));
        }

        [Test]
        public void LeaderProgress_SurvivesSaveAndLoad_AndEveryDescriptionMatches()
        {
            var g = Game(CivilizationId.ForestFolk);
            Road(g);
            Road(g);
            Road(g);
            var restored = SaveGame.RestoreState(SaveGame.Parse(SaveGame.Serialize(g)));
            Assert.AreEqual(3, restored.LeaderProgress);
            var cost = CivilizationRules.ApplyCostModifiers(restored, PlayerId.Human, BalanceConfig.RoadCost, false, false, true);
            Assert.AreEqual(0, cost.Wood);

            string old = System.Text.RegularExpressions.Regex.Replace(SaveGame.Serialize(g),
                "\"LeaderProgress\"\\s*:\\s*\\d+,?", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Assert.IsFalse(old.IndexOf("LeaderProgress", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.AreEqual(0, SaveGame.RestoreState(SaveGame.Parse(old)).LeaderProgress);

            foreach (var def in CivilizationLibrary.Pool)
            {
                Assert.AreEqual(LeaderAbilities.Describe(def.Id, true), def.Passive);
                Assert.AreEqual(def.Passive, LeaderTraits.Get(def.Id).Description);
                Assert.IsFalse(def.HasDrawback);
            }
        }
    }
}
