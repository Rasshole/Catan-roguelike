using System;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Net;

namespace CatanRoguelike.Core.Match
{
    /// <summary>
    /// v134 Phase 2: pass-and-play driver around a <see cref="MatchController"/>. It owns the turn clock
    /// (1.5 min turns, manual +90 s charge, pulsing last 5 s), runs AI seats, resolves human timeouts, and
    /// gates each human turn behind a pass screen so the previous player's hand is hidden while the device
    /// changes hands. Pure C#: the HUD only renders it and forwards button presses as commands.
    /// </summary>
    public sealed class HotSeatSession
    {
        public MatchController Match { get; private set; }
        public TurnClock Clock { get; private set; }

        /// <summary>True while the "pass the device to X" screen covers the table (clock paused, hands hidden).</summary>
        private bool _passScreenPending;
        public bool PassScreenPending
        {
            get => !IsOnline && _passScreenPending;
            private set => _passScreenPending = value;
        }

        /// <summary>Seat that last saw its hand; a pass screen appears whenever a different human takes over.</summary>
        public int LastRevealedHumanSeat { get; private set; } = -1;

        public string LastMessage { get; private set; } = "";

        /// <summary>v146: a player trade offer stays open this long, then closes by itself.</summary>
        public const float TradeOpenSeconds = 15f;

        /// <summary>v149: set when this table is an online session (no pass screen, commands go to the host).</summary>
        public INetSession Online { get; private set; }
        public bool IsOnline => Online != null;
        public int LocalSeat => Online != null ? Online.LocalSeat : -1;

        /// <summary>
        /// v150: seat whose private cards this client should show. Online: always the local seat.
        /// Pass-and-play: the acting seat (the device holder).
        /// </summary>
        public int ViewSeat =>
            IsOnline && LocalSeat >= 0 && LocalSeat < (Match?.State.Seats.Count ?? 0)
                ? LocalSeat
                : Match.State.ActingSeat;

        /// <summary>
        /// v150: this client may issue the acting seat's turn actions (roll, build, trade, end turn, play a card).
        /// Online: only on your own turn. Pass-and-play: the acting seat is a human and the pass screen is down.
        /// Answering a trade or discarding after a 7 uses their own panels, not these actions.
        /// </summary>
        public bool CanIssueTurnActions =>
            !IsOver && !PassScreenPending
            && (IsOnline ? LocalSeat >= 0 && LocalSeat == State.ActingSeat : !Acting.IsAi);

        private MatchTradeOffer _tradeSeen;
        private float _tradeAge;

        /// <summary>Seconds until the open offer closes (0 when none is open).</summary>
        public float TradeSecondsLeft =>
            Match.State.ActiveTrade == null ? 0f
            : Match.State.ActiveTrade == _tradeSeen ? Math.Max(0f, TradeOpenSeconds - _tradeAge) : TradeOpenSeconds;

        public event Action Changed;

        private (int seat, int turn, int step, MatchPhase phase) _turnKey;

        public HotSeatSession(MatchConfig config)
        {
            Match = new MatchController(config);
            Clock = new TurnClock(config.TurnSeconds, config.TurnTimer);
            _turnKey = Key();
            BeginTurn(force: true);
        }

        /// <summary>v149: drive the existing table HUD from an online session (host or guest).</summary>
        public static HotSeatSession ForOnline(INetSession session)
        {
            if (session == null)
                throw new ArgumentNullException(nameof(session));
            if (session.LatestView == null && session.HostMatch == null)
                throw new InvalidOperationException("The match has not started.");
            var table = new HotSeatSession(session);
            table.SyncFromNetwork();
            return table;
        }

        private HotSeatSession(INetSession session)
        {
            Online = session;
            session.Changed += () =>
            {
                SyncFromNetwork();
                Changed?.Invoke();
            };
            SyncFromNetwork();
            _turnKey = Key();
        }

        public MatchState State => Match.State;
        public bool IsOver => Match.IsOver;
        public MatchSeatState Current => Match.State.Current;
        /// <summary>v135: the seat holding the device: the current seat, or a seat discarding after a 7.</summary>
        public MatchSeatState Acting => Match.State.Acting;
        public int HumanCount => Match.State.Config.HumanCount;

        /// <summary>A seat's hand may be shown only to itself, on its own turn, after the pass screen.</summary>
        public bool IsHandVisible(int seat) =>
            IsOnline
                ? !IsOver && seat == LocalSeat && seat >= 0
                : !PassScreenPending && !Match.State.Seats[seat].IsAi && seat == Match.State.ActingSeat && !IsOver;

        public bool CanUseExtraTime
        {
            get
            {
                var s = Current;
                return Clock.Enabled && !IsOver && !s.IsAi && !PassScreenPending && !Match.IsPregame
                       && s.ExtraTimeCharges > 0 && !s.ExtraTimeUsedThisTurn
                       && (!IsOnline || LocalSeat == Match.State.CurrentSeat);
            }
        }

        public void ConfirmPass()
        {
            if (!PassScreenPending)
                return;
            PassScreenPending = false;
            LastRevealedHumanSeat = Match.State.ActingSeat;
            StartClock();
            Changed?.Invoke();
        }

        /// <summary>Advances time. AI seats act immediately; an expired human turn is resolved by the AI policy.</summary>
        public void Tick(float deltaSeconds)
        {
            if (IsOnline)
            {
                Online.Tick(deltaSeconds);
                SyncFromNetwork();
                if (IsOver)
                    LastMessage = Online.StatusMessage;
                // Rebuilding the table every frame destroys buttons between mouse-down and mouse-up,
                // so online clicks (civ pick, and everything else) never land. Only notify on a real change.
                ulong hash = Match != null ? Match.State.ComputeHash() : 0;
                int log = Match?.CommandLog.Count ?? 0;
                string message = LastMessage ?? "";
                if (hash != _onlineSeenHash || log != _onlineSeenLog || message != _onlineSeenMessage)
                {
                    _onlineSeenHash = hash;
                    _onlineSeenLog = log;
                    _onlineSeenMessage = message;
                    Changed?.Invoke();
                }

                return;
            }

            if (IsOver)
                return;
            if (MatchRunner.HasAiWork(Match))
            {
                RunAi();
                return;
            }

            if (PassScreenPending)
                return;
            if (TickTradeTimeout(deltaSeconds))
                return;
            Clock.Tick(deltaSeconds);
            if (Clock.Expired)
            {
                LastMessage = $"{Acting.Name} ran out of time.";
                MatchRunner.ResolveTimeout(Match);
                AfterChange();
                RunAi();
            }
        }

        public MatchCommandResult Apply(MatchCommand command)
        {
            if (IsOnline)
            {
                if (command != null && LocalSeat >= 0)
                    command.Seat = LocalSeat;
                Online.SendCommand(command);
                SyncFromNetwork();
                Changed?.Invoke();
                return string.IsNullOrEmpty(Online.StatusMessage)
                       || Online.StatusMessage == LastMessage
                    ? MatchCommandResult.Accepted
                    : MatchCommandResult.Rejected(Online.StatusMessage);
            }

            if (PassScreenPending)
                return MatchCommandResult.Rejected("Pass the device first.");
            var result = Match.Apply(command);
            if (!result.Ok)
            {
                LastMessage = result.Error;
                Changed?.Invoke();
                return result;
            }

            if (command.Type == MatchCommandType.UseExtraTime)
                Clock.AddExtraTime();
            AfterChange();
            if (MatchRunner.HasAiWork(Match))
                RunAi();
            return result;
        }

        public MatchCommandResult UseExtraTime() =>
            Apply(MatchCommand.Simple(MatchCommandType.UseExtraTime, Match.State.CurrentSeat));

        public MatchCommandResult EndTurn() =>
            Apply(MatchCommand.Simple(MatchCommandType.EndTurn, Match.State.CurrentSeat));

        public MatchCommandResult Roll() =>
            Apply(MatchCommand.Simple(MatchCommandType.RollDice, Match.State.CurrentSeat));

        /// <summary>One suggested action for the current human (the AI policy), e.g. for setup placement.</summary>
        public MatchCommandResult ApplySuggested()
        {
            if (IsOver || Acting.IsAi || PassScreenPending)
                return MatchCommandResult.Rejected("Not a human turn.");
            return Apply(MatchAi.ChooseCommand(Match));
        }

        /// <summary>Applies suggestions until the policy would end the turn (it never ends the turn itself).</summary>
        public int AutoBuild(int maxCommands = 32)
        {
            if (IsOnline)
                return 0;
            int seat = Match.State.ActingSeat;
            int turn = Match.State.TurnNumber;
            int applied = 0;
            while (applied < maxCommands && !IsOver && !PassScreenPending
                   && Match.State.ActingSeat == seat && Match.State.TurnNumber == turn)
            {
                var command = MatchAi.ChooseCommand(Match);
                if (command.Type == MatchCommandType.EndTurn)
                    break;
                if (!Apply(command).Ok)
                    break;
                applied++;
                if (Match.IsSetup)
                    break;
            }

            return applied;
        }

        /// <summary>v146: ages the open offer; at <see cref="TradeOpenSeconds"/> it is withdrawn automatically.</summary>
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
            if (_tradeAge < TradeOpenSeconds)
                return false;
            var result = Match.Apply(MatchCommand.Simple(MatchCommandType.CancelTrade, trade.From));
            _tradeSeen = null;
            _tradeAge = 0f;
            if (!result.Ok)
                return false;
            LastMessage = $"{Match.State.Seats[trade.From].Name}'s trade offer closed after {TradeOpenSeconds:0} s.";
            AfterChange();
            RunAi();
            return true;
        }

        private void RunAi()
        {
            if (!MatchRunner.HasAiWork(Match))
                return;
            MatchRunner.AdvanceAi(Match);
            AfterChange();
        }

        private void AfterChange()
        {
            var key = Key();
            if (key.seat != _turnKey.seat || key.turn != _turnKey.turn || key.phase != _turnKey.phase)
            {
                _turnKey = key;
                BeginTurn(force: false);
            }
            else
            {
                _turnKey = key;
            }

            if (IsOver)
                LastMessage = $"{Match.State.Seats[Match.State.Winner ?? 0].Name} wins!";
            Changed?.Invoke();
        }

        private void StartClock() => Clock.StartForPhase(Match.State.Phase);

        private void BeginTurn(bool force)
        {
            StartClock();
            if (IsOver || Acting.IsAi)
            {
                PassScreenPending = false;
                return;
            }

            // A pass screen whenever a different human takes the device (always for the first human turn
            // in a game with 2+ humans; never in a 1-human game, where nobody else is looking).
            int seat = Match.State.ActingSeat;
            PassScreenPending = HumanCount >= 2 && seat != LastRevealedHumanSeat;
            if (!PassScreenPending)
                LastRevealedHumanSeat = seat;
            Clock.Paused = PassScreenPending;
            _ = force;
        }

        private void SyncFromNetwork()
        {
            if (Online == null)
                return;
            LastMessage = Online.StatusMessage ?? "";
            if (Online.HostMatch != null)
            {
                Match = Online.HostMatch;
                Clock = Clock ?? new TurnClock(Match.State.Config.TurnSeconds, Match.State.Config.TurnTimer);
            }
            else if (Online.LatestView != null)
            {
                var view = Online.LatestView;
                if (Match == null || Match.IsDisplayOnly)
                {
                    var board = Match?.State.Board ?? MapPresets.CreateBoard(
                        view.Config.MapSize, view.Config.Seed,
                        new MapGenerationOptions(fishermenOfCatan: view.Config.Fishermen, shuffleTerrain: true, goldenDesert: view.Config.GoldenDesert));
                    if (Match == null)
                        Match = MatchViewSync.ForDisplay(view, board);
                    else
                        MatchViewSync.Apply(Match.State, view);
                }

                Clock = Clock ?? new TurnClock(view.Config.TurnSeconds, view.Config.TurnTimer);
            }

            if (Online.LatestView != null)
            {
                Clock = Clock ?? new TurnClock(
                    Online.LatestView.Config.TurnSeconds, Online.LatestView.Config.TurnTimer);
                Clock.SyncDisplay(Online.LatestView.TurnSecondsLeft, Online.LatestView.TurnTimerEnabled);
            }

            if (LocalSeat >= 0)
                LastRevealedHumanSeat = LocalSeat;
        }

        private (int seat, int turn, int step, MatchPhase phase) Key() =>
            Match == null ? default
            : (Match.State.ActingSeat, Match.State.TurnNumber, Match.State.SetupStep, Match.State.Phase);

        private ulong _onlineSeenHash;
        private int _onlineSeenLog = -1;
        private string _onlineSeenMessage;
    }
}
