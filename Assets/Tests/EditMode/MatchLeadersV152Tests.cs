using System;
using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using NUnit.Framework;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Tests
{
    /// <summary>v152: every match leader has one small ability; the old powerful passives are gone.</summary>
    public partial class MatchLeadersV152Tests
    {
        private static readonly ResourceBundle Rich = new() { Wood = 5, Brick = 5, Wheat = 5, Sheep = 5, Stone = 5 };

        private static MatchConfig Config(bool fishermen = false)
        {
            var c = MatchConfig.Create(3, 0, 152, partyRules: true);
            c.Fishermen = fishermen;
            c.EventCards = false;
            c.Shenanigans = false;
            return c;
        }

        private static MatchController Raw(bool fishermen = false)
        {
            var m = new MatchController(Config(fishermen));
            for (int i = 0; m.State.IsPicking || m.State.Phase == MatchPhase.SetupSettlement || m.State.Phase == MatchPhase.SetupRoad; i++)
            {
                Assert.Less(i, 200, "setup should finish");
                var r = m.Apply(MatchAi.ChooseCommand(m));
                Assert.IsTrue(r.Ok, r.Error);
            }
            return m;
        }

        private static MatchController Game(CivilizationId civ, bool fishermen = false)
        {
            var m = Raw(fishermen);
            foreach (var s in m.State.Seats)
            {
                s.Civilization = CivilizationId.None;
                s.Trait = MatchTraitId.None;
                s.LeaderProgress = 0;
                s.Hand = Rich;
            }
            var me = m.State.Current;
            me.Civilization = civ;
            m.State.Phase = MatchPhase.Main;
            m.State.ActiveEvent = EventId.None;
            m.State.Ports.Clear();
            return m;
        }

        private static void Ok(MatchController m, MatchCommand c)
        {
            var r = m.Apply(c);
            Assert.IsTrue(r.Ok, c.Type + ": " + r.Error);
        }

        private static ResourceBundle Build(MatchController m, MatchCommand c)
        {
            var s = m.State.Current;
            s.Hand = Rich;
            Ok(m, c);
            var after = s.Hand;
            return new ResourceBundle
            {
                Wood = Rich.Wood - after.Wood, Brick = Rich.Brick - after.Brick, Wheat = Rich.Wheat - after.Wheat,
                Sheep = Rich.Sheep - after.Sheep, Stone = Rich.Stone - after.Stone
            };
        }

        private static void Eq(ResourceBundle expected, ResourceBundle actual, string message = null)
        {
            foreach (var r in MatchController.AllResources)
                Assert.AreEqual(expected[r], actual[r], (message ?? "") + " " + r);
        }

        private static ResourceBundle Road(MatchController m)
        {
            int seat = m.State.CurrentSeat;
            return Build(m, MatchCommand.AtEdge(MatchCommandType.BuildRoad, seat, m.ValidRoads(seat).First()));
        }

        private static void Roll(MatchController m, int roll)
        {
            for (int i = 1; i < 10000; i++)
            {
                var rng = new MatchRng(i);
                if (rng.RollDie() + rng.RollDie() == roll)
                {
                    m.State.Rng = new MatchRng(i);
                    m.State.Phase = MatchPhase.Roll;
                    Ok(m, MatchCommand.Simple(MatchCommandType.RollDice, m.State.CurrentSeat));
                    Assert.AreEqual(roll, m.State.LastRoll);
                    return;
                }
            }
            Assert.Fail("no seed rolls " + roll);
        }

        private static HexCoord IsolateTile(MatchController m, ResourceType resource, int roll)
        {
            foreach (var t in m.State.Board.Tiles.Values)
                if (!t.IsDesert && t.NumberToken.HasValue && t.NumberToken.Value == roll)
                    t.NumberToken = roll == 8 ? 9 : 8;
            var tile = m.State.Board.Tiles.Values.First(t => !t.IsDesert && !t.IsFishTile && t.Resource == resource);
            tile.NumberToken = roll;
            m.State.Board.VertexBuildings.Clear();
            var other = m.State.Board.Tiles.Values.First(t => !t.Coord.Equals(tile.Coord));
            m.State.Board.PlaceRobber(other.Coord);
            foreach (var s in m.State.Seats)
                s.Hand = ResourceBundle.Zero;
            return tile.Coord;
        }

        private static Vertex Corner(HexCoord h, int c) => VertexGraph.Canonicalize(new Vertex(h, c));

        private static void PassToNextTurnOf(MatchController m, int target)
        {
            do
            {
                m.State.Phase = MatchPhase.Main;
                Ok(m, MatchCommand.Simple(MatchCommandType.EndTurn, m.State.CurrentSeat));
            } while (m.State.CurrentSeat != target);
        }

        [Test]
        public void NoLeader_StartsWithExtraResources()
        {
            var m = new MatchController(Config());
            while (m.State.Phase == MatchPhase.CivPick)
                Ok(m, MatchAi.ChooseCommand(m));
            Assert.IsTrue(m.State.Seats.All(s => s.Hand.Total == 0));
            foreach (var def in CivilizationLibrary.Pool)
            {
                Assert.AreEqual(LeaderAbilities.Describe(def.Id), MatchCivRules.Passive(def.Id));
                Assert.IsNotEmpty(MatchCivRules.Passive(def.Id));
                Assert.IsEmpty(MatchCivRules.Drawback(def.Id));
            }
        }

        [Test]
        public void SeaFolk_NoLongerDrawsFishAtTurnStart_AndHasNoTradeBonus()
        {
            var m = Game(CivilizationId.SeaFolk, true);
            int seat = m.State.CurrentSeat;
            var first = m.State.Current;
            first.FishTokens.Clear();
            int bag = m.State.FishBag.Count;
            PassToNextTurnOf(m, seat);
            Assert.AreEqual(0, first.FishTokens.Count, "v155: no free fish at the start of the turn");
            Assert.AreEqual(bag, m.State.FishBag.Count);

            first.SetFishTokens(1, 1, 1, 1, 1, 1, 1);
            m.State.Phase = MatchPhase.Main;
            PassToNextTurnOf(m, seat);
            Assert.AreEqual(7, first.FishTokens.Count);

            m.State.Ports.Clear();
            foreach (var r in MatchController.AllResources)
                Assert.AreEqual(4, m.BankRatio(seat, r), "old Sea Folk 3:1 on everything is gone");

            var dry = Game(CivilizationId.SeaFolk, false);
            int other = dry.State.CurrentSeat;
            PassToNextTurnOf(dry, other);
            Assert.AreEqual(0, dry.State.Seats[other].FishTokens.Count);
            foreach (var r in MatchController.AllResources)
                Assert.AreEqual(4, dry.BankRatio(other, r));
        }

        [Test]
        public void ForestFolk_EverySecondRoadSavesOneLumber_NoDiceBonus()
        {
            var m = Game(CivilizationId.ForestFolk);
            var cheap = new ResourceBundle { Brick = 1 };
            Eq(MatchController.RoadCost, Road(m), "first road");
            Eq(cheap, Road(m), "second road");
            Eq(MatchController.RoadCost, Road(m), "third road");
            Eq(cheap, Road(m), "fourth road");
            IsolateTile(m, ResourceType.Wood, 8);
            Roll(m, 2);
            Assert.AreEqual(0, m.State.Current.Hand.Total, "no free Lumber on 2");
            Roll(m, 12);
            Assert.AreEqual(0, m.State.Current.Hand.Total, "no free Lumber on 12");
        }

        [Test]
        public void MerchantRepublic_FirstBankTradeEachTurnIsThreeToOne()
        {
            foreach (var give in MatchController.AllResources)
            {
                var m = Game(CivilizationId.MerchantRepublic);
                int seat = m.State.CurrentSeat;
                var receive = give == ResourceType.Stone ? ResourceType.Wood : ResourceType.Stone;
                foreach (var r in MatchController.AllResources)
                    Assert.AreEqual(3, m.BankRatio(seat, r), r.ToString());
                var hand = new ResourceBundle();
                hand.Add(give, 7);
                m.State.Current.Hand = hand;
                Ok(m, MatchCommand.Trade(seat, give, receive));
                Assert.AreEqual(4, m.State.Current.Hand[give]);
                foreach (var r in MatchController.AllResources)
                    Assert.AreEqual(4, m.BankRatio(seat, r), "only the first bank trade: " + r);
                Ok(m, MatchCommand.Trade(seat, give, receive));
                Assert.AreEqual(0, m.State.Current.Hand[give]);
                Assert.AreEqual(2, m.State.Current.Hand[receive]);

                PassToNextTurnOf(m, seat);
                Assert.AreEqual(3, m.BankRatio(seat, give), "the next own turn restores 3:1");
            }
        }

        [Test]
        public void SteppeNomads_OnlyFirstTwoSettlementsSaveOneBrick()
        {
            var m = Game(CivilizationId.SteppeNomads);
            int seat = m.State.CurrentSeat;
            var paid = new System.Collections.Generic.List<ResourceBundle>();
            for (int n = 0; n < 3; n++)
            {
                for (int k = 0; k < 20 && !m.ValidSettlements(seat).Any(); k++)
                {
                    var e = m.ValidRoads(seat).First();
                    m.State.Board.Roads[e] = m.State.Current.Owner;
                }
                Assert.IsTrue(m.ValidSettlements(seat).Any(), "a settlement spot exists");
                // Upgrade existing extra settlements only if needed; three new settlements fit the limit.
                if (m.State.Board.CountBuildings(m.State.Current.Owner, BuildingType.Settlement) >= 5)
                {
                    var old = m.State.Board.VertexBuildings.First(kv => kv.Value.owner == m.State.Current.Owner
                        && kv.Value.type == BuildingType.Settlement).Key;
                    m.State.Board.VertexBuildings[old] = (BuildingType.City, m.State.Current.Owner);
                }
                paid.Add(Build(m, MatchCommand.AtVertex(MatchCommandType.BuildSettlement, seat, m.ValidSettlements(seat).First())));
            }
            var cheap = MatchController.SettlementCost;
            cheap.Brick = 0;
            Eq(cheap, paid[0]);
            Eq(cheap, paid[1]);
            Eq(MatchController.SettlementCost, paid[2], "old unlimited discount is gone");
        }

        [Test]
        public void HighlandClans_OnlyFirstCitySavesOneOre_NoExtraOreProduction()
        {
            var m = Game(CivilizationId.HighlandClans);
            int seat = m.State.CurrentSeat;
            var first = MatchController.CityCost;
            first.Stone--;
            Eq(first, Build(m, MatchCommand.AtVertex(MatchCommandType.BuildCity, seat, m.UpgradableSettlements(seat).First())));
            Eq(MatchController.CityCost,
                Build(m, MatchCommand.AtVertex(MatchCommandType.BuildCity, seat, m.UpgradableSettlements(seat).First())));

            var h = IsolateTile(m, ResourceType.Stone, 8);
            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.Settlement, m.State.Current.Owner);
            Roll(m, 8);
            Assert.AreEqual(1, m.State.Current.Hand.Stone);
        }

        [Test]
        public void ShepherdKingdom_OnlyWoolTradesThreeToOne_NoExtraWool()
        {
            var m = Game(CivilizationId.ShepherdKingdom);
            int seat = m.State.CurrentSeat;
            foreach (var r in MatchController.AllResources)
                Assert.AreEqual(r == ResourceType.Sheep ? 3 : 4, m.BankRatio(seat, r), r.ToString());
            var h = IsolateTile(m, ResourceType.Sheep, 8);
            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.City, m.State.Current.Owner);
            Roll(m, 8);
            Assert.AreEqual(2, m.State.Current.Hand.Sheep);
        }

        [Test]
        public void Brickwrights_EverySecondRoadSavesOneBrick()
        {
            var m = Game(CivilizationId.Brickwrights);
            Eq(MatchController.RoadCost, Road(m), "the first road is no longer discounted");
            Eq(new ResourceBundle { Wood = 1 }, Road(m));
            Eq(MatchController.RoadCost, Road(m));
        }

        [Test]
        public void Academy_OnlyFirstTwoDevelopmentCardsSaveOneGrain()
        {
            var m = Game(CivilizationId.Academy);
            int seat = m.State.CurrentSeat;
            for (int i = 0; i < m.State.DevDeck.Count; i++)
                m.State.DevDeck[i] = MatchDevCard.Knight;
            var cheap = MatchController.DevCardCost;
            cheap.Wheat--;
            var buy = MatchCommand.Simple(MatchCommandType.BuyDevCard, seat);
            Eq(cheap, Build(m, buy));
            Eq(cheap, Build(m, buy));
            Eq(MatchController.DevCardCost, Build(m, buy), "old unlimited discount is gone");
        }

        [Test]
        public void NorthernRaiders_StealsOnlyTwice_AndOnlyOnOwnSeven()
        {
            var m = Game(CivilizationId.NorthernRaiders);
            int seat = m.State.CurrentSeat;
            int other = (seat + 1) % 3;
            foreach (var s in m.State.Seats)
                s.Hand = ResourceBundle.Zero;
            m.State.Seats[other].Hand = new ResourceBundle { Wheat = 5 };

            m.State.CurrentSeat = other;
            Roll(m, 7);
            Assert.AreEqual(0, m.State.Seats[seat].Hand.Total);
            m.State.CurrentSeat = seat;
            for (int i = 0; i < 4; i++)
                Roll(m, 7);
            Assert.AreEqual(2, m.State.Seats[seat].Hand.Wheat);
            Assert.AreEqual(3, m.State.Seats[other].Hand.Wheat);
        }

        [Test]
        public void SunKingdom_RobberBlocksAllProduction_ButCannotSteal()
        {
            var m = Game(CivilizationId.SunKingdom);
            var h = IsolateTile(m, ResourceType.Brick, 8);
            var owner = m.State.Current.Owner;
            m.State.Board.PlaceRobber(h);
            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.Settlement, owner);
            Roll(m, 8);
            Assert.AreEqual(0, m.State.Current.Hand.Total, "the robber blocks settlements");

            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.City, owner);
            m.State.Board.VertexBuildings[Corner(h, 3)] = (BuildingType.City, owner);
            Roll(m, 8);
            Assert.AreEqual(0, m.State.Current.Hand.Total, "the robber blocks Sun Kingdom cities too");

            int thief = (m.State.CurrentSeat + 1) % 3;
            foreach (int cards in new[] { 1, 4, 7 })
            {
                m.State.Current.Hand = new ResourceBundle { Wheat = cards };
                Assert.IsFalse(m.RobberVictims(thief, h).Contains(m.State.CurrentSeat), "Sun Kingdom can't be robbed");
            }
        }
        [Test]
        public void LeaderProgress_IsHashedAndSynced_AndSetupDoesNotCount()
        {
            var raw = Raw();
            Assert.IsTrue(raw.State.Seats.All(s => s.LeaderProgress == 0), "setup placements are free and do not count");

            var m = Game(CivilizationId.ForestFolk);
            int seat = m.State.CurrentSeat;
            Road(m);
            Assert.AreEqual(1, m.State.Current.LeaderProgress);
            var hash = m.State.ComputeHash();
            m.State.Current.LeaderProgress = 2;
            Assert.AreNotEqual(hash, m.State.ComputeHash());
            m.State.Current.LeaderProgress = 1;

            m.State.Seats[(seat + 1) % 3].Civilization = CivilizationId.Academy;
            m.State.Seats[(seat + 2) % 3].Civilization = CivilizationId.SunKingdom;
            var view = MatchView.FromJson(MatchView.ForSeat(m.State, (seat + 1) % 3).ToJson());
            Assert.AreEqual(1, view.Seats[seat].LeaderProgress);
            var display = MatchViewSync.ForDisplay(view, m.State.Board);
            Assert.AreEqual(1, display.State.Seats[seat].LeaderProgress);
            Eq(m.RoadCostFor(seat), display.RoadCostFor(seat));

            var log1 = new MatchController(Config(true));
            MatchRunner.RunToEnd(log1);
            var replay = MatchController.Replay(Config(true), log1.CommandLog);
            Assert.AreEqual(log1.State.ComputeHash(), replay.State.ComputeHash());
            CollectionAssert.AreEqual(log1.State.Seats.Select(s => s.LeaderProgress).ToArray(),
                replay.State.Seats.Select(s => s.LeaderProgress).ToArray());
        }
    }
}
