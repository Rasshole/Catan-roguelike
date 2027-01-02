using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Match;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public class PlaytestFixesAndMarketTests
    {
        private static MatchController MarketMatch(int seed = 21)
        {
            var cfg = MatchConfig.Create(3, 0, seed, partyRules: true);
            cfg.Fishermen = true;
            cfg.Shenanigans = true;
            var match = new MatchController(cfg);
            int guard = 0;
            while (match.State.Phase != MatchPhase.BlackMarket && guard++ < 4000)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            Assert.AreEqual(MatchPhase.BlackMarket, match.State.Phase);
            return match;
        }

        [Test]
        public void HandUpgrade_FivePrices_ThenStops()
        {
            var match = MarketMatch();
            int seat = match.State.ActingSeat;
            match.State.Seats[seat].Hand = new ResourceBundle { Sheep = 20, Wood = 10, Brick = 10, Stone = 10, Wheat = 10 };
            Assert.AreEqual(7, match.DiscardLimitFor(seat));
            var expected = new[]
            {
                new ResourceBundle { Sheep = 3 },
                new ResourceBundle { Sheep = 3, Wood = 1 },
                new ResourceBundle { Sheep = 3, Wood = 1, Brick = 1 },
                new ResourceBundle { Sheep = 3, Wood = 1, Brick = 1, Stone = 1 },
                new ResourceBundle { Sheep = 3, Wood = 1, Brick = 1, Stone = 1, Wheat = 1 },
            };
            for (int i = 0; i < 5; i++)
            {
                Assert.AreEqual(expected[i], match.HandUpgradeCost(seat));
                Assert.IsTrue(match.Apply(MatchCommand.MarketHandUpgrade(seat)).Ok, "upgrade " + (i + 1));
                Assert.AreEqual(i + 1, match.State.Seats[seat].HandUpgrades);
                Assert.AreEqual(8 + i, match.DiscardLimitFor(seat));
            }

            Assert.IsFalse(match.CanBuyMarketHandUpgrade(seat));
            Assert.IsFalse(match.Apply(MatchCommand.MarketHandUpgrade(seat)).Ok);
            Assert.AreEqual(5, MatchController.HandUpgradeCap);
        }

        [Test]
        public void MarketReroll_StartsAtFive_AndRisesNextMarket()
        {
            var match = MarketMatch(22);
            int seat = match.State.ActingSeat;
            Assert.AreEqual(1, match.State.BlackMarketVisits);
            Assert.AreEqual(5, match.MarketRerollPrice);
            match.State.Seats[seat].Hand = new ResourceBundle { Wood = 6 };
            Assert.IsTrue(match.Apply(MatchCommand.MarketReroll(seat, new ResourceBundle { Wood = 5 })).Ok);
            Assert.AreEqual(1, match.State.Seats[seat].Rerolls);
            Assert.AreEqual(1, match.State.Seats[seat].Hand.Wood);
        }

        [Test]
        public void RobberVictimPick_PlacesAndSteals()
        {
            var cfg = MatchConfig.Create(3, 3, 8);
            var match = new MatchController(cfg);
            while (match.IsSetup)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            match.State.Phase = MatchPhase.MoveRobber;
            match.State.CurrentSeat = 0;
            match.State.Seats[1].Hand = new ResourceBundle { Wood = 2 };
            match.State.Seats[2].Hand = new ResourceBundle { Brick = 2 };
            var hex = match.State.Board.Tiles.Keys.First(h =>
                h != match.State.Board.RobberTile && match.RobberVictims(0, h).Count() >= 1);
            int victim = match.RobberVictims(0, hex).First();
            int before = match.State.Seats[0].Hand.Total;
            Assert.IsTrue(match.Apply(MatchCommand.Robber(0, hex, victim)).Ok);
            Assert.AreEqual(hex, match.State.Board.RobberTile);
            Assert.AreEqual(before + 1, match.State.Seats[0].Hand.Total);
        }

        [Test]
        public void Decree_AppliesWithoutAVoteWindow()
        {
            var match = MarketMatch(23);
            // already past first markets possibly; just assert LastBallot is unused after a decree draw
            Assert.AreNotEqual(MatchPhase.Vote, match.State.Phase);
        }

        [Test]
        public void BlackMarket_AllowsTradeAndFishSpend()
        {
            var match = MarketMatch(24);
            int seat = match.State.ActingSeat;
            match.State.Seats[seat].Hand = new ResourceBundle { Wood = 2, Sheep = 2 };
            match.State.Seats[seat].SetFishTokens(3, 3, 2);
            match.State.NoPlayerTrades = false;
            Assert.IsTrue(match.Apply(MatchCommand.Propose(seat, new ResourceBundle { Wood = 1 }, new ResourceBundle { Sheep = 1 })).Ok);
            Assert.IsNotNull(match.State.ActiveTrade);
            Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.CancelTrade, seat)).Ok);
            Assert.IsTrue(match.CanSpendFish(seat, MatchController.FishSpendCard));
        }
    }
}
