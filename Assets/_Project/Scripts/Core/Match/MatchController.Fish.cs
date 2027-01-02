using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Yield;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Core.Match
{
    /// <summary>
    /// Fishermen of Catan in pass &amp; play (setup-screen toggle). Official Traders &amp; Barbarians (lake) rules,
    /// v151: 29 face-down tokens (11×1, 10×2, 8×3) plus the old boot; settlement 1 token / city 2; clockwise
    /// one-at-a-time from the active player; empty supply reshuffles the discard (boot stays out while held);
    /// max 7 tokens (boot does not count) with one optional discard-and-replace, then stop; fish are not
    /// resource cards (no 7-discard, no robber steal, no trades); spend tiles whose sum is at least the cost
    /// (excess is lost); 2 robber off the board, 3 steal, 4 a chosen bank resource, 5 a free road or ship,
    /// 7 a development card. The robber may sit on the lake (blocking 2/3/11/12) but not on a fishing ground,
    /// and starts next to the board. A second setup settlement on a ground or the lake draws one token.
    /// </summary>
    public sealed partial class MatchController
    {
        public const int FishPerCard = 4;

        /// <summary>Coast corners each fishing ground feeds (deterministic order).</summary>
        public static Vertex[] FishingCorners(BoardState board, Hex.HexCoord ground)
        {
            if (!SeaFrameSlotLayout.TryGetFishShoalPlacement(board, ground, 1f, out var p))
                return System.Array.Empty<Vertex>();
            return new[] { p.BorderVertexInland, p.BorderVertexLeft, p.BorderVertexRight }
                .Select(VertexGraph.Canonicalize).Distinct().ToArray();
        }

        public bool CanFishForCard(int seat) => CanSpendFish(seat, FishSpendCard) && State.Seats[seat].Fish >= FishPaid(FishPerCard);

        // ---------- official Fishermen of Catan ----------

        /// <summary>The lake (where the desert was) catches fish on these rolls.</summary>
        public static readonly int[] LakeNumbers = FishermenTokens.LakeNumbers;

        /// <summary>Spend options by cost (official): 2 robber off, 3 steal, 4 a card, 5 a road/ship, 7 a dev card.</summary>
        public static readonly int[] FishSpendCosts = { 2, 3, 4, 5, 7 };

        public const int FishSpendRobberOff = 2, FishSpendSteal = 3, FishSpendCard = 4, FishSpendRoad = 5, FishSpendDevCard = 7;

        /// <summary>Official token mix: 11 one-fish, 10 two-fish and 8 three-fish tokens, plus the old boot (0).</summary>
        public static int[] FishTokenSet() => FishermenTokens.OfficialSupply();

        /// <summary>Win target. The old boot lowers current VP by 1; it does not raise the target.</summary>
        public int VictoryTarget(int seat) => State.Config.VictoryPoints;

        public bool IsFishingGround(Hex.HexCoord hex) =>
            State.Board.SeaFishGrounds.ContainsKey(hex);

        public bool LakeBlocked =>
            State.Board.LakeHex.HasValue && State.Board.RobberTile == State.Board.LakeHex;

        private void SetUpFishermen()
        {
            State.FishRng = new MatchRng(State.Config.Seed, 0xF15E);
            State.FishBag.Clear();
            State.FishDiscard.Clear();
            State.FishBag.AddRange(FishTokenSet());
            ShuffleFish(State.FishBag);
            // T&B: the robber starts next to the board when the lake replaced the desert.
            // Golden Desert keeps the desert, so the robber starts there.
            if (!State.Config.GoldenDesert)
                State.Board.ClearRobber();
            else if (State.Board.Tiles.Values.FirstOrDefault(t => t.IsDesert) is { } desert)
                State.Board.PlaceRobber(desert.Coord);
        }

        private void ShuffleFish(List<int> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = State.FishRng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        /// <summary>When the supply is empty, shuffle only the discard pile into a new face-down supply.</summary>
        private void ReshuffleFishDiscard()
        {
            if (State.FishBag.Count > 0 || State.FishDiscard.Count == 0)
                return;
            State.FishBag.AddRange(State.FishDiscard);
            State.FishDiscard.Clear();
            ShuffleFish(State.FishBag);
        }

        /// <summary>Corners of the lake hex (buildings there fish on 2, 3, 11 and 12).</summary>
        public Vertex[] LakeCorners()
        {
            if (!State.Board.LakeHex.HasValue)
                return System.Array.Empty<Vertex>();
            var lake = State.Board.LakeHex.Value;
            return Enumerable.Range(0, 6).Select(c => VertexGraph.Canonicalize(new Vertex(lake, c))).Distinct().ToArray();
        }

        public bool VertexTouchesFish(Vertex v)
        {
            v = VertexGraph.Canonicalize(v);
            if (LakeCorners().Contains(v))
                return true;
            foreach (var g in State.Board.SeaFishGrounds.Keys)
                if (FishingCorners(State.Board, g).Contains(v))
                    return true;
            return false;
        }

        public bool CanSpendFish(int seat, int cost)
        {
            if (!State.Config.Fishermen || seat != State.ActingSeat
                || (State.Phase != MatchPhase.Main && State.Phase != MatchPhase.BlackMarket)
                || State.ActiveTrade != null || State.FishReplaceSeat >= 0
                || State.Seats[seat].Fish < FishPaid(cost))
                return false;
            return cost switch
            {
                FishSpendRobberOff => State.Board.RobberTile.HasValue,
                FishSpendSteal => State.Seats.Any(o => o.Index != seat && CanBeRobbed(o.Index)),
                FishSpendCard => true,
                FishSpendRoad => FreePiecesInSupply(seat) > 0 && AnyFreePieceSpot(seat),
                FishSpendDevCard => State.DevDeck.Count > 0,
                _ => false
            };
        }

        /// <summary>The old-boot holder may hand it to a player with at least as many visible VP (own turn, main). Hidden VP cards do not count.</summary>
        public bool CanOfferOldBoot(int seat, int to) =>
            State.Config.Fishermen && State.OldBootSeat == seat && seat == State.CurrentSeat
            && State.Phase == MatchPhase.Main && State.FishReplaceSeat < 0
            && to >= 0 && to < State.Seats.Count && to != seat
            && State.Seats[to].PublicVictoryPoints >= State.Seats[seat].PublicVictoryPoints;

        /// <summary>The old boot may be passed only at the end of the turn.</summary>
        public bool CanPassOldBoot(int seat, int to) => State.BootPassOpen && CanOfferOldBoot(seat, to);

        private int DrawFishToken(int seat) => DrawFishTokenCore(seat, isBonus: false);

        private int DrawFishTokenCore(int seat, bool isBonus)
        {
            if (State.FishBag.Count == 0)
                ReshuffleFishDiscard();
            if (State.FishBag.Count == 0)
                return 0;
            int token = State.FishBag[State.FishBag.Count - 1];
            State.FishBag.RemoveAt(State.FishBag.Count - 1);
            if (token == FishermenTokens.Boot)
            {
                State.OldBootSeat = seat;
                AppendLog($"{State.Seats[seat].Name} fished up the old boot (−1 VP).");
                RefreshVictoryPoints();
                return 0;
            }

            // v161 Sea Folk: 50/50 two or three fish, and every 2nd fish draw gives 1 extra fish token.
            bool isSeaFolk = State.Config.Fishermen && State.Seats[seat].Civilization == CatanRoguelike.Core.Civilizations.CivilizationId.SeaFolk;
            if (isSeaFolk)
            {
                State.FishRng ??= new MatchRng(State.Config.Seed, 0xF15E);
                token = FishermenTokens.SeaFolkValue(State.FishRng.Next(100));
            }

            State.Seats[seat].FishTokens.Add(token);
            return token;
        }

        /// <summary>Owed token count for each seat on this roll, then a clockwise one-token-at-a-time queue from the active player.</summary>
        private List<int> FishDrawsForRoll(int roll)
        {
            var owed = new int[State.Seats.Count];
            foreach (var kv in State.Board.SeaFishGrounds)
            {
                var ground = kv.Value;
                if (!ground.IsFishTile || ground.NumberToken != roll)
                    continue;
                CountFishOwed(owed, FishingCorners(State.Board, kv.Key));
            }

            if (LakeNumbers.Contains(roll))
            {
                if (!LakeBlocked)
                    CountFishOwed(owed, LakeCorners());
                else
                {
                    // Sun Kingdom + Tough Hide: the robber doesn't block their lake fishing either.
                    var lake = new int[State.Seats.Count];
                    CountFishOwed(lake, LakeCorners());
                    for (int i = 0; i < lake.Length; i++)
                        if (IsRobberImmune(i))
                            owed[i] += lake[i];
                }
            }

            if (State.ExtraFish)
            {
                for (int i = 0; i < owed.Length; i++)
                    if (owed[i] > 0 && State.Rng.Next(2) == 0)
                        owed[i]++;
            }

            var queue = new List<int>();
            int n = State.Seats.Count;
            int start = State.CurrentSeat;
            for (int step = 0; step < n; step++)
            {
                int seat = (start + step) % n;
                for (int k = 0; k < owed[seat]; k++)
                    queue.Add(seat);
            }

            return queue;
        }

        private void CountFishOwed(int[] owed, IEnumerable<Vertex> corners)
        {
            foreach (var v in corners)
            {
                if (!State.Board.VertexBuildings.TryGetValue(v, out var b) || b.type == BuildingType.None)
                    continue;
                int seat = MatchSeats.ToSeat(b.owner);
                owed[seat] += b.type == BuildingType.City ? 2 : 1;
            }
        }

        private void ProduceFish(int roll)
        {
            var queue = FishDrawsForRoll(roll);
            DrainFishDraws(queue);
        }

        /// <summary>Fish are drawn only when a fish tile's number is rolled, never for placing a settlement.</summary>
        private void TryDrawSetupFish(int seat, Vertex v)
        {
            _ = seat;
            _ = v;
        }

        private void DrainFishDraws(List<int> queue)
        {
            var caught = new int[State.Seats.Count];
            var tokens = new int[State.Seats.Count];
            while (queue.Count > 0)
            {
                int seat = queue[0];
                queue.RemoveAt(0);
                var hand = State.Seats[seat];
                if (hand.FishTokenCount >= FishermenTokens.MaxHeld)
                {
                    // At the cap: optional discard-and-replace, then this seat stops drawing.
                    queue.RemoveAll(s => s == seat);
                    if (hand.Kind == SeatKind.Ai)
                    {
                        AutoFishReplace(seat);
                    }
                    else
                    {
                        State.FishReplaceSeat = seat;
                        State.FishDrawQueue.Clear();
                        State.FishDrawQueue.AddRange(queue);
                        break;
                    }

                    continue;
                }

                int v = DrawFishToken(seat);
                if (v > 0)
                {
                    caught[seat] += v;
                    tokens[seat]++;
                }
            }

            for (int i = 0; i < caught.Length; i++)
            {
                if (tokens[i] <= 0)
                    continue;
                AppendLog($"{State.Seats[i].Name} caught {caught[i]} fish ({tokens[i]} token{(tokens[i] == 1 ? "" : "s")}).");
            }
        }

        private void AutoFishReplace(int seat)
        {
            int i = FishermenTokens.SuggestReplaceDiscard(State.Seats[seat].FishTokens);
            if (i < 0)
            {
                AppendLog($"{State.Seats[seat].Name} keeps 7 fish tokens.");
                return;
            }

            ApplyFishReplace(seat, State.Seats[seat].FishTokens[i]);
        }

        private void ApplyFishReplace(int seat, int discard)
        {
            var hand = State.Seats[seat].FishTokens;
            if (!FishermenTokens.TryRemove(hand, new[] { discard }))
                return;
            State.FishDiscard.Add(discard);
            int drawn = DrawFishToken(seat);
            AppendLog(drawn > 0
                ? $"{State.Seats[seat].Name} discarded a {discard}-fish token and drew a {drawn}."
                : $"{State.Seats[seat].Name} discarded a {discard}-fish token and drew the old boot.");
        }

        private void ContinueFishDraws()
        {
            var rest = State.FishDrawQueue.ToList();
            State.FishDrawQueue.Clear();
            State.FishReplaceSeat = -1;
            DrainFishDraws(rest);
        }

        private MatchCommandResult ResolveFishOverflow(MatchCommand c)
        {
            if (!State.Config.Fishermen || State.FishReplaceSeat != c.Seat)
                return MatchCommandResult.Rejected("No fish token to replace.");
            if (c.Pick == 0)
            {
                AppendLog($"{State.Seats[c.Seat].Name} keeps 7 fish tokens.");
                ContinueFishDraws();
                return MatchCommandResult.Accepted;
            }

            if (c.Tokens == null || c.Tokens.Length != 1 || c.Tokens[0] < 1 || c.Tokens[0] > 3
                || !State.Seats[c.Seat].FishTokens.Contains(c.Tokens[0]))
                return MatchCommandResult.Rejected("Discard one of your fish tokens.");
            ApplyFishReplace(c.Seat, c.Tokens[0]);
            ContinueFishDraws();
            return MatchCommandResult.Accepted;
        }

        private bool TryPayFish(MatchSeatState seat, int cost, int[] specified)
        {
            var spend = specified != null && specified.Length > 0
                ? specified.ToList()
                : FishermenTokens.SelectToSpend(seat.FishTokens, cost);
            if (spend == null || spend.Sum() < cost)
                return false;
            if (!FishermenTokens.TryRemove(seat.FishTokens, spend))
                return false;
            State.FishDiscard.AddRange(spend);
            return true;
        }

        private MatchCommandResult SpendFish(MatchCommand c)
        {
            if (!State.Config.Fishermen)
                return MatchCommandResult.Rejected("Fishermen is off for this match.");
            if (c.Seat != State.ActingSeat || (State.Phase != MatchPhase.Main && State.Phase != MatchPhase.BlackMarket))
                return MatchCommandResult.Rejected("Spend fish on your own turn, after rolling, or at the Black Market.");
            if (State.FishReplaceSeat >= 0)
                return MatchCommandResult.Rejected("Finish drawing fish first.");
            if (State.ActiveTrade != null)
                return MatchCommandResult.Rejected("Close the trade offer first.");
            int cost = c.Pick;
            if (!FishSpendCosts.Contains(cost))
                return MatchCommandResult.Rejected("Pick a fish action (2, 3, 4, 5 or 7).");
            var seat = State.Seats[c.Seat];
            int paid = FishPaid(cost);
            if (seat.Fish < paid)
                return MatchCommandResult.Rejected($"You need {paid} fish.");
            if (cost == FishSpendCard)
                return FishForCard(c);
            if (!CanSpendFish(c.Seat, cost))
                return MatchCommandResult.Rejected("That fish action isn't possible now.");
            if (cost == FishSpendSteal
                && (c.Victim < 0 || c.Victim >= State.Seats.Count || c.Victim == c.Seat || !CanBeRobbed(c.Victim)))
                return MatchCommandResult.Rejected("Pick a player with cards to steal from.");
            if (!TryPayFish(seat, paid, c.Tokens))
                return MatchCommandResult.Rejected("Choose fish tokens that cover the cost.");
            switch (cost)
            {
                case FishSpendRobberOff:
                    State.Board.ClearRobber();
                    AppendLog($"{seat.Name} paid {cost} fish to chase the robber off the board.");
                    break;
                case FishSpendSteal:
                    StealOne(c.Seat, c.Victim, $"{cost} fish");
                    break;
                case FishSpendRoad:
                    State.ResumePhase = MatchPhase.Main;
                    State.FreeRoadsLeft = 1;
                    State.Phase = MatchPhase.RoadBuilding;
                    AppendLog($"{seat.Name} paid {cost} fish for a free road or ship.");
                    break;
                case FishSpendDevCard:
                {
                    var card = State.DevDeck[State.DevDeck.Count - 1];
                    State.DevDeck.RemoveAt(State.DevDeck.Count - 1);
                    seat.NewDevCards.Add(card);
                    seat.DevCardsBought++;
                    AppendLog($"{seat.Name} paid {cost} fish for a development card.");
                    AfterBuild();
                    break;
                }
            }

            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult PassOldBoot(MatchCommand c)
        {
            if (!CanPassOldBoot(c.Seat, c.Victim))
                return MatchCommandResult.Rejected("Pass the old boot only at the end of the turn, to a player with as many VP or more.");
            State.OldBootSeat = c.Victim;
            State.BootPassOpen = false;
            AppendLog($"{State.Seats[c.Seat].Name} passed the old boot to {State.Seats[c.Victim].Name}.");
            RefreshVictoryPoints();
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult FishForCard(MatchCommand c)
        {
            if (!State.Config.Fishermen)
                return MatchCommandResult.Rejected("Fishermen is off for this match.");
            if (c.Seat != State.ActingSeat || (State.Phase != MatchPhase.Main && State.Phase != MatchPhase.BlackMarket))
                return MatchCommandResult.Rejected("Spend fish on your own turn, after rolling, or at the Black Market.");
            if (State.FishReplaceSeat >= 0)
                return MatchCommandResult.Rejected("Finish drawing fish first.");
            var get = c.Request;
            if (!IsValidBundle(get) || get.Total != 1)
                return MatchCommandResult.Rejected("Pick one card.");
            var seat = State.Seats[c.Seat];
            int cardCost = FishPaid(FishPerCard);
            if (seat.Fish < cardCost)
                return MatchCommandResult.Rejected($"You need {cardCost} fish.");
            if (!TryPayFish(seat, cardCost, c.Tokens))
                return MatchCommandResult.Rejected("Choose fish tokens that cover the cost.");
            var hand = seat.Hand;
            hand.Add(get);
            seat.Hand = hand;
            AppendLog($"{seat.Name} paid {cardCost} fish for a card.");
            return MatchCommandResult.Accepted;
        }
    }
}
