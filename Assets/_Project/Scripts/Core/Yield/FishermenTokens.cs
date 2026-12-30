using System;
using System.Collections.Generic;
using System.Linq;

namespace CatanRoguelike.Core.Yield
{
    /// <summary>
    /// v151 official Fishermen of Catan (Traders &amp; Barbarians, lake version): 29 face-down tokens
    /// (11×1, 10×2, 8×3) plus the old boot (0), a held maximum of 7 tokens (boot does not count),
    /// and spend-by-tiles with no change (excess on the tiles you discard is lost).
    /// </summary>
    public static class FishermenTokens
    {
        public const int MaxHeld = 7;
        public const int Boot = 0;

        /// <summary>The lake (where the desert was) catches fish on these rolls.</summary>
        public static readonly int[] LakeNumbers = { 2, 3, 11, 12 };

        /// <summary>The official 30-token supply: 11 ones, 10 twos, 8 threes, and the old boot.</summary>
        public static int[] OfficialSupply()
        {
            var list = new List<int>(30);
            list.AddRange(Enumerable.Repeat(1, 11));
            list.AddRange(Enumerable.Repeat(2, 10));
            list.AddRange(Enumerable.Repeat(3, 8));
            list.Add(Boot);
            return list.ToArray();
        }

        /// <summary>v155 Sea Folk: roll 0–99 → 25% one fish, 40% two, 35% three.</summary>
        public static int SeaFolkValue(int roll)
        {
            if (roll < 25) return 1;
            if (roll < 65) return 2;
            return 3;
        }

        /// <summary>
        /// A subset of <paramref name="tokens"/> whose fish sum is at least <paramref name="cost"/>,
        /// preferring an exact payment, then the smallest excess, then fewer tiles.
        /// Returns null if the hand cannot cover the cost.
        /// </summary>
        public static List<int> SelectToSpend(IReadOnlyList<int> tokens, int cost)
        {
            if (tokens == null || cost <= 0)
                return null;
            var values = tokens.Where(t => t > 0).ToList();
            if (values.Sum() < cost)
                return null;

            List<int> best = null;
            int bestExcess = int.MaxValue;
            int bestCount = int.MaxValue;
            int n = values.Count;
            int limit = 1 << n;
            for (int mask = 1; mask < limit; mask++)
            {
                int sum = 0;
                int count = 0;
                for (int i = 0; i < n; i++)
                {
                    if ((mask & (1 << i)) == 0)
                        continue;
                    sum += values[i];
                    count++;
                }

                if (sum < cost)
                    continue;
                int excess = sum - cost;
                if (excess < bestExcess || (excess == bestExcess && count < bestCount))
                {
                    bestExcess = excess;
                    bestCount = count;
                    best = new List<int>(count);
                    for (int i = 0; i < n; i++)
                        if ((mask & (1 << i)) != 0)
                            best.Add(values[i]);
                    if (excess == 0 && count == 1)
                        return best;
                }
            }

            return best;
        }

        /// <summary>Remove one copy of each value in <paramref name="spend"/> from <paramref name="hand"/>. False if the hand lacks them.</summary>
        public static bool TryRemove(List<int> hand, IReadOnlyList<int> spend)
        {
            if (hand == null || spend == null)
                return false;
            var next = new List<int>(hand);
            foreach (int v in spend)
            {
                int i = next.IndexOf(v);
                if (i < 0)
                    return false;
                next.RemoveAt(i);
            }

            hand.Clear();
            hand.AddRange(next);
            return true;
        }

        /// <summary>
        /// AI / timeout policy for the 7-token cap: discard a 1 if the hand has one (hoping for a 2 or 3),
        /// otherwise decline the optional replace.
        /// </summary>
        public static int SuggestReplaceDiscard(IReadOnlyList<int> tokens)
        {
            if (tokens == null)
                return -1;
            for (int i = 0; i < tokens.Count; i++)
                if (tokens[i] == 1)
                    return i;
            return -1;
        }
    }
}
