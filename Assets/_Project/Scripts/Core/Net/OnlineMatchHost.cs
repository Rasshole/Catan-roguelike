using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;

namespace CatanRoguelike.Core.Net
{
    /// <summary>
    /// v149: the host-side match and lobby, shared by the loopback and LAN transports. It is the only place a
    /// <see cref="MatchController"/> runs. Clients send commands; after every accepted command (and on the clock)
    /// each seat gets a fresh <see cref="MatchView"/>. Simultaneous-phase commands (discards, votes, bids) are
    /// queued and applied in official seat order so the hash matches a hot-seat replay of the same log.
    /// </summary>
    public sealed class OnlineMatchHost
    {
        public string JoinCode { get; }
        public NetSessionPhase Phase { get; private set; } = NetSessionPhase.Lobby;
        public MatchConfig Draft { get; }
        public MatchController Match { get; private set; }
        public TurnClock Clock { get; private set; }
        private (int seat, int turn, MatchPhase phase) _clockKey;
        public IReadOnlyList<NetLobbySeat> Lobby => _lobby;
        public string LastMessage { get; private set; } = "";
        public IReadOnlyList<MatchCommand> CommandLog => Match == null
            ? Array.Empty<MatchCommand>()
            : (IReadOnlyList<MatchCommand>)Match.CommandLog;
        public bool IsOver => Match != null && Match.IsOver;

        public event Action Changed;

        private readonly List<NetLobbySeat> _lobby = new();
        private readonly Dictionary<string, int> _clientToSeat = new();
        private readonly List<MatchCommand> _inbox = new();
        private readonly HashSet<string> _connected = new();
        private MatchTradeOffer _tradeSeen;
        private float _tradeAge;

        public OnlineMatchHost(string hostName, int seatCount, string hostClientId, string joinCode = null)
        {
            if (seatCount < MatchConfig.MinSeats || seatCount > MatchConfig.MaxSeats)
                throw new ArgumentOutOfRangeException(nameof(seatCount));
            JoinCode = string.IsNullOrEmpty(joinCode) ? JoinCodes.New() : JoinCodes.Normalize(joinCode);
            Draft = new MatchConfig
            {
                MapSize = MatchConfig.RecommendedMap(seatCount),
                Seed = Environment.TickCount,
                PartyRules = true,
                Fishermen = true,
                FriendlyRobber = true,
                TurnTimer = true,
                EventCards = true,
                Shenanigans = true
            };
            for (int i = 0; i < seatCount; i++)
                _lobby.Add(new NetLobbySeat { Index = i, Kind = null, Name = "", Ready = false });
            Sit(0, hostClientId, hostName);
            _lobby[0].Ready = true;
        }

        public int SeatOf(string clientId) =>
            _clientToSeat.TryGetValue(clientId ?? "", out int s) ? s : -1;

        public bool IsConnected(string clientId) =>
            !string.IsNullOrEmpty(clientId) && _connected.Contains(clientId);

        public int TryJoin(string clientId, string name, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(clientId))
            {
                error = "Missing client id.";
                return -1;
            }

            if (_clientToSeat.TryGetValue(clientId, out int existing))
            {
                _connected.Add(clientId);
                _lobby[existing].Connected = true;
                _lobby[existing].Away = false;
                if (!string.IsNullOrEmpty(name))
                    _lobby[existing].Name = name;
                if (Match != null && existing < Match.State.Seats.Count)
                    Match.State.Seats[existing].Kind = SeatKind.Human;
                Changed?.Invoke();
                return existing;
            }

            if (Phase != NetSessionPhase.Lobby)
            {
                error = "The match has already started.";
                return -1;
            }

            int open = _lobby.FindIndex(s => s.Kind == null);
            if (open < 0)
            {
                error = "The lobby is full.";
                return -1;
            }

            Sit(open, clientId, name);
            Changed?.Invoke();
            return open;
        }

        public void Leave(string clientId)
        {
            if (string.IsNullOrEmpty(clientId) || !_clientToSeat.TryGetValue(clientId, out int seat))
                return;
            _connected.Remove(clientId);
            _lobby[seat].Connected = false;
            if (Phase == NetSessionPhase.Lobby)
            {
                _clientToSeat.Remove(clientId);
                _lobby[seat].Kind = null;
                _lobby[seat].Name = "";
                _lobby[seat].Ready = false;
                _lobby[seat].ClientId = "";
                _lobby[seat].Away = false;
            }
            else
            {
                _lobby[seat].Away = true;
                LastMessage = $"{_lobby[seat].Name} is away. The AI will play until they rejoin.";
            }

            Changed?.Invoke();
        }

        public void SetName(string clientId, string name)
        {
            int seat = SeatOf(clientId);
            if (seat < 0 || string.IsNullOrEmpty(name))
                return;
            _lobby[seat].Name = name.Trim();
            if (Match != null)
                Match.State.Seats[seat].Name = _lobby[seat].Name;
            Changed?.Invoke();
        }

        public void SetReady(string clientId, bool ready)
        {
            int seat = SeatOf(clientId);
            if (seat < 0 || Phase != NetSessionPhase.Lobby)
                return;
            _lobby[seat].Ready = ready;
            Changed?.Invoke();
        }

        public void SetSeatKind(int seat, SeatKind? kind, string name)
        {
            if (Phase != NetSessionPhase.Lobby || seat < 0 || seat >= _lobby.Count || seat == 0)
                return;
            if (kind == null)
            {
                if (!string.IsNullOrEmpty(_lobby[seat].ClientId))
                    _clientToSeat.Remove(_lobby[seat].ClientId);
                _lobby[seat].Kind = null;
                _lobby[seat].Name = "";
                _lobby[seat].Ready = false;
                _lobby[seat].Connected = false;
                _lobby[seat].ClientId = "";
            }
            else if (kind == SeatKind.Ai)
            {
                if (!string.IsNullOrEmpty(_lobby[seat].ClientId))
                    _clientToSeat.Remove(_lobby[seat].ClientId);
                _lobby[seat].Kind = SeatKind.Ai;
                _lobby[seat].Name = string.IsNullOrEmpty(name) ? $"AI {seat + 1}" : name;
                _lobby[seat].Ready = true;
                _lobby[seat].Connected = false;
                _lobby[seat].ClientId = "";
            }

            Changed?.Invoke();
        }

        public void FillEmptySeatsWithAi()
        {
            if (Phase != NetSessionPhase.Lobby)
                return;
            for (int i = 0; i < _lobby.Count; i++)
                if (_lobby[i].Kind == null)
                    SetSeatKind(i, SeatKind.Ai, $"AI {i + 1}");
        }

        public void SetRules(Action<MatchConfig> edit)
        {
            if (Phase != NetSessionPhase.Lobby || edit == null)
                return;
            edit(Draft);
            if (Draft.Seats.Count != _lobby.Count)
            {
                // Seat count is owned by the lobby chairs, not the draft list (filled at StartMatch).
            }

            if (Draft.TurnSeconds < MatchConfig.MinTurnSeconds)
                Draft.TurnSeconds = MatchConfig.MinTurnSeconds;
            if (Draft.TurnSeconds > MatchConfig.MaxTurnSeconds)
                Draft.TurnSeconds = MatchConfig.MaxTurnSeconds;
            Changed?.Invoke();
        }

        public void Kick(int seat)
        {
            if (Phase != NetSessionPhase.Lobby || seat <= 0 || seat >= _lobby.Count)
                return;
            SetSeatKind(seat, null, "");
        }

        public void Resize(int seatCount)
        {
            if (Phase != NetSessionPhase.Lobby)
                return;
            if (seatCount < MatchConfig.MinSeats || seatCount > MatchConfig.MaxSeats)
                return;
            while (_lobby.Count < seatCount)
                _lobby.Add(new NetLobbySeat { Index = _lobby.Count });
            while (_lobby.Count > seatCount)
            {
                var last = _lobby[_lobby.Count - 1];
                if (!string.IsNullOrEmpty(last.ClientId))
                    _clientToSeat.Remove(last.ClientId);
                _lobby.RemoveAt(_lobby.Count - 1);
            }

            for (int i = 0; i < _lobby.Count; i++)
                _lobby[i].Index = i;
            Draft.MapSize = MatchConfig.RecommendedMap(seatCount);
            Changed?.Invoke();
        }

        public string StartMatch()
        {
            if (Phase != NetSessionPhase.Lobby)
                return "The match has already started.";
            for (int i = 0; i < _lobby.Count; i++)
            {
                if (_lobby[i].Kind == null)
                    return "Fill the open seats with AI first, or wait for a friend.";
                if (_lobby[i].Kind == SeatKind.Human && !_lobby[i].Ready)
                    return $"{_lobby[i].Name} is not ready yet.";
            }

            Draft.Seats = _lobby.Select(s => new SeatConfig(s.Kind ?? SeatKind.Ai, s.Name)).ToList();
            try
            {
                Draft.Validate();
            }
            catch (ArgumentException ex)
            {
                return ex.Message;
            }

            Match = new MatchController(Draft);
            Clock = new TurnClock(Draft.TurnSeconds, Draft.TurnTimer);
            Clock.StartForPhase(Match.State.Phase);
            _clockKey = ClockKey();
            Phase = NetSessionPhase.Playing;
            LastMessage = "The match is on.";
            FlushAi();
            Changed?.Invoke();
            return null;
        }

        public void Tick(float deltaSeconds)
        {
            if (Phase != NetSessionPhase.Playing || Match == null || Match.IsOver)
            {
                if (Match != null && Match.IsOver)
                    Phase = NetSessionPhase.Ended;
                return;
            }

            FlushInbox();
            FlushAi();
            if (TickTradeTimeout(deltaSeconds))
                return;
            Clock.Tick(deltaSeconds);
            if (Clock.Expired)
            {
                LastMessage = $"{Match.State.Acting.Name} ran out of time.";
                MatchRunner.ResolveTimeout(Match);
                Clock.StartForPhase(Match.State.Phase);
                _clockKey = ClockKey();
                FlushAi();
                RestartClockIfNeeded();
                Changed?.Invoke();
            }
        }

        public MatchCommandResult Submit(string clientId, MatchCommand command)
        {
            if (Phase != NetSessionPhase.Playing || Match == null)
                return MatchCommandResult.Rejected("The match has not started.");
            if (command == null)
                return MatchCommandResult.Rejected("No command.");
            int seat = SeatOf(clientId);
            if (seat < 0)
                return MatchCommandResult.Rejected("You are not in this match.");
            if (_lobby[seat].Away)
                return MatchCommandResult.Rejected("This seat is away; rejoin to play.");
            if (command.Seat != seat)
                return MatchCommandResult.Rejected("You can only act for your own seat.");
            return SubmitFromSeat(command);
        }

        /// <summary>Apply or buffer a command already stamped with its seat (tests, the host's own seat, the inbox flush).</summary>
        public MatchCommandResult SubmitFromSeat(MatchCommand command)
        {
            if (Phase != NetSessionPhase.Playing || Match == null)
                return MatchCommandResult.Rejected("The match has not started.");
            if (command == null)
                return MatchCommandResult.Rejected("No command.");

            if (CanApplyNow(command))
            {
                var result = ApplyNow(command);
                if (result.Ok)
                {
                    FlushInbox();
                    FlushAi();
                }

                return result;
            }

            if (IsBufferable(command))
            {
                _inbox.RemoveAll(c => c.Seat == command.Seat && c.Type == command.Type);
                _inbox.Add(command);
                Changed?.Invoke();
                return MatchCommandResult.Accepted;
            }

            return MatchCommandResult.Rejected($"Not seat {command.Seat}'s turn (seat {Match.State.ActingSeat} acts).");
        }

        public MatchView ViewFor(int seat)
        {
            if (Match == null || seat < 0 || seat >= Match.State.Seats.Count)
                return null;
            var clock = new MatchViewClock
            {
                TradeSecondsLeft = TradeSecondsLeft,
                TurnSecondsLeft = Clock == null ? 0f : Clock.Remaining,
                TurnTimerEnabled = Clock != null && Clock.Enabled,
                TurnTimerPulsing = Clock != null && Clock.ShouldPulse,
                LastMessage = LastMessage
            };
            return MatchView.ForSeat(Match.State, seat, clock);
        }

        public float TradeSecondsLeft
        {
            get
            {
                if (Match?.State.ActiveTrade == null)
                    return 0f;
                return Match.State.ActiveTrade == _tradeSeen
                    ? Math.Max(0f, HotSeatSession.TradeOpenSeconds - _tradeAge)
                    : HotSeatSession.TradeOpenSeconds;
            }
        }

        public void EndBecauseHostLeft()
        {
            Phase = NetSessionPhase.Disconnected;
            LastMessage = "The host left. The match is over.";
            Changed?.Invoke();
        }

        private void Sit(int seat, string clientId, string name)
        {
            _lobby[seat].Kind = SeatKind.Human;
            _lobby[seat].Name = string.IsNullOrEmpty(name) ? $"Player {seat + 1}" : name.Trim();
            _lobby[seat].ClientId = clientId;
            _lobby[seat].Connected = true;
            _lobby[seat].Away = false;
            _lobby[seat].Ready = seat == 0;
            _clientToSeat[clientId] = seat;
            _connected.Add(clientId);
        }

        private bool CanApplyNow(MatchCommand command)
        {
            var state = Match.State;
            if (command.Type == MatchCommandType.RespondTrade)
                return state.ActiveTrade != null && command.Seat != state.ActiveTrade.From;
            if (command.Type == MatchCommandType.UseExtraTime)
                return command.Seat == state.CurrentSeat;
            return command.Seat == state.ActingSeat;
        }

        private static bool IsBufferable(MatchCommand command) =>
            command.Type == MatchCommandType.Discard
            || command.Type == MatchCommandType.CastVote
            || command.Type == MatchCommandType.PlaceBid;

        private MatchCommandResult ApplyNow(MatchCommand command)
        {
            var result = Match.Apply(command);
            if (!result.Ok)
            {
                LastMessage = result.Error;
                Changed?.Invoke();
                return result;
            }

            if (command.Type == MatchCommandType.UseExtraTime)
                Clock.AddExtraTime();
            if (Match.IsOver)
            {
                Phase = NetSessionPhase.Ended;
                LastMessage = $"{Match.State.Seats[Match.State.Winner ?? 0].Name} wins!";
            }

            Clock.Paused = false;
            RestartClockIfNeeded();
            Changed?.Invoke();
            return result;
        }

        private void FlushInbox()
        {
            bool progress = true;
            int guard = 0;
            while (progress && guard++ < 64 && Match != null && !Match.IsOver)
            {
                progress = false;
                int acting = Match.State.ActingSeat;
                int i = _inbox.FindIndex(c => c.Seat == acting && CanApplyNow(c));
                if (i < 0)
                    continue;
                var cmd = _inbox[i];
                _inbox.RemoveAt(i);
                var result = ApplyNow(cmd);
                progress = result.Ok;
            }
        }

        private void FlushAi()
        {
            int guard = 0;
            while (Match != null && !Match.IsOver && guard++ < 10000 && HasAiWork())
            {
                var pending = MatchRunner.PendingAiResponse(Match);
                if (pending != null)
                {
                    ApplyNow(pending);
                    continue;
                }

                if (Match.State.Acting.IsAi || IsAway(Match.State.ActingSeat))
                    ApplyNow(MatchAi.ChooseCommand(Match));
                else
                    break;
            }

            RestartClockIfNeeded();
        }

        private (int seat, int turn, MatchPhase phase) ClockKey() =>
            Match == null ? default : (Match.State.ActingSeat, Match.State.TurnNumber, Match.State.Phase);

        private void RestartClockIfNeeded()
        {
            if (Match == null || Clock == null)
                return;
            var key = ClockKey();
            if (key == _clockKey)
                return;
            _clockKey = key;
            Clock.StartForPhase(Match.State.Phase);
        }

        private bool HasAiWork()
        {
            if (Match == null || Match.IsOver)
                return false;
            if (Match.State.FishReplaceSeat >= 0)
            {
                int overflow = Match.State.FishReplaceSeat;
                return Match.State.Seats[overflow].IsAi || IsAway(overflow);
            }
            if (MatchRunner.PendingAiResponse(Match) != null)
                return true;
            int seat = Match.State.ActingSeat;
            return Match.State.Seats[seat].IsAi || IsAway(seat);
        }

        private bool IsAway(int seat) =>
            seat >= 0 && seat < _lobby.Count && _lobby[seat].Kind == SeatKind.Human && _lobby[seat].Away;

        private bool TickTradeTimeout(float deltaSeconds)
        {
            var trade = Match.State.ActiveTrade;
            if (trade == null)
            {
                _tradeSeen = null;
                _tradeAge = 0f;
                return false;
            }

            if (!ReferenceEquals(trade, _tradeSeen))
            {
                _tradeSeen = trade;
                _tradeAge = 0f;
            }

            _tradeAge += Math.Max(0f, deltaSeconds);
            if (_tradeAge < HotSeatSession.TradeOpenSeconds)
                return false;
            var result = Match.Apply(MatchCommand.Simple(MatchCommandType.CancelTrade, trade.From));
            _tradeSeen = null;
            _tradeAge = 0f;
            if (!result.Ok)
                return false;
            LastMessage = $"{Match.State.Seats[trade.From].Name}'s trade offer closed after {HotSeatSession.TradeOpenSeconds:0} s.";
            FlushAi();
            Changed?.Invoke();
            return true;
        }
    }
}
