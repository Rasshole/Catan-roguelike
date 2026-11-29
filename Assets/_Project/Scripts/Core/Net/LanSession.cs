using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;
using Newtonsoft.Json;

namespace CatanRoguelike.Core.Net
{
    /// <summary>LAN / same-machine host: TCP game port + UDP discovery + a temp-file advert for two processes on one box.</summary>
    public sealed class LanNetHost : INetSession
    {
        private readonly OnlineMatchHost _runtime;
        private readonly TcpListener _listener;
        private readonly UdpClient _udp;
        private readonly List<NetConnection> _peers = new();
        private readonly string _name;
        private volatile bool _closed;
        private int _tcpPort;

        public static LanNetHost Start(string name, int seatCount, string clientId)
        {
            string id = string.IsNullOrEmpty(clientId) ? Guid.NewGuid().ToString("N") : clientId;
            var runtime = new OnlineMatchHost(name, seatCount, id);
            return new LanNetHost(runtime, id, name);
        }

        private LanNetHost(OnlineMatchHost runtime, string clientId, string name)
        {
            _runtime = runtime;
            ClientId = clientId;
            _name = name;
            _listener = new TcpListener(IPAddress.Any, 0);
            _listener.Start();
            _tcpPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
            LanDiscovery.Publish(runtime.JoinCode, _tcpPort, name);
            _udp = new UdpClient();
            _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udp.EnableBroadcast = true;
            try { _udp.Client.Bind(new IPEndPoint(IPAddress.Any, LanDiscovery.UdpPort)); }
            catch (SocketException)
            {
                // Another host on this machine already bound the discovery port; the temp file still works.
            }

            _runtime.Changed += BroadcastState;
        }

        public NetTransportKind Transport => NetTransportKind.LocalLan;
        public NetSessionPhase Phase => _closed ? NetSessionPhase.Disconnected : _runtime.Phase;
        public bool IsHost => true;
        public bool IsConnected => !_closed;
        public string JoinCode => _runtime.JoinCode;
        public string StatusMessage => _runtime.LastMessage;
        public string ClientId { get; }
        public int LocalSeat => _runtime.SeatOf(ClientId);
        public string LocalName => _name;
        public IReadOnlyList<NetLobbySeat> LobbySeats => _runtime.Lobby;
        public MatchConfig DraftConfig => _runtime.Draft;
        public MatchView LatestView { get; private set; }
        public bool MatchStarted => _runtime.Phase == NetSessionPhase.Playing || _runtime.Phase == NetSessionPhase.Ended;
        public MatchController HostMatch => IsHost ? _runtime.Match : null;
        public int TcpPort => _tcpPort;

        public event Action Changed;
        public event Action<string> Error;
        public event Action HostLeft;

        public void Tick(float deltaSeconds)
        {
            if (_closed)
                return;
            AcceptPending();
            PollUdp();
            DrainPeers();
            _runtime.Tick(deltaSeconds);
            RefreshView();
        }

        public void SendCommand(MatchCommand command)
        {
            var result = _runtime.Submit(ClientId, command);
            if (!result.Ok)
                Error?.Invoke(result.Error);
            RefreshView();
        }

        public void SetReady(bool ready) => _runtime.SetReady(ClientId, ready);
        public void SetName(string name) => _runtime.SetName(ClientId, name);
        public void SetSeatKind(int seat, SeatKind? kind, string name = "") => _runtime.SetSeatKind(seat, kind, name);
        public void FillEmptySeatsWithAi() => _runtime.FillEmptySeatsWithAi();
        public void SetRules(Action<MatchConfig> edit) => _runtime.SetRules(edit);
        public void ResizeLobby(int seatCount) => _runtime.Resize(seatCount);

        public void Kick(int seat)
        {
            _runtime.Kick(seat);
        }

        public void StartMatch()
        {
            string error = _runtime.StartMatch();
            if (!string.IsNullOrEmpty(error))
                Error?.Invoke(error);
            RefreshView();
        }

        public void Dispose()
        {
            if (_closed)
                return;
            _closed = true;
            _runtime.Changed -= BroadcastState;
            _runtime.EndBecauseHostLeft();
            Broadcast(NetEnvelope.Of("HostLeft"));
            LanDiscovery.Unpublish(JoinCode);
            try { _listener.Stop(); } catch { /* ignore */ }
            try { _udp.Close(); } catch { /* ignore */ }
            foreach (var p in _peers)
                p.Dispose();
            _peers.Clear();
            HostLeft?.Invoke();
        }

        public OnlineMatchHost Runtime => _runtime;


        private void AcceptPending()
        {
            try
            {
                while (!_closed && _listener.Pending())
                {
                    var tcp = _listener.AcceptTcpClient();
                    lock (_peers)
                        _peers.Add(new NetConnection(tcp));
                }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        private void PollUdp()
        {
            if (_udp == null || _udp.Client == null || !_udp.Client.IsBound)
                return;
            try
            {
                while (_udp.Available > 0)
                {
                    var any = new IPEndPoint(IPAddress.Any, 0);
                    var data = _udp.Receive(ref any);
                    string line = Encoding.UTF8.GetString(data);
                    if (!line.StartsWith("CATANQ|", StringComparison.Ordinal))
                        continue;
                    string code = JoinCodes.Normalize(line.Substring(7));
                    if (code != JoinCode)
                        continue;
                    byte[] reply = LanDiscovery.Advertisement(JoinCode, _tcpPort, _name);
                    _udp.Send(reply, reply.Length, any);
                }
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        private void DrainPeers()
        {
            List<NetConnection> snapshot;
            lock (_peers)
                snapshot = new List<NetConnection>(_peers);
            foreach (var peer in snapshot)
            {
                if (!peer.IsAlive)
                {
                    if (!string.IsNullOrEmpty(peer.ClientId))
                        _runtime.Leave(peer.ClientId);
                    lock (_peers)
                        _peers.Remove(peer);
                    peer.Dispose();
                    continue;
                }

                peer.Poll();
                while (peer.TryDequeue(out var env))
                    Handle(peer, env);
            }
        }

        private void Handle(NetConnection peer, NetEnvelope env)
        {
            switch (env.Type)
            {
                case "Hello":
                {
                    var hello = env.Read<NetHello>() ?? new NetHello();
                    int seat = _runtime.TryJoin(hello.ClientId, hello.Name, out string error);
                    peer.ClientId = hello.ClientId;
                    peer.Send(NetEnvelope.Of("Welcome", new NetWelcome
                    {
                        Seat = seat, JoinCode = JoinCode, IsHost = false, Error = error
                    }));
                    if (seat < 0)
                        Error?.Invoke(error ?? "Join failed.");
                    BroadcastState();
                    break;
                }
                case "Command":
                    _runtime.Submit(peer.ClientId, env.Read<MatchCommand>());
                    break;
                case "Ready":
                    _runtime.SetReady(peer.ClientId, env.Read<bool>());
                    break;
                case "SetName":
                    _runtime.SetName(peer.ClientId, env.Read<string>());
                    break;
                case "Leave":
                    _runtime.Leave(peer.ClientId);
                    break;
            }
        }

        private void BroadcastState()
        {
            var lobby = new NetLobbySnapshot
            {
                JoinCode = JoinCode,
                Status = _runtime.LastMessage,
                Phase = _runtime.Phase,
                Draft = MatchView.CloneConfig(_runtime.Draft),
                Seats = new List<NetLobbySeat>(_runtime.Lobby)
            };
            Broadcast(NetEnvelope.Of("Lobby", lobby));
            if (_runtime.Match != null)
            {
                List<NetConnection> snapshot;
                lock (_peers)
                    snapshot = new List<NetConnection>(_peers);
                foreach (var peer in snapshot)
                {
                    int seat = _runtime.SeatOf(peer.ClientId);
                    if (seat < 0)
                        continue;
                    var view = _runtime.ViewFor(seat);
                    if (view != null)
                        peer.Send(NetEnvelope.Of("View", view));
                }
            }

            RefreshView();
            Changed?.Invoke();
        }

        private void Broadcast(NetEnvelope env)
        {
            List<NetConnection> snapshot;
            lock (_peers)
                snapshot = new List<NetConnection>(_peers);
            foreach (var peer in snapshot)
                if (peer.IsAlive)
                    peer.Send(env);
        }

        private void RefreshView()
        {
            int seat = LocalSeat;
            LatestView = seat >= 0 && _runtime.Match != null ? _runtime.ViewFor(seat) : null;
        }
    }

    /// <summary>LAN / same-machine guest: looks up the code, opens a TCP link, and applies lobby + view snapshots.</summary>
    public sealed class LanNetClient : INetSession
    {
        private readonly NetConnection _link;
        private readonly string _name;
        private bool _closed;
        private string _status = "Connecting…";
        private readonly List<NetLobbySeat> _lobby = new();
        private MatchConfig _draft = new();

        public static LanNetClient Connect(string joinCode, string name, string clientId, int timeoutMs = 4000) =>
            ConnectTo(LanDiscovery.Resolve(joinCode, timeoutMs), joinCode, name, clientId, timeoutMs);

        /// <summary>Connect straight to an address (tests, or when the host already published its port).</summary>
        public static LanNetClient ConnectTo(IPEndPoint end, string joinCode, string name, string clientId,
            int timeoutMs = 4000, Action pollHost = null)
        {
            if (end == null)
                throw new ArgumentNullException(nameof(end));
            string id = string.IsNullOrEmpty(clientId) ? Guid.NewGuid().ToString("N") : clientId;
            var tcp = new TcpClient();
            var done = tcp.BeginConnect(end.Address, end.Port, null, null);
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (!done.IsCompleted && DateTime.UtcNow < deadline)
            {
                pollHost?.Invoke();
                Thread.Sleep(15);
            }

            if (!done.IsCompleted)
            {
                tcp.Close();
                throw new TimeoutException("Could not reach the host. Are you on the same Wi-Fi?");
            }

            tcp.EndConnect(done);
            var link = new NetConnection(tcp);
            var session = new LanNetClient(link, id, name, JoinCodes.Normalize(joinCode));
            link.Send(NetEnvelope.Of("Hello", new NetHello { ClientId = id, Name = name, JoinCode = session.JoinCode }));
            pollHost?.Invoke();
            return session;
        }

        private LanNetClient(NetConnection link, string clientId, string name, string joinCode)
        {
            _link = link;
            ClientId = clientId;
            _name = name;
            JoinCode = joinCode;
        }

        public NetTransportKind Transport => NetTransportKind.LocalLan;
        public NetSessionPhase Phase { get; private set; } = NetSessionPhase.Lobby;
        public bool IsHost => false;
        public bool IsConnected => !_closed && _link.IsAlive;
        public string JoinCode { get; }
        public string StatusMessage => _status;
        public string ClientId { get; }
        public int LocalSeat { get; private set; } = -1;
        public string LocalName => _name;
        public IReadOnlyList<NetLobbySeat> LobbySeats => _lobby;
        public MatchConfig DraftConfig => _draft;
        public MatchView LatestView { get; private set; }
        public bool MatchStarted => Phase == NetSessionPhase.Playing || Phase == NetSessionPhase.Ended;
        public MatchController HostMatch => null;

        public event Action Changed;
        public event Action<string> Error;
        public event Action HostLeft;

        public void Tick(float deltaSeconds)
        {
            _ = deltaSeconds;
            if (_closed)
                return;
            _link.Poll();
            if (!_link.IsAlive)
            {
                _closed = true;
                Phase = NetSessionPhase.Disconnected;
                _status = "Lost the connection to the host.";
                HostLeft?.Invoke();
                Changed?.Invoke();
                return;
            }

            bool dirty = false;
            while (_link.TryDequeue(out var env))
            {
                Handle(env);
                dirty = true;
            }

            if (dirty)
                Changed?.Invoke();
        }

        public void SendCommand(MatchCommand command) => _link.Send(NetEnvelope.Of("Command", command));
        public void SetReady(bool ready) => _link.Send(NetEnvelope.Of("Ready", ready));
        public void SetName(string name) => _link.Send(NetEnvelope.Of("SetName", name ?? ""));
        public void SetSeatKind(int seat, SeatKind? kind, string name = "") { }
        public void FillEmptySeatsWithAi() { }
        public void SetRules(Action<MatchConfig> edit) { }
        public void Kick(int seat) { }
        public void ResizeLobby(int seatCount) { }
        public void StartMatch() { }

        public void Dispose()
        {
            if (_closed)
                return;
            _closed = true;
            try { _link.Send(NetEnvelope.Of("Leave")); } catch { /* ignore */ }
            _link.Dispose();
        }

        private void Handle(NetEnvelope env)
        {
            switch (env.Type)
            {
                case "Welcome":
                {
                    var w = env.Read<NetWelcome>();
                    if (w == null)
                        return;
                    if (!string.IsNullOrEmpty(w.Error) || w.Seat < 0)
                    {
                        _status = w.Error ?? "Could not join.";
                        Error?.Invoke(_status);
                        break;
                    }

                    LocalSeat = w.Seat;
                    JoinCodes.Normalize(w.JoinCode);
                    _status = "Joined the lobby.";
                    break;
                }
                case "Lobby":
                {
                    var lobby = env.Read<NetLobbySnapshot>();
                    if (lobby == null)
                        return;
                    _lobby.Clear();
                    if (lobby.Seats != null)
                        _lobby.AddRange(lobby.Seats);
                    if (lobby.Draft != null)
                        _draft = lobby.Draft;
                    Phase = lobby.Phase;
                    _status = lobby.Status ?? _status;
                    break;
                }
                case "View":
                    LatestView = env.Read<MatchView>();
                    if (LatestView != null)
                    {
                        LocalSeat = LatestView.ViewerSeat;
                        Phase = LatestView.Winner.HasValue ? NetSessionPhase.Ended : NetSessionPhase.Playing;
                    }

                    break;
                case "HostLeft":
                    Phase = NetSessionPhase.Disconnected;
                    _status = "The host left. The match is over.";
                    HostLeft?.Invoke();
                    break;
                case "Error":
                    _status = env.Read<string>() ?? "Something went wrong.";
                    Error?.Invoke(_status);
                    break;
            }
        }
    }
}
