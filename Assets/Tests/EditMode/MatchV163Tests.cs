using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Shop;
using CatanRoguelike.Core.Turn;
using CatanRoguelike.Core.Yield;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public partial class MatchLeadersV152Tests
    {
        [Test]
        public void V163_SeaFolk_25_40_35()
        {
            int c1 = 0, c2 = 0, c3 = 0;
            for (int r = 0; r < 100; r++)
            {
                int v = FishermenTokens.SeaFolkValue(r);
                if (v == 1) c1++; else if (v == 2) c2++; else if (v == 3) c3++;
            }
            Assert.AreEqual(25, c1);
            Assert.AreEqual(40, c2);
            Assert.AreEqual(35, c3);
        }

        [Test]
        public void V163_MerchantRepublic_UpgradeStartsAtRoundEight()
        {
            var m = Game(CivilizationId.MerchantRepublic);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            m.State.Ports.Clear();
            s.BankTradesThisTurn = 0;

            m.State.Round = 6; // display round 7
            Assert.AreEqual(3, m.BankRatio(seat, ResourceType.Wood));
            m.State.Round = 7; // display round 8
            Assert.AreEqual(2, m.BankRatio(seat, ResourceType.Wood));
            s.BankTradesThisTurn = 1;
            Assert.AreEqual(3, m.BankRatio(seat, ResourceType.Wood));
        }

        [Test]
        public void V163_NorthernRaiders_MaxFiveRaids()
        {
            var m = Game(CivilizationId.NorthernRaiders);
            int seat = m.State.CurrentSeat;
            int other = (seat + 1) % 3;
            foreach (var seatState in m.State.Seats)
                seatState.Hand = ResourceBundle.Zero;
            m.State.Seats[other].Hand = new ResourceBundle { Wheat = 8 };
            m.State.CurrentSeat = other;
            for (int i = 0; i < 6; i++)
                Roll(m, 7);
            Assert.AreEqual(5, m.State.Seats[seat].Hand.Wheat);
            Assert.AreEqual(3, m.State.Seats[other].Hand.Wheat);
            Assert.AreEqual("0/5", MatchPartyLibrary.LeaderCounterBadge(m.State.Seats[seat])?.text);
        }

        [Test]
        public void V163_ForestFolk_NineRoadsUnlocksWoodTrade()
        {
            var m = Game(CivilizationId.ForestFolk);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            m.State.Ports.Clear();
            Assert.IsTrue(MatchPartyLibrary.LeaderCounterDetail(s, 8).Contains("roads 8/9"));
            Assert.AreEqual(4, m.BankRatio(seat, ResourceType.Wood));

            foreach (var v in m.State.Board.Tiles.Keys.SelectMany(h => Enumerable.Range(0, 6).Select(c => VertexGraph.Canonicalize(new HexMath.Vertex(h, c)))).Distinct())
            {
                if (m.CountRoads(seat) >= 9) break;
                foreach (var nb in VertexGraph.GetAdjacentVertices(v))
                {
                    if (m.CountRoads(seat) >= 9) break;
                    var e = MatchController.NormalizeEdge(new HexMath.Edge(v, nb));
                    if (!m.State.Board.Roads.ContainsKey(e))
                        m.State.Board.Roads[e] = s.Owner;
                }
            }
            Assert.GreaterOrEqual(m.CountRoads(seat), 9);
            s.WoodBankTradesThisTurn = 0;
            Assert.AreEqual(2, m.BankRatio(seat, ResourceType.Wood));
        }

        [Test]
        public void V163_SunKingdom_CannotBeStolenFromOnASeven_KnightStillSteals()
        {
            var m = Game(CivilizationId.ForestFolk);
            int thief = m.State.CurrentSeat;
            var sun = m.State.Seats[(thief + 1) % 3];
            sun.Civilization = CivilizationId.SunKingdom;
            var h = IsolateTile(m, ResourceType.Brick, 8);
            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.Settlement, sun.Owner);
            sun.Hand = new ResourceBundle { Wood = 3 };
            m.State.Seats[thief].Hand = ResourceBundle.Zero;

            Roll(m, 7);
            Assert.IsTrue(m.State.RobberFromSeven);
            if (m.State.Phase == MatchPhase.Discard)
                m.State.PendingDiscards.Clear();
            m.State.Phase = MatchPhase.MoveRobber;
            CollectionAssert.Contains(m.RobberVictims(thief, h).ToList(), sun.Index);
            Ok(m, MatchCommand.Robber(thief, h, sun.Index));
            Assert.AreEqual(2, sun.Hand.Wood, "v164: robber can steal from Sun Kingdom");

            m.State.Phase = MatchPhase.Main;
            m.State.Current.DevCards.Add(MatchDevCard.Knight);
            Ok(m, MatchCommand.Simple(MatchCommandType.PlayKnight, thief));
            var knightHex = m.State.Board.Tiles.Keys.First(t => !t.Equals(h) && m.RobberVictims(thief, t).Contains(sun.Index));
            Ok(m, MatchCommand.Robber(thief, knightHex, sun.Index));
            Assert.AreEqual(1, sun.Hand.Wood, "Knight still steals from Sun Kingdom");
        }

        [Test]
        public void V163_Quartermaster_FirstKnightOrAlreadyPlayedGivesOneGrain()
        {
            var m = Game(CivilizationId.ForestFolk);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            s.Trait = MatchTraitId.Quartermaster;
            s.Hand = ResourceBundle.Zero;
            s.DevCards.Clear();
            s.DevCards.Add(MatchDevCard.Knight);
            s.DevCards.Add(MatchDevCard.Knight);
            m.State.Phase = MatchPhase.Main;
            Ok(m, MatchCommand.Simple(MatchCommandType.PlayKnight, seat));
            Assert.AreEqual(1, s.Hand.Wheat, "first Knight of the game is uniquely most");
            m.State.Phase = MatchPhase.Main;
            s.PlayedDevCardThisTurn = false;
            Ok(m, MatchCommand.Simple(MatchCommandType.PlayKnight, seat));
            Assert.AreEqual(1, s.Hand.Wheat, "second Knight gives nothing more");

            var late = Game(CivilizationId.ForestFolk);
            var p = late.State.Current;
            p.Trait = MatchTraitId.None;
            p.KnightsPlayed = 1;
            late.State.Seats[(p.Index + 1) % 3].KnightsPlayed = 1;
            p.Hand = ResourceBundle.Zero;
            p.TraitOffer.Clear();
            p.TraitOffer.Add(MatchTraitId.Quartermaster);
            p.TraitOffer.Add(MatchTraitId.Granary);
            late.State.Phase = MatchPhase.TraitPick;
            late.State.CurrentSeat = p.Index;
            Ok(late, MatchCommand.PickTrait(p.Index, MatchTraitId.Quartermaster));
            Assert.AreEqual(0, p.Hand.Wheat, "tied for most Knights: no Grain yet");
            Assert.IsFalse(p.QuartermasterArmyGrainTaken);
            late.State.CurrentSeat = p.Index;
            late.State.Phase = MatchPhase.Main;
            p.DevCards.Add(MatchDevCard.Knight);
            p.PlayedDevCardThisTurn = false;
            Ok(late, MatchCommand.Simple(MatchCommandType.PlayKnight, p.Index));
            Assert.AreEqual(1, p.Hand.Wheat, "pulling ahead on Knights gives 1 Grain");
            Assert.IsTrue(p.QuartermasterArmyGrainTaken);
        }

        [Test]
        public void V164_SunKingdom_ChoosesStolenCard_WhenHandHasSeveralResources()
        {
            var m = Game(CivilizationId.ForestFolk);
            int thief = m.State.CurrentSeat;
            var sun = m.State.Seats[(thief + 1) % 3];
            sun.Civilization = CivilizationId.SunKingdom;
            var h = IsolateTile(m, ResourceType.Brick, 8);
            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.Settlement, sun.Owner);
            sun.Hand = new ResourceBundle { Wood = 1, Brick = 1 };
            m.State.Seats[thief].Hand = ResourceBundle.Zero;
            m.State.Phase = MatchPhase.MoveRobber;
            m.State.ResumePhase = MatchPhase.Main;
            Ok(m, MatchCommand.Robber(thief, h, sun.Index));
            Assert.AreEqual(MatchPhase.StealPick, m.State.Phase);
            Assert.AreEqual(sun.Index, m.State.ActingSeat);
            Ok(m, MatchCommand.StolenPick(sun.Index, ResourceType.Brick));
            Assert.AreEqual(0, sun.Hand.Brick);
            Assert.AreEqual(1, sun.Hand.Wood);
            Assert.AreEqual(1, m.State.Seats[thief].Hand.Brick);
            Assert.AreEqual(MatchPhase.Main, m.State.Phase);
        }

        [Test]
        public void V163_HarbourPilot_CityPaysTwo()
        {
            var m = Raw();
            foreach (var seat in m.State.Seats)
            {
                seat.Civilization = CivilizationId.None;
                seat.Trait = MatchTraitId.None;
                seat.Hand = ResourceBundle.Zero;
            }
            int pilot = m.State.CurrentSeat;
            m.State.Seats[pilot].Trait = MatchTraitId.HarbourPilot;
            m.State.Board.VertexBuildings.Clear();
            var port = m.State.Ports.First(p => p.SpecificResource.HasValue);
            foreach (var v in PortAccess.ServedVertices(m.State.Board, port))
                m.State.Board.VertexBuildings[v] = (BuildingType.City, m.State.Seats[pilot].Owner);
            foreach (var t in m.State.Board.Tiles.Values)
                if (t.NumberToken == 2)
                    t.NumberToken = 8;
            Roll(m, 2);
            Assert.AreEqual(2, m.State.Seats[pilot].Hand[port.SpecificResource.Value]);
        }

        [Test]
        public void V163_Quests_SeaMaster_DevExpert_Metropolis_SixHarvests_Highway_HarbourVp_CardCollector()
        {
            Assert.AreEqual("Six Harvests", MatchPartyLibrary.Quest(MatchQuestId.Diverse).Name);
            Assert.AreEqual("Harbour VP", MatchPartyLibrary.Quest(MatchQuestId.TwinHarbours).Name);
            Assert.AreEqual(5, MatchPartyLibrary.Quest(MatchQuestId.RoadBuilder).Target);
            Assert.AreEqual(4, MatchPartyLibrary.Quest(MatchQuestId.GrandArmy).Target);
            Assert.AreEqual(4, MatchPartyLibrary.Quest(MatchQuestId.Metropolis).Target);
            Assert.AreEqual(6, MatchPartyLibrary.Quest(MatchQuestId.OreBaron).Target);

            var m = Game(CivilizationId.ForestFolk, fishermen: true);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            m.State.Board.VertexBuildings.Clear();
            var lake = m.LakeCorners();
            m.State.Board.VertexBuildings[lake[0]] = (BuildingType.City, s.Owner);
            m.State.Board.VertexBuildings[lake[1]] = (BuildingType.Settlement, s.Owner);
            Assert.AreEqual(2, MatchPartyLibrary.WaterBuildingCount(m, seat), "city counts as 1 building, not 2 VP");
            Assert.IsFalse(MatchPartyLibrary.Quest(MatchQuestId.Harbourmaster).IsComplete(m, seat));
            m.State.Board.VertexBuildings[lake[2]] = (BuildingType.Settlement, s.Owner);
            Assert.IsTrue(MatchPartyLibrary.Quest(MatchQuestId.Harbourmaster).IsComplete(m, seat));

            s.DevCardsBought = 3;
            Assert.IsFalse(MatchPartyLibrary.Quest(MatchQuestId.GrandArmy).IsComplete(m, seat));
            s.DevCardsBought = 4;
            Assert.IsTrue(MatchPartyLibrary.Quest(MatchQuestId.GrandArmy).IsComplete(m, seat));
        }

        [Test]
        public void V163_SinglePlayer_MerchantDayEight_ForestNineRoads_SunSevenSteal()
        {
            var g = new GameController(163, MapSize.Small);
            var st = g.State;
            st.Civilization = CivilizationId.MerchantRepublic;
            st.Leader = CivilizationLibrary.Get(CivilizationId.MerchantRepublic).Leader;
            st.Board.DayNumber = 7;
            st.Ports.Clear();
            Assert.AreEqual(3, CatanRoguelike.Core.Trade.BankTradeCalculator.GetGiveRateForResource(st, PlayerId.Human, ResourceType.Wood));
            st.Board.DayNumber = 8;
            Assert.AreEqual(2, CatanRoguelike.Core.Trade.BankTradeCalculator.GetGiveRateForResource(st, PlayerId.Human, ResourceType.Wood));

            st.Civilization = CivilizationId.ForestFolk;
            st.Leader = CivilizationLibrary.Get(CivilizationId.ForestFolk).Leader;
            st.ForestWoodTradeDay = 0;
            foreach (var e in st.Board.Tiles.Keys.SelectMany(h => Enumerable.Range(0, 6)
                         .Select(c => VertexGraph.GetEdgeBetween(
                             VertexGraph.Canonicalize(new HexMath.Vertex(h, c)),
                             VertexGraph.Canonicalize(new HexMath.Vertex(h, (c + 1) % 6))))).Distinct())
            {
                if (st.Board.Roads.Values.Count(o => o == PlayerId.Human) >= 9) break;
                st.Board.Roads[e] = PlayerId.Human;
            }
            Assert.GreaterOrEqual(st.Board.Roads.Values.Count(o => o == PlayerId.Human), 9);
            Assert.IsTrue(CivilizationRules.ForestFirstWoodAvailable(st, PlayerId.Human));

            st.Civilization = CivilizationId.SunKingdom;
            st.Phase = GamePhase.DayPlaceRobberSeven;
            st.PlayerInventory = new ResourceBundle { Wheat = 2 };
            st.AiInventory = new ResourceBundle();
            var hex = st.Board.Tiles.Values.First(t => !t.IsDesert).Coord;
            st.Board.VertexBuildings.Clear();
            st.Board.VertexBuildings[VertexGraph.Canonicalize(new HexMath.Vertex(hex, 0))] = (BuildingType.Settlement, PlayerId.Human);
            CollectionAssert.Contains(RobberSteal.GetVictimsOnHex(st, hex, PlayerId.Ai).ToList(), PlayerId.Human);
        }
    }
}
