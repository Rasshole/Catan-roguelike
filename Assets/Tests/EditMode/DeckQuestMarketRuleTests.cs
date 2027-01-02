using System.Linq;
using System.Reflection;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using NUnit.Framework;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Tests
{
    public class DeckQuestMarketRuleTests
    {
        private static MatchController AtMain(int seed, bool shenanigans = true)
        {
            var cfg = MatchConfig.Create(3, 0, seed, partyRules: true);
            cfg.Shenanigans = shenanigans;
            var match = new MatchController(cfg);
            int guard = 0;
            while (!(match.State.Phase == MatchPhase.Main && match.State.CurrentSeat == 0) && guard++ < 5000)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            return match;
        }

        [Test]
        public void BlockedCity_ProducesOneResource_LikeASettlement()
        {
            var match = AtMain(61);
            var building = match.State.Board.VertexBuildings.First(kv => MatchSeats.ToSeat(kv.Value.owner) == 1);
            match.State.Board.VertexBuildings[building.Key] = (BuildingType.City, building.Value.owner);
            var tile = match.State.Board.Tiles.Values.First(t =>
                !t.IsDesert && t.NumberToken.HasValue && t.Coord != match.State.Board.RobberTile
                && Touches(building.Key, t.Coord));
            var produce = typeof(MatchController).GetMethod("Produce", BindingFlags.NonPublic | BindingFlags.Instance);
            var open = (ResourceBundle[])produce.Invoke(match, new object[] { tile.NumberToken.Value });
            match.State.Seats[0].Sabotage.Add(MatchSabotageKind.BlockedCity);
            Assert.IsTrue(match.Apply(MatchCommand.SabotageCity(0, 1, building.Key)).Ok);
            Assert.That(MatchController.SabotageText(MatchSabotageKind.BlockedCity), Does.Contain("only 1 resource"));
            var blocked = (ResourceBundle[])produce.Invoke(match, new object[] { tile.NumberToken.Value });
            Assert.AreEqual(open[1][tile.Resource] - 1, blocked[1][tile.Resource]);
        }

        [Test]
        public void SpoiledGrain_DiscardsTwoOrOneOrNone()
        {
            Assert.That(MatchController.SabotageText(MatchSabotageKind.SpoiledGrain), Does.Contain("2 Grain"));
            AssertGrainLoss(2, 2);
            AssertGrainLoss(1, 1);
            AssertGrainLoss(0, 0);
        }

        [Test]
        public void NightMarket_WithSabotageOff_NeverSellsASabotageCard()
        {
            for (int seed = 1; seed <= 12; seed++)
            {
                var match = AtMain(seed, shenanigans: false);
                int last = match.State.TurnOrder[match.State.TurnOrder.Count - 1];
                int guard = 0;
                while (!(match.State.Phase == MatchPhase.Main && match.State.CurrentSeat == last) && guard++ < 5000)
                    Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
                match.State.ActiveTrade = null;
                match.State.EventDeck.Clear();
                match.State.EventDeckNatural = 0;
                match.State.EventDeck.Add(EventId.NightMarket);
                Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.EndTurn, last)).Ok);
                guard = 0;
                while (match.State.Phase != MatchPhase.Auction && guard++ < 5000)
                    Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
                Assert.AreEqual(MatchPhase.Auction, match.State.Phase);
                Assert.AreNotEqual(MatchAuctionItem.SabotageCard, match.State.AuctionItem);
            }
        }

        [Test]
        public void BlackMarket_SellsARerollToken_WhenSabotageIsOff()
        {
            var cfg = MatchConfig.Create(3, 0, 27, partyRules: true);
            cfg.Shenanigans = false;
            var match = new MatchController(cfg);
            int guard = 0;
            while (match.State.Phase != MatchPhase.BlackMarket && guard++ < 4000)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            int seat = match.State.ActingSeat;
            match.State.Seats[seat].Hand = new ResourceBundle { Wood = 6 };
            Assert.IsTrue(match.CanBuyMarketReroll(seat));
            Assert.IsTrue(match.Apply(MatchCommand.MarketReroll(seat, new ResourceBundle { Wood = 5 })).Ok);
            Assert.AreEqual(1, match.State.Seats[seat].Rerolls);
        }

        private static void AssertGrainLoss(int held, int lost)
        {
            var match = AtMain(70 + held);
            match.State.Seats[0].Sabotage.Add(MatchSabotageKind.SpoiledGrain);
            int target = match.NextSeat(0);
            match.State.Seats[0].Sabotage.Add(MatchSabotageKind.SpoiledGrain);
            Assert.IsTrue(match.Apply(MatchCommand.Sabotage(0, MatchSabotageKind.SpoiledGrain, target)).Ok);
            match.State.ActiveTrade = null;
            Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.EndTurn, 0)).Ok);
            match.State.Seats[target].Hand = new ResourceBundle { Wheat = held };
            Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.RollDice, target)).Ok);
            Assert.That(match.State.Log, Has.Some.Contains(lost > 0 ? $"loses {lost} Grain" : "has no Grain to lose"));
        }

        private static bool Touches(Vertex vertex, HexCoord hex)
        {
            for (int corner = 0; corner < 6; corner++)
            {
                if (VertexGraph.Canonicalize(new Vertex(hex, corner)).Equals(vertex))
                    return true;
            }

            return false;
        }
    }
}
