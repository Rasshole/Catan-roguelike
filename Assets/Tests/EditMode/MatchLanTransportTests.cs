using System;
using System.Net;
using System.Linq;
using System.Threading;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    /// <summary>v149: two sockets on one machine join by a 6-character code with no Unity account.</summary>
    public class MatchLanTransportTests
    {
        [Test]
        public void Lan_HostAndGuest_JoinByCode_StartAndSeePrivateViews()
        {
            LanNetHost host = null;
            LanNetClient guest = null;
            try
            {
                host = (LanNetHost)NetSessionFactory.HostLan("Rasmus", 3, "host-id");
                Assert.IsTrue(JoinCodes.IsValid(host.JoinCode));
                Assert.Greater(host.TcpPort, 0);
                Pump(host, 4);

                guest = LanNetClient.ConnectTo(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, host.TcpPort), host.JoinCode, "Freja", "freja-id", 4000, () => host.Tick(0f));
                PumpBoth(host, guest, 20);
                Assert.AreEqual(1, guest.LocalSeat, "Freja sits in seat 1");
                Assert.AreEqual(2, host.LobbySeats.Count(s => s.Kind == SeatKind.Human));

                host.FillEmptySeatsWithAi();
                host.SetRules(c =>
                {
                    c.Seed = 1490;
                    c.MapSize = MapSize.Large;
                    c.PartyRules = true;
                    c.Fishermen = true;
                    c.TurnTimer = false;
                });
                guest.SetReady(true);
                PumpBoth(host, guest, 15);
                host.StartMatch();
                PumpBoth(host, guest, 30);

                Assert.IsTrue(host.MatchStarted, host.StatusMessage);
                Assert.IsTrue(guest.MatchStarted);
                Assert.IsNotNull(host.LatestView);
                Assert.IsNotNull(guest.LatestView);
                Assert.AreEqual(0, host.LatestView.ViewerSeat);
                Assert.AreEqual(1, guest.LatestView.ViewerSeat);
                Assert.AreEqual(host.LatestView.StateHash, guest.LatestView.StateHash);
                Assert.IsTrue(host.LatestView.HasNoHiddenLeaks(host.Runtime.Match.State, out string leak), leak);
                Assert.IsTrue(guest.LatestView.HasNoHiddenLeaks(host.Runtime.Match.State, out leak), leak);

                // Drive the host's first civ pick from the view, then let the AI seat act.
                PumpBoth(host, guest, 40);
                int pickSeat = host.Runtime.Match.State.ActingSeat;
                Assert.Less(pickSeat, 2, "an AI pick should already have been resolved");
                CatanRoguelike.Core.Net.INetSession picker = pickSeat == 0 ? host : guest;
                var offer = picker.LatestView.Seats[pickSeat].CivOffer;
                Assert.Greater(offer.Count, 0);
                picker.SendCommand(MatchCommand.PickCiv(pickSeat, offer[0]));
                PumpBoth(host, guest, 20);
                Assert.AreNotEqual(picker.LatestView.Seats[pickSeat].Civilization, CatanRoguelike.Core.Civilizations.CivilizationId.None);
                Assert.IsFalse(guest.LatestView.CivsRevealed);
                Assert.AreEqual(CatanRoguelike.Core.Civilizations.CivilizationId.None,
                    guest.LatestView.Seats[0].Civilization, "Freja must not see Rasmus' civ until everyone has picked");
            }
            finally
            {
                guest?.Dispose();
                host?.Dispose();
            }
        }

        [Test]
        public void Lan_UnknownCode_FailsClearly()
        {
            var ex = Assert.Throws<InvalidOperationException>(() => NetSessionFactory.JoinLan("ZZZZZZ", "Freja"));
            StringAssert.Contains("ZZZZZZ", ex.Message);
        }

        private static void PumpBoth(INetSession host, INetSession guest, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                host.Tick(0f);
                guest.Tick(0f);
                Thread.Sleep(20);
            }
        }

        private static void Pump(INetSession s, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                s.Tick(0f);
                Thread.Sleep(10);
            }
        }
    }
}
