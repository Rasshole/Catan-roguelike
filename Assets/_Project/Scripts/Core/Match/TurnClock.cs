using System;

namespace CatanRoguelike.Core.Match
{
    /// <summary>
    /// v134 (DECIDED): 1.5-minute turns. Each player starts with 1 "extra turn time" charge, activated manually
    /// for +90 s on one turn, and gains +1 charge every 5 rounds. In the last 5 seconds the HUD number pulses.
    /// Pure time math only; charges live on <see cref="MatchSeatState"/> and are spent through a command.
    /// Leader pick at match start uses its own 3-minute clock; real turns keep the match's configured length.
    /// </summary>
    public sealed class TurnClock
    {
        public const float TurnSeconds = 90f;
        public const float ExtraTimeSeconds = 90f;
        public const float PulseThresholdSeconds = 5f;
        public const float LeaderPickSeconds = 180f;
        public const int StartingCharges = 1;
        public const int RoundsPerNewCharge = 5;

        public TurnClock() : this(TurnSeconds, true)
        {
        }

        /// <summary>v143: the setup screen picks the turn length, or switches the timer off entirely.</summary>
        public TurnClock(float turnSeconds, bool enabled)
        {
            Seconds = turnSeconds > 0f ? turnSeconds : TurnSeconds;
            Enabled = enabled;
            Budget = Seconds;
        }

        /// <summary>Length of a fresh real turn (not the leader-pick clock).</summary>
        public float Seconds { get; }

        /// <summary>False = untimed: never expires, never pulses.</summary>
        public bool Enabled { get; private set; }

        public float Elapsed { get; private set; }
        public float Budget { get; private set; }
        public bool Paused { get; set; }

        public float Remaining => Enabled ? Math.Max(0f, Budget - Elapsed) : Budget;
        public bool Expired => Enabled && Remaining <= 0f;

        /// <summary>True in the last 5 seconds: the HUD grows/pulses the number so you know to use a charge.</summary>
        public bool ShouldPulse => Enabled && !Expired && Remaining <= PulseThresholdSeconds;

        /// <summary>Whole seconds for display, rounded up (so "1" shows until the very end).</summary>
        public int DisplaySeconds => (int)Math.Ceiling(Remaining);

        /// <summary>Leader pick is always 3 minutes; every other phase uses the configured turn length.</summary>
        public static float SecondsForPhase(MatchPhase phase, float turnSeconds) =>
            phase == MatchPhase.CivPick
                ? LeaderPickSeconds
                : (turnSeconds > 0f ? turnSeconds : TurnSeconds);

        public void StartTurn() => StartTurn(Seconds);

        public void StartTurn(float seconds)
        {
            Elapsed = 0f;
            Budget = seconds > 0f ? seconds : Seconds;
            Paused = false;
        }

        public void StartForPhase(MatchPhase phase) => StartTurn(SecondsForPhase(phase, Seconds));

        public void Tick(float deltaSeconds)
        {
            if (!Enabled || Paused || deltaSeconds <= 0f)
                return;
            Elapsed += deltaSeconds;
        }

        public void AddExtraTime() => Budget += ExtraTimeSeconds;

        /// <summary>Online guests (and the host table HUD) copy the host clock so the timer actually ticks.</summary>
        public void SyncDisplay(float remaining, bool enabled)
        {
            Enabled = enabled;
            Budget = Math.Max(0f, remaining);
            Elapsed = 0f;
        }

        /// <summary>Scale 1 normally; in the last 5 s pulses between ~1.15 and ~1.6 (grows as time runs out).</summary>
        public float PulseScale(float timeSeconds)
        {
            if (!ShouldPulse)
                return 1f;
            float urgency = 1f - Remaining / PulseThresholdSeconds;
            float wave = 0.5f + 0.5f * (float)Math.Sin(timeSeconds * Math.PI * 4.0);
            return 1.15f + 0.25f * urgency + 0.2f * wave;
        }

        /// <summary>Charges a player has after <paramref name="completedRounds"/> full rounds if none were spent.</summary>
        public static int ChargesEarned(int completedRounds) =>
            StartingCharges + Math.Max(0, completedRounds) / RoundsPerNewCharge;
    }
}
