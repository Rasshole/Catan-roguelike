using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Shop;
using CatanRoguelike.Core.Trade;
using CatanRoguelike.Core.Yield;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public partial class MatchLeadersV152Tests
    {
        [Test]
        public void V162_SeaFolk_20_45_35_NoExtraTokenOrCounter_KeepsFishAi()
        {
            int c1 = 0, c2 = 0, c3 = 0;
            for (int r = 0; r < 100; r++)
            {
                int v = FishermenTokens.SeaFolkValue(r);
                if (v == 1) c1++; else if (v == 2) c2++; else if (v == 3) c3++;
            }
            Assert.AreEqual(20, c1);
            Assert.AreEqual(45, c2);
            Assert.AreEqual(35, c3);

            var m = Game(CivilizationId.SeaFolk, fishermen: true);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            s.FishTokens.Clear();
            s.LeaderProgress = 0;
            m.State.FishBag.Clear();
            for (int i = 0; i < 10; i++) m.State.FishBag.Add(1);

            Assert.IsNull(MatchPartyLibrary.LeaderCounterBadge(s));
            Assert.IsNull(MatchPartyLibrary.LeaderCounterDetail(s));

            for (int i = 0; i < 4; i++)
                CallV155(m, "DrawFishToken", seat);
            Assert.AreEqual(4, s.FishTokenCount, "No extra fish token every 2nd draw in v162.");

            // v161 AI fish-valuation fix kept
            var lakeV = m.LakeCorners().First();
            int seaScore = MatchAi.PlacementScore(m, lakeV, seat);
            s.Civilization = CivilizationId.ForestFolk;
            int forestScore = MatchAi.PlacementScore(m, lakeV, seat);
            Assert.Greater(seaScore, forestScore);
        }

        [Test]
        public void V162_MerchantRepublic_Round7Starts2To1FirstThen3To1()
        {
            var m = Game(CivilizationId.MerchantRepublic);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            m.State.Ports.Clear();
            s.BankTradesThisTurn = 0;

            m.State.Round = 5; // Display Round 6
            Assert.AreEqual(3, m.BankRatio(seat, ResourceType.Wood));
            s.BankTradesThisTurn = 1;
            Assert.AreEqual(4, m.BankRatio(seat, ResourceType.Wood));

            m.State.Round = 6; // Display Round 7
            s.BankTradesThisTurn = 0;
            Assert.AreEqual(2, m.BankRatio(seat, ResourceType.Wood));
            s.BankTradesThisTurn = 1;
            Assert.AreEqual(3, m.BankRatio(seat, ResourceType.Wood));
        }

        [Test]
        public void V162_HighlandClans_FirstTwoCitiesCostOneLessOre()
        {
            var m = Game(CivilizationId.HighlandClans);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            s.LeaderProgress = 0;
            Assert.AreEqual(2, m.CityCostFor(seat).Stone);
            Assert.AreEqual("0/2", MatchPartyLibrary.LeaderCounterBadge(s)?.text);

            s.LeaderProgress = 1;
            Assert.AreEqual(2, m.CityCostFor(seat).Stone);
            Assert.AreEqual("1/2", MatchPartyLibrary.LeaderCounterBadge(s)?.text);

            s.LeaderProgress = 2;
            Assert.AreEqual(3, m.CityCostFor(seat).Stone);
            Assert.AreEqual("2/2", MatchPartyLibrary.LeaderCounterBadge(s)?.text);
        }

        [Test]
        public void V162_ForestFolk_Every3rdRoadNoWood_AndTenRoadsUnlocks2To1WoodOncePerTurn()
        {
            var m = Game(CivilizationId.ForestFolk);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            m.State.Ports.Clear();
            s.Trait = MatchTraitId.None;
            s.LeaderProgress = 0;
            Assert.AreEqual(1, m.RoadCostFor(seat).Wood);
            Assert.AreEqual(1, m.SettlementCostFor(seat).Wood);

            s.LeaderProgress = 2;
            Assert.AreEqual(0, m.RoadCostFor(seat).Wood, "3rd post-setup road costs no Lumber.");
            Assert.AreEqual(1, m.SettlementCostFor(seat).Wood, "Settlements no longer get Forest Folk discount.");

            Assert.Less(m.CountRoads(seat), 10);
            Assert.AreEqual(4, m.BankRatio(seat, ResourceType.Wood));
            Assert.IsTrue(MatchPartyLibrary.LeaderCounterDetail(s, 7).Contains("roads 7/10"));

            // Add roads up to 10 total
            foreach (var v in m.State.Board.Tiles.Keys.SelectMany(h => Enumerable.Range(0, 6).Select(c => VertexGraph.Canonicalize(new HexMath.Vertex(h, c)))).Distinct())
            {
                if (m.CountRoads(seat) >= 10) break;
                foreach (var nb in VertexGraph.GetAdjacentVertices(v))
                {
                    if (m.CountRoads(seat) >= 10) break;
                    var e = MatchController.NormalizeEdge(new HexMath.Edge(v, nb));
                    if (!m.State.Board.Roads.ContainsKey(e))
                        m.State.Board.Roads[e] = s.Owner;
                }
            }
            Assert.GreaterOrEqual(m.CountRoads(seat), 10);
            s.WoodBankTradesThisTurn = 0;
            Assert.AreEqual(2, m.BankRatio(seat, ResourceType.Wood));
            Assert.AreEqual(4, m.BankRatio(seat, ResourceType.Brick));

            var h = default(ResourceBundle);
            h.Wood = 6;
            s.Hand = h;
            m.State.Phase = MatchPhase.Main;
            Assert.IsTrue(m.Apply(MatchCommand.Trade(seat, ResourceType.Wood, ResourceType.Stone)).Ok);
            Assert.AreEqual(4, s.Hand.Wood);
            Assert.AreEqual(1, s.WoodBankTradesThisTurn);
            Assert.AreEqual(4, m.BankRatio(seat, ResourceType.Wood), "Only 1st Lumber bank trade per turn is 2:1.");
        }

        [Test]
        public void V162_Quartermaster_1stAnd3rdKnightGiveGrain()
        {
            var m = Game(CivilizationId.ForestFolk);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            s.Trait = MatchTraitId.Quartermaster;
            s.Hand = default;
            s.DevCards.Clear();
            s.DevCards.Add(MatchDevCard.Knight);
            s.DevCards.Add(MatchDevCard.Knight);
            s.DevCards.Add(MatchDevCard.Knight);
            s.DevCards.Add(MatchDevCard.Knight);

            void PlayOneKnight()
            {
                m.State.Phase = MatchPhase.Main;
                s.PlayedDevCardThisTurn = false;
                Ok(m, MatchCommand.Simple(MatchCommandType.PlayKnight, seat));
                m.State.Phase = MatchPhase.Main;
            }

            PlayOneKnight();
            Assert.AreEqual(1, s.Hand.Wheat, "1st Knight gives 1 Grain.");
            PlayOneKnight();
            Assert.AreEqual(1, s.Hand.Wheat, "2nd Knight gives nothing.");
            PlayOneKnight();
            Assert.AreEqual(2, s.Hand.Wheat, "3rd Knight gives 1 Grain.");
            PlayOneKnight();
            Assert.AreEqual(2, s.Hand.Wheat, "4th Knight gives nothing.");
        }

        [Test]
        public void V162_Quests_UpdatedAndTownPlannerRemoved()
        {
            Assert.IsNull(MatchPartyLibrary.Quest(MatchQuestId.TownPlanner), "Town Planner removed.");
            Assert.AreEqual(13, MatchPartyLibrary.Quests.Count);
            Assert.AreEqual(3, MatchPartyLibrary.Quest(MatchQuestId.Harbourmaster).Target);
            Assert.AreEqual(5, MatchPartyLibrary.Quest(MatchQuestId.OreBaron).Target);
            Assert.AreEqual(2, MatchPartyLibrary.Quest(MatchQuestId.TwinHarbours).Target);
            Assert.AreEqual(3, MatchPartyLibrary.Quest(MatchQuestId.Metropolis).Target);
            Assert.AreEqual(8, MatchPartyLibrary.Quest(MatchQuestId.Highway).Target);
            Assert.AreEqual(5, MatchPartyLibrary.Quest(MatchQuestId.OreEmpire).Target);
            Assert.AreEqual(6, MatchPartyLibrary.Quest(MatchQuestId.Diverse).Target);

            // Harbour Road: harbour building connected to another own building via continuous road
            var m = Game(CivilizationId.ForestFolk);
            int seat = m.State.CurrentSeat;
            var owner = m.State.Seats[seat].Owner;
            m.State.Board.VertexBuildings.Clear();
            m.State.Board.Roads.Clear();
            var pv = VertexGraph.Canonicalize(m.State.Board.Tiles.Keys.SelectMany(h => Enumerable.Range(0, 6).Select(c => new HexMath.Vertex(h, c))).First());
            m.State.Ports.Clear();
            m.State.Ports.Add(new PortDefinition(pv));
            var nb1 = VertexGraph.Canonicalize(VertexGraph.GetAdjacentVertices(pv).First());
            var nb2 = VertexGraph.Canonicalize(VertexGraph.GetAdjacentVertices(nb1).First(v => !v.Equals(pv)));
            m.State.Board.VertexBuildings[pv] = (BuildingType.Settlement, owner);
            Assert.AreEqual(1, MatchPartyLibrary.HarbourConnectedToBuilding(m, seat));
            m.State.Board.VertexBuildings[nb2] = (BuildingType.Settlement, owner);
            Assert.AreEqual(1, MatchPartyLibrary.HarbourConnectedToBuilding(m, seat));
            m.State.Board.Roads[MatchController.NormalizeEdge(new HexMath.Edge(pv, nb1))] = owner;
            m.State.Board.Roads[MatchController.NormalizeEdge(new HexMath.Edge(nb1, nb2))] = owner;
            Assert.AreEqual(2, MatchPartyLibrary.HarbourConnectedToBuilding(m, seat));
        }
    }
}
