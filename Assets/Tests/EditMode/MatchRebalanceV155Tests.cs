using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using CatanRoguelike.Core.Shop;
using CatanRoguelike.Core.Yield;
using NUnit.Framework;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Tests
{
    /// <summary>v155: all quests 1 VP, default 12 VP, Sea Folk fish odds, Merchant Republic first bank trade.</summary>
    public partial class MatchLeadersV152Tests
    {
        private static object CallV155(MatchController m, string method, params object[] args) =>
            typeof(MatchController).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(m, args);

        private static List<Vertex> VerticesV155(MatchController m) =>
            m.State.Board.Tiles.Keys.OrderBy(h => h.Q).ThenBy(h => h.R)
                .SelectMany(h => Enumerable.Range(0, 6).Select(c => Corner(h, c))).Distinct().ToList();

        private static void LayRoadV155(MatchController m, int seat, int length)
        {
            var b = m.State.Board;
            b.Roads.Clear();
            b.Ships.Clear();
            var hex = b.Tiles.Keys.First(h => Enumerable.Range(0, 6).All(c =>
                !b.VertexBuildings.ContainsKey(Corner(h, c)) || b.VertexBuildings[Corner(h, c)].owner == m.State.Seats[seat].Owner));
            for (int c = 0; c < length; c++)
                b.Roads[MatchController.NormalizeEdge(new HexMath.Edge(Corner(hex, c), Corner(hex, (c + 1) % 6)))] =
                    m.State.Seats[seat].Owner;
        }

        [Test]
        public void V155_EverySecretQuest_AwardsExactlyOneHiddenPoint()
        {
            Assert.AreEqual(13, MatchPartyLibrary.Quests.Count);
            foreach (var q in MatchPartyLibrary.Quests)
            {
                Assert.AreEqual(1, q.Points, q.Name);
                var m = Game(CivilizationId.None);
                var me = m.State.Current;
                me.Quest = q.Id;
                me.QuestDone = true;
                Assert.AreEqual(1, me.QuestVictoryPoints, q.Name);
                m.RecomputeScores();
                int hidden = me.VictoryPoints;
                me.QuestDone = false;
                m.RecomputeScores();
                Assert.AreEqual(hidden - 1, me.VictoryPoints, q.Name);
            }
        }

        [Test]
        public void V155_EasedQuests_CompleteOneStepEarlier()
        {
            var m = Game(CivilizationId.None);
            int seat = m.State.CurrentSeat;
            var me = m.State.Current;
            bool Done(MatchQuestId id) => MatchPartyLibrary.Quest(id).IsComplete(m, seat);

            me.KnightsPlayed = 0;
            me.DevCards.Clear();
            me.NewDevCards.Clear();
            me.DevCards.Add(MatchDevCard.Knight);
            me.NewDevCards.Add(MatchDevCard.Knight);
            Assert.IsTrue(Done(MatchQuestId.Knighthood), "v160: 2 Knights in hand completes Knighthood");
            me.DevCardsBought = 2;
            Assert.IsFalse(Done(MatchQuestId.GrandArmy), "v161: Card Collector needs 3 dev cards bought");
            me.DevCardsBought = 3;
            Assert.IsTrue(Done(MatchQuestId.GrandArmy));

            me.PlayerTrades = 6;
            Assert.IsFalse(Done(MatchQuestId.Trader));
            me.PlayerTrades = 7;
            Assert.IsTrue(Done(MatchQuestId.Trader), "v161: Trader needs 7 trades");
            Assert.IsNull(MatchPartyLibrary.Quest(MatchQuestId.MerchantPrince), "v160: Merchant Prince removed");

            var board = m.State.Board;
            board.VertexBuildings.Clear();
            var vs = VerticesV155(m);
            var h0 = VertexGraph.Canonicalize(vs[0]);
            var h1 = VertexGraph.Canonicalize(VertexGraph.GetAdjacentVertices(h0).First());
            var h2 = VertexGraph.Canonicalize(VertexGraph.GetAdjacentVertices(h1).First(v => !v.Equals(h0)));
            board.VertexBuildings[h0] = (BuildingType.Settlement, me.Owner);
            board.VertexBuildings[h2] = (BuildingType.Settlement, me.Owner);
            m.State.Ports.Add(new PortDefinition(h0));
            Assert.IsFalse(Done(MatchQuestId.TwinHarbours));
            board.Roads[MatchController.NormalizeEdge(new HexMath.Edge(h0, h1))] = me.Owner;
            board.Roads[MatchController.NormalizeEdge(new HexMath.Edge(h1, h2))] = me.Owner;
            Assert.IsTrue(Done(MatchQuestId.TwinHarbours));
            m.State.Ports.Clear();
            Assert.IsFalse(Done(MatchQuestId.TwinHarbours), "still needs a harbour");

            for (int i = 1; i < 6; i++)
                board.VertexBuildings[vs[i]] = (BuildingType.Settlement, me.Owner);
            Assert.IsNull(MatchPartyLibrary.Quest(MatchQuestId.Sprawl), "v160: Sprawl removed");
            LayRoadV155(m, seat, 6);
            Assert.IsTrue(Done(MatchQuestId.RoadBuilder), "v161: Highway (continuous road) needs 6");

            // Ten separate roads (v161 Road Builder = 10).
            board.Roads.Clear();
            board.Ships.Clear();
            var used = new HashSet<Vertex>();
            foreach (var h in board.Tiles.Keys.OrderBy(k => k.Q).ThenBy(k => k.R))
            {
                var a = Corner(h, 0);
                var c = Corner(h, 1);
                if (used.Contains(a) || used.Contains(c)) continue;
                used.Add(a);
                used.Add(c);
                board.Roads[MatchController.NormalizeEdge(new HexMath.Edge(a, c))] = me.Owner;
                if (board.Roads.Count == 7)
                {
                    Assert.IsFalse(Done(MatchQuestId.Highway));
                }
                if (board.Roads.Count == 8) break;
            }
            Assert.AreEqual(8, board.Roads.Count);
            Assert.AreEqual(1, MatchPartyLibrary.LongestRoad(m, seat));
            Assert.IsTrue(Done(MatchQuestId.Highway), "v162: Road Builder needs 8 roads/ships");
        }

        [Test]
        public void V155_DefaultWin_IsTwelve_ThirteenWithBoot_AndCustomTargetsRemain()
        {
            Assert.AreEqual(12, new MatchConfig().VictoryPoints);
            Assert.AreEqual(12, MatchConfig.Create(3, 0, 1).VictoryPoints);
            foreach (int custom in new[] { 0, 8, 10, 15 })
            {
                var m = Game(CivilizationId.None);
                if (custom != 0) m.State.Config.VictoryPoints = custom;
                int target = custom == 0 ? 12 : custom;
                int seat = m.State.CurrentSeat;
                var me = m.State.Current;
                Assert.AreEqual(target, m.VictoryTarget(seat));
                m.State.OldBootSeat = seat;
                Assert.AreEqual(target + 1, m.VictoryTarget(seat));
                m.State.OldBootSeat = -1;

                me.Quest = MatchQuestId.None;
                m.State.Board.VertexBuildings.Clear();
                m.State.Board.Roads.Clear();
                m.State.Board.Ships.Clear();
                me.KnightsPlayed = 0;
                me.DevCards.Clear();
                me.NewDevCards.Clear();

                void SetPoints(int n)
                {
                    me.DevCards.Clear();
                    for (int i = 0; i < n; i++) me.DevCards.Add(MatchDevCard.VictoryPoint);
                }

                // End turns check victory too; use a dev-card-only score on the current seat.
                SetPoints(target - 1);
                CallV155(m, "AfterBuild");
                Assert.IsFalse(m.IsOver, "one below the target");
                m.State.OldBootSeat = seat;
                SetPoints(target);
                CallV155(m, "AfterBuild");
                Assert.IsFalse(m.IsOver, "the boot holder needs one more");
                SetPoints(target + 1);
                CallV155(m, "AfterBuild");
                Assert.IsTrue(m.IsOver);
                Assert.AreEqual(seat, m.State.Winner);
            }
        }

        [Test]
        public void V155_SeaFolk_DrawsFollowWeightedOdds_AndPreserveSupply()
        {
            var mapping = new int[4];
            for (int i = 0; i < 100; i++) mapping[FishermenTokens.SeaFolkValue(i)]++;
            CollectionAssert.AreEqual(new[] { 0, 20, 45, 35 }, mapping);

            var m = Game(CivilizationId.SeaFolk, true);
            int seat = m.State.CurrentSeat;
            var me = m.State.Current;
            var counts = new int[4];
            const int n = 4000;
            for (int i = 0; i < n; i++)
            {
                me.FishTokens.Clear();
                m.State.FishBag.Clear();
                m.State.FishBag.Add(1); // the natural token is always a 1 here
                int v = (int)CallV155(m, "DrawFishToken", seat);
                CollectionAssert.AreEqual(new[] { v }, me.FishTokens);
                counts[v]++;
            }
            Assert.AreEqual(0.20, counts[1] / (double)n, 0.03);
            Assert.AreEqual(0.45, counts[2] / (double)n, 0.03);
            Assert.AreEqual(0.35, counts[3] / (double)n, 0.03);

            me.FishTokens.Clear();
            m.State.FishBag.Add(2);
            CallV155(m, "DrawFishToken", seat);
            int kept = me.FishTokens.Single();

            int other = (seat + 1) % 3;
            m.State.Seats[other].FishTokens.Clear();
            ulong rng = m.State.FishRng.State;
            foreach (int natural in new[] { 3, 2, 1 }) m.State.FishBag.Add(natural);
            Assert.AreEqual(1, (int)CallV155(m, "DrawFishToken", other));
            Assert.AreEqual(2, (int)CallV155(m, "DrawFishToken", other));
            Assert.AreEqual(3, (int)CallV155(m, "DrawFishToken", other));
            Assert.AreEqual(rng, m.State.FishRng.State, "other leaders do not re-roll");

            m.State.FishBag.Add(FishermenTokens.Boot);
            Assert.AreEqual(0, (int)CallV155(m, "DrawFishToken", seat));
            Assert.AreEqual(seat, m.State.OldBootSeat);
            Assert.AreEqual(13, m.VictoryTarget(seat));
            CollectionAssert.AreEqual(new[] { kept }, me.FishTokens);
            Assert.AreEqual(rng, m.State.FishRng.State, "the boot is not re-rolled");

            m.State.FishDiscard.Clear();
            Assert.AreEqual(0, (int)CallV155(m, "DrawFishToken", seat), "empty supply");
            Assert.AreEqual(1, me.FishTokens.Count);

            m.State.FishDiscard.Add(1);
            int recycled = (int)CallV155(m, "DrawFishToken", seat);
            Assert.That(recycled, Is.InRange(1, 3));
            Assert.AreEqual(2, me.FishTokens.Count);
            Assert.AreEqual(0, m.State.FishDiscard.Count);
            Assert.AreNotEqual(rng, m.State.FishRng.State);
        }

        [Test]
        public void V155_SeaFolk_SetupProductionAndReplacement_AllUseTheNewOdds()
        {
            var m = Game(CivilizationId.SeaFolk, true);
            int seat = m.State.CurrentSeat;
            var me = m.State.Current;
            foreach (var s in m.State.Seats) s.FishTokens.Clear();
            m.State.OldBootSeat = -1;

            Vertex fishing = VerticesV155(m).First(v => m.VertexTouchesFish(v));
            me.FishTokens.Clear();

            void Prepare(out int expected)
            {
                m.State.FishBag.Clear();
                m.State.FishBag.Add(1);
                var copy = new MatchRng { State = m.State.FishRng.State };
                expected = FishermenTokens.SeaFolkValue(copy.Next(100));
            }

            Prepare(out int setup);
            CallV155(m, "TryDrawSetupFish", seat, fishing);
            CollectionAssert.AreEqual(new[] { setup }, me.FishTokens, "setup");

            m.State.Board.VertexBuildings.Clear();
            m.State.Board.VertexBuildings[fishing] = (BuildingType.Settlement, me.Owner);
            int roll = new[] { 1, 2, 3, 4, 5, 6, 8, 9, 10, 11, 12 }
                .First(r => ((List<int>)CallV155(m, "FishDrawsForRoll", r)).Contains(seat));
            Prepare(out int production);
            ulong before = m.State.FishRng.State;
            CallV155(m, "ProduceFish", roll);
            Assert.AreEqual(2, me.FishTokens.Count);
            Assert.AreEqual(production, me.FishTokens.Last(), "production");
            Assert.AreNotEqual(before, m.State.FishRng.State);

            me.Kind = SeatKind.Human;
            me.SetFishTokens(1, 1, 2, 2, 2, 2, 2);
            Prepare(out int replacement);
            CallV155(m, "ProduceFish", roll);
            Assert.AreEqual(seat, m.State.FishReplaceSeat);
            Ok(m, MatchCommand.FishOverflow(seat, new[] { 1 }));
            Assert.AreEqual(7, me.FishTokens.Count);
            Assert.AreEqual(replacement, me.FishTokens.Last(), "replacement at 7");
            StringAssert.Contains($"drew a {replacement}.", string.Join("\n", m.State.Log));
        }

        [Test]
        public void V155_Merchant_KeepsBetterPorts_IgnoresFailedTrades_AndDiscountsOneBatchCard()
        {
            var m = Game(CivilizationId.MerchantRepublic);
            int seat = m.State.CurrentSeat;
            var me = m.State.Current;
            var v = m.State.Board.VertexBuildings.First(kv => kv.Value.owner == me.Owner).Key;
            m.State.Ports.Add(new PortDefinition(v, ResourceType.Wood));
            m.State.ActiveDecree = MatchDecreeId.None;
            Assert.AreEqual(2, m.BankRatio(seat, ResourceType.Wood));
            Assert.AreEqual(3, m.BankRatio(seat, ResourceType.Brick));

            int other = (seat + 1) % 3;
            Assert.AreEqual(4, m.BankRatio(other, ResourceType.Brick), "other leaders are unchanged");

            me.Hand = new ResourceBundle { Brick = 2, Wood = 10 };
            Assert.IsFalse(m.Apply(MatchCommand.Trade(seat, ResourceType.Brick, ResourceType.Stone)).Ok);
            Assert.IsFalse(m.Apply(MatchCommand.Trade(seat, ResourceType.Wood, ResourceType.Wood)).Ok);
            Assert.AreEqual(0, me.BankTradesThisTurn, "failed trades do not use the bonus");

            var give = new ResourceBundle { Brick = 7 };
            me.Hand = new ResourceBundle { Brick = 11, Wood = 2 };
            Assert.AreEqual(2, m.BankBatchCards(seat, give), "3 + 4");
            Assert.AreEqual(3, m.BankBatchCards(seat, new ResourceBundle { Brick = 11 }), "3 + 4 + 4");
            Assert.AreEqual(-1, m.BankBatchCards(seat, new ResourceBundle { Brick = 6 }), "not 3 + 3");
            Assert.AreEqual(0, me.BankTradesThisTurn, "planning does not use the bonus");
            Ok(m, MatchCommand.BankBatch(seat, give, new ResourceBundle { Stone = 2 }));
            Assert.AreEqual(2, me.BankTradesThisTurn);
            Assert.AreEqual(4, me.Hand.Brick);
            Assert.AreEqual(2, m.BankRatio(seat, ResourceType.Wood), "2:1 harbour remains");
            Assert.AreEqual(4, m.BankRatio(seat, ResourceType.Brick));

            // A first trade through a 2:1 port is still the first bank trade of the turn.
            me.BankTradesThisTurn = 0;
            Ok(m, MatchCommand.Trade(seat, ResourceType.Wood, ResourceType.Stone));
            Assert.AreEqual(0, me.Hand.Wood);
            Assert.AreEqual(4, m.BankRatio(seat, ResourceType.Brick));

            me.Trait = MatchTraitId.HarbourPilot;
            me.BankTradesThisTurn = 0;
            Assert.AreEqual(3, m.BankRatio(seat, ResourceType.Brick), "v156: Harbour Pilot no longer changes trade rates");
        }

        [Test]
        public void V155_MerchantAi_PlansOnlyOneDiscountedTrade()
        {
            var m = Game(CivilizationId.MerchantRepublic);
            int seat = m.State.CurrentSeat;
            var hand = new ResourceBundle { Wood = 15 };
            var goal = new ResourceBundle { Brick = 3 };
            var plan = typeof(MatchAi).GetMethod("PlanBankBatch", BindingFlags.Static | BindingFlags.NonPublic);
            var args = new object[] { m, seat, hand, goal };
            var command = (MatchCommand)plan.Invoke(null, args);
            Assert.IsNotNull(command);
            Assert.AreEqual(3, command.Request.Total);
            Assert.AreEqual(11, command.Offer.Wood);
            Assert.AreEqual(0, m.State.Current.BankTradesThisTurn);
        }

        [TestCase(8)]
        [TestCase(12)]
        [TestCase(15)]
        public void V155_OnlineLoopback_SeaFolkAndMerchant_HaveMatchingHashes(int victoryPoints)
        {
            LoopbackHub.Clear();
            const int seats = 5;
            var peers = new INetSession[seats];
            try
            {
                peers[0] = NetSessionFactory.HostLoopback("P1", seats, "v155-0");
                Assert.AreEqual(12, peers[0].DraftConfig.VictoryPoints, "online lobby default");
                peers[0].SetRules(c =>
                {
                    c.Seed = 155;
                    c.PartyRules = true;
                    c.Fishermen = true;
                    c.Shenanigans = false;
                    c.EventCards = false;
                    c.TurnTimer = false;
                    if (victoryPoints != 12) c.VictoryPoints = victoryPoints;
                });
                for (int i = 1; i < seats; i++)
                    peers[i] = NetSessionFactory.JoinLoopback(peers[0].JoinCode, "P" + (i + 1), "v155-" + i);
                foreach (var p in peers) p.SetReady(true);
                peers[0].StartMatch();
                var host = ((LoopbackSession)peers[0]).Runtime;
                var m = host.Match;
                Assert.AreEqual(victoryPoints, m.State.Config.VictoryPoints);

                int steps = 0;
                int checks = 0;
                while (!m.IsOver && steps < 5000)
                {
                    steps++;
                    var command = MatchAi.ChooseCommand(m);
                    if (m.State.Phase == MatchPhase.CivPick)
                    {
                        // Use normal picks, but prefer Sea Folk and Merchant whenever offered.
                        var chooser = m.State.Seats[m.State.ActingSeat];
                        if (chooser.CivOffer.Contains(CivilizationId.SeaFolk))
                            command = MatchCommand.PickCiv(chooser.Index, CivilizationId.SeaFolk);
                        else if (chooser.CivOffer.Contains(CivilizationId.MerchantRepublic))
                            command = MatchCommand.PickCiv(chooser.Index, CivilizationId.MerchantRepublic);
                    }
                    var result = host.SubmitFromSeat(command);
                    Assert.IsTrue(result.Ok, $"{command}: {result.Error}");
                    if (command.Type == MatchCommandType.BankTrade || command.Type == MatchCommandType.BankTradeBatch
                        || command.Type == MatchCommandType.PickCivilization)
                    {
                        for (int i = 0; i < seats; i++)
                        {
                            var view = MatchView.FromJson(host.ViewFor(i).ToJson());
                            Assert.AreEqual(m.State.ComputeHash(), view.StateHash);
                            Assert.IsTrue(view.HasNoHiddenLeaks(m.State, out string leak), leak);
                            var display = MatchViewSync.ForDisplay(view, m.State.Board);
                            foreach (var r in MatchController.AllResources)
                                Assert.AreEqual(m.BankRatio(i, r), display.BankRatio(i, r));
                            CollectionAssert.AreEqual(m.State.Seats[i].FishTokens, display.State.Seats[i].FishTokens);
                            checks++;
                        }
                    }
                }
                Assert.IsTrue(m.IsOver, "game finishes");
                Assert.Greater(checks, 0);
                CollectionAssert.Contains(m.State.Seats.Select(x => x.Civilization).ToArray(), CivilizationId.SeaFolk);
                CollectionAssert.Contains(m.State.Seats.Select(x => x.Civilization).ToArray(), CivilizationId.MerchantRepublic);

                MatchConfig ReplayConfig()
                {
                    var c = MatchConfig.Create(seats, seats, 155, m.State.Config.MapSize, partyRules: true);
                    c.Fishermen = true;
                    c.Shenanigans = false;
                    c.EventCards = false;
                    c.TurnTimer = false;
                    c.VictoryPoints = victoryPoints;
                    return c;
                }
                var replay = MatchController.Replay(ReplayConfig(), host.CommandLog);
                Assert.AreEqual(m.State.ComputeHash(), replay.State.ComputeHash());
                Assert.AreEqual(m.State.FishRng.State, replay.State.FishRng.State);
                CollectionAssert.AreEqual(
                    m.State.Seats.Select(s => string.Join(",", s.FishTokens)).ToArray(),
                    replay.State.Seats.Select(s => string.Join(",", s.FishTokens)).ToArray());
            }
            finally
            {
                foreach (var p in peers) p?.Dispose();
                LoopbackHub.Clear();
            }
        }
    }
}
