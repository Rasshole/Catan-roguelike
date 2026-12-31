using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Shop;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public partial class MatchLeadersV152Tests
    {
        [Test]
        public void V160_ExcludedTraitCombos_AreNeverOfferedOrAccepted()
        {
            Assert.IsFalse(MatchController.IsTraitAllowedFor(CivilizationId.SunKingdom, MatchTraitId.ToughHide));
            Assert.IsFalse(MatchController.IsTraitAllowedFor(CivilizationId.ForestFolk, MatchTraitId.RoadCrew));
            Assert.IsTrue(MatchController.IsTraitAllowedFor(CivilizationId.SunKingdom, MatchTraitId.RoadCrew));
            Assert.IsTrue(MatchController.IsTraitAllowedFor(CivilizationId.ForestFolk, MatchTraitId.ToughHide));

            for (int seed = 100; seed < 140; seed++)
            {
                var m = new MatchController(MatchConfig.Create(5, 0, seed, MapSize.Extended, partyRules: true));
                while (!m.IsOver && m.State.Phase != MatchPhase.TraitPick)
                {
                    var cmd = MatchAi.ChooseCommand(m);
                    Assert.IsTrue(m.Apply(cmd).Ok, $"{cmd}");
                }
                Assert.AreEqual(MatchPhase.TraitPick, m.State.Phase);
                while (m.State.Phase == MatchPhase.TraitPick)
                {
                    var seat = m.State.Seats[m.State.ActingSeat];
                    Assert.AreEqual(MatchPartyLibrary.TraitOfferSize, seat.TraitOffer.Count, $"seed {seed} seat {seat.Index}");
                    if (seat.Civilization == CivilizationId.SunKingdom)
                        CollectionAssert.DoesNotContain(seat.TraitOffer, MatchTraitId.ToughHide);
                    if (seat.Civilization == CivilizationId.ForestFolk)
                        CollectionAssert.DoesNotContain(seat.TraitOffer, MatchTraitId.RoadCrew);
                    var cmd = MatchAi.ChooseCommand(m);
                    Assert.IsTrue(m.Apply(cmd).Ok, $"{cmd}");
                }
            }
        }

        [Test]
        public void V160_ForestFolk_SharedCounterForRoadsAndSettlements_EveryThirdCostsNoWood()
        {
            var m = Game(CivilizationId.ForestFolk);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            s.LeaderProgress = 0;
            Assert.AreEqual(1, m.RoadCostFor(seat).Wood, "1st build normal");
            Assert.AreEqual(1, m.SettlementCostFor(seat).Wood, "1st build normal");
            s.LeaderProgress = 1;
            Assert.AreEqual(1, m.RoadCostFor(seat).Wood, "2nd build normal");
            Assert.AreEqual(1, m.SettlementCostFor(seat).Wood, "2nd build normal");
            s.LeaderProgress = 2;
            Assert.AreEqual(0, m.RoadCostFor(seat).Wood, "3rd road costs no Lumber in v162");
            Assert.AreEqual(1, m.SettlementCostFor(seat).Wood, "settlements do not get discount in v162");
        }

        [Test]
        public void V160_MerchantRepublic_AnyTwoHarbours_MakeAllBankTradesTwoToOne()
        {
            var m = Game(CivilizationId.MerchantRepublic);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            s.BankTradesThisTurn = 1;
            m.State.Board.VertexBuildings.Clear();
            Assert.AreEqual(4, m.BankRatio(seat, ResourceType.Stone));

            var vs = VerticesV155(m);
            m.State.Ports.Clear();
            var p1 = new PortDefinition(vs[0], ResourceType.Wood);
            var p2 = new PortDefinition(vs[1], ResourceType.Brick);
            m.State.Ports.Add(p1);
            m.State.Ports.Add(p2);
            m.State.Board.VertexBuildings[p1.Vertex] = (BuildingType.Settlement, s.Owner);
            Assert.AreEqual(4, m.BankRatio(seat, ResourceType.Stone), "only 1 harbour is not enough for non-matching resource");

            m.State.Board.VertexBuildings[p2.Vertex] = (BuildingType.Settlement, s.Owner);
            // v163: 2+ harbours rule removed; round 8+ gives 2:1 first trade and 3:1 further trades.
            m.State.Round = 7;
            s.BankTradesThisTurn = 0;
            foreach (var r in MatchController.AllResources)
                Assert.AreEqual(2, m.BankRatio(seat, r), $"v163 round 8+ first trade -> 2:1 for {r}");
        }

        [Test]
        public void V160_Prospector_TriggersOnRivalRolls_FromRoundSixOnly()
        {
            var m = Game(CivilizationId.None);
            IsolateTile(m, ResourceType.Wood, 8);
            int holder = m.State.CurrentSeat;
            int other = (holder + 1) % 3;
            m.State.Seats[holder].Trait = MatchTraitId.Prospector;
            m.State.Seats[holder].Hand = ResourceBundle.Zero;

            m.State.Round = 6;
            m.State.CurrentSeat = other;
            Roll(m, 9);
            Assert.AreEqual(0, m.State.Seats[holder].Hand.Total, "v165: round 7 rival roll does not trigger");

            m.State.Round = 7;
            m.State.CurrentSeat = other;
            Roll(m, 9);
            Assert.AreEqual(1, m.State.Seats[holder].Hand.Total, "v165: round 8 rival roll triggers Prospector");
            Roll(m, 9);
            Assert.AreEqual(1, m.State.Seats[holder].Hand.Total, "still at most once per round");
        }

        [Test]
        public void V160_Quests_Harbourmaster_Knighthood_CardCollector_Highway_Metropolis_AndRemoved()
        {
            Assert.AreEqual(13, MatchPartyLibrary.Quests.Count);
            Assert.IsNull(MatchPartyLibrary.Quest(MatchQuestId.Sprawl));
            Assert.IsNull(MatchPartyLibrary.Quest(MatchQuestId.MerchantPrince));
            Assert.AreEqual("Card Collector", MatchPartyLibrary.Quest(MatchQuestId.GrandArmy).Name);

            var m = Game(CivilizationId.None, fishermen: true);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            bool Done(MatchQuestId id) => MatchPartyLibrary.Quest(id).IsComplete(m, seat);

            var lake = m.LakeCorners();
            m.State.Board.VertexBuildings.Clear();
            m.State.Board.VertexBuildings[lake[0]] = (BuildingType.Settlement, s.Owner);
            Assert.IsFalse(Done(MatchQuestId.Harbourmaster), "1 water building is not enough");
            m.State.Board.VertexBuildings[lake[1]] = (BuildingType.City, s.Owner);
            Assert.IsFalse(Done(MatchQuestId.Harbourmaster), "v163: 2 water buildings are not enough");
            m.State.Board.VertexBuildings[lake[2]] = (BuildingType.Settlement, s.Owner);
            Assert.IsTrue(Done(MatchQuestId.Harbourmaster), "v163: 3 water buildings complete Sea Master");

            s.KnightsPlayed = 0;
            s.DevCards.Clear();
            s.NewDevCards.Clear();
            s.DevCards.Add(MatchDevCard.Knight);
            Assert.IsFalse(Done(MatchQuestId.Knighthood));
            s.NewDevCards.Add(MatchDevCard.Knight);
            Assert.IsTrue(Done(MatchQuestId.Knighthood), "2 in hand completes Knighthood");

            s.DevCardsBought = 0;
            s.Hand = new ResourceBundle { Sheep = 2, Wheat = 2, Stone = 2 };
            for (int i = 0; i < 2; i++)
                Ok(m, MatchCommand.Simple(MatchCommandType.BuyDevCard, seat));
            Assert.AreEqual(2, s.DevCardsBought);
            Assert.IsFalse(Done(MatchQuestId.GrandArmy));
            s.SetFishTokens(3, 3, 2);
            Ok(m, MatchCommand.SpendFish(seat, MatchController.FishSpendDevCard));
            Assert.AreEqual(3, s.DevCardsBought);
            Assert.IsFalse(Done(MatchQuestId.GrandArmy), "v163: 3 dev cards is not enough");
            s.Hand = new ResourceBundle { Sheep = 1, Wheat = 1, Stone = 1 };
            Ok(m, MatchCommand.Simple(MatchCommandType.BuyDevCard, seat));
            Assert.AreEqual(4, s.DevCardsBought);
            Assert.IsTrue(Done(MatchQuestId.GrandArmy), "v163: 4 dev cards (including fish) completes Card Collector");

            Assert.AreEqual(8, MatchPartyLibrary.Quest(MatchQuestId.Highway).Target);
        }
    }
}
