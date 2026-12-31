using System;
using System.Collections.Generic;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Map;

namespace CatanRoguelike.Core.Yield
{
    /// <summary>
    /// Official Fishermen of Catan supply (11×1, 10×2, 8×3, plus the old boot).
    /// An empty bag is refilled from the discard pile only (tokens still in hand stay out).
    /// </summary>
    public static class FishTokenBag
    {
        public static readonly int[] DefaultTokenValues = FishermenTokens.OfficialSupply();

        public static void EnsureInitialized(GameState state, int runSeed)
        {
            if (state == null || !FishermenRules.IsEnabled(state))
                return;

            state.FishBagRemaining ??= new List<int>();
            state.FishDiscard ??= new List<int>();
            state.PlayerFishTokens ??= new List<int>();
            state.AiFishTokens ??= new List<int>();
            if (state.FishBagRemaining.Count > 0 || state.FishDiscard.Count > 0)
                return;
            if (state.PlayerFishTokens.Count > 0 || state.AiFishTokens.Count > 0 || state.OldBootPlayer >= 0)
                return;

            state.FishBagRemaining = new List<int>(DefaultTokenValues);
            Shuffle(state.FishBagRemaining, runSeed ^ 0xF15E);
        }

        /// <summary>Draw the next face-down token (0 is the boot). Returns -1 if nothing is left to draw.</summary>
        public static int Draw(GameState state, int runSeed)
        {
            if (state == null)
                return -1;
            state.FishBagRemaining ??= new List<int>();
            state.FishDiscard ??= new List<int>();
            if (state.FishBagRemaining.Count == 0)
            {
                if (state.FishDiscard.Count == 0)
                    return -1;
                state.FishBagRemaining.AddRange(state.FishDiscard);
                state.FishDiscard.Clear();
                Shuffle(state.FishBagRemaining, runSeed ^ 0xF15E ^ (state.Board?.DayNumber ?? 0));
            }

            int value = state.FishBagRemaining[0];
            state.FishBagRemaining.RemoveAt(0);
            return value;
        }

        /// <summary>
        /// Give one token from the supply to <paramref name="player"/>. The boot is assigned immediately
        /// and is not a held token. At 7 tokens, optionally discards a 1 and replaces once, then stops.
        /// Returns the drawn value (0 boot, 1–3 fish, -1 none / stopped without a draw).
        /// </summary>
        public static int TryGiveToken(GameState state, PlayerId player, int runSeed, bool allowReplace = true)
            => TryGiveTokenInternal(state, player, runSeed, allowReplace, isBonus: false);

        private static int TryGiveTokenInternal(GameState state, PlayerId player, int runSeed, bool allowReplace, bool isBonus)
        {
            var hand = state.FishTokensFor(player);
            if (hand == null)
                return -1;
            int result;
            if (hand.Count >= FishermenTokens.MaxHeld)
            {
                if (!allowReplace)
                    return -1;
                int i = FishermenTokens.SuggestReplaceDiscard(hand);
                if (i < 0)
                    return -1;
                int discarded = hand[i];
                hand.RemoveAt(i);
                state.FishDiscard.Add(discarded);
                int replacement = Draw(state, runSeed);
                result = AcceptDraw(state, player, hand, SeaFolkDraw(state, player, runSeed, replacement));
            }
            else
            {
                result = AcceptDraw(state, player, hand, SeaFolkDraw(state, player, runSeed, Draw(state, runSeed)));
            }

            // v161 Sea Folk: every 2nd fish draw gives 1 extra fish token (if under hand cap).
            if (!isBonus && result >= 1 && result <= 3 && player == PlayerId.Human && FishermenRules.IsEnabled(state)
                && Civilizations.CivilizationRules.Effective(state) == Civilizations.CivilizationId.SeaFolk)
            {
                state.LeaderProgress++;
                if (state.LeaderProgress % 2 == 0 && hand.Count < FishermenTokens.MaxHeld)
                    TryGiveTokenInternal(state, player, runSeed, allowReplace: false, isBonus: true);
            }

            return result;
        }

        /// <summary>v155: the human Sea Folk player re-rolls every fish token drawn; the boot and an empty supply stay as they are.</summary>
        private static int SeaFolkDraw(GameState state, PlayerId player, int runSeed, int drawn)
        {
            if (drawn < 1 || drawn > 3 || player != PlayerId.Human || !FishermenRules.IsEnabled(state)
                || Civilizations.CivilizationRules.Effective(state) != Civilizations.CivilizationId.SeaFolk)
                return drawn;
            var rng = new Match.MatchRng(runSeed, unchecked(0xF155UL + (ulong)(uint)state.SeaFolkFishDraws));
            state.SeaFolkFishDraws++;
            return FishermenTokens.SeaFolkValue(rng.Next(100));
        }

        private static int AcceptDraw(GameState state, PlayerId player, List<int> hand, int drawn)
        {
            if (drawn < 0)
                return -1;
            if (drawn == FishermenTokens.Boot)
            {
                if (state.OldBootPlayer < 0)
                    state.OldBootPlayer = (int)player;
                else
                    state.FishDiscard.Add(drawn); // should not happen; boot stays with its holder
                return 0;
            }

            if (drawn >= 1 && drawn <= 3)
                hand.Add(drawn);
            return drawn;
        }

        public static bool TryPay(GameState state, PlayerId player, int cost, IReadOnlyList<int> chosen = null)
        {
            var hand = state.FishTokensFor(player);
            if (hand == null)
                return false;
            var spend = chosen != null && chosen.Count > 0
                ? new List<int>(chosen)
                : FishermenTokens.SelectToSpend(hand, cost);
            if (spend == null || Sum(spend) < cost)
                return false;
            if (!FishermenTokens.TryRemove(hand, spend))
                return false;
            state.FishDiscard ??= new List<int>();
            state.FishDiscard.AddRange(spend);
            return true;
        }

        private static int Sum(IReadOnlyList<int> list)
        {
            int n = 0;
            if (list == null)
                return 0;
            for (int i = 0; i < list.Count; i++)
                n += list[i];
            return n;
        }

        private static void Shuffle(List<int> list, int seed)
        {
            var rng = new Random(seed);
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
