using System;
using System.Collections.Generic;
using CatanRoguelike.Core.Match;

namespace CatanRoguelike.Core.Net
{
    /// <summary>
    /// v149 Phase 5: an in-memory "network". Several <see cref="INetSession"/> peers share one
    /// <see cref="OnlineMatchHost"/>. Used by the loopback tests and by the same-process PlayMode harness.
    /// </summary>
    public static class LoopbackHub
    {
        private static readonly Dictionary<string, OnlineMatchHost> Hosts = new();
        private static readonly object Gate = new();

        public static INetSession Host(string name, int seatCount, string clientId)
        {
            string id = string.IsNullOrEmpty(clientId) ? Guid.NewGuid().ToString("N") : clientId;
            var runtime = new OnlineMatchHost(name, seatCount, id);
            lock (Gate)
                Hosts[runtime.JoinCode] = runtime;
            return new LoopbackSession(runtime, id, name, isHost: true);
        }

        public static INetSession Join(string joinCode, string name, string clientId)
        {
            string code = JoinCodes.Normalize(joinCode);
            OnlineMatchHost runtime;
            lock (Gate)
            {
                if (!Hosts.TryGetValue(code, out runtime))
                    throw new InvalidOperationException($"No loopback lobby with the code {code}.");
            }

            string id = string.IsNullOrEmpty(clientId) ? Guid.NewGuid().ToString("N") : clientId;
            int seat = runtime.TryJoin(id, name, out string error);
            if (seat < 0)
                throw new InvalidOperationException(error);
            return new LoopbackSession(runtime, id, name, isHost: false);
        }

        public static void Forget(string joinCode)
        {
            lock (Gate)
                Hosts.Remove(JoinCodes.Normalize(joinCode));
        }

        public static void Clear()
        {
            lock (Gate)
                Hosts.Clear();
        }
    }

    public sealed class LoopbackSession : INetSession
    {
        private readonly OnlineMatchHost _host;
        private readonly string _name;
        private bool _disposed;

        internal LoopbackSession(OnlineMatchHost host, string clientId, string name, bool isHost)
        {
            _host = host;
            ClientId = clientId;
            _name = name;
            IsHost = isHost;
            _host.Changed += OnHostChanged;
            RefreshView();
        }

        public NetTransportKind Transport => NetTransportKind.Loopback;
        public NetSessionPhase Phase => _disposed ? NetSessionPhase.Disconnected : _host.Phase;
        public bool IsHost { get; }
        public bool IsConnected => !_disposed && (_host.Phase != NetSessionPhase.Disconnected);
        public string JoinCode => _host.JoinCode;
        public string StatusMessage => _host.LastMessage;
        public string ClientId { get; }
        public int LocalSeat => _host.SeatOf(ClientId);
        public string LocalName => _name;
        public IReadOnlyList<NetLobbySeat> LobbySeats => _host.Lobby;
        public MatchConfig DraftConfig => _host.Draft;
        public MatchView LatestView { get; private set; }
        public bool MatchStarted => _host.Phase == NetSessionPhase.Playing || _host.Phase == NetSessionPhase.Ended;
        public MatchController HostMatch => IsHost ? _host.Match : null;

        public event Action Changed;
        public event Action<string> Error;
        public event Action HostLeft;

        public void Tick(float deltaSeconds)
        {
            if (_disposed)
                return;
            if (IsHost)
                _host.Tick(deltaSeconds);
            RefreshView();
        }

        public void SendCommand(MatchCommand command)
        {
            if (_disposed)
                return;
            var result = _host.Submit(ClientId, command);
            if (!result.Ok)
                Error?.Invoke(result.Error);
            RefreshView();
        }

        public void SetReady(bool ready) => _host.SetReady(ClientId, ready);
        public void SetName(string name) => _host.SetName(ClientId, name);

        public void SetSeatKind(int seat, SeatKind? kind, string name = "")
        {
            if (IsHost) _host.SetSeatKind(seat, kind, name);
        }

        public void FillEmptySeatsWithAi()
        {
            if (IsHost) _host.FillEmptySeatsWithAi();
        }

        public void SetRules(Action<MatchConfig> edit)
        {
            if (IsHost) _host.SetRules(edit);
        }

        public void Kick(int seat)
        {
            if (IsHost) _host.Kick(seat);
        }

        public void ResizeLobby(int seatCount)
        {
            if (IsHost) _host.Resize(seatCount);
        }

        public void StartMatch()
        {
            if (!IsHost)
                return;
            string error = _host.StartMatch();
            if (!string.IsNullOrEmpty(error))
                Error?.Invoke(error);
            RefreshView();
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            _host.Changed -= OnHostChanged;
            if (IsHost)
            {
                _host.EndBecauseHostLeft();
                LoopbackHub.Forget(_host.JoinCode);
                HostLeft?.Invoke();
            }
            else
            {
                _host.Leave(ClientId);
            }
        }

        public OnlineMatchHost Runtime => _host;

        private void OnHostChanged()
        {
            if (_disposed)
                return;
            if (_host.Phase == NetSessionPhase.Disconnected && !IsHost)
                HostLeft?.Invoke();
            RefreshView();
            Changed?.Invoke();
        }

        private void RefreshView()
        {
            int seat = LocalSeat;
            LatestView = seat >= 0 && _host.Match != null ? _host.ViewFor(seat) : null;
        }
    }
}
