using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;
using Newtonsoft.Json;

namespace CatanRoguelike.Core.Net
{
    /// <summary>Host-authoritative internet session over Lobby + Relay. Services and transport are injectable.</summary>
    public sealed class RelayConnection : INetSession
    {
        public const double HeartbeatSeconds = 15;
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static readonly HashSet<RelayConnection> ActiveSessions = new();

        private sealed class Peer
        {
            public int Connection;
            public string ClientId = "";
            public bool Closing;
            public double ConnectedAt;
            public RelayAssembler Assembler = new();
        }

        private readonly IRelayServices _services;
        private readonly string _name;
        private readonly Func<double> _now;
        private RelayRoom _room;
        private OnlineMatchHost _runtime;
        private readonly Dictionary<int, Peer> _peers = new();
        private readonly Peer _hostPeer = new();
        private readonly List<NetLobbySeat> _lobby = new();
        private MatchConfig _draft = new();
        private NetSessionPhase _phase = NetSessionPhase.Lobby;
        private bool _closed;

        private double _lastHeartbeat;
        private Task _heartbeatTask;
        private TaskCompletionSource<bool> _welcome;
        private double _reconnectAt;
        private int _reconnectAttempts;
        private bool _reconnecting;
        private bool _reconnectPending;
        private bool _clientEnded;

        public static IEnumerable<RelayConnection> Active => ActiveSessions.ToArray();
        public static int ConnectTimeoutMs = 15000;

        private RelayConnection(IRelayServices services, RelayRoom room, bool host, string name, string clientId,
            Func<double> now)
        {
            _services = services;
            _room = room;
            IsHost = host;
            _name = name ?? "";
            ClientId = clientId;
            _now = now ?? (() => Clock.Elapsed.TotalSeconds);
            JoinCode = room.JoinCode;
            _lastHeartbeat = _now();
            _hostPeer.ConnectedAt = _now();
        }

        public NetTransportKind Transport => NetTransportKind.UnityRelay;
        public NetSessionPhase Phase => _closed ? NetSessionPhase.Disconnected
            : IsHost ? _runtime.Phase : _phase;
        public bool IsHost { get; }
        public bool IsConnected => !_closed && !_clientEnded;
        public string JoinCode { get; }
        public string RelayCode => _room.RelayCode;
        public string StatusMessage => IsHost ? _runtime.LastMessage : _status;
        private string _status = "Connecting…";
        public string ClientId { get; }
        public int LocalSeat { get; private set; } = -1;
        public string LocalName => _name;
        public IReadOnlyList<NetLobbySeat> LobbySeats => IsHost ? _runtime.Lobby : _lobby;
        public MatchConfig DraftConfig => IsHost ? _runtime.Draft : _draft;
        public MatchView LatestView { get; private set; }
        public bool MatchStarted => IsHost
            ? _runtime.Phase == NetSessionPhase.Playing || _runtime.Phase == NetSessionPhase.Ended
            : _phase == NetSessionPhase.Playing || _phase == NetSessionPhase.Ended;
        public MatchController HostMatch => IsHost ? _runtime.Match : null;
        public OnlineMatchHost Runtime => _runtime;
        public Task Cleanup => _room.Cleanup;
        public int Heartbeats { get; private set; }
        public bool IsReconnecting => !_closed && !_clientEnded && (_reconnectPending || _awaitingReconnectWelcome);

        public event Action Changed;
        public event Action<string> Error;
        public event Action HostLeft;

        public static async Task<RelayConnection> HostAsync(IRelayServices services, string name, int seatCount,
            string clientId, CancellationToken cancellation = default, Func<double> clock = null)
        {
            if (services == null) throw new ArgumentNullException(nameof(services));
            if (seatCount < MatchConfig.MinSeats || seatCount > MatchConfig.MaxSeats)
                throw new ArgumentOutOfRangeException(nameof(seatCount));
            string id = string.IsNullOrEmpty(clientId) ? Guid.NewGuid().ToString("N") : clientId;
            await RelayNetSession.AwaitAsync(services.InitializeAsync(), cancellation, 15000);
            cancellation.ThrowIfCancellationRequested();
            RelayRoom room = await RelayNetSession.AwaitAsync(services.HostAsync(name), cancellation, 30000,
                late => late?.Close());
            try
            {
                cancellation.ThrowIfCancellationRequested();
                if (room == null || room.Transport == null || !InternetJoinCodes.IsValid(room.JoinCode))
                    throw new InvalidOperationException("The internet service did not return a 6-character code.");
                room.JoinCode = InternetJoinCodes.Normalize(room.JoinCode);
                var session = new RelayConnection(services, room, true, name, id, clock);
                session._runtime = new OnlineMatchHost(name, seatCount, id);
                session.LocalSeat = session._runtime.SeatOf(id);
                session._runtime.Changed += session.BroadcastState;
                ActiveSessions.Add(session);
                return session;
            }
            catch
            {
                if (room != null) _ = room.Close();
                throw;
            }
        }

        /// <summary>Try the displayed Lobby code first, then the same code as a direct Relay join code.</summary>
        public static async Task<RelayRoom> ResolveAsync(IRelayServices services, string code,
            CancellationToken cancellation = default)
        {
            string normalized = InternetJoinCodes.Normalize(code);
            if (!InternetJoinCodes.IsValid(normalized))
                throw new RelayJoinRejectedException("Type the 6-character code the host can see.");
            RelayLobbyEntry lobby = null;
            try
            {
                lobby = await RelayNetSession.AwaitAsync(services.JoinLobbyAsync(normalized), cancellation, 15000,
                    late => late == null ? Task.CompletedTask : RelayRoom.SafeLeave(late.Leave));
            }
            catch (RelayCodeNotFoundException)
            {
                // It may be the Relay join code itself.
            }

            try
            {
                string relayCode = lobby != null ? lobby.RelayCode : normalized;
                if (!InternetJoinCodes.IsValid(relayCode))
                    throw new RelayJoinRejectedException("This lobby is not a compatible game.");
                IRelayTransport transport = await RelayNetSession.AwaitAsync(services.JoinRelayAsync(relayCode),
                    cancellation, 15000, late => { late?.Dispose(); return Task.CompletedTask; });
                return new RelayRoom
                {
                    Transport = transport,
                    JoinCode = lobby != null && InternetJoinCodes.IsValid(lobby.Code)
                        ? InternetJoinCodes.Normalize(lobby.Code) : normalized,
                    RelayCode = relayCode,
                    Leave = lobby?.Leave
                };
            }
            catch
            {
                if (lobby != null) _ = RelayRoom.SafeLeave(lobby.Leave);
                throw;
            }
        }

        public static async Task<RelayConnection> JoinAsync(IRelayServices services, string code, string name,
            string clientId, CancellationToken cancellation = default, Func<double> clock = null)
        {
            if (services == null) throw new ArgumentNullException(nameof(services));
            string normalized = InternetJoinCodes.Normalize(code);
            if (!InternetJoinCodes.IsValid(normalized))
                throw new RelayJoinRejectedException("Type the 6-character code the host can see.");
            string id = string.IsNullOrEmpty(clientId) ? Guid.NewGuid().ToString("N") : clientId;
            await RelayNetSession.AwaitAsync(services.InitializeAsync(), cancellation, 15000);
            cancellation.ThrowIfCancellationRequested();
            var room = await ResolveAsync(services, normalized, cancellation);
            var session = new RelayConnection(services, room, false, name, id, clock);
            session._welcome = new TaskCompletionSource<bool>();
            ActiveSessions.Add(session);
            try
            {
                await RelayNetSession.AwaitAsync(session._welcome.Task, cancellation, ConnectTimeoutMs);
                return session;
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        /// <summary>Keep lobby and transport alive independently of the current screen.</summary>
        public void Pump()
        {
            if (_closed || _clientEnded)
                return;
            if (_awaitingReconnectWelcome && _now() - _reconnectStarted > 15)
            {
                _awaitingReconnectWelcome = false;
                BeginReconnect();
                return;
            }
            if (IsHost)
                Heartbeat();
            if (_reconnectPending)
            {
                if (!_reconnecting && _now() >= _reconnectAt)
                    _ = ReconnectAsync();
                return;
            }
            _room.Transport.Poll();
        }

        private void Heartbeat()
        {
            double now = _now();
            if (now - _lastHeartbeat < HeartbeatSeconds || _room.Heartbeat == null)
                return;
            if (_heartbeatTask != null && !_heartbeatTask.IsCompleted)
                return;
            _lastHeartbeat = now;
            _heartbeatTask = SendHeartbeatAsync();
        }

        private async Task SendHeartbeatAsync()
        {
            try
            {
                await _room.Heartbeat();
                Heartbeats++;
            }
            catch (Exception)
            {
                // Retry sooner than the next full interval; the game itself runs over Relay.
                if (!_closed)
                    _lastHeartbeat = _now() - HeartbeatSeconds + 5;
            }
        }

        public void Tick(float deltaSeconds)
        {
            if (_closed || _clientEnded)
                return;
            ProcessNetwork();
            if (_closed || _clientEnded)
                return;
            if (IsHost)
            {
                _runtime.Tick(deltaSeconds);
                RefreshView();
            }
        }

        /// <summary>Process connection events without advancing the match clock.</summary>
        public void ProcessNetwork()
        {
            if (_closed || _clientEnded)
                return;
            Pump();
            bool dirty = false;
            var room = _room;
            while (!_closed && !_clientEnded && !_reconnectPending && ReferenceEquals(room, _room) && room.Transport.TryGetEvent(out var e))
            {
                if (IsHost) HandleHostEvent(e);
                else HandleClientEvent(e);
                dirty = true;
            }
            if (_closed || _clientEnded)
                return;
            if (IsHost)
            {
                double now = _now();
                foreach (var peer in _peers.Values.ToArray())
                    if (string.IsNullOrEmpty(peer.ClientId) && !peer.Closing && now - peer.ConnectedAt > 15)
                        ClosePeer(peer);
            }
            else if (dirty)
            {
                Changed?.Invoke();
            }
        }

        private void HandleHostEvent(RelayEvent e)
        {
            switch (e.Kind)
            {
                case RelayEventKind.Failed:
                    FailHost();
                    break;
                case RelayEventKind.Connected:
                    if (_peers.Count >= 16)
                    {
                        _room.Transport.CloseConnection(e.Connection);
                        break;
                    }
                    _peers[e.Connection] = new Peer { Connection = e.Connection, ConnectedAt = _now() };
                    break;
                case RelayEventKind.Disconnected:
                    if (_peers.TryGetValue(e.Connection, out var gone))
                        DropPeer(gone);
                    break;
                case RelayEventKind.Data:
                    if (!_peers.TryGetValue(e.Connection, out var peer) || peer.Closing)
                        break;
                    try
                    {
                        var env = peer.Assembler.Add(e.Data, 256_000);
                        if (env != null)
                            HandleHostMessage(peer, env);
                    }
                    catch (Exception ex) when (ex is InvalidDataException || ex is JsonException
                                               || ex is ArgumentException || ex is InvalidOperationException)
                    {
                        ClosePeer(peer);
                    }
                    break;
            }
        }

        private void FailHost()
        {
            Dispose();
            Error?.Invoke("The internet connection was lost. Leave and create a new game.");
        }

        private void HandleHostMessage(Peer peer, NetEnvelope env)
        {
            if (env.Type == "Hello")
            {
                if (!string.IsNullOrEmpty(peer.ClientId))
                {
                    ClosePeer(peer);
                    return;
                }
                var hello = env.Read<NetHello>() ?? new NetHello();
                int seat;
                string error;
                if (hello.ClientId == ClientId)
                {
                    seat = -1;
                    error = "This player is already hosting the game.";
                }
                else
                {
                    seat = _runtime.TryJoin(hello.ClientId, hello.Name, out error);
                }

                if (seat < 0)
                {
                    Send(peer.Connection, NetEnvelope.Of("Welcome", new NetWelcome
                    {
                        Seat = -1, JoinCode = JoinCode, Error = error ?? "Join failed."
                    }));
                    peer.Closing = true;
                    _room.Transport.CloseConnection(peer.Connection);
                    _peers.Remove(peer.Connection);
                    return;
                }

                foreach (var old in _peers.Values.Where(p => p != peer && p.ClientId == hello.ClientId).ToArray())
                {
                    old.ClientId = "";
                    old.Closing = true;
                    _peers.Remove(old.Connection);
                    _room.Transport.CloseConnection(old.Connection);
                }
                peer.ClientId = hello.ClientId;
                Send(peer.Connection, NetEnvelope.Of("Welcome", new NetWelcome
                {
                    Seat = seat, JoinCode = JoinCode, IsHost = false
                }));
                BroadcastState();
                return;
            }

            if (string.IsNullOrEmpty(peer.ClientId) || _runtime.SeatOf(peer.ClientId) < 0)
                return;

            switch (env.Type)
            {
                case "Command":
                    var command = env.Read<MatchCommand>();
                    var result = _runtime.Submit(peer.ClientId, command);
                    if (!result.Ok)
                        Send(peer.Connection, NetEnvelope.Of("Error", result.Error ?? "Command rejected."));
                    break;
                case "Ready":
                    _runtime.SetReady(peer.ClientId, env.Read<bool>());
                    break;
                case "SetName":
                    _runtime.SetName(peer.ClientId, env.Read<string>());
                    break;
                case "Leave":
                    ClosePeer(peer);
                    break;
            }
        }

        private void DropPeer(Peer peer)
        {
            _peers.Remove(peer.Connection);
            if (!string.IsNullOrEmpty(peer.ClientId))
            {
                string id = peer.ClientId;
                peer.ClientId = "";
                if (!_peers.Values.Any(p => p.ClientId == id) && _runtime.IsConnected(id))
                    _runtime.Leave(id);
            }
        }

        private void ClosePeer(Peer peer)
        {
            peer.Closing = true;
            _room.Transport.CloseConnection(peer.Connection);
            DropPeer(peer);
        }

        private void RemoveUnseatedPeers()
        {
            foreach (var peer in _peers.Values.ToArray())
            {
                if (string.IsNullOrEmpty(peer.ClientId) || _runtime.SeatOf(peer.ClientId) >= 0)
                    continue;
                peer.Closing = true;
                peer.ClientId = "";
                _peers.Remove(peer.Connection);
                Send(peer.Connection, NetEnvelope.Of("Kicked", "The host removed you from the game."));
                _room.Transport.CloseConnection(peer.Connection);
            }
        }

        private void BroadcastState()
        {
            if (_closed)
                return;
            RemoveUnseatedPeers();
            var lobby = new NetLobbySnapshot
            {
                JoinCode = JoinCode,
                Status = _runtime.LastMessage,
                Phase = _runtime.Phase,
                Draft = MatchView.CloneConfig(_runtime.Draft),
                Seats = new List<NetLobbySeat>(_runtime.Lobby)
            };
            var lobbyMessage = NetEnvelope.Of("Lobby", lobby);
            foreach (var peer in _peers.Values.ToArray())
            {
                if (string.IsNullOrEmpty(peer.ClientId) || peer.Closing)
                    continue;
                int seat = _runtime.SeatOf(peer.ClientId);
                if (seat < 0)
                    continue;
                Send(peer.Connection, lobbyMessage);
                if (_runtime.Match != null)
                {
                    var view = _runtime.ViewFor(seat);
                    if (view != null)
                        Send(peer.Connection, NetEnvelope.Of("View", view));
                }
            }
            RefreshView();
            Changed?.Invoke();
        }

        private void RefreshView()
        {
            int seat = _runtime.SeatOf(ClientId);
            LocalSeat = seat;
            LatestView = seat >= 0 && _runtime.Match != null ? _runtime.ViewFor(seat) : null;
        }

        private void HandleClientEvent(RelayEvent e)
        {
            switch (e.Kind)
            {
                case RelayEventKind.Connected:
                    Send(0, NetEnvelope.Of("Hello", new NetHello
                    {
                        ClientId = ClientId, Name = _name, JoinCode = JoinCode
                    }));
                    break;
                case RelayEventKind.Data:
                    try
                    {
                        var env = _hostPeer.Assembler.Add(e.Data);
                        if (env != null)
                            HandleClientMessage(env);
                    }
                    catch (Exception ex) when (ex is InvalidDataException || ex is JsonException
                                               || ex is ArgumentException || ex is InvalidOperationException)
                    {
                        EndClient("The host sent an invalid message.", false);
                    }
                    break;
                case RelayEventKind.Disconnected:
                case RelayEventKind.Failed:
                    if (_welcome != null && !_welcome.Task.IsCompleted)
                        _welcome.TrySetException(new RelayConnectionFailedException(
                            "Could not connect to the host over the internet."));
                    else
                        BeginReconnect();
                    break;
            }
        }

        private void HandleClientMessage(NetEnvelope env)
        {
            switch (env.Type)
            {
                case "Welcome":
                {
                    var w = env.Read<NetWelcome>();
                    if (w == null) return;
                    if (!string.IsNullOrEmpty(w.Error) || w.Seat < 0)
                    {
                        string message = w.Error ?? "Could not join.";
                        if (_welcome != null && !_welcome.Task.IsCompleted)
                        {
                            _status = message;
                            _welcome.TrySetException(new RelayJoinRejectedException(message));
                        }
                        else
                            EndClient(message, false);
                        return;
                    }
                    LocalSeat = w.Seat;
                    _reconnectAttempts = 0;
                    _awaitingReconnectWelcome = false;
                    _status = "Joined the lobby.";
                    _welcome?.TrySetResult(true);
                    break;
                }
                case "Lobby":
                {
                    var lobby = env.Read<NetLobbySnapshot>();
                    if (lobby == null) return;
                    _lobby.Clear();
                    if (lobby.Seats != null) _lobby.AddRange(lobby.Seats);
                    if (lobby.Draft != null) _draft = lobby.Draft;
                    _phase = lobby.Phase;
                    _status = lobby.Status ?? _status;
                    break;
                }
                case "View":
                    LatestView = env.Read<MatchView>();
                    if (LatestView != null)
                    {
                        LocalSeat = LatestView.ViewerSeat;
                        _phase = LatestView.Winner.HasValue ? NetSessionPhase.Ended : NetSessionPhase.Playing;
                    }
                    break;
                case "HostLeft":
                    EndClient("The host left. The match is over.", true);
                    break;
                case "Kicked":
                    EndClient(env.Read<string>() ?? "The host removed you from the game.", false);
                    break;
                case "Error":
                    _status = env.Read<string>() ?? "Something went wrong.";
                    Error?.Invoke(_status);
                    break;
            }
        }

        private void BeginReconnect()
        {
            if (_reconnectPending || _closed || _clientEnded)
                return;
            if (_reconnectAttempts >= 3)
            {
                EndClient("Lost the connection to the host.", false);
                return;
            }
            _reconnectAttempts++;
            _reconnectPending = true;
            _reconnectAt = _now() + _reconnectAttempts;
            _status = "Connection lost. Reconnecting…";

            // Start reconnecting after releasing the old room's lobby membership.
            _ = _room.Close();
            Changed?.Invoke();
        }

        private async Task ReconnectAsync()
        {
            _reconnecting = true;
            try
            {
                await _room.Cleanup;
                var room = await ResolveAsync(_services, JoinCode);
                if (_closed || _clientEnded)
                {
                    _ = room.Close();
                    return;
                }
                _room = room;
                _hostPeer.Assembler = new RelayAssembler();
                _reconnectPending = false;
                // Wait for a new welcome; if the transport never completes, retry.
                _reconnectStarted = _now();
                _awaitingReconnectWelcome = true;
            }
            catch (Exception)
            {
                if (!_closed && !_clientEnded)
                {
                    if (_reconnectAttempts >= 3)
                        EndClient("Lost the connection to the host.", false);
                    else
                    {
                        _reconnectAttempts++;
                        _reconnectAt = _now() + _reconnectAttempts;
                    }
                }
            }
            finally
            {
                _reconnecting = false;
            }
        }

        private double _reconnectStarted;
        private bool _awaitingReconnectWelcome;

        private void EndClient(string message, bool hostLeft)
        {
            if (_closed || _clientEnded)
                return;
            _clientEnded = true;

            _phase = NetSessionPhase.Disconnected;
            _status = message;
            _welcome?.TrySetException(new RelayConnectionFailedException(message));
            ActiveSessions.Remove(this);
            _ = _room.Close();
            if (_welcome != null && _welcome.Task.IsFaulted)
            {
                // Observe the exception; the joining caller receives it too.
                var observed = _welcome.Task.Exception;
            }
            HostLeft?.Invoke();
            Changed?.Invoke();
        }

        private void Send(int connection, NetEnvelope env)
        {
            if (_closed)
                return;
            foreach (var packet in RelayFraming.Split(env))
                _room.Transport.Send(connection, packet);
        }

        private bool HostCanAct => IsHost && !_closed;

        public void SendCommand(MatchCommand command)
        {
            if (!IsHost)
            {
                SendFromClient(NetEnvelope.Of("Command", command));
                return;
            }
            if (!HostCanAct) return;
            var result = _runtime.Submit(ClientId, command);
            if (!result.Ok) Error?.Invoke(result.Error);
            RefreshView();
        }

        private void SendFromClient(NetEnvelope env)
        {
            if (_closed || _clientEnded)
                return;
            if (_reconnectPending || _awaitingReconnectWelcome)
            {
                Error?.Invoke("Reconnecting to the host. Try again in a moment.");
                return;
            }
            Send(0, env);
        }

        public void SetReady(bool ready)
        {
            if (IsHost) { if (HostCanAct) _runtime.SetReady(ClientId, ready); }
            else SendFromClient(NetEnvelope.Of("Ready", ready));
        }

        public void SetName(string name)
        {
            if (IsHost) { if (HostCanAct) _runtime.SetName(ClientId, name); }
            else SendFromClient(NetEnvelope.Of("SetName", name ?? ""));
        }

        public void SetSeatKind(int seat, SeatKind? kind, string name = "")
        {
            if (HostCanAct) _runtime.SetSeatKind(seat, kind, name);
        }

        public void FillEmptySeatsWithAi() { if (HostCanAct) _runtime.FillEmptySeatsWithAi(); }
        public void SetRules(Action<MatchConfig> edit) { if (HostCanAct) _runtime.SetRules(edit); }
        public void Kick(int seat) { if (HostCanAct) _runtime.Kick(seat); }
        public void ResizeLobby(int seatCount) { if (HostCanAct) _runtime.Resize(seatCount); }

        public void StartMatch()
        {
            if (!HostCanAct) return;
            string error = _runtime.StartMatch();
            if (!string.IsNullOrEmpty(error)) Error?.Invoke(error);
            RefreshView();
        }

        public void Dispose()
        {
            if (_closed)
                return;
            ActiveSessions.Remove(this);
            if (!_clientEnded)
            {
                try
                {
                    if (IsHost)
                    {
                        _runtime.Changed -= BroadcastState;
                        _runtime.EndBecauseHostLeft();
                        foreach (var peer in _peers.Values.ToArray())
                            if (!string.IsNullOrEmpty(peer.ClientId))
                                Send(peer.Connection, NetEnvelope.Of("HostLeft"));
                    }
                    else if (!_reconnectPending)
                    {
                        Send(0, NetEnvelope.Of("Leave"));
                    }
                }
                catch (Exception) { }
            }
            _closed = true;
            _peers.Clear();
            _ = _room.Close();
            if (IsHost)
                HostLeft?.Invoke();
        }
    }
}
