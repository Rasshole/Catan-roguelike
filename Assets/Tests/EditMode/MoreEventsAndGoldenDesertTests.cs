using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Match;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public class MoreEventsAndGoldenDesertTests
    {
        private static MatchController AtMain(int seed = 12)
        {
            var match = new MatchController(MatchConfig.Create(3, 0, seed, partyRules: true));
            int guard = 0;
            while (!(match.State.Phase == MatchPhase.Main && match.State.CurrentSeat == 0) && guard++ < 5000)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            return match;
        }

        private static void Night(MatchController match, EventId ev)
        {
            int last = match.State.Seats.Count - 1;
            int guard = 0;
            while (!(match.State.Phase == MatchPhase.Main && match.State.CurrentSeat == last) && guard++ < 8000)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            match.State.ActiveTrade = null;
            match.State.EventDeck.Clear();
            match.State.EventDeckNatural = 0;
            match.State.EventDeck.Add(ev);
            Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.EndTurn, last)).Ok);
            guard = 0;
            while (match.State.ActiveEvent != ev && guard++ < 8000)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            Assert.AreEqual(ev, match.State.ActiveEvent);
        }

        [Test]
        public void ThisRoundEvents_SetVisibleRules()
        {
            var match = AtMain();
            Night(match, EventId.BrickBoom);
            Assert.IsTrue(match.State.BrickBoom);
            Night(match, EventId.BankClosed);
            Assert.IsTrue(match.State.BankClosed);
            Night(match, EventId.NoPlayerTrades);
            Assert.IsTrue(match.State.NoPlayerTrades);
            Night(match, EventId.FreeRoadEach);
            Assert.IsTrue(match.State.FreeRoadEach);
            Night(match, EventId.FirstHarvest);
            Assert.IsTrue(match.State.FirstHarvest);
        }

        [Test]
        public void PermanentEvents_RaiseThresholdsAndCosts()
        {
            var match = AtMain(19);
            Night(match, EventId.LongRoadEight);
            Assert.IsTrue(match.State.LongestRoadEight);
            Night(match, EventId.ArmyFour);
            Assert.IsTrue(match.State.ArmyNeedsFour);
            Night(match, EventId.HarbourFour);
            Assert.AreEqual(4, match.State.HarbourMasterNeed);
            Night(match, EventId.CostlySettlements);
            Assert.GreaterOrEqual(match.SettlementCostFor(0).Stone, 1);
            Night(match, EventId.NoSevens);
            Assert.IsTrue(match.State.NoSevens);
            Night(match, EventId.HighFish);
            Assert.AreEqual(5, match.FishPaid(4));
            Night(match, EventId.RobberOffReds);
            Assert.IsTrue(match.State.RobberOffReds);
        }

        [Test]
        public void BigEvents_AskEachPlayer()
        {
            var match = AtMain(27);
            Night(match, EventId.PickDevelopment);
            Assert.AreEqual(MatchPhase.EventChoice, match.State.Phase);
            Assert.IsTrue(match.Apply(MatchCommand.PickDev(0, MatchDevCard.Knight)).Ok);
            Night(match, EventId.ClockwiseFields);
            Assert.Greater(match.State.EventPulseTiles.Count, 0);
            Night(match, EventId.SharedHands);
            Night(match, EventId.Demolish);
            Assert.AreEqual(MatchController.ChoiceDemolish, match.State.EventChoiceKind);
        }

        [Test]
        public void GoldenDesert_OffByDefault_AndKeepsDesertWithFishermen()
        {
            var plain = MatchConfig.Create(3, 0, 4, partyRules: true);
            Assert.IsFalse(plain.GoldenDesert);
            var cfg = MatchConfig.Create(3, 0, 4, partyRules: true);
            cfg.Fishermen = true;
            cfg.GoldenDesert = true;
            var match = new MatchController(cfg);
            Assert.IsTrue(match.State.Board.Tiles.Values.Any(t => t.IsDesert));
            Assert.IsFalse(match.State.Board.LakeHex.HasValue);
            match.State.Round = 5;
            match.State.GetType();
            // Awakening is checked at the next night.
            Assert.IsFalse(match.State.GoldAwake);
        }

        [Test]
        public void NewEvents_HaveText()
        {
            foreach (var id in new[]
            {
                EventId.BrickBoom, EventId.DiscardOne, EventId.RobberHome, EventId.FreeRoadEach,
                EventId.CityGift, EventId.CityLoss, EventId.NoPlayerTrades, EventId.BankClosed,
                EventId.ExtraFish, EventId.RichToPoor, EventId.FirstHarvest, EventId.LongRoadEight,
                EventId.ArmyFour, EventId.HarbourFour, EventId.CostlySettlements, EventId.CostlyCities,
                EventId.RobberOffReds, EventId.NoSevens, EventId.HighFish, EventId.Demolish,
                EventId.ClockwiseFields, EventId.SharedHands, EventId.PickDevelopment
            })
            {
                var def = MatchPartyLibrary.Event(id);
                Assert.IsNotNull(def, id.ToString());
                Assert.IsNotEmpty(def.Description);
            }
        }
    }
}
