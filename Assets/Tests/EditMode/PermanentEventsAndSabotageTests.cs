using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Match;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public class PermanentEventsAndSabotageTests
    {
        private static MatchController AtMain(int seed = 21)
        {
            var match = new MatchController(MatchConfig.Create(3, 0, seed, partyRules: true));
            int guard = 0;
            while (!(match.State.Phase == MatchPhase.Main && match.State.CurrentSeat == 0) && guard++ < 5000)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            return match;
        }

        private static void Night(MatchController match, EventId ev)
        {
            int last = match.State.TurnOrder[match.State.TurnOrder.Count - 1];
            int guard = 0;
            while (!(match.State.Phase == MatchPhase.Main && match.State.CurrentSeat == last) && !match.IsOver && guard++ < 5000)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            if (match.IsOver)
                return;
            match.State.ActiveTrade = null;
            match.State.EventDeck.Clear();
            match.State.EventDeckNatural = 0;
            match.State.EventDeck.Add(ev);
            Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.EndTurn, last)).Ok);
            guard = 0;
            while (match.State.ActiveEvent != ev && guard++ < 5000)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            Assert.AreEqual(ev, match.State.ActiveEvent);
        }

        [Test]
        public void Blight_StartsWhenPlayed_AndLastsAFullRound()
        {
            var match = AtMain(31);
            match.State.Seats[0].Sabotage.Add(MatchSabotageKind.Blight);
            var hex = match.BlightTiles(1).First();
            Assert.IsTrue(match.Apply(MatchCommand.Sabotage(0, MatchSabotageKind.Blight, 1, hex)).Ok);
            Assert.IsNotNull(match.State.ActiveBlight);
            Assert.AreEqual(hex, match.State.ActiveBlight.Hex);
            int until = match.State.BlightUntil;
            Assert.AreEqual(match.State.TurnNumber + match.State.Seats.Count, until);
            match.State.ActiveTrade = null;
            for (int i = 0; i < match.State.Seats.Count; i++)
            {
                Assert.IsNotNull(match.State.ActiveBlight);
                int seat = match.State.CurrentSeat;
                if (match.State.Phase == MatchPhase.Roll)
                    Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.RollDice, seat)).Ok);
                if (match.State.Phase == MatchPhase.MoveRobber)
                    Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
                if (match.State.Phase == MatchPhase.Discard)
                    Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
                match.State.ActiveTrade = null;
                if (match.State.Phase == MatchPhase.Main)
                    Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.EndTurn, match.State.CurrentSeat)).Ok);
                while (match.State.Phase == MatchPhase.EventChoice || match.State.Phase == MatchPhase.SabotageChoice)
                    Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            }
            Assert.IsNull(match.State.ActiveBlight);
        }

        [Test]
        public void NewSabotageCards_HaveRuleText_AndPlay()
        {
            foreach (var kind in new[]
            {
                MatchSabotageKind.ClosedHarbour, MatchSabotageKind.BlockedCity, MatchSabotageKind.Toll,
                MatchSabotageKind.Spy, MatchSabotageKind.Tax, MatchSabotageKind.FalseTrail, MatchSabotageKind.EmptyCart
            })
            {
                Assert.IsNotEmpty(MatchController.SabotageName(kind));
                Assert.IsNotEmpty(MatchController.SabotageText(kind));
            }

            var match = AtMain(44);
            match.State.Seats[0].Sabotage.Add(MatchSabotageKind.ClosedHarbour);
            Assert.IsTrue(match.Apply(MatchCommand.Sabotage(0, MatchSabotageKind.ClosedHarbour, 1)).Ok);
            Assert.AreEqual(1, match.State.ClosedHarbourSeat);

            match.State.Seats[1].Hand = new ResourceBundle { Wood = 1, Brick = 1 };
            match.State.Seats[0].Sabotage.Add(MatchSabotageKind.Toll);
            Assert.IsTrue(match.Apply(MatchCommand.Sabotage(0, MatchSabotageKind.Toll, 1)).Ok);
            Assert.AreEqual(MatchPhase.SabotageChoice, match.State.Phase);
            int woodBefore = match.State.Seats[0].Hand.Wood;
            Assert.IsTrue(match.Apply(MatchCommand.PickResource(1, ResourceType.Wood)).Ok);
            Assert.AreEqual(0, match.State.Seats[1].Hand.Wood);
            Assert.AreEqual(woodBefore + 1, match.State.Seats[0].Hand.Wood);

            match.State.Seats[1].Hand = new ResourceBundle { Sheep = 2 };
            match.State.Seats[0].Sabotage.Add(MatchSabotageKind.Tax);
            var tax = MatchCommand.Sabotage(0, MatchSabotageKind.Tax, 1);
            tax.Receive = ResourceType.Stone;
            int sheep = match.State.Seats[0].Hand.Sheep;
            Assert.IsTrue(match.Apply(tax).Ok);
            Assert.AreEqual(1, match.State.Seats[1].Hand.Sheep);
            Assert.AreEqual(sheep + 1, match.State.Seats[0].Hand.Sheep);

            match.State.Seats[1].Hand = new ResourceBundle { Wheat = 1 };
            match.State.Seats[0].Sabotage.Add(MatchSabotageKind.Spy);
            Assert.IsTrue(match.Apply(MatchCommand.Sabotage(0, MatchSabotageKind.Spy, 1)).Ok);
            Assert.AreEqual(MatchPhase.SabotageChoice, match.State.Phase);
            Assert.IsTrue(match.Apply(MatchCommand.PickResource(0, ResourceType.Wheat)).Ok);
            Assert.AreEqual(0, match.State.Seats[1].Hand.Wheat);

            match.State.Seats[0].Sabotage.Add(MatchSabotageKind.EmptyCart);
            Assert.IsTrue(match.Apply(MatchCommand.Sabotage(0, MatchSabotageKind.EmptyCart, 1)).Ok);
            Assert.AreEqual(1, match.State.EmptyCartSeat);

            var trail = match.FalseTrailTiles(0, 1).ToList();
            if (trail.Count > 0)
            {
                match.State.Seats[0].Sabotage.Add(MatchSabotageKind.FalseTrail);
                Assert.IsTrue(match.Apply(MatchCommand.Sabotage(0, MatchSabotageKind.FalseTrail, 1)).Ok);
                Assert.IsTrue(trail.Contains(match.State.Board.RobberTile.Value));
            }
        }

        [Test]
        public void SpecialEvents_ChangeTheBoardOrRules_AndFirstEventIsNeverSpecial()
        {
            var match = AtMain(8);
            match.State.Config.VictoryPoints = 40;
            Assert.IsFalse(MatchController.IsSpecialEvent(match.State.ActiveEvent) && match.State.EventsDrawn == 1
                           && match.State.Round == 1);

            Night(match, EventId.ResourceSwap);
            Assert.Greater(match.State.EventPulseTiles.Count, 0);

            Night(match, EventId.NumberSwap);
            Night(match, EventId.WildSeven);
            Assert.IsTrue(match.State.WildSeven);
            Night(match, EventId.OpenHarbours);
            Assert.IsTrue(match.State.HarboursOpenThree);
            Night(match, EventId.RobberHangover);
            Assert.IsTrue(match.State.RobberHangover);
            Night(match, EventId.SettlementFirst);
            Assert.IsTrue(match.State.SettlementGate);
            Night(match, EventId.CostlyDevelopment);
            Assert.AreEqual(1, match.State.DevCostDelta);
            Night(match, EventId.CheapDevelopment);
            Assert.AreEqual(-1, match.State.DevCostDelta);
            Night(match, EventId.RerollNumber);
            Night(match, EventId.HotNumbers);
            Night(match, EventId.SilentResource);
            Assert.IsTrue(match.State.SilentResource.HasValue);
            Night(match, EventId.TwoForOne);
            Assert.AreEqual(2, match.State.CalmTradeRatio);
            Night(match, EventId.OneForOne);
            Assert.AreEqual(1, match.State.CalmTradeRatio);
            Night(match, EventId.SharedGift);
            Assert.AreEqual(MatchPhase.EventChoice, match.State.Phase);
            Assert.IsTrue(match.Apply(MatchCommand.PickResource(0, ResourceType.Wood)).Ok);

            match.State.TurnNumber = 7;
            Night(match, EventId.GreatReshuffle);
            Assert.AreEqual(EventId.GreatReshuffle, match.State.ActiveEvent);
        }

        [Test]
        public void HandUpgrades_StayCappedAtFive()
        {
            Assert.AreEqual(5, MatchController.HandUpgradeCap);
        }
    }
}
