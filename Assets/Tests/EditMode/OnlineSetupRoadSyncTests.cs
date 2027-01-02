using System.Linq;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public class OnlineSetupRoadSyncTests
    {
        [TearDown]
        public void TearDown() => LoopbackHub.Clear();

        [Test]
        public void OnlineMatch_ShowsOpeningRolls_GuestCanPlaceSetupRoad_AndQuestsFollowSetup()
        {
            int seed = FindSeed();
            LoopbackHub.Clear();
            var hostNet = NetSessionFactory.HostLoopback("Host", 3, "host");
            var guestNet = NetSessionFactory.JoinLoopback(hostNet.JoinCode, "Guest", "guest");
            hostNet.SetRules(c =>
            {
                c.Seed = seed;
                c.PartyRules = true;
                c.Fishermen = true;
                c.TurnTimer = false;
            });
            hostNet.FillEmptySeatsWithAi();
            guestNet.SetReady(true);
            hostNet.SetReady(true);
            hostNet.StartMatch();

            var host = HotSeatSession.ForOnline(hostNet);
            var guest = HotSeatSession.ForOnline(guestNet);
            var match = hostNet.HostMatch;
            Assert.AreNotEqual(0, match.State.TurnOrder[0], "seat 0 is not first");
            Assert.Greater(match.State.OrderRolls.Count, 1, "a tie forced a reroll");
            Assert.IsNotEmpty(host.Match.OpeningRollText());
            Assert.IsNotEmpty(guest.Match.OpeningRollText());
            CollectionAssert.AreEqual(match.State.OrderRolls, hostNet.LatestView.OrderRolls);
            CollectionAssert.AreEqual(match.State.OrderRolls, guestNet.LatestView.OrderRolls);
            Assert.AreEqual(MatchPhase.CivPick, match.State.Phase, "rolls happen before leader pick");

            DriveUntil(host, guest, match, () => match.State.Phase == MatchPhase.SetupSettlement);
            Assert.AreEqual(MatchPhase.SetupSettlement, guest.State.Phase);

            bool manualRoad = false;
            bool suggestedRoad = false;
            int guard = 0;
            while (match.IsSetup && guard++ < 40)
            {
                host = HotSeatSession.ForOnline(hostNet);
                guest = HotSeatSession.ForOnline(guestNet);
                int acting = match.State.ActingSeat;
                if (match.State.Seats[acting].IsAi)
                {
                    hostNet.Tick(0f);
                    continue;
                }

                var table = acting == hostNet.LocalSeat ? host : guest;
                if (match.State.Phase == MatchPhase.SetupSettlement)
                {
                    var spot = table.Match.ValidSetupSettlements().First();
                    Assert.IsTrue(table.Apply(MatchCommand.AtVertex(MatchCommandType.PlaceSetupSettlement, acting, spot)).Ok);
                    continue;
                }

                Assert.AreEqual(MatchPhase.SetupRoad, match.State.Phase);
                Assert.AreEqual(MatchPhase.SetupRoad, table.State.Phase, "guest view advances to the road");
                Assert.IsTrue(table.State.LastSetupSettlement.HasValue, "LastSetupSettlement survives sync");
                Assert.IsTrue(table.Match.ValidSetupRoads().Any(), "legal setup roads are listed on the client");

                if (acting == guestNet.LocalSeat && !manualRoad)
                {
                    var edge = table.Match.ValidSetupRoads().First();
                    Assert.IsTrue(table.Apply(MatchCommand.AtEdge(MatchCommandType.PlaceSetupRoad, acting, edge)).Ok,
                        "guest manual adjacent road");
                    manualRoad = true;
                }
                else if (acting == guestNet.LocalSeat)
                {
                    Assert.IsTrue(table.ApplySuggested().Ok, "guest Best road");
                    suggestedRoad = true;
                }
                else
                {
                    Assert.IsTrue(table.ApplySuggested().Ok);
                }
            }

            Assert.IsTrue(manualRoad, "guest placed a road by clicking an adjacent edge");
            Assert.IsTrue(suggestedRoad, "guest placed a road with Best road");
            Assert.AreEqual(MatchPhase.QuestPick, match.State.Phase, "quests appear as soon as setup finishes");
            guest = HotSeatSession.ForOnline(guestNet);
            Assert.AreEqual(MatchPhase.QuestPick, guest.State.Phase);
            int picker = match.State.ActingSeat;
            var pickerView = picker == guestNet.LocalSeat ? guestNet.LatestView : hostNet.LatestView;
            Assert.Greater(pickerView.Seats[picker].QuestOffer.Count, 0, "the current picker sees quest offers");

            DriveUntil(host, guest, match, () => match.State.Phase == MatchPhase.Roll || match.State.Phase == MatchPhase.Main);
            Assert.That(match.State.Phase, Is.EqualTo(MatchPhase.Roll).Or.EqualTo(MatchPhase.Main));
            hostNet.Dispose();
            guestNet.Dispose();
        }

        private static int FindSeed()
        {
            for (int seed = 1; seed < 400; seed++)
            {
                var match = new MatchController(MatchConfig.Create(3, 2, seed, partyRules: true));
                if (match.State.TurnOrder[0] != 0 && match.State.OrderRolls.Count > 1)
                    return seed;
            }

            Assert.Fail("no seed with seat 0 not first and a tie reroll");
            return 0;
        }

        private static void DriveUntil(HotSeatSession host, HotSeatSession guest, MatchController match, System.Func<bool> done)
        {
            int guard = 0;
            while (!done() && guard++ < 80)
            {
                int acting = match.State.ActingSeat;
                if (match.State.Seats[acting].IsAi)
                {
                    host.Online.Tick(0f);
                    continue;
                }

                var table = acting == host.LocalSeat ? host : guest;
                Assert.IsTrue(table.ApplySuggested().Ok, match.State.Phase + " seat " + acting);
            }

            Assert.IsTrue(done(), "stopped before the expected phase: " + match.State.Phase);
        }
    }
}
