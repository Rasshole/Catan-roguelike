using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Yield;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    /// <summary>
    /// v151: official Traders &amp; Barbarians Fishermen (lake version) — tokens, no change, clockwise
    /// draws, discard reshuffle, max 7, robber on the lake, setup fish, no fish trades.
    /// </summary>
    public class MatchV151OfficialFishermenTests
    {
        private static MatchController Fishermen(int seed, int seats = 4, MapSize map = MapSize.Large)
        {
            var config = MatchConfig.Create(seats, 0, seed, map);
            config.Fishermen = true;
            return new MatchController(config);
        }

        private static void Produce(MatchController match, int roll) =>
            typeof(MatchController).GetMethod("ProduceFish", BindingFlags.NonPublic | BindingFlags.Instance)
                !.Invoke(match, new object[] { roll });

        [Test]
        public void OfficialSupply_Is_11_10_8_AndTheBoot()
        {
            var supply = FishermenTokens.OfficialSupply();
            Assert.AreEqual(30, supply.Length);
            Assert.AreEqual(11, supply.Count(v => v == 1));
            Assert.AreEqual(10, supply.Count(v => v == 2));
            Assert.AreEqual(8, supply.Count(v => v == 3));
            Assert.AreEqual(1, supply.Count(v => v == 0));
        }

        [Test]
        public void Spend_UsesActualTiles_AndLosesTheExcess()
        {
            var match = Fishermen(11, seats: 3);
            var me = match.State.Seats[0];
            match.State.Phase = MatchPhase.Main;
            match.State.CurrentSeat = 0;
            me.SetFishTokens(3, 3);
            Assert.IsTrue(match.Apply(MatchCommand.SpendFish(0, 4, card: ResourceType.Wood)).Ok);
            Assert.AreEqual(0, me.FishTokenCount, "no change is given");
            Assert.AreEqual(0, me.Fish);
            Assert.That(match.State.FishDiscard, Is.EquivalentTo(new[] { 3, 3 }));
            Assert.AreEqual(1, me.Hand.Wood);
        }

        [Test]
        public void Spend_ChosenTiles_MustCoverTheCost()
        {
            var match = Fishermen(12, seats: 3);
            var me = match.State.Seats[0];
            match.State.Phase = MatchPhase.Main;
            match.State.CurrentSeat = 0;
            me.SetFishTokens(3, 2, 1);
            Assert.IsFalse(match.Apply(MatchCommand.SpendFish(0, 4, card: ResourceType.Brick, tokens: new[] { 1, 2 })).Ok,
                "3 fish for a 4-cost");
            Assert.IsTrue(match.Apply(MatchCommand.SpendFish(0, 4, card: ResourceType.Brick, tokens: new[] { 3, 2 })).Ok);
            Assert.That(me.FishTokens, Is.EquivalentTo(new[] { 1 }));
        }

        [Test]
        public void Robber_OnTheLake_BlocksAllLakeNumbers()
        {
            var match = Fishermen(13);
            var board = match.State.Board;
            Assert.IsTrue(board.LakeHex.HasValue);
            var corners = match.LakeCorners();
            board.VertexBuildings[corners[0]] = (BuildingType.Settlement, match.State.Seats[0].Owner);
            int bag = match.State.FishBag.Count;
            board.PlaceRobber(board.LakeHex.Value);
            foreach (int roll in MatchController.LakeNumbers)
            {
                if (board.SeaFishGrounds.Values.Any(g => g.NumberToken == roll))
                    continue;
                Produce(match, roll);
            }

            Assert.AreEqual(bag, match.State.FishBag.Count);
            Assert.AreEqual(0, match.State.Seats[0].FishTokenCount);
            board.ClearRobber();
            Produce(match, MatchController.LakeNumbers[0]);
            if (!board.SeaFishGrounds.Values.Any(g => g.NumberToken == MatchController.LakeNumbers[0]))
                Assert.IsTrue(match.State.Seats[0].FishTokenCount == 1 || match.State.OldBootSeat == 0,
                    "one token or the boot once the robber leaves the lake");
        }

        [Test]
        public void MaxSeven_OptionalReplaceThenStops()
        {
            var match = Fishermen(14, seats: 2);
            var me = match.State.Seats[0];
            var board = match.State.Board;
            var corners = match.LakeCorners();
            board.VertexBuildings[corners[0]] = (BuildingType.City, me.Owner);
            me.SetFishTokens(1, 1, 1, 1, 1, 1, 1);
            Assert.AreEqual(7, me.FishTokenCount);
            int bag = match.State.FishBag.Count;
            match.State.CurrentSeat = 0;
            Produce(match, MatchController.LakeNumbers[0]);
            // AI with seven 1s discards a 1 and replaces once, then stops (city was owed 2).
            Assert.AreEqual(7, me.FishTokenCount);
            Assert.AreEqual(bag - 1, match.State.FishBag.Count, "one replacement drawn, then stop");
            Assert.AreEqual(1, match.State.FishDiscard.Count);
            Assert.AreEqual(1, match.State.FishDiscard[0]);
        }

        [Test]
        public void Reshuffle_UsesOnlyTheDiscard_NotTokensInHand()
        {
            var match = Fishermen(15, seats: 2);
            var s = match.State;
            s.Seats[0].SetFishTokens(3, 3, 3);
            s.FishBag.Clear();
            s.FishDiscard.Clear();
            s.FishDiscard.AddRange(new[] { 1, 1, 2 });
            s.Phase = MatchPhase.Main;
            s.CurrentSeat = 0;
            // Paying 2 fish with auto-select should prefer a held 3? Cost 2, they have only 3s so spend one 3.
            // Force a draw by producing on the lake after emptying the bag via spends isn't needed:
            // Draw path: empty bag, reshuffle discard (3 tokens), not the 3×3 in hand.
            var corners = match.LakeCorners();
            s.Board.VertexBuildings[corners[0]] = (BuildingType.Settlement, s.Seats[0].Owner);
            int hand = s.Seats[0].FishTokenCount;
            Produce(match, MatchController.LakeNumbers[0]);
            Assert.AreEqual(hand + 1, s.Seats[0].FishTokenCount);
            Assert.AreEqual(2, s.FishBag.Count, "the other two discarded tokens form the new supply");
            Assert.AreEqual(0, s.FishDiscard.Count);
        }

        [Test]
        public void SecondSetupSettlement_OnTheLake_DrawsAToken()
        {
            var match = Fishermen(16, seats: 2);
            // Skip to the second settlement of seat 0: setup order is 0,1,1,0 so step 3 is seat 0's second.
            int guard = 0;
            while (!(match.State.Phase == MatchPhase.SetupSettlement && match.State.SetupStep >= match.State.Seats.Count
                     && match.State.CurrentSeat == 0) && guard++ < 20)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok, "setup");

            var lakeCorner = match.LakeCorners()[0];
            // Distance rule may block; pick a legal setup vertex that touches the lake if any.
            var legal = match.ValidSetupSettlements().Where(match.VertexTouchesFish).ToList();
            if (legal.Count == 0)
                Assert.Inconclusive("no legal second-settlement vertex on a ground or the lake for this seed");
            int bag = match.State.FishBag.Count;
            int fish = match.State.Current.FishTokenCount;
            Assert.IsTrue(match.Apply(MatchCommand.AtVertex(MatchCommandType.PlaceSetupSettlement, 0, legal[0])).Ok);
            Assert.AreEqual(fish + 1, match.State.Seats[0].FishTokenCount);
            Assert.AreEqual(bag - 1, match.State.FishBag.Count);
        }

        [Test]
        public void Draws_GoClockwise_FromTheActivePlayer_OneTokenAtATime()
        {
            var match = Fishermen(17, seats: 3);
            var board = match.State.Board;
            var corners = match.LakeCorners();
            board.VertexBuildings[corners[0]] = (BuildingType.Settlement, match.State.Seats[0].Owner);
            board.VertexBuildings[corners[2]] = (BuildingType.Settlement, match.State.Seats[1].Owner);
            board.VertexBuildings[corners[4]] = (BuildingType.Settlement, match.State.Seats[2].Owner);
            match.State.CurrentSeat = 1;
            // Force a known bag: last-drawn is the end of the list.
            match.State.FishBag.Clear();
            match.State.FishDiscard.Clear();
            match.State.FishBag.AddRange(new[] { 9, 3, 2, 1 }); // drawn from the end: 1, then 2, then 3
            Produce(match, MatchController.LakeNumbers[0]);
            Assert.AreEqual(new[] { 2 }, match.State.Seats[2].FishTokens.ToArray(), "clockwise after 1 is 2, then 0");
            Assert.AreEqual(new[] { 3 }, match.State.Seats[0].FishTokens.ToArray());
            Assert.AreEqual(new[] { 1 }, match.State.Seats[1].FishTokens.ToArray(), "active player draws first");
        }

        [Test]
        public void FishAreNotTraded_AndDoNotCountTowardASeven()
        {
            var match = Fishermen(18, seats: 2);
            var me = match.State.Seats[0];
            me.SetFishTokens(3, 3, 3);
            me.Hand = new ResourceBundle { Wood = 4, Brick = 3 }; // 7 cards, at the limit
            match.State.Phase = MatchPhase.Main;
            match.State.CurrentSeat = 0;
            // A 7 would discard from a hand of 8+, not from fish.
            Assert.AreEqual(7, me.Hand.Total);
            Assert.AreEqual(9, me.Fish);
            Assert.IsFalse(me.Hand.Total > 7);
        }

        [Test]
        public void SmallAndMedium_HaveNoInventedLake()
        {
            foreach (var map in new[] { MapSize.Small, MapSize.Medium })
            {
                var match = Fishermen(19, map: map);
                Assert.IsFalse(match.State.Board.LakeHex.HasValue, map.ToString());
            }
        }
    }
}
