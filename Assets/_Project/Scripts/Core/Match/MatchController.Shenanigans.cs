using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Shop;
using CatanRoguelike.Core.Yield;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Core.Match
{
    /// <summary>
    /// v141 Phase 4 shenanigans (party rules only): secret-ballot decrees, the Night Market (sealed-bid, second-price
    /// auctions of rare items), bounties claimed with the robber, face-down sabotage cards and the Chaos event.
    /// Everything is a plain serializable <see cref="MatchCommand"/>; every random draw uses <see cref="MatchState.PartyRng"/>.
    /// A night is the round boundary, a day is one round, an act is <see cref="ActLength"/> rounds.
    /// </summary>
    public sealed partial class MatchController
    {
        public const int ActLength = 5;
        public const int MaxBountyReward = 3;
        public const int MaxSabotageHeld = 2;
        public const int SabotageCopies = 4;
        public static readonly ResourceBundle SabotageCost = new() { Brick = 1, Sheep = 1 };

        // ---------- night ----------

        /// <summary>Start of a new round (before the event card): yesterday's decree and blight end. Washed-out
        /// roads stay broken until their owner repairs them.</summary>
        private void BeginNight()
        {
            State.ActiveDecree = MatchDecreeId.None;
            State.SilentResource = null;
            State.CalmTradeRatio = 0;
            State.BrickBoom = false;
            State.ExtraFish = false;
            State.FreeRoadEach = false;
            State.NoPlayerTrades = false;
            State.BankClosed = false;
            MaybeAwakenGold();
            if (State.NoSevens)
                JumpRobberForRound();
            if (State.RobberHangover && State.Board.RobberTile.HasValue)
            {
                State.HangoverTile = State.Board.RobberTile;
                State.HangoverRound = State.Round;
            }
            ExpireTimedEffects();

            if (State.Round % ActLength == 0 && State.Bounties.Count > 0)
            {
                foreach (var b in State.Bounties)
                {
                    var poster = State.Seats[b.Poster];
                    var h = poster.Hand;
                    h.Add(b.Reward);
                    poster.Hand = h;
                }

                State.Bounties.Clear();
                AppendLog("End of the act: unclaimed bounties return to their posters.");
            }
        }

        // ---------- secret ballot ----------

        /// <summary>Decrees apply immediately. The table does not vote.</summary>
        private void ApplyDecreeWithoutVote()
        {
            var decrees = new[] { MatchDecreeId.PortsThreeToOne, MatchDecreeId.NoDesertRobber, MatchDecreeId.RichestDiscardsToSeven };
            var decree = decrees[State.PartyRng.Next(decrees.Length)];
            State.BallotDecree = MatchDecreeId.None;
            State.Votes.Clear();
            State.LastBallot = null;
            State.PickOrder.Clear();
            State.PickStep = 0;
            State.Phase = MatchPhase.Roll;
            ApplyDecreeEffects(decree);
            AppendLog($"Decree: {DecreeName(decree)}. {DecreeText(decree)}");
            MaybeOpenBlackMarket();
        }

        private void ApplyDecreeEffects(MatchDecreeId decree)
        {
            if (decree == MatchDecreeId.RichestDiscardsToSeven)
            {
                foreach (int i in WealthTaxPayers().ToList())
                {
                    var seat = State.Seats[i];
                    var h = seat.Hand;
                    var r = MostHeld(h);
                    h.Add(r, -1);
                    seat.Hand = h;
                    AppendLog($"{seat.Name} pays 1 {r} in tax.");
                }
            }
            else
            {
                State.ActiveDecree = decree;
                if (decree == MatchDecreeId.PortsThreeToOne)
                {
                    foreach (var seat in State.Seats.Where(s => HarbourTariffPays(s.Index)).ToList())
                    {
                        var r = LeastHeld(seat.Hand);
                        Give(seat, r, 1);
                        AppendLog($"{seat.Name} takes 1 {r}.");
                    }
                }
            }
        }

        private void BeginVote()
        {
            var decrees = new[] { MatchDecreeId.PortsThreeToOne, MatchDecreeId.NoDesertRobber, MatchDecreeId.RichestDiscardsToSeven };
            State.BallotDecree = decrees[State.PartyRng.Next(decrees.Length)];
            State.Votes.Clear();
            for (int i = 0; i < State.Seats.Count; i++)
                State.Votes.Add(-1);
            BeginBallotOrder(MatchPhase.Vote);
            AppendLog($"Decree on the ballot: {DecreeText(State.BallotDecree)} Everyone votes in secret.");
        }

        private void BeginBallotOrder(MatchPhase phase)
        {
            State.PickOrder.Clear();
            for (int i = 0; i < State.Seats.Count; i++)
                State.PickOrder.Add(i);
            State.PickStep = 0;
            State.Phase = phase;
        }

        public static string DecreeName(MatchDecreeId id) => id switch
        {
            MatchDecreeId.PortsThreeToOne => "Harbour Tariff",
            MatchDecreeId.NoDesertRobber => "Desert Watch",
            MatchDecreeId.RichestDiscardsToSeven => "Wealth Tax",
            _ => "Decree"
        };

        public static string DecreeText(MatchDecreeId id) => id switch
        {
            MatchDecreeId.PortsThreeToOne => $"Harbours close today; players without one holding {HarbourTariffHandCap} or fewer cards take 1.",
            MatchDecreeId.NoDesertRobber => "The robber can't enter a desert today.",
            MatchDecreeId.RichestDiscardsToSeven => $"Everyone holding at least the average hand ({WealthTaxFloor}+ cards) pays 1 card.",
            _ => ""
        };

        private MatchCommandResult CastVote(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Vote)
                return MatchCommandResult.Rejected("No ballot is open.");
            if (c.Pick != 0 && c.Pick != 1)
                return MatchCommandResult.Rejected("Vote aye or nay.");
            State.Votes[c.Seat] = c.Pick;
            State.PickStep++;
            if (State.PickStep >= State.PickOrder.Count)
                TallyVote();
            return MatchCommandResult.Accepted;
        }

        /// <summary>Seat that breaks ties (ballots and auctions): fewest public VP, then fewest cards, then lowest seat.</summary>
        public int TieBreakSeat(IEnumerable<int> among) =>
            among.OrderBy(i => State.Seats[i].PublicVictoryPoints).ThenBy(i => State.Seats[i].CardCount).ThenBy(i => i).First();

        private void TallyVote()
        {
            int yes = State.Votes.Count(v => v == 1);
            int no = State.Votes.Count(v => v == 0);
            int tieBreaker = -1;
            bool passed;
            if (yes == no)
            {
                tieBreaker = TieBreakSeat(Enumerable.Range(0, State.Seats.Count));
                passed = State.Votes[tieBreaker] == 1;
            }
            else
                passed = yes > no;

            var decree = State.BallotDecree;
            State.LastBallot = new MatchBallotResult
            {
                Decree = decree, Yes = yes, No = no, Passed = passed, TieBreaker = tieBreaker, Round = State.Round
            };
            State.Votes.Clear();
            State.BallotDecree = MatchDecreeId.None;
            State.PickOrder.Clear();
            State.PickStep = 0;
            State.Phase = MatchPhase.Roll;
            string tie = tieBreaker >= 0 ? $" (tie: {State.Seats[tieBreaker].Name}, with the fewest points, decides)" : "";
            AppendLog($"Ballot: {yes} aye, {no} nay{tie} – {DecreeName(decree)} {(passed ? "passes" : "fails")}.");
            if (!passed)
            {
                MaybeOpenBlackMarket();
                return;
            }

            if (decree == MatchDecreeId.RichestDiscardsToSeven)
            {
                // v142: the richer half of the table pays 1 card each (their most plentiful).
                foreach (int i in WealthTaxPayers().ToList())
                {
                    var seat = State.Seats[i];
                    var h = seat.Hand;
                    var r = MostHeld(h);
                    h.Add(r, -1);
                    seat.Hand = h;
                    AppendLog($"{seat.Name} pays 1 {r} in tax.");
                }
            }
            else
            {
                State.ActiveDecree = decree;
                if (decree == MatchDecreeId.PortsThreeToOne)
                {
                    // v142: the harbours close for the day; everyone without one takes a card.
                    foreach (var seat in State.Seats.Where(s => HarbourTariffPays(s.Index)).ToList())
                    {
                        var r = LeastHeld(seat.Hand);
                        Give(seat, r, 1);
                        AppendLog($"{seat.Name} takes 1 {r}.");
                    }
                }
            }

            MaybeOpenBlackMarket();
        }

        /// <summary>v142 Wealth Tax: nobody with fewer cards pays.</summary>
        public const int WealthTaxFloor = 4;

        /// <summary>v142: seats the Wealth Tax would hit — hands at or above the table average (and at least
        /// <see cref="WealthTaxFloor"/> cards), so roughly half the table pays and the vote is contested.</summary>
        public IEnumerable<int> WealthTaxPayers()
        {
            double avg = State.Seats.Average(s => (double)s.CardCount);
            return State.Seats.Where(s => s.CardCount >= WealthTaxFloor && s.CardCount >= avg).Select(s => s.Index);
        }

        /// <summary>v142 Harbour Tariff: only small hands without a harbour get the card.</summary>
        public const int HarbourTariffHandCap = 4;

        public bool HarbourTariffPays(int seat) =>
            !OwnsHarbour(seat) && State.Seats[seat].CardCount <= HarbourTariffHandCap;

        /// <summary>v142: whether <paramref name="seat"/> has a settlement or city on any harbour.</summary>
        public bool OwnsHarbour(int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            return State.Ports.Any(p => PortAccess.PlayerControlsPort(State.Board, owner, p));
        }

        // ---------- Night Market (sealed-bid, second-price) ----------

        private void BeginAuction()
        {
            // Rare items only: token reroll (twice as likely), a sabotage card when sabotage is on, a Victory Point card.
            if (ShenanigansOn)
            {
                int roll = State.PartyRng.Next(4);
                State.AuctionItem = roll < 2 ? MatchAuctionItem.TokenReroll
                    : roll == 2 ? MatchAuctionItem.SabotageCard : MatchAuctionItem.VictoryPointCard;
            }
            else
            {
                State.AuctionItem = State.PartyRng.Next(3) < 2
                    ? MatchAuctionItem.TokenReroll
                    : MatchAuctionItem.VictoryPointCard;
            }
            State.Bids.Clear();
            for (int i = 0; i < State.Seats.Count; i++)
                State.Bids.Add(ResourceBundle.Zero);
            BeginBallotOrder(MatchPhase.Auction);
            AppendLog($"Night Market: {AuctionItemName(State.AuctionItem)} goes to sealed bids.");
        }

        /// <summary>v142: minimum bid (and price) per item — a VP card 3, a sabotage card 2, a reroll 1.</summary>
        public static int ReservePrice(MatchAuctionItem item) => item switch
        {
            MatchAuctionItem.VictoryPointCard => 3,
            MatchAuctionItem.SabotageCard => 2,
            _ => 1
        };

        public static string AuctionItemName(MatchAuctionItem item) => item switch
        {
            MatchAuctionItem.TokenReroll => "a token reroll",
            MatchAuctionItem.SabotageCard => "a sabotage card",
            MatchAuctionItem.VictoryPointCard => "a Victory Point card",
            _ => "nothing"
        };

        private MatchCommandResult PlaceBid(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Auction)
                return MatchCommandResult.Rejected("No auction is open.");
            if (!IsValidBundle(c.Offer))
                return MatchCommandResult.Rejected("Invalid bid.");
            if (!State.Seats[c.Seat].Hand.CanAfford(c.Offer))
                return MatchCommandResult.Rejected("You don't have those cards.");
            int reserve = ReservePrice(State.AuctionItem);
            if (c.Offer.Total > 0 && c.Offer.Total < reserve)
                return MatchCommandResult.Rejected($"The minimum bid is {reserve} cards.");
            State.Bids[c.Seat] = c.Offer;
            State.PickStep++;
            if (State.PickStep >= State.PickOrder.Count)
                ResolveAuction();
            return MatchCommandResult.Accepted;
        }

        private void ResolveAuction()
        {
            var totals = State.Bids.Select(b => b.Total).ToList();
            var bidders = Enumerable.Range(0, totals.Count).Where(i => totals[i] > 0).ToList();
            var item = State.AuctionItem;
            var result = new MatchAuctionResult { Item = item, Bidders = bidders.Count, Round = State.Round };
            if (bidders.Count == 0)
                AppendLog($"Night Market: no bids – {AuctionItemName(item)} goes back.");
            else
            {
                int top = bidders.Max(i => totals[i]);
                int winner = TieBreakSeat(bidders.Where(i => totals[i] == top));
                int second = bidders.Where(i => i != winner).Select(i => totals[i]).DefaultIfEmpty(0).Max();
                int price = System.Math.Max(ReservePrice(item), second);
                var seat = State.Seats[winner];
                var h = seat.Hand;
                h.Pay(SuggestDiscard(State.Bids[winner], price));
                seat.Hand = h;
                result.Winner = winner;
                result.Price = price;
                switch (item)
                {
                    case MatchAuctionItem.TokenReroll:
                        seat.Rerolls++;
                        break;
                    case MatchAuctionItem.SabotageCard:
                        seat.Sabotage.Add(DrawSabotage());
                        break;
                    case MatchAuctionItem.VictoryPointCard:
                        seat.DevCards.Add(MatchDevCard.VictoryPoint);
                        RefreshVictoryPoints();
                        break;
                }

                AppendLog($"Night Market: {seat.Name} wins {AuctionItemName(item)} for {price} card{(price == 1 ? "" : "s")}.");
            }

            State.LastAuction = result;
            State.Bids.Clear();
            State.AuctionItem = MatchAuctionItem.None;
            State.PickOrder.Clear();
            State.PickStep = 0;
            State.Phase = MatchPhase.Roll;
            MaybeOpenBlackMarket();
        }

        /// <summary>Tiles whose token <paramref name="seat"/> may reroll (numbered, touching one of its buildings).</summary>
        public IEnumerable<HexCoord> RerollableTiles(int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            foreach (var tile in State.Board.Tiles.Values.OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R))
            {
                if (tile.IsDesert || !tile.NumberToken.HasValue)
                    continue;
                for (int c = 0; c < 6; c++)
                {
                    var v = VertexGraph.Canonicalize(new Vertex(tile.Coord, c));
                    if (State.Board.VertexBuildings.TryGetValue(v, out var b) && b.owner == owner)
                    {
                        yield return tile.Coord;
                        break;
                    }
                }
            }
        }

        private MatchCommandResult RerollToken(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Main)
                return MatchCommandResult.Rejected("Roll first.");
            var seat = State.Seats[c.Seat];
            if (seat.Rerolls <= 0)
                return MatchCommandResult.Rejected("You have no token reroll.");
            if (!RerollableTiles(c.Seat).Contains(c.Hex))
                return MatchCommandResult.Rejected("Pick a numbered tile next to one of your buildings.");
            var tile = State.Board.Tiles[c.Hex];
            int old = tile.NumberToken.Value;
            bool redNeighbour = false;
            for (int d = 0; d < 6; d++)
                if (State.Board.TryGetTile(HexMath.GetNeighbor(c.Hex, d), out var n) && n.NumberToken.HasValue
                    && NumberTokenLibrary.IsRedNumber(n.NumberToken.Value))
                    redNeighbour = true;
            // Drawn from the classic token pool; a 6/8 never lands next to another 6/8.
            var pool = NumberTokenLibrary.ClassicPool.Where(v => v != old && !(redNeighbour && NumberTokenLibrary.IsRedNumber(v))).ToList();
            int value = pool[State.PartyRng.Next(pool.Count)];
            tile.NumberToken = value;
            seat.Rerolls--;
            AppendLog($"{seat.Name} rerolled a token: {old} → {value}.");
            return MatchCommandResult.Accepted;
        }

        // ---------- bounties ----------

        public MatchBounty BountyBy(int poster) => State.Bounties.FirstOrDefault(b => b.Poster == poster);

        public IEnumerable<MatchBounty> BountiesOn(int target) => State.Bounties.Where(b => b.Target == target);

        private MatchCommandResult PostBounty(MatchCommand c) =>
            MatchCommandResult.Rejected("Bounties are no longer part of the game.");

        /// <summary>The robber stole from <paramref name="victim"/>: the mover collects every bounty on them (not their own).</summary>
        private void ClaimBounties(int mover, int victim)
        {
            foreach (var b in State.Bounties.Where(b => b.Target == victim && b.Poster != mover).ToList())
            {
                var me = State.Seats[mover];
                var h = me.Hand;
                h.Add(b.Reward);
                me.Hand = h;
                State.Bounties.Remove(b);
                AppendLog($"{me.Name} claims {State.Seats[b.Poster].Name}'s bounty on {State.Seats[victim].Name} (+{b.Reward.Total}).");
            }
        }

        // ---------- sabotage ----------

        public static string SabotageName(MatchSabotageKind kind) => kind switch
        {
            MatchSabotageKind.Blight => "Blight",
            MatchSabotageKind.WashedOutRoad => "Washed-out Road",
            MatchSabotageKind.SpoiledGrain => "Spoiled Grain",
            MatchSabotageKind.ClosedHarbour => "Closed Harbour",
            MatchSabotageKind.BlockedCity => "Blocked City",
            MatchSabotageKind.Toll => "Toll",
            MatchSabotageKind.Spy => "Spy",
            MatchSabotageKind.Tax => "Tax",
            MatchSabotageKind.FalseTrail => "False Trail",
            MatchSabotageKind.EmptyCart => "Empty Cart",
            MatchSabotageKind.Divert => "Divert",
            _ => "Sabotage"
        };

        public static string SabotageText(MatchSabotageKind kind) => kind switch
        {
            MatchSabotageKind.Blight => "One hex produces nothing for the target for a full round from when this is played.",
            MatchSabotageKind.WashedOutRoad => "Breaks one of the target's roads. They must repair it before building new roads.",
            MatchSabotageKind.SpoiledGrain => "At their next dawn, the target discards 2 Grain if they have 2 or more, otherwise 1 Grain if they have 1.",
            MatchSabotageKind.ClosedHarbour => "The target cannot use harbours for a full round. Their bank trades are 4:1.",
            MatchSabotageKind.BlockedCity => "For one round, one chosen city of the target produces only 1 resource, like a settlement.",
            MatchSabotageKind.Toll => "The target pays the player who played this card 1 Wood or 1 Brick. They choose if they have both.",
            MatchSabotageKind.Spy => "Look at the target's hand and take 1 card of your choice.",
            MatchSabotageKind.Tax => "Name a resource. The target gives you 1 of it, or 1 random resource if they have none.",
            MatchSabotageKind.FalseTrail => "Move the robber to a random tile the target has that you do not also have. No steal.",
            MatchSabotageKind.EmptyCart => "The next resources the player receives this turn is blocked (Max 2)",
            MatchSabotageKind.Divert => "The next resource the target receives goes to the player who played the card instead.",
            _ => ""
        };

        private MatchSabotageKind DrawSabotage()
        {
            if (State.SabotageDeck.Count == 0)
            {
                var all = new List<MatchSabotageKind>();
                foreach (var k in new[]
                {
                    MatchSabotageKind.Blight, MatchSabotageKind.WashedOutRoad, MatchSabotageKind.SpoiledGrain,
                    MatchSabotageKind.ClosedHarbour, MatchSabotageKind.BlockedCity, MatchSabotageKind.Toll,
                    MatchSabotageKind.Spy, MatchSabotageKind.Tax, MatchSabotageKind.FalseTrail, MatchSabotageKind.EmptyCart,
                    MatchSabotageKind.Divert
                })
                    for (int i = 0; i < SabotageCopies; i++)
                        all.Add(k);
                State.SabotageDeck.AddRange(Shuffled(all));
            }

            var card = State.SabotageDeck[State.SabotageDeck.Count - 1];
            State.SabotageDeck.RemoveAt(State.SabotageDeck.Count - 1);
            return card;
        }

        public bool CanBuySabotage(int seat) =>
            ShenanigansOn && State.Phase == MatchPhase.BlackMarket && seat == State.ActingSeat
            && State.Seats[seat].Sabotage.Count < MaxSabotageHeld && State.Seats[seat].Hand.CanAfford(SabotageCost);

        public bool CanBuyMarketDeal(int seat) =>
            State.Phase == MatchPhase.BlackMarket && seat == State.ActingSeat
            && !State.BlackMarketDevBought.Contains(seat) && State.DevDeck.Count > 0
            && State.Seats[seat].Hand.CanAfford(State.BlackMarketDeal);

        public MatchSabotage PendingSabotageOn(int target) => State.PendingSabotage.FirstOrDefault(p => p.Target == target);

        private MatchCommandResult BuySabotage(MatchCommand c) =>
            MatchCommandResult.Rejected("Sabotage cards are only sold at the Black Market.");

        /// <summary>Hexes a Blight on <paramref name="target"/> may hit (numbered, touching one of their buildings).</summary>
        public IEnumerable<HexCoord> BlightTiles(int target) => RerollableTiles(target);

        public IEnumerable<Vertex> TargetCities(int target)
        {
            var owner = MatchSeats.ToPlayerId(target);
            return State.Board.VertexBuildings
                .Where(kv => kv.Value.owner == owner && kv.Value.type == BuildingType.City)
                .Select(kv => kv.Key)
                .OrderBy(v => v.Hex.Q).ThenBy(v => v.Hex.R).ThenBy(v => v.CornerIndex);
        }

        public IEnumerable<HexCoord> FalseTrailTiles(int author, int target) =>
            State.Board.Tiles.Keys.Where(h => TouchesSeat(h, target) && !TouchesSeat(h, author))
                .OrderBy(h => h.Q).ThenBy(h => h.R);

        /// <summary>Roads of <paramref name="target"/> a Washed-out Road may hit.</summary>
        public IEnumerable<HexMath.Edge> WashableRoads(int target)
        {
            var owner = MatchSeats.ToPlayerId(target);
            return State.Board.Roads.Where(kv => kv.Value == owner && !State.Board.DisabledRoads.Contains(kv.Key))
                .Select(kv => kv.Key)
                .OrderBy(e => $"{e.A.Hex.Q},{e.A.Hex.R},{e.A.CornerIndex},{e.B.Hex.Q},{e.B.Hex.R},{e.B.CornerIndex}", System.StringComparer.Ordinal);
        }

        private MatchCommandResult PlaySabotage(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Main)
                return MatchCommandResult.Rejected("Roll first.");
            var author = State.Seats[c.Seat];
            var kind = (MatchSabotageKind)c.Pick;
            if (!author.Sabotage.Contains(kind))
                return MatchCommandResult.Rejected("You don't hold that card.");
            if (c.Victim < 0 || c.Victim >= State.Seats.Count || c.Victim == c.Seat)
                return MatchCommandResult.Rejected("Pick another player.");
            var target = State.Seats[c.Victim];
            switch (kind)
            {
                case MatchSabotageKind.SpoiledGrain:
                {
                    if (PendingSabotageOn(c.Victim) != null)
                        return MatchCommandResult.Rejected("A face-down card already lies on that player.");
                    State.PendingSabotage.Add(new MatchSabotage
                    {
                        Author = c.Seat, Target = c.Victim, Kind = kind, Q = 0, R = 0
                    });
                    AppendLog($"A face-down card lands on {target.Name}.");
                    break;
                }
                case MatchSabotageKind.Blight:
                {
                    if (!BlightTiles(c.Victim).Contains(c.Hex))
                        return MatchCommandResult.Rejected("Blight a numbered hex next to their buildings.");
                    State.ActiveBlight = new MatchSabotage
                    {
                        Author = c.Seat, Target = c.Victim, Kind = kind, Q = c.Q, R = c.R
                    };
                    State.BlightUntil = FullRoundUntil();
                    Reveal(kind, c.Seat, c.Victim, false);
                    AppendLog($"Blight: the chosen hex produces nothing for {target.Name} for a full round.");
                    break;
                }
                case MatchSabotageKind.WashedOutRoad:
                {
                    var e = NormalizeEdge(c.Edge);
                    var key = WashableRoads(c.Victim).Where(r => NormalizeEdge(r).Equals(e)).Cast<HexMath.Edge?>().FirstOrDefault();
                    if (!key.HasValue)
                        return MatchCommandResult.Rejected("Wash out one of their roads.");
                    State.Board.DisabledRoads.Add(key.Value);
                    State.WashedRoads.Add(new MatchWashedRoad { Edge = key.Value, Owner = c.Victim, Round = State.Round });
                    Reveal(kind, c.Seat, c.Victim, false);
                    AppendLog($"Washed-out Road! {author.Name} broke a road of {target.Name}. They must repair it before building new roads.");
                    RefreshVictoryPoints();
                    break;
                }
                case MatchSabotageKind.ClosedHarbour:
                    State.ClosedHarbourSeat = c.Victim;
                    State.ClosedHarbourUntil = FullRoundUntil();
                    Reveal(kind, c.Seat, c.Victim, false);
                    AppendLog($"Closed Harbour: {target.Name} cannot use harbours for a full round.");
                    break;
                case MatchSabotageKind.BlockedCity:
                {
                    var city = new Vertex(new HexCoord(c.Q, c.R), c.Corner);
                    city = VertexGraph.Canonicalize(city);
                    if (!TargetCities(c.Victim).Contains(city))
                        return MatchCommandResult.Rejected("Pick one of their cities.");
                    State.BlockedCitySeat = c.Victim;
                    State.BlockedCityQ = city.Hex.Q;
                    State.BlockedCityR = city.Hex.R;
                    State.BlockedCityCorner = city.CornerIndex;
                    State.BlockedCityUntil = FullRoundUntil();
                    Reveal(kind, c.Seat, c.Victim, false);
                    AppendLog($"Blocked City: one of {target.Name}'s cities produces only 1 resource for a full round.");
                    break;
                }
                case MatchSabotageKind.Toll:
                {
                    bool wood = target.Hand.Wood > 0;
                    bool brick = target.Hand.Brick > 0;
                    if (!wood && !brick)
                        return MatchCommandResult.Rejected("They have no Wood or Brick to pay.");
                    Reveal(kind, c.Seat, c.Victim, false);
                    if (wood && brick)
                    {
                        State.ChoiceSeat = c.Victim;
                        State.ChoiceKind = MatchSabotageKind.Toll;
                        State.ChoiceAuthor = c.Seat;
                        State.Phase = MatchPhase.SabotageChoice;
                        AppendLog($"Toll: {target.Name} chooses Wood or Brick.");
                    }
                    else
                    {
                        var paid = wood ? ResourceType.Wood : ResourceType.Brick;
                        Give(target, paid, -1);
                        Give(author, paid, 1);
                        AppendLog($"Toll: {target.Name} pays 1 {paid} to {author.Name}.");
                    }
                    break;
                }
                case MatchSabotageKind.Spy:
                    if (target.Hand.Total <= 0)
                        return MatchCommandResult.Rejected("They have no cards to spy.");
                    State.ChoiceSeat = c.Seat;
                    State.ChoiceKind = MatchSabotageKind.Spy;
                    State.ChoiceAuthor = c.Seat;
                    State.SpyTarget = c.Victim;
                    State.Phase = MatchPhase.SabotageChoice;
                    Reveal(kind, c.Seat, c.Victim, false);
                    AppendLog($"Spy: {author.Name} looks at {target.Name}'s hand.");
                    break;
                case MatchSabotageKind.Tax:
                {
                    if (target.Hand.Total <= 0)
                        return MatchCommandResult.Rejected("They have no cards to tax.");
                    var named = c.Receive;
                    ResourceType taken;
                    if (target.Hand[named] > 0)
                        taken = named;
                    else
                    {
                        var held = AllResources.Where(r => target.Hand[r] > 0).ToList();
                        taken = held[State.PartyRng.Next(held.Count)];
                    }
                    Give(target, taken, -1);
                    Give(author, taken, 1);
                    Reveal(kind, c.Seat, c.Victim, false);
                    AppendLog($"Tax: {target.Name} gives 1 {taken}.");
                    break;
                }
                case MatchSabotageKind.FalseTrail:
                {
                    var tiles = FalseTrailTiles(c.Seat, c.Victim).ToList();
                    if (tiles.Count == 0)
                        return MatchCommandResult.Rejected("They have no tile that you do not share.");
                    var hex = tiles[State.PartyRng.Next(tiles.Count)];
                    State.Board.PlaceRobber(hex);
                    Reveal(kind, c.Seat, c.Victim, false);
                    AppendLog($"False Trail: the robber moves to a tile only {target.Name} holds.");
                    break;
                }
                case MatchSabotageKind.EmptyCart:
                    State.EmptyCartSeat = c.Victim;
                    State.EmptyCartUntil = State.TurnNumber;
                    State.EmptyCartLeft = 2;
                    Reveal(kind, c.Seat, c.Victim, false);
                    AppendLog($"Empty Cart: the next resources {target.Name} receives this turn are blocked (max 2).");
                    break;
                case MatchSabotageKind.Divert:
                    State.DivertSeat = c.Victim;
                    State.DivertAuthor = c.Seat;
                    Reveal(kind, c.Seat, c.Victim, false);
                    AppendLog($"Divert: the next resource {target.Name} receives goes to {author.Name}.");
                    break;
                default:
                    return MatchCommandResult.Rejected("Unknown sabotage card.");
            }

            author.Sabotage.Remove(kind);
            return MatchCommandResult.Accepted;
        }

        private void Reveal(MatchSabotageKind kind, int author, int target, bool cancelled) =>
            State.LastSabotageReveal = new MatchSabotageReveal
            {
                Kind = kind, Author = author, Target = target, Cancelled = cancelled,
                Serial = (State.LastSabotageReveal?.Serial ?? 0) + 1
            };

        /// <summary>Whether <paramref name="seat"/> may name the author of the face-down card on them now.</summary>
        public bool CanGuessSaboteur(int seat) => false;

        /// <summary>Hot-seat adaptation of the fish rule: pay 1 card to name the author; right = cancelled and unmasked.</summary>
        private MatchCommandResult GuessSaboteur(MatchCommand c) =>
            MatchCommandResult.Rejected("Naming the saboteur is no longer part of the game.");

        /// <summary>The current seat's dawn (just before their roll): a face-down card on them triggers and is revealed.</summary>
        private void OnDawnSabotage()
        {
            var p = PendingSabotageOn(State.CurrentSeat);
            if (p == null)
                return;
            State.PendingSabotage.Remove(p);
            var target = State.Current;
            string author = State.Seats[p.Author].Name;
            Reveal(p.Kind, p.Author, p.Target, false);
            if (p.Kind == MatchSabotageKind.SpoiledGrain)
            {
                int lost = target.Hand.Wheat >= 2 ? 2 : target.Hand.Wheat >= 1 ? 1 : 0;
                if (lost > 0)
                    Give(target, ResourceType.Wheat, -lost);
                AppendLog($"Spoiled Grain by {author}: {target.Name} {(lost > 0 ? $"loses {lost} Grain" : "has no Grain to lose")}.");
            }
            else if (p.Kind == MatchSabotageKind.Blight)
            {
                State.ActiveBlight = p;
                State.Board.TryGetTile(p.Hex, out var tile);
                AppendLog($"Blight by {author}: the {tile?.Resource} {tile?.NumberToken} produces nothing for {target.Name} for a full round.");
            }
        }

        private void AfterRollSabotage()
        {
            // Blight lasts until the next night, so every player gets a turn while it is in force.
        }

        // ---------- Chaos ----------

        private void DoChaos()
        {
            var tiles = State.Board.Tiles.Values.Where(t => t.Coord != State.Board.RobberTile && t.Coord != State.Board.LakeHex)
                .OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R).ToList();
            if (tiles.Count > 0)
                State.Board.PlaceRobber(tiles[State.PartyRng.Next(tiles.Count)].Coord);

            // Everyone picks one random card first, then all pass to the left at once.
            int n = State.Seats.Count;
            var picks = new ResourceType?[n];
            for (int i = 0; i < n; i++)
            {
                var hand = State.Seats[i].Hand;
                if (hand.Total == 0)
                    continue;
                int pick = State.PartyRng.Next(hand.Total);
                foreach (var r in AllResources)
                {
                    if (pick < hand[r])
                    {
                        picks[i] = r;
                        break;
                    }

                    pick -= hand[r];
                }
            }

            for (int i = 0; i < n; i++)
            {
                if (!picks[i].HasValue)
                    continue;
                Give(State.Seats[i], picks[i].Value, -1);
                Give(State.Seats[(i + 1) % n], picks[i].Value, 1);
            }
        }

        // ---------- black market ----------

        /// <summary>Display rounds 3, 6, 9… (State.Round 2, 5, 8…).</summary>
        public static bool IsBlackMarketRound(int round) => round > 0 && (round + 1) % 3 == 0;

        private void MaybeOpenBlackMarket()
        {
            if (!PartyRules || State.Phase != MatchPhase.Roll || !IsBlackMarketRound(State.Round))
                return;
            if (State.BlackMarketRound == State.Round)
                return;
            BeginBlackMarket();
        }

        private void BeginBlackMarket()
        {
            State.BlackMarketRound = State.Round;
            State.BlackMarketVisits++;
            State.PickOrder.Clear();
            for (int i = 0; i < State.Seats.Count; i++)
                State.PickOrder.Add(i);
            State.PickStep = 0;
            State.CurrentSeat = 0;
            State.BlackMarketDeal = RollBlackMarketDeal();
            State.BlackMarketDevBought.Clear();
            State.Phase = MatchPhase.BlackMarket;
            if (ShenanigansOn)
            {
                foreach (var seat in State.Seats)
                {
                    if (seat.Sabotage.Count >= MaxSabotageHeld)
                        continue;
                    seat.Sabotage.Add(DrawSabotage());
                }
            }

            AppendLog($"Round {State.Round + 1}: the Black Market opens. Deal: {DealText(State.BlackMarketDeal)} for 1 development card.");
        }

        private ResourceBundle RollBlackMarketDeal()
        {
            var normal = DevCardCost;
            for (int attempt = 0; attempt < 24; attempt++)
            {
                var deal = ResourceBundle.Zero;
                for (int i = 0; i < 3; i++)
                    deal.Add(AllResources[State.PartyRng.Next(AllResources.Length)], 1);
                if (deal.Wood != normal.Wood || deal.Brick != normal.Brick || deal.Wheat != normal.Wheat
                    || deal.Sheep != normal.Sheep || deal.Stone != normal.Stone)
                    return deal;
            }

            return new ResourceBundle { Wood = 2, Brick = 1 };
        }

        public static string DealText(ResourceBundle deal)
        {
            var parts = new List<string>();
            foreach (var r in AllResources)
                if (deal[r] > 0)
                    parts.Add(deal[r] + " " + r);
            return parts.Count == 0 ? "nothing" : string.Join(" + ", parts);
        }

        private MatchCommandResult LeaveBlackMarket(MatchCommand c)
        {
            if (State.Phase != MatchPhase.BlackMarket)
                return MatchCommandResult.Rejected("The Black Market is closed.");
            AppendLog($"{State.Seats[c.Seat].Name} leaves the Black Market.");
            State.PickStep++;
            if (State.PickStep >= State.PickOrder.Count)
            {
                State.PickOrder.Clear();
                State.PickStep = 0;
                State.CurrentSeat = 0;
                State.Phase = MatchPhase.Roll;
                AppendLog($"The Black Market closes. {State.Current.Name} rolls.");
            }
            else
                State.CurrentSeat = State.PickOrder[State.PickStep];
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult BuyMarketDevCard(MatchCommand c)
        {
            if (State.Phase != MatchPhase.BlackMarket)
                return MatchCommandResult.Rejected("The Black Market is closed.");
            if (State.BlackMarketDevBought.Contains(c.Seat))
                return MatchCommandResult.Rejected("You already bought the Black Market deal.");
            if (State.DevDeck.Count == 0)
                return MatchCommandResult.Rejected("The development deck is empty.");
            var cost = State.BlackMarketDeal;
            if (cost.Total <= 0)
                return MatchCommandResult.Rejected("There is no deal.");
            if (!State.Seats[c.Seat].Hand.CanAfford(cost))
                return MatchCommandResult.Rejected("Can't afford the Black Market deal.");
            var hand = State.Seats[c.Seat].Hand;
            hand.Pay(cost);
            State.Seats[c.Seat].Hand = hand;
            var card = State.DevDeck[State.DevDeck.Count - 1];
            State.DevDeck.RemoveAt(State.DevDeck.Count - 1);
            State.Seats[c.Seat].NewDevCards.Add(card);
            State.Seats[c.Seat].DevCardsBought++;
            State.BlackMarketDevBought.Add(c.Seat);
            AppendLog($"{State.Seats[c.Seat].Name} bought the Black Market deal.");
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult BuyMarketSabotage(MatchCommand c)
        {
            if (State.Phase != MatchPhase.BlackMarket)
                return MatchCommandResult.Rejected("The Black Market is closed.");
            if (!ShenanigansOn)
                return MatchCommandResult.Rejected("Sabotage cards are off.");
            if (State.Seats[c.Seat].Sabotage.Count >= MaxSabotageHeld)
                return MatchCommandResult.Rejected($"You can hold {MaxSabotageHeld} sabotage cards.");
            if (!State.Seats[c.Seat].Hand.CanAfford(SabotageCost))
                return MatchCommandResult.Rejected("Can't afford a sabotage card.");
            var hand = State.Seats[c.Seat].Hand;
            hand.Pay(SabotageCost);
            State.Seats[c.Seat].Hand = hand;
            State.Seats[c.Seat].Sabotage.Add(DrawSabotage());
            AppendLog($"{State.Seats[c.Seat].Name} bought a sabotage card at the Black Market.");
            return MatchCommandResult.Accepted;
        }

        public const int HandUpgradeCap = 5;
        public const int RerollBasePrice = 5;

        public int MarketRerollPrice => RerollBasePrice + Math.Max(0, State.BlackMarketVisits - 1);

        public ResourceBundle HandUpgradeCost(int seat)
        {
            int n = State.Seats[seat].HandUpgrades;
            var cost = new ResourceBundle { Sheep = 3 };
            if (n >= 1) cost.Wood = 1;
            if (n >= 2) cost.Brick = 1;
            if (n >= 3) cost.Stone = 1;
            if (n >= 4) cost.Wheat = 1;
            return cost;
        }

        public bool CanBuyMarketReroll(int seat) =>
            State.Phase == MatchPhase.BlackMarket && seat == State.ActingSeat
            && State.Seats[seat].Hand.Total >= MarketRerollPrice;

        public bool CanBuyMarketHandUpgrade(int seat) =>
            State.Phase == MatchPhase.BlackMarket && seat == State.ActingSeat
            && State.Seats[seat].HandUpgrades < HandUpgradeCap
            && State.Seats[seat].Hand.CanAfford(HandUpgradeCost(seat));

        public bool HasBrokenRoad(int seat) =>
            State.WashedRoads.Any(w => w.Owner == seat);

        private MatchCommandResult BuyMarketReroll(MatchCommand c)
        {
            if (State.Phase != MatchPhase.BlackMarket)
                return MatchCommandResult.Rejected("The Black Market is closed.");
            int price = MarketRerollPrice;
            var seat = State.Seats[c.Seat];
            if (seat.Hand.Total < price)
                return MatchCommandResult.Rejected($"A reroll token costs {price} cards.");
            var pay = c.Offer.Total == price ? c.Offer : SuggestDiscard(seat.Hand, price);
            if (pay.Total != price || !seat.Hand.CanAfford(pay))
                return MatchCommandResult.Rejected($"Pay exactly {price} cards for the reroll token.");
            var hand = seat.Hand;
            hand.Pay(pay);
            seat.Hand = hand;
            seat.Rerolls++;
            AppendLog($"{seat.Name} bought a reroll token at the Black Market.");
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult BuyMarketHandUpgrade(MatchCommand c)
        {
            if (State.Phase != MatchPhase.BlackMarket)
                return MatchCommandResult.Rejected("The Black Market is closed.");
            var seat = State.Seats[c.Seat];
            if (seat.HandUpgrades >= HandUpgradeCap)
                return MatchCommandResult.Rejected("Hand size is already fully upgraded.");
            var cost = HandUpgradeCost(c.Seat);
            if (!seat.Hand.CanAfford(cost))
                return MatchCommandResult.Rejected("Can't afford the hand-size upgrade.");
            var hand = seat.Hand;
            hand.Pay(cost);
            seat.Hand = hand;
            seat.HandUpgrades++;
            AppendLog($"{seat.Name} bought a hand-size upgrade ({seat.HandUpgrades}/{HandUpgradeCap}).");
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult RepairRoad(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Main)
                return MatchCommandResult.Rejected("Repair a road on your turn.");
            var washed = State.WashedRoads.FirstOrDefault(w => w.Owner == c.Seat);
            if (washed == null)
                return MatchCommandResult.Rejected("You have no washed-out road to repair.");
            var cost = RoadCostFor(c.Seat);
            if (!TryPay(cost))
                return MatchCommandResult.Rejected("Can't afford to repair the road.");
            State.Board.DisabledRoads.Remove(washed.Edge);
            State.WashedRoads.Remove(washed);
            AppendLog($"{State.Seats[c.Seat].Name} repaired a washed-out road.");
            RefreshVictoryPoints();
            return MatchCommandResult.Accepted;
        }
    }
}
