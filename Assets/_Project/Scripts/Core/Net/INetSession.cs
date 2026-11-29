using System;
using System.Collections.Generic;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;

namespace CatanRoguelike.Core.Net
{
    public enum NetTransportKind
    {
        Loopback = 0,
        LocalLan = 1,
        UnityRelay = 2
    }

    public enum NetSessionPhase
    {
        Lobby = 0,
        Playing = 1,
        Ended = 2,
        Disconnected = 3
    }

    /// <summary>One chair in the lobby (human connected, an AI, or still empty).</summary>
    [Serializable]
    public sealed class NetLobbySeat
    {
        public int Index { get; set; }
        public SeatKind? Kind { get; set; }
        public string Name { get; set; } = "";
        public bool Ready { get; set; }
        public bool Connected { get; set; }
        public bool Away { get; set; }
        /// <summary>Stable id of the human in this seat, used to reclaim it on reconnect. Empty for AI / open.</summary>
        public string ClientId { get; set; } = "";
    }

    /// <summary>
    /// v149 Phase 6: one session, two transports (local/LAN and Unity Lobby + Relay) behind the same interface.
    /// The host runs the only <see cref="MatchController"/>; every peer receives a <see cref="MatchView"/> for its
    /// own seat and sends <see cref="MatchCommand"/>s in. A loopback implementation of the same interface is used
    /// by the tests in Phase 5.
    /// </summary>
    public interface INetSession : IDisposable
    {
        NetTransportKind Transport { get; }
        NetSessionPhase Phase { get; }
        bool IsHost { get; }
        bool IsConnected { get; }
        string JoinCode { get; }
        string StatusMessage { get; }
        string ClientId { get; }
        int LocalSeat { get; }
        string LocalName { get; }
        IReadOnlyList<NetLobbySeat> LobbySeats { get; }
        MatchConfig DraftConfig { get; }
        MatchView LatestView { get; }
        bool MatchStarted { get; }
        /// <summary>The host's authoritative controller, or null on a guest.</summary>
        MatchController HostMatch { get; }

        event Action Changed;
        event Action<string> Error;
        event Action HostLeft;

        void Tick(float deltaSeconds);
        void SendCommand(MatchCommand command);
        void SetReady(bool ready);
        void SetName(string name);

        // Host-only lobby
        void SetSeatKind(int seat, SeatKind? kind, string name = "");
        void FillEmptySeatsWithAi();
        void SetRules(Action<MatchConfig> edit);
        void Kick(int seat);
        void ResizeLobby(int seatCount);
        void StartMatch();
    }

    /// <summary>How to create or join a session on a given transport.</summary>
    public static class NetSessionFactory
    {
        public const int MinSeats = MatchConfig.MinSeats;
        public const int MaxSeats = MatchConfig.MaxSeats;

        public static INetSession HostLoopback(string name, int seatCount = 4, string clientId = null) =>
            LoopbackHub.Host(name, seatCount, clientId);

        public static INetSession JoinLoopback(string joinCode, string name, string clientId = null) =>
            LoopbackHub.Join(joinCode, name, clientId);

        public static INetSession HostLan(string name, int seatCount = 4, string clientId = null) =>
            LanNetHost.Start(name, seatCount, clientId);

        public static INetSession JoinLan(string joinCode, string name, string clientId = null) =>
            LanNetClient.Connect(joinCode, name, clientId);

        /// <summary>
        /// Host an internet session through Unity Lobby + Relay when a project ID is configured; otherwise
        /// throw <see cref="RelayUnavailableException"/> with a message the HUD can show.
        /// </summary>
        public static INetSession HostRelay(string name, int seatCount = 4, string clientId = null) =>
            RelayNetSession.Host(name, seatCount, clientId);

        public static INetSession JoinRelay(string joinCode, string name, string clientId = null) =>
            RelayNetSession.Join(joinCode, name, clientId);
    }

    public sealed class RelayUnavailableException : Exception
    {
        public RelayUnavailableException(string message) : base(message) { }
    }
}
