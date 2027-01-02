using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CatanRoguelike.Core.Hex;
using Edge = CatanRoguelike.Core.Hex.HexMath.Edge;

namespace CatanRoguelike.Core.Match
{
    /// <summary>v141: decrees put to a secret ballot (Decree event). Values are the wire format (append only).</summary>
    public enum MatchDecreeId
    {
        None = 0,
        /// <summary>Every harbour trades at 3:1 for the day (2:1 harbours lose their edge).</summary>
        PortsThreeToOne = 1,
        /// <summary>The robber can't be moved onto a desert for the day.</summary>
        NoDesertRobber = 2,
        /// <summary>Whoever holds the most cards (above 7) discards down to 7 at once.</summary>
        RichestDiscardsToSeven = 3
    }

    /// <summary>v141: rare items sold at the Night Market (sealed-bid, second price).</summary>
    public enum MatchAuctionItem
    {
        None = 0,
        /// <summary>The right to reroll the number token of one tile touching your own building.</summary>
        TokenReroll = 1,
        /// <summary>A face-down sabotage card from the deck.</summary>
        SabotageCard = 2,
        /// <summary>A rare Victory Point card (hidden VP, like the development card).</summary>
        VictoryPointCard = 3
    }

    /// <summary>v141: secret sabotage cards (bought or won, played face-down).</summary>
    public enum MatchSabotageKind
    {
        None = 0,
        /// <summary>One hex produces nothing for the target for a full round after it triggers.</summary>
        Blight = 1,
        /// <summary>Breaks one of the target's roads until they repair it.</summary>
        WashedOutRoad = 2,
        /// <summary>At their next dawn, the target discards 2 Grain if they have 2 or more, otherwise 1 if they have 1.</summary>
        SpoiledGrain = 3,
        /// <summary>The target cannot use harbours for a full round.</summary>
        ClosedHarbour = 4,
        /// <summary>For one round, one chosen city of the target produces only 1 resource, like a settlement.</summary>
        BlockedCity = 5,
        /// <summary>The target pays 1 Wood or 1 Brick to the author.</summary>
        Toll = 6,
        /// <summary>The author sees the target's hand and takes 1 chosen card.</summary>
        Spy = 7,
        /// <summary>The target gives 1 named resource, or 1 random resource if they lack it.</summary>
        Tax = 8,
        /// <summary>The robber moves to a random tile the target has and the author does not.</summary>
        FalseTrail = 9,
        /// <summary>The next resources the target receives this turn are blocked, at most 2.</summary>
        EmptyCart = 10,
        /// <summary>The next resource the target receives goes to the player who played the card.</summary>
        Divert = 11
    }

    /// <summary>v141: a resource bounty posted on another seat; the reward sits in escrow until claimed or returned.</summary>
    [Serializable]
    public sealed class MatchBounty
    {
        public int Poster { get; set; }
        public int Target { get; set; }
        public ResourceBundle Reward { get; set; }
        public int Round { get; set; }
    }

    /// <summary>v141: a face-down sabotage card lying on a target (Blight / Spoiled Grain) until it triggers.</summary>
    [Serializable]
    public sealed class MatchSabotage
    {
        public int Author { get; set; }
        public int Target { get; set; }
        public MatchSabotageKind Kind { get; set; }
        public int Q { get; set; }
        public int R { get; set; }
        /// <summary>The target already spent their one guess on this card.</summary>
        public bool Guessed { get; set; }
        public HexCoord Hex => new(Q, R);
    }

    /// <summary>A washed-out road. It stays broken until its owner repairs it.</summary>
    [Serializable]
    public sealed class MatchWashedRoad
    {
        public Edge Edge { get; set; }
        public int Owner { get; set; }
        public int Round { get; set; }
    }

    /// <summary>v141: the public result of the last ballot: only the totals and the outcome.</summary>
    public sealed class MatchBallotResult
    {
        public MatchDecreeId Decree { get; set; }
        public int Yes { get; set; }
        public int No { get; set; }
        public bool Passed { get; set; }
        /// <summary>Seat whose vote broke a tie (fewest VP), or -1.</summary>
        public int TieBreaker { get; set; } = -1;
        public int Round { get; set; }
    }

    /// <summary>v141: the public result of the last Night Market: winner and price (bids stay sealed).</summary>
    public sealed class MatchAuctionResult
    {
        public MatchAuctionItem Item { get; set; }
        public int Winner { get; set; } = -1;
        public int Price { get; set; }
        public int Bidders { get; set; }
        public int Round { get; set; }
    }

    /// <summary>v141: a sabotage card that was revealed (it triggered, or its author was guessed).</summary>
    public sealed class MatchSabotageReveal
    {
        public MatchSabotageKind Kind { get; set; }
        public int Author { get; set; }
        public int Target { get; set; }
        /// <summary>True when the target guessed the author and cancelled the card.</summary>
        public bool Cancelled { get; set; }
        /// <summary>Increments with every reveal, so the HUD can show each one once.</summary>
        public int Serial { get; set; }
    }

    public sealed partial class MatchSeatState
    {
        /// <summary>v141: token rerolls won at the Night Market and not used yet.</summary>
        public int Rerolls { get; set; }
        /// <summary>Black Market hand-size upgrades bought (0–5). Each raises the 7-discard limit by 1.</summary>
        public int HandUpgrades { get; set; }
        /// <summary>v141: secret sabotage cards in hand (only their owner sees them).</summary>
        public List<MatchSabotageKind> Sabotage { get; set; } = new();
    }

    public sealed partial class MatchState
    {
        /// <summary>v141: the decree on today's ballot (Vote phase).</summary>
        public MatchDecreeId BallotDecree { get; set; }
        /// <summary>v141: sealed votes per seat (-1 = not cast, 0 = nay, 1 = aye). Cleared after the tally.</summary>
        public List<int> Votes { get; } = new();
        /// <summary>v141: the decree in force for the rest of this round.</summary>
        public MatchDecreeId ActiveDecree { get; set; }
        public MatchBallotResult LastBallot { get; set; }

        /// <summary>v141: the item at tonight's Night Market (Auction phase).</summary>
        public MatchAuctionItem AuctionItem { get; set; }
        /// <summary>v141: sealed bids per seat (cards offered; empty = pass). Cleared after the auction.</summary>
        public List<ResourceBundle> Bids { get; } = new();
        public MatchAuctionResult LastAuction { get; set; }

        public List<MatchBounty> Bounties { get; } = new();
        public List<MatchSabotage> PendingSabotage { get; } = new();
        public List<MatchSabotageKind> SabotageDeck { get; } = new();
        public List<MatchWashedRoad> WashedRoads { get; } = new();
        public MatchSabotageReveal LastSabotageReveal { get; set; }
        /// <summary>Blight in effect for the rest of the round after it triggers.</summary>
        public MatchSabotage ActiveBlight { get; set; }
        /// <summary>How many Black Markets have opened this match (reroll price rises with this).</summary>
        public int BlackMarketVisits { get; set; }

        public int EventsDrawn { get; set; }
        public int EventDeckNatural { get; set; }
        /// <summary>Old boot may be passed only after the holder tries to end the turn.</summary>
        public bool BootPassOpen { get; set; }
        public int ChoiceSeat { get; set; } = -1;
        public MatchSabotageKind ChoiceKind { get; set; }
        public int ChoiceAuthor { get; set; } = -1;
        public int SpyTarget { get; set; } = -1;
        public int ClosedHarbourSeat { get; set; } = -1;
        public int ClosedHarbourUntil { get; set; }
        public int BlockedCitySeat { get; set; } = -1;
        public int BlockedCityQ { get; set; }
        public int BlockedCityR { get; set; }
        public int BlockedCityCorner { get; set; }
        public int BlockedCityUntil { get; set; }
        public int EmptyCartSeat { get; set; } = -1;
        public int EmptyCartUntil { get; set; }
        public int EmptyCartLeft { get; set; }
        public int DivertSeat { get; set; } = -1;
        public int DivertAuthor { get; set; } = -1;
        public int HarbourDeedSeat { get; set; } = -1;
        public int WatchtowerSeat { get; set; } = -1;
        public int CardChoiceKind { get; set; }
        public List<MatchDevCard> ScoutPeek { get; set; } = new();
        public MatchPhase CardChoiceResume { get; set; } = MatchPhase.Main;
        public int BlightUntil { get; set; }
        public bool WildSeven { get; set; }
        public bool RobberHangover { get; set; }
        public HexCoord? HangoverTile { get; set; }
        public int HangoverRound { get; set; } = -1;
        public bool HarboursOpenThree { get; set; }
        public int DevCostDelta { get; set; }
        public ResourceType DevCostResource { get; set; }
        public bool SettlementGate { get; set; }
        public List<int> SettlementsAtGate { get; set; } = new();
        public ResourceType? SilentResource { get; set; }
        public int CalmTradeRatio { get; set; }
        public List<bool> CalmTradeUsed { get; set; } = new();
        public List<HexCoord> EventPulseTiles { get; set; } = new();
        public int LastFishRoll { get; set; }
        public bool BrickBoom { get; set; }
        public bool ExtraFish { get; set; }
        public bool FirstHarvest { get; set; }
        public List<bool> GotResourceThisRound { get; set; } = new();
        public bool FreeRoadEach { get; set; }
        public List<bool> FreeRoadUsed { get; set; } = new();
        public bool NoPlayerTrades { get; set; }
        public bool BankClosed { get; set; }
        public bool LongestRoadEight { get; set; }
        public bool ArmyNeedsFour { get; set; }
        public int HarbourMasterNeed { get; set; } = 3;
        public int? HarbourMasterSeat { get; set; }
        public bool CostlySettlements { get; set; }
        public bool CostlyCities { get; set; }
        public ResourceType CityExtraResource { get; set; }
        public bool RobberOffReds { get; set; }
        public bool NoSevens { get; set; }
        public bool FishHighRoll { get; set; }
        public bool FishCostsPlusOne { get; set; }
        public int EventChoiceKind { get; set; }
        public List<int> GoldPicksLeft { get; set; } = new();
        public bool PendingRoundEvent { get; set; }
        public bool GoldAwake { get; set; }
        public int GoldRollSeat { get; set; }

        private void AppendShenanigans(StringBuilder sb)
        {
            static string B(ResourceBundle b) => $"{b.Wood}.{b.Brick}.{b.Wheat}.{b.Sheep}.{b.Stone}";
            sb.Append("V").Append((int)BallotDecree).Append(':').Append(string.Join(",", Votes))
                .Append(':').Append((int)ActiveDecree)
                .Append(":A").Append((int)AuctionItem).Append(':').Append(string.Join(",", Bids.Select(B)))
                .Append(":K").Append(string.Join(",", SabotageDeck.Select(k => (int)k)))
                .Append(":M").Append(B(BlackMarketDeal)).Append(':').Append(string.Join(",", BlackMarketDevBought)).Append('|');
            foreach (var b in Bounties)
                sb.Append($"BO{b.Poster}>{b.Target}:{B(b.Reward)}@{b.Round};");
            foreach (var p in PendingSabotage)
                sb.Append($"SB{p.Author}>{p.Target}:{(int)p.Kind}@{p.Q},{p.R}{(p.Guessed ? "g" : "")};");
            foreach (var w in WashedRoads)
                sb.Append($"WR{w.Edge.A.Hex.Q},{w.Edge.A.Hex.R},{w.Edge.A.CornerIndex}-{w.Edge.B.Hex.Q},{w.Edge.B.Hex.R},{w.Edge.B.CornerIndex}/{w.Owner}@{w.Round};");
            foreach (var s in Seats)
                sb.Append($"Z{s.Index}:{s.Rerolls}/{s.HandUpgrades}/{string.Join("", s.Sabotage.Select(k => (int)k))};");
            sb.Append("BM").Append(BlackMarketVisits).Append('|');
            if (ActiveBlight != null)
                sb.Append($"BL{ActiveBlight.Target}@{ActiveBlight.Q},{ActiveBlight.R}/{BlightUntil};");
            sb.Append("EV").Append(EventsDrawn).Append('/').Append(EventDeckNatural).Append('/').Append(BootPassOpen ? 1 : 0)
                .Append('/').Append(ChoiceSeat).Append('/').Append((int)ChoiceKind).Append('/').Append(ChoiceAuthor)
                .Append('/').Append(SpyTarget)
                .Append('/').Append(ClosedHarbourSeat).Append('/').Append(ClosedHarbourUntil)
                .Append('/').Append(BlockedCitySeat).Append('/').Append(BlockedCityQ).Append(',').Append(BlockedCityR).Append(',').Append(BlockedCityCorner)
                .Append('/').Append(BlockedCityUntil)
                .Append('/').Append(EmptyCartSeat).Append('/').Append(EmptyCartUntil).Append('/').Append(EmptyCartLeft)
                .Append('/').Append(DivertSeat).Append('/').Append(DivertAuthor)
                .Append('/').Append(HarbourDeedSeat).Append('/').Append(WatchtowerSeat)
                .Append('/').Append(CardChoiceKind).Append('/').Append(string.Join(",", ScoutPeek.Select(c => (int)c)))
                .Append('/').Append(WildSeven ? 1 : 0).Append('/').Append(RobberHangover ? 1 : 0)
                .Append('/').Append(HangoverTile.HasValue ? $"{HangoverTile.Value.Q},{HangoverTile.Value.R}" : "-")
                .Append('/').Append(HangoverRound)
                .Append('/').Append(HarboursOpenThree ? 1 : 0)
                .Append('/').Append(DevCostDelta).Append('/').Append((int)DevCostResource)
                .Append('/').Append(SettlementGate ? 1 : 0)
                .Append('/').Append(string.Join(",", SettlementsAtGate))
                .Append('/').Append(SilentResource.HasValue ? ((int)SilentResource.Value).ToString() : "-")
                .Append('/').Append(CalmTradeRatio)
                .Append('/').Append(string.Join("", CalmTradeUsed.Select(u => u ? 1 : 0)))
                .Append('/').Append(BrickBoom ? 1 : 0).Append(ExtraFish ? 1 : 0).Append(FirstHarvest ? 1 : 0)
                .Append(FreeRoadEach ? 1 : 0).Append(NoPlayerTrades ? 1 : 0).Append(BankClosed ? 1 : 0)
                .Append(LongestRoadEight ? 1 : 0).Append(ArmyNeedsFour ? 1 : 0).Append(HarbourMasterNeed)
                .Append(CostlySettlements ? 1 : 0).Append(CostlyCities ? 1 : 0).Append((int)CityExtraResource)
                .Append(RobberOffReds ? 1 : 0).Append(NoSevens ? 1 : 0).Append(FishHighRoll ? 1 : 0)
                .Append(FishCostsPlusOne ? 1 : 0).Append(EventChoiceKind).Append(GoldAwake ? 1 : 0)
                .Append(HarbourMasterSeat?.ToString() ?? "-")
                .Append('|');
        }
    }
}
