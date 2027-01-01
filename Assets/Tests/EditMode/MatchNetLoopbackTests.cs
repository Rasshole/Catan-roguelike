using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    /// <summary>
    /// v149 Phase 5: 2–5 virtual clients play a full party game over the in-memory loopback. The host hash
    /// matches a hot-seat / <see cref="MatchController.Replay"/> of the same log, and no hidden info appears
    /// in another seat's view.
    /// </summary>
    public class MatchNetLoopbackTests
    {
        [TearDown]
        public void TearDown() => LoopbackHub.Clear();

        [Test]
        public void Loopback_FullPartyGame_MatchesReplayHash_AndViewsStayPrivate(
            [Values(2, 3, 4, 5)] int seats)
        {
            int seed = 200 + seats;
            var map = seats >= 5 ? MapSize.Extended : MapSize.Large;
            var (log, hash) = ReferenceLog(seats, seed, map);
            PlayOverLoopback(seats, seed, map, log, hash);
        }

        [Test]
        public void Loopback_IslandsMap_CoversShipsAndStaysPrivate()
        {
            int seed = 1451;
            var (log, hash) = ReferenceLog(4, seed, MapSize.Islands);
            // v152: leader balance changed game flow; find a nearby deterministic Islands game with ships.
            while (!log.Any(c => c.Type == MatchCommandType.BuildShip || c.Type == MatchCommandType.MoveShip
                                 || c.Type == MatchCommandType.MovePirate) && seed < 1461)
                (log, hash) = ReferenceLog(4, ++seed, MapSize.Islands);
            Assert.IsTrue(log.Any(c => c.Type == MatchCommandType.BuildShip || c.Type == MatchCommandType.MoveShip
                                       || c.Type == MatchCommandType.MovePirate),
                $"the Islands reference game should involve ships or the pirate (seed {seed})");
            PlayOverLoopback(4, seed, MapSize.Islands, log, hash);
        }

        [Test]
        public void Loopback_AcrossSeeds_CoversTradesSevensBallotsFishAndSabotage()
        {
            var seen = new HashSet<MatchCommandType>();
            int checkedGames = 0;
            for (int seed = 401; seed <= 430 && !HasCoverage(seen); seed++)
            {
                var (log, hash) = ReferenceLog(4, seed, MapSize.Large);
                PlayOverLoopback(4, seed, MapSize.Large, log, hash);
                foreach (var c in log)
                    seen.Add(c.Type);
                checkedGames++;
            }

            Assert.Greater(checkedGames, 0);
            foreach (var need in new[]
                     {
                         MatchCommandType.PickCivilization, MatchCommandType.PickQuest,
                         MatchCommandType.ProposeTrade, MatchCommandType.RespondTrade,
                         MatchCommandType.Discard, MatchCommandType.RollDice
                     })
                Assert.IsTrue(seen.Contains(need), "missing " + need);
            Assert.IsTrue(seen.Contains(MatchCommandType.CastVote) || seen.Contains(MatchCommandType.PlaceBid)
                          || seen.Contains(MatchCommandType.PlaySabotage) || seen.Contains(MatchCommandType.BuyMarketSabotage),
                "a shenanigan (vote, bid or sabotage) should show up in the seed window");
            Assert.IsTrue(seen.Contains(MatchCommandType.SpendFish) || seen.Contains(MatchCommandType.FishForCard)
                          || seen.Contains(MatchCommandType.PassOldBoot),
                "a fish action should show up in the seed window");
        }

        [Test]
        public void Loopback_ReconnectsTheSameClientId_ToTheSameSeat()
        {
            var host = NetSessionFactory.HostLoopback("Rasmus", 3, "host-id");
            host.FillEmptySeatsWithAi();
            host.SetSeatKind(1, null);
            var guest = NetSessionFactory.JoinLoopback(host.JoinCode, "Freja", "freja-id");
            Assert.AreEqual(1, guest.LocalSeat);
            host.SetReady(true);
            guest.SetReady(true);
            guest.Dispose();
            Assert.IsFalse(host.LobbySeats[1].Connected);
            var back = NetSessionFactory.JoinLoopback(host.JoinCode, "Freja", "freja-id");
            Assert.AreEqual(1, back.LocalSeat);
            Assert.IsTrue(back.LobbySeats[1].Connected);
            back.Dispose();
            host.Dispose();
        }

        [Test]
        public void Relay_WithoutProjectId_ThrowsAClearMessage()
        {
            Environment.SetEnvironmentVariable(RelayNetSession.EnvVar, null);
            var ex = Assert.Throws<RelayUnavailableException>(() => NetSessionFactory.HostRelay("Rasmus"));
            StringAssert.Contains("Unity project ID", ex.Message);
            StringAssert.Contains("same Wi-Fi", ex.Message);
        }

        private static (List<MatchCommand> log, ulong hash) ReferenceLog(int seats, int seed, MapSize map)
        {
            var match = new MatchController(Config(seats, seed, map));
            MatchRunner.RunToEnd(match);
            Assert.IsTrue(match.IsOver, $"reference game seats={seats} seed={seed} should finish");
            var replay = MatchController.Replay(Config(seats, seed, map), match.CommandLog);
            Assert.AreEqual(match.State.ComputeHash(), replay.State.ComputeHash(), "replay of the reference log");
            return (match.CommandLog.ToList(), match.State.ComputeHash());
        }

        private static void PlayOverLoopback(int seats, int seed, MapSize map, List<MatchCommand> log, ulong hash)
        {
            LoopbackHub.Clear();
            var peers = new INetSession[seats];
            peers[0] = NetSessionFactory.HostLoopback("P1", seats, "c0");
            peers[0].SetRules(c =>
            {
                c.Seed = seed;
                c.MapSize = map;
                c.PartyRules = true;
                c.Fishermen = true;
                c.FriendlyRobber = false;
                c.Shenanigans = true;
                c.EventCards = true;
                c.TurnTimer = false;
            });
            for (int i = 1; i < seats; i++)
                peers[i] = NetSessionFactory.JoinLoopback(peers[0].JoinCode, "P" + (i + 1), "c" + i);
            foreach (var p in peers)
                p.SetReady(true);
            peers[0].StartMatch();
            Assert.IsTrue(peers[0].MatchStarted);

            var host = ((LoopbackSession)peers[0]).Runtime;
            foreach (var command in log)
            {
                var result = host.SubmitFromSeat(command);
                Assert.IsTrue(result.Ok, $"loopback rejected {command}: {result.Error}");
                for (int i = 0; i < seats; i++)
                {
                    var view = host.ViewFor(i);
                    Assert.IsNotNull(view, "client " + i);
                    Assert.IsTrue(view.HasNoHiddenLeaks(host.Match.State, out string leak),
                        $"seed {seed} after {command}: {leak}");
                }
            }

            Assert.IsTrue(host.IsOver);
            Assert.AreEqual(hash, host.Match.State.ComputeHash(),
                $"loopback hash diverged from hot-seat (seats={seats} seed={seed})");
            var recorded = MatchController.Replay(Config(seats, seed, map), host.CommandLog);
            Assert.AreEqual(hash, recorded.State.ComputeHash());
            foreach (var p in peers)
                p.Dispose();
        }

        private static bool HasCoverage(HashSet<MatchCommandType> seen) =>
            seen.Contains(MatchCommandType.ProposeTrade)
            && seen.Contains(MatchCommandType.Discard)
            && seen.Contains(MatchCommandType.PickQuest)
            && (seen.Contains(MatchCommandType.CastVote) || seen.Contains(MatchCommandType.PlaceBid)
                || seen.Contains(MatchCommandType.PlaySabotage) || seen.Contains(MatchCommandType.BuyMarketSabotage))
            && (seen.Contains(MatchCommandType.SpendFish) || seen.Contains(MatchCommandType.FishForCard)
                || seen.Contains(MatchCommandType.PassOldBoot));

        private static MatchConfig Config(int seats, int seed, MapSize map)
        {
            var c = MatchConfig.Create(seats, seats, seed, map, partyRules: true);
            c.Fishermen = true;
            c.Shenanigans = true;
            c.EventCards = true;
            c.TurnTimer = false;
            return c;
        }
    }
}
