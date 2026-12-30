using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public class MatchNetRelayTests
    {
        private sealed class FakeTransport : IRelayTransport
        {
            public FakeService Service;
            public bool Host;
            public bool Disposed;
            public int Id;
            public readonly Queue<RelayEvent> Events = new();
            public readonly Dictionary<int, FakeTransport> Peers = new();
            public FakeTransport Server;

            public void Poll() { }
            public bool TryGetEvent(out RelayEvent e)
            {
                if (Events.Count > 0) { e = Events.Dequeue(); return true; }
                e = default;
                return false;
            }

            public void Send(int connection, byte[] packet)
            {
                if (Disposed) return;
                if (Host)
                {
                    if (Peers.TryGetValue(connection, out var client) && !client.Disposed)
                        client.Events.Enqueue(new RelayEvent(RelayEventKind.Data, 0, packet));
                }
                else if (Server != null && !Server.Disposed)
                    Server.Events.Enqueue(new RelayEvent(RelayEventKind.Data, Id, packet));
            }

            public void CloseConnection(int connection)
            {
                if (Host)
                {
                    if (Peers.TryGetValue(connection, out var client))
                    {
                        Peers.Remove(connection);
                        if (!client.Disposed)
                            client.Events.Enqueue(new RelayEvent(RelayEventKind.Disconnected, 0));
                    }
                }
                else if (Server != null && Server.Peers.Remove(Id))
                    Server.Events.Enqueue(new RelayEvent(RelayEventKind.Disconnected, Id));
            }

            public void Dispose()
            {
                if (Disposed) return;
                if (Host)
                    foreach (int id in Peers.Keys.ToArray())
                        CloseConnection(id);
                else
                    CloseConnection(0);
                Disposed = true;
            }
        }

        private sealed class FakeService : IRelayServices
        {
            public bool Offline;
            public int Initializations;
            public int Heartbeats;
            public int LobbyJoins;
            public readonly Dictionary<string, FakeTransport> Relays = new();
            public readonly Dictionary<string, string> Lobbies = new();
            public TaskCompletionSource<RelayRoom> DelayedHost;

            public Task InitializeAsync()
            {
                Initializations++;
                if (Offline) throw new InvalidOperationException("Offline");
                return Task.CompletedTask;
            }

            public Task<RelayRoom> HostAsync(string name)
            {
                if (DelayedHost != null) return DelayedHost.Task;
                return Task.FromResult(CreateRoom());
            }

            public RelayRoom CreateRoom()
            {
                var host = new FakeTransport { Service = this, Host = true };
                Relays["IL0O19"] = host;
                Lobbies["AB1IL0"] = "IL0O19";
                return new RelayRoom
                {
                    Transport = host,
                    JoinCode = "AB1IL0",
                    RelayCode = "IL0O19",
                    Heartbeat = () => { Heartbeats++; return Task.CompletedTask; },
                    Leave = () => { Lobbies.Remove("AB1IL0"); Relays.Remove("IL0O19"); return Task.CompletedTask; }
                };
            }

            public Task<RelayLobbyEntry> JoinLobbyAsync(string code)
            {
                if (!Lobbies.TryGetValue(code, out var relay))
                    throw new RelayCodeNotFoundException();
                LobbyJoins++;
                return Task.FromResult(new RelayLobbyEntry { Code = code, RelayCode = relay });
            }

            public Task<IRelayTransport> JoinRelayAsync(string relayCode)
            {
                if (!Relays.TryGetValue(relayCode, out var host))
                    throw new RelayCodeNotFoundException();
                int id = ++_next;
                var client = new FakeTransport { Service = this, Id = id, Server = host };
                host.Peers[id] = client;
                host.Events.Enqueue(new RelayEvent(RelayEventKind.Connected, id));
                client.Events.Enqueue(new RelayEvent(RelayEventKind.Connected, 0));
                return Task.FromResult<IRelayTransport>(client);
            }

            private int _next;
        }

        private FakeService _fake;
        private double _time;
        private readonly List<RelayConnection> _sessions = new();

        [SetUp]
        public void SetUp()
        {
            _fake = new FakeService();
            _time = 0;
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _sessions.Count - 1; i >= 0; i--)
                _sessions[i].Dispose();
            _sessions.Clear();
        }

        private void Pump()
        {
            for (int i = 0; i < 5; i++)
                foreach (var s in _sessions.ToArray())
                    s.Tick(0);
        }

        private RelayConnection Host(int seats = 3)
        {
            var task = RelayConnection.HostAsync(_fake, "Rasmus", seats, "host", default, () => _time);
            Assert.IsTrue(task.IsCompleted);
            _sessions.Add(task.Result);
            return task.Result;
        }

        private Task<RelayConnection> BeginJoin(string code, string id)
        {
            return RelayConnection.JoinAsync(_fake, code, id, id, default, () => _time);
        }

        private RelayConnection Join(string code = "AB1IL0", string id = "freja")
        {
            var task = RelayConnection.JoinAsync(_fake, code, id, id, default, () => _time);
            // Process the host and the newly created client handshake.
            foreach (var s in RelayConnection.Active) s.ProcessNetwork();
            foreach (var s in RelayConnection.Active) s.ProcessNetwork();
            foreach (var s in RelayConnection.Active) s.ProcessNetwork();
            Assert.IsTrue(task.IsCompleted, "join completed");
            var result = task.GetAwaiter().GetResult();
            _sessions.Add(result);
            Pump();
            return result;
        }

        [Test]
        public void Codes_PreserveUnityCharacters_AndRejectInvalidInput()
        {
            Assert.AreEqual("AB1IL0", InternetJoinCodes.Normalize("  ab1-il0 "));
            Assert.AreEqual("IL0O19", InternetJoinCodes.Normalize("il0 o19"));
            Assert.IsTrue(InternetJoinCodes.IsValid("012IL9"));
            Assert.IsFalse(InternetJoinCodes.IsValid("ABCDE"));
            Assert.IsFalse(InternetJoinCodes.IsValid("ABCDEFG"));
            Assert.IsFalse(InternetJoinCodes.IsValid("ABC!DEF"));
            Assert.IsFalse(InternetJoinCodes.IsValid(null));
            Assert.IsTrue(JoinCodes.IsValid(JoinCodes.New()));
        }

        [Test]
        public void ProjectId_ExternalOverrideWins_AndEmbeddedIdIsDefault()
        {
            string previous = Environment.GetEnvironmentVariable(RelayNetSession.EnvVar);
            try
            {
                Environment.SetEnvironmentVariable(RelayNetSession.EnvVar, null);
                if (RelayNetSession.FindOverride() == null)
                {
                    string expected = string.IsNullOrWhiteSpace(RelayNetSession.LinkedProjectId)
                        ? RelayNetSession.DefaultProjectId : RelayNetSession.LinkedProjectId.Trim();
                    Assert.AreEqual(expected, RelayNetSession.FindProjectId());
                }
                Environment.SetEnvironmentVariable(RelayNetSession.EnvVar, "  11111111-2222-3333-4444-555555555555 ");
                Assert.AreEqual("11111111-2222-3333-4444-555555555555", RelayNetSession.FindProjectId());
            }
            finally
            {
                Environment.SetEnvironmentVariable(RelayNetSession.EnvVar, previous);
            }
        }

        [Test]
        public void Framing_ReassemblesLargeUnicodeMessage_AndRejectsBadFragments()
        {
            string text = new string('ø', 5000) + " end";
            var packets = RelayFraming.Split(NetEnvelope.Of("Error", text));
            Assert.Greater(packets.Count, 1);
            var assembler = new RelayAssembler();
            NetEnvelope result = null;
            for (int i = 0; i < packets.Count; i++)
            {
                Assert.LessOrEqual(packets[i].Length, RelayFraming.HeaderSize + RelayFraming.ChunkSize);
                result = assembler.Add(packets[i]);
                if (i < packets.Count - 1) Assert.IsNull(result);
            }
            Assert.AreEqual(text, result.Read<string>());
            Assert.Throws<InvalidDataException>(() => new RelayAssembler().Add(packets[1]));
            var tooBig = (byte[])packets[0].Clone();
            tooBig[0] = 0x7f;
            Assert.Throws<InvalidDataException>(() => new RelayAssembler().Add(tooBig));
        }

        [Test]
        public void LobbyCode_AndDirectRelayCode_JoinTheSameHost()
        {
            var host = Host();
            var first = Join("ab1 il0", "freja");
            var second = Join("IL0O19", "anders");
            Assert.AreEqual(NetTransportKind.UnityRelay, first.Transport);
            Assert.AreEqual("AB1IL0", first.JoinCode);
            Assert.AreEqual(1, first.LocalSeat);
            Assert.AreEqual(2, second.LocalSeat);
            Assert.AreEqual(1, _fake.LobbyJoins);
            Assert.AreEqual(3, host.LobbySeats.Count(s => s.Kind == SeatKind.Human));
            Assert.IsNull(first.HostMatch);

            first.SetReady(true);
            Pump();
            Assert.IsTrue(host.LobbySeats[1].Ready);
        }

        [Test]
        public void Match_SendsPrivateViews_AndReconnectRestoresSeat()
        {
            var host = Host(2);
            var guest = Join();
            host.SetRules(c => { c.Seed = 154; c.TurnTimer = false; });
            guest.SetReady(true);
            Pump();
            host.StartMatch();
            Pump();
            Assert.IsTrue(guest.MatchStarted);
            Assert.IsNotNull(guest.LatestView);
            Assert.AreEqual(1, guest.LatestView.ViewerSeat);
            Assert.IsTrue(guest.LatestView.Viewer.HandVisible);
            Assert.IsFalse(guest.LatestView.Seats[0].HandVisible);

            var old = guest;
            old.Dispose();
            Pump();
            Assert.IsFalse(host.LobbySeats[1].Connected);
            var back = Join("AB1IL0", "freja");
            Assert.AreEqual(1, back.LocalSeat);
            Assert.IsTrue(host.LobbySeats[1].Connected);
            Assert.IsNotNull(back.LatestView);
            Assert.AreEqual(1, back.LatestView.ViewerSeat);
        }

        [Test]
        public void UnexpectedDisconnect_AutomaticallyReconnectsToSameSeat()
        {
            var host = Host(2);
            var guest = Join();
            var hostTransport = _fake.Relays["IL0O19"];
            int id = hostTransport.Peers.Keys.Single();
            var clientTransport = hostTransport.Peers[id];
            hostTransport.CloseConnection(id);
            hostTransport.Events.Enqueue(new RelayEvent(RelayEventKind.Disconnected, id));
            Pump();
            Assert.IsTrue(guest.IsReconnecting);
            Assert.IsFalse(host.LobbySeats[1].Connected);

            _time += 2;
            Pump();
            Assert.IsTrue(clientTransport.Disposed);
            Assert.IsFalse(guest.IsReconnecting);
            Assert.IsTrue(guest.IsConnected);
            Assert.AreEqual(1, guest.LocalSeat);
            Assert.IsTrue(host.LobbySeats[1].Connected);
        }

        [Test]
        public void Host_RejectsFullLobby_AndRemovesKickedPlayer()
        {
            var host = Host(2);
            var guest = Join();
            var second = BeginJoin("AB1IL0", "second");
            foreach (var s in RelayConnection.Active) s.ProcessNetwork();
            Pump();
            foreach (var s in RelayConnection.Active) s.ProcessNetwork();
            Assert.IsTrue(second.IsFaulted);
            Assert.IsInstanceOf<RelayJoinRejectedException>(second.Exception.InnerException);

            host.Kick(1);
            Pump();
            Assert.IsFalse(guest.IsConnected);
            Assert.AreEqual(NetSessionPhase.Disconnected, guest.Phase);
            var replacement = Join("AB1IL0", "third");
            Assert.AreEqual(1, replacement.LocalSeat);
        }

        [Test]
        public void Heartbeat_Repeats_AndLeavingClosesLobbyAndNotifiesGuests()
        {
            var host = Host();
            var guest = Join();
            _time = 14;
            Pump();
            Assert.AreEqual(0, _fake.Heartbeats);
            _time = 15;
            Pump();
            Assert.AreEqual(1, _fake.Heartbeats);
            _time = 30;
            Pump();
            Assert.AreEqual(2, _fake.Heartbeats);

            bool left = false;
            guest.HostLeft += () => left = true;
            host.Dispose();
            host.Dispose();
            Assert.IsEmpty(_fake.Lobbies);
            Assert.IsFalse(host.IsConnected);
            _time = 60;
            Pump();
            Assert.AreEqual(2, _fake.Heartbeats);
            // The transport is closed immediately in the fake; the client eventually disconnects.
            Assert.IsFalse(guest.IsConnected);
            Assert.IsTrue(left);
        }

        [Test]
        public void UnavailableService_AndUnknownCode_FailClearly()
        {
            _fake.Offline = true;
            var offline = RelayConnection.HostAsync(_fake, "Rasmus", 4, "host");
            Assert.IsTrue(offline.IsFaulted);
            Assert.AreEqual("Offline", offline.Exception.InnerException.Message);

            _fake.Offline = false;
            var unknown = RelayConnection.JoinAsync(_fake, "ZZZZZZ", "Freja", "freja");
            Assert.IsTrue(unknown.IsFaulted);
            Assert.IsInstanceOf<RelayCodeNotFoundException>(unknown.Exception.InnerException);
        }

        [Test]
        public async Task CancelledHost_ClosesARoomThatFinishesLater()
        {
            _fake.DelayedHost = new TaskCompletionSource<RelayRoom>();
            using (var cts = new CancellationTokenSource())
            {
                var task = RelayConnection.HostAsync(_fake, "Rasmus", 4, "host", cts.Token);
                cts.Cancel();
                bool cancelled = false;
                try { await task; }
                catch (OperationCanceledException) { cancelled = true; }
                Assert.IsTrue(cancelled);
                var room = _fake.CreateRoom();
                _fake.DelayedHost.SetResult(room);
                for (int i = 0; i < 100 && !((FakeTransport)room.Transport).Disposed; i++)
                    await Task.Delay(10);
                Assert.IsEmpty(_fake.Lobbies);
                Assert.IsTrue(((FakeTransport)room.Transport).Disposed);
            }
        }
    }
}
