using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Shop;
using CatanRoguelike.Core.Yield;
using NUnit.Framework;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Tests
{
    /// <summary>v159: balance, round-3 traits, quest reworks, 6 settlements, Brickwrights removal.</summary>
    public partial class MatchLeadersV152Tests
    {
        [Test]
        public void V159_SunKingdomToughHideCombo_DiscardsHalfAboveSix_KeepsRobberImmunity()
        {
            var m = Game(CivilizationId.SunKingdom);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            s.Trait = MatchTraitId.ToughHide;

            Assert.IsFalse(m.IsRobberImmune(seat), "v160: combo removed");
            Assert.IsTrue(m.IsStealProtected(seat), "v165: Sun Kingdom cannot be stolen from");
            Assert.AreEqual(7, m.DiscardLimitFor(seat), "v160: normal discard threshold 7");

            s.Hand = new ResourceBundle { Wood = 7 };
            Assert.AreEqual(0, m.DiscardOwed(seat), "7 cards is safe");
            s.Hand = new ResourceBundle { Wood = 8 };
            Assert.AreEqual(4, m.DiscardOwed(seat), "8 cards discards 4");

            // Non-combo Tough Hide keeps normal limit 7
            s.Civilization = CivilizationId.ForestFolk;
            Assert.AreEqual(7, m.DiscardLimitFor(seat));
            s.Hand = new ResourceBundle { Wood = 7 };
            Assert.AreEqual(0, m.DiscardOwed(seat));
        }

        [Test]
        public void V159_ShepherdKingdom_FirstWoolTradeIsTwoToOne_FurtherThreeToOne_ResetsNextTurn()
        {
            var m = Game(CivilizationId.ShepherdKingdom);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            m.State.Board.VertexBuildings.Clear();
            m.State.Phase = MatchPhase.Main;
            s.Hand = new ResourceBundle { Sheep = 10 };

            Assert.AreEqual(2, m.BankRatio(seat, ResourceType.Sheep), "first Wool trade is 2:1");
            Assert.AreEqual(4, m.BankRatio(seat, ResourceType.Wood), "other resources stay 4:1");
            Ok(m, MatchCommand.Trade(seat, ResourceType.Sheep, ResourceType.Wood));
            Assert.AreEqual(8, s.Hand.Sheep);
            Assert.AreEqual(1, s.Hand.Wood);

            Assert.AreEqual(3, m.BankRatio(seat, ResourceType.Sheep), "second Wool trade same turn is 3:1");
            Ok(m, MatchCommand.Trade(seat, ResourceType.Sheep, ResourceType.Brick));
            Assert.AreEqual(5, s.Hand.Sheep);
            Assert.AreEqual(1, s.Hand.Brick);

            // Batch trade also respects 2 then 3
            s.WoolBankTradesThisTurn = 0;
            Assert.AreEqual(2, m.BankBatchCards(seat, new ResourceBundle { Sheep = 5 }), "5 Wool = 2 + 3 = 2 cards");

            // End turn and come back to this seat: resets to 2:1
            s.WoolBankTradesThisTurn = 1;
            Ok(m, MatchCommand.Simple(MatchCommandType.EndTurn, seat));
            Assert.AreEqual(0, s.WoolBankTradesThisTurn);
            Assert.AreEqual(2, m.BankRatio(seat, ResourceType.Sheep));
        }

        [Test]
        public void V159_MerchantRepublic_TwoGenericHarbours_MakeAllBankTradesTwoToOne()
        {
            var m = Raw();
            m.State.Current.Civilization = CivilizationId.MerchantRepublic;
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            m.State.Board.VertexBuildings.Clear();
            m.State.Phase = MatchPhase.Main;

            var genericPorts = m.State.Ports.Where(p => p.IsGeneric).Take(2).ToList();
            Assert.AreEqual(2, genericPorts.Count);

            // With 1 generic harbour: first trade 3:1, second trade 3:1
            m.State.Board.VertexBuildings[PortAccess.ServedVertices(m.State.Board, genericPorts[0])[0]] = (BuildingType.Settlement, s.Owner);
            Assert.AreEqual(3, m.BankRatio(seat, ResourceType.Wood));
            s.BankTradesThisTurn = 1;
            Assert.AreEqual(3, m.BankRatio(seat, ResourceType.Wood));

            // v163: from round 8 (State.Round >= 7), first trade is 2:1 and further trades are 3:1.
            m.State.Round = 7;
            s.BankTradesThisTurn = 0;
            foreach (var r in MatchController.AllResources)
                Assert.AreEqual(2, m.BankRatio(seat, r), "round 8+ first trade 2:1: " + r);
            s.BankTradesThisTurn = 1;
            foreach (var r in MatchController.AllResources)
                Assert.AreEqual(3, m.BankRatio(seat, r), "round 8+ further trades 3:1: " + r);
        }

        [Test]
        public void V159_Quartermaster_GivesOneGrainOnceOnLargestArmy_NotPerKnight()
        {
            var m = Game(CivilizationId.ForestFolk);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            s.Trait = MatchTraitId.Quartermaster;
            s.Hand = ResourceBundle.Zero;
            m.State.Phase = MatchPhase.Main;

            // Dev card still costs no Wool
            Assert.AreEqual(0, m.DevCardCostFor(seat).Sheep);

            // v161: each Knight played gives 1 random Ore, Grain or Wool (Largest Army Grain removed).
            for (int i = 0; i < 3; i++)
            {
                int before = s.Hand.Wheat;
                s.DevCards.Add(MatchDevCard.Knight);
                s.PlayedDevCardThisTurn = false;
                Ok(m, MatchCommand.Simple(MatchCommandType.PlayKnight, seat));
                m.State.Phase = MatchPhase.Main;
                m.RecomputeScores();
                int expected = i == 0 ? before + 1 : before;
                Assert.AreEqual(expected, s.Hand.Wheat, $"v164: Grain when uniquely ahead on Knights (i={i})");
            }
            Assert.AreEqual(seat, m.State.LargestArmySeat);
            Assert.AreEqual(1, s.Hand.Wheat, "v164: Grain once when first to lead in Knights");

            // Losing and regaining Largest Army does NOT give another Grain
            int other = (seat + 1) % m.State.Seats.Count;
            m.State.Seats[other].KnightsPlayed = 4;
            m.RecomputeScores();
            Assert.AreEqual(other, m.State.LargestArmySeat);
            s.KnightsPlayed = 5;
            m.RecomputeScores();
            Assert.AreEqual(seat, m.State.LargestArmySeat);
            Assert.AreEqual(1, s.Hand.Total, "v163: regaining Largest Army adds nothing extra");
        }

        [Test]
        public void V159_RoundThreeTraitPick_OccursAtStartOfRoundThree()
        {
            var m = new MatchController(MatchConfig.Create(3, 0, 15901, MapSize.Large, partyRules: true));
            // Advance through CivPick, Setup, and QuestPick
            int guard = 0;
            while (m.IsSetup || m.State.Phase == MatchPhase.CivPick || m.State.Phase == MatchPhase.QuestPick)
            {
                Assert.Less(guard++, 500);
                if (m.State.Phase == MatchPhase.QuestPick)
                    Assert.AreEqual(0, m.State.Current.TraitOffer.Count, "no traits at QuestPick");
                Ok(m, MatchRunner.PendingResponse(m) ?? MatchAi.ChooseCommand(m));
            }
            foreach (var s in m.State.Seats)
                Assert.AreEqual(MatchTraitId.None, s.Trait, "no traits during round 1");

            // Play until TraitPick starts
            while (m.State.Phase != MatchPhase.TraitPick && !m.IsOver && guard++ < 2500)
                Ok(m, MatchRunner.PendingResponse(m) ?? MatchAi.ChooseCommand(m));

            Assert.AreEqual(MatchPhase.TraitPick, m.State.Phase, "entered TraitPick");
            Assert.AreEqual(MatchController.TraitPickRound, m.State.Round, "start of round 3 (Round == 2)");

            // All 3 seats pick 1 of 2 traits
            for (int k = 0; k < 3; k++)
            {
                Assert.AreEqual(MatchPhase.TraitPick, m.State.Phase);
                var s = m.State.Seats[m.State.ActingSeat];
                Assert.AreEqual(2, s.TraitOffer.Count);
                Ok(m, MatchCommand.PickTrait(s.Index, s.TraitOffer[0]));
            }
            foreach (var s in m.State.Seats)
                Assert.AreNotEqual(MatchTraitId.None, s.Trait, "every seat has a trait after round 3 pick");
            Assert.AreNotEqual(MatchPhase.TraitPick, m.State.Phase);
        }

        [Test]
        public void V159_Quests_TownPlannerThreeCities_ExpansionSix_SettlementLimitSix()
        {
            var m = Game(CivilizationId.None);
            int seat = m.State.CurrentSeat;
            var owner = m.State.Seats[seat].Owner;
            m.State.Board.VertexBuildings.Clear();

            Assert.IsNull(MatchPartyLibrary.Quest(MatchQuestId.TownPlanner), "v162: Town Planner removed");
            var tp = MatchPartyLibrary.Quest(MatchQuestId.Metropolis);
            var ex = MatchPartyLibrary.Quest(MatchQuestId.Expansion);
            Assert.AreEqual(4, tp.Target);
            Assert.AreEqual(6, ex.Target);
            Assert.AreEqual(6, BuildingPieceLimits.MaxSettlements);

            var corners = m.State.Board.Tiles.Keys
                .SelectMany(h => Enumerable.Range(0, 6).Select(c => VertexGraph.Canonicalize(new Vertex(h, c))))
                .Distinct().Take(10).ToList();

            // Place 5 settlements -> Expansion not done yet, still 1 settlement left in supply
            for (int i = 0; i < 5; i++)
                m.State.Board.VertexBuildings[corners[i]] = (BuildingType.Settlement, owner);
            Assert.IsFalse(ex.IsComplete(m, seat), "5 buildings is not enough for Expansion (6)");
            Assert.AreEqual(1, BuildingPieceLimits.GetSettlementsRemaining(m.State.Board, owner), "can build a 6th settlement");

            // Place 6th settlement -> Expansion done, 0 settlements remaining
            m.State.Board.VertexBuildings[corners[5]] = (BuildingType.Settlement, owner);
            Assert.IsTrue(ex.IsComplete(m, seat));
            Assert.AreEqual(0, BuildingPieceLimits.GetSettlementsRemaining(m.State.Board, owner));

            // Town Planner: 3 cities only (clear settlements)
            m.State.Board.VertexBuildings.Clear();
            m.State.Board.VertexBuildings[corners[0]] = (BuildingType.City, owner);
            m.State.Board.VertexBuildings[corners[1]] = (BuildingType.City, owner);
            Assert.IsFalse(tp.IsComplete(m, seat));
            m.State.Board.VertexBuildings[corners[2]] = (BuildingType.City, owner);
            Assert.IsFalse(tp.IsComplete(m, seat), "v163: 3 cities without a settlement is not Metropolis");
            m.State.Board.VertexBuildings[corners[3]] = (BuildingType.Settlement, owner);
            Assert.IsTrue(tp.IsComplete(m, seat), "v163: 3 cities and 1 settlement completes Metropolis");
        }

        [Test]
        public void V159_BrickwrightsRemoved_NineLeadersTotal()
        {
            Assert.AreEqual(9, CivilizationLibrary.Pool.Count);
            Assert.AreEqual(8, CivilizationLibrary.Available(fishermen: false).Count);
            Assert.AreEqual(9, CivilizationLibrary.Available(fishermen: true).Count);
            Assert.IsFalse(CivilizationLibrary.Pool.Any(c => c.Name.Contains("Brickwright")));
        }
    }
}
