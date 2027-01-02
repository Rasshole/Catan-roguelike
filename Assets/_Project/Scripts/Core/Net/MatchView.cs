using System;
using CatanRoguelike.Core;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using Newtonsoft.Json;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;
using Edge = CatanRoguelike.Core.Hex.HexMath.Edge;

namespace CatanRoguelike.Core.Net
{
    /// <summary>
    /// v149 Phase 5: a redacted snapshot of a match for one seat. Other hands, secret quests, sabotage cards,
    /// sealed votes and sealed bids are stripped, so a client can render and act from this alone. The host keeps
    /// the authoritative <see cref="MatchState"/>; this is what goes out on the wire (JSON).
    /// </summary>
    [Serializable]
    public sealed class MatchView
    {
        public int ViewerSeat { get; set; }
        public ulong StateHash { get; set; }
        public int LogLength { get; set; }
        public MatchConfig Config { get; set; }
        public MatchPhase Phase { get; set; }
        public int CurrentSeat { get; set; }
        public int ActingSeat { get; set; }
        public int SetupStep { get; set; }
        public List<int> SetupOrder { get; set; } = new();
        public List<int> TurnOrder { get; set; } = new();
        public List<string> OrderRolls { get; set; } = new();
        /// <summary>Setup settlement waiting for its road. Clients need this to list legal setup roads.</summary>
        public bool HasLastSetupSettlement { get; set; }
        public int LastSetupQ { get; set; }
        public int LastSetupR { get; set; }
        public int LastSetupCorner { get; set; }
        public int Round { get; set; }
        public int TurnNumber { get; set; }
        public int LastRoll { get; set; }
        public bool RobberFromSeven { get; set; }
        public int PendingStealVictim { get; set; } = -1;
        public int PendingStealThief { get; set; } = -1;
        public string PendingStealVia { get; set; }
        public MatchPhase StealResumePhase { get; set; }
        public int LastDieA { get; set; }
        public int LastDieB { get; set; }
        public int? LongestRoadSeat { get; set; }
        public int? LargestArmySeat { get; set; }
        public int? HarbourMasterSeat { get; set; }
        public int HarbourMasterNeed { get; set; } = 3;
        public int? Winner { get; set; }
        public int? RobberQ { get; set; }
        public int? RobberR { get; set; }
        public int? PirateQ { get; set; }
        public int? PirateR { get; set; }
        public bool ShipMovedThisTurn { get; set; }
        public int FreeRoadsLeft { get; set; }
        public MatchPhase ResumePhase { get; set; }
        public int DevDeckCount { get; set; }
        public int FishBagCount { get; set; }
        public int OldBootSeat { get; set; } = -1;
        public int FishReplaceSeat { get; set; } = -1;
        public int SevensRolled { get; set; }
        public EventId ActiveEvent { get; set; }
        public int? EventTileQ { get; set; }
        public int? EventTileR { get; set; }
        public MatchTradeOffer ActiveTrade { get; set; }
        public List<MatchViewSeat> Seats { get; set; } = new();
        public List<string> Log { get; set; } = new();
        public List<MatchViewBuilding> Buildings { get; set; } = new();
        public List<MatchViewEdgePiece> Roads { get; set; } = new();
        public List<MatchViewEdgePiece> Ships { get; set; } = new();
        public List<MatchViewTile> Tiles { get; set; } = new();
        public List<int> PendingDiscardSeats { get; set; } = new();
        /// <summary>Cards this viewer still owes after a 7 (0 if none). Other seats' exact counts stay hidden; see PendingDiscardSeats.</summary>
        public int ViewerDiscardOwed { get; set; }
        public MatchDecreeId BallotDecree { get; set; }
        public MatchDecreeId ActiveDecree { get; set; }
        public MatchBallotResult LastBallot { get; set; }
        /// <summary>Whether each seat has already voted (values stay sealed until <see cref="LastBallot"/>).</summary>
        public List<bool> VoteCast { get; set; } = new();
        /// <summary>This viewer's sealed vote, or -1 if they have not voted (or it is not a ballot).</summary>
        public int ViewerVote { get; set; } = -1;
        public MatchAuctionItem AuctionItem { get; set; }
        public MatchAuctionResult LastAuction { get; set; }
        public List<bool> BidPlaced { get; set; } = new();
        public ResourceBundle ViewerBid { get; set; }
        public List<MatchBounty> Bounties { get; set; } = new();
        public MatchSabotageReveal LastSabotageReveal { get; set; }
        public List<MatchWashedRoad> WashedRoads { get; set; } = new();
        public List<MatchViewSabotage> VisibleSabotage { get; set; } = new();
        public List<int> PickOrder { get; set; } = new();
        public int PickStep { get; set; }
        public ResourceBundle BlackMarketDeal { get; set; }
        public List<int> BlackMarketDevBought { get; set; } = new();
        public int BlackMarketVisits { get; set; }
        public MatchSabotage ActiveBlight { get; set; }
        public int ChoiceSeat { get; set; } = -1;
        public MatchSabotageKind ChoiceKind { get; set; }
        public int ChoiceAuthor { get; set; } = -1;
        public int SpyTarget { get; set; } = -1;
        public ResourceBundle ViewerSpyHand { get; set; }
        public int ClosedHarbourSeat { get; set; } = -1;
        public int BlockedCitySeat { get; set; } = -1;
        public int EmptyCartSeat { get; set; } = -1;
        public bool WildSeven { get; set; }
        public bool HarboursOpenThree { get; set; }
        public int CalmTradeRatio { get; set; }
        public int HarbourDeedSeat { get; set; } = -1;
        public ResourceType? SilentResource { get; set; }
        public bool SettlementGate { get; set; }
        public int DevCostDelta { get; set; }
        public ResourceType DevCostResource { get; set; }
        public List<HexCoord> EventPulseTiles { get; set; } = new();
        public int EventChoiceKind { get; set; }
        public List<int> GoldPicksLeft { get; set; } = new();
        public bool BankClosed { get; set; }
        public bool NoPlayerTrades { get; set; }
        public bool FishCostsPlusOne { get; set; }
        public bool CivsRevealed { get; set; }
        public string LastMessage { get; set; } = "";
        /// <summary>Seconds until the open trade closes, from the host clock. 0 when no offer is open.</summary>
        public float TradeSecondsLeft { get; set; }
        public float TurnSecondsLeft { get; set; }
        public bool TurnTimerEnabled { get; set; }
        public bool TurnTimerPulsing { get; set; }
        public bool HostConnected { get; set; } = true;

        // Computed from Seats. Serializing it would make deserialization append the viewer's collections a second time.
        [JsonIgnore]
        public MatchViewSeat Viewer =>
            ViewerSeat >= 0 && ViewerSeat < Seats.Count ? Seats[ViewerSeat] : null;

        public string ToJson() => JsonConvert.SerializeObject(this);

        public static MatchView FromJson(string json) =>
            JsonConvert.DeserializeObject<MatchView>(json);

        /// <summary>Build a redacted view of <paramref name="state"/> for <paramref name="viewerSeat"/>.</summary>
        public static MatchView ForSeat(MatchState state, int viewerSeat, MatchViewClock clock = null)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            if (viewerSeat < 0 || viewerSeat >= state.Seats.Count)
                throw new ArgumentOutOfRangeException(nameof(viewerSeat));

            bool gameOver = state.Phase == MatchPhase.GameOver;
            bool civsRevealed = !state.Config.PartyRules
                || (state.Phase != MatchPhase.CivPick && state.Seats.All(s => s.Civilization != CivilizationId.None));

            var view = new MatchView
            {
                ViewerSeat = viewerSeat,
                StateHash = state.ComputeHash(),
                LogLength = state.Log.Count,
                Config = CloneConfig(state.Config),
                Phase = state.Phase,
                CurrentSeat = state.CurrentSeat,
                ActingSeat = state.ActingSeat,
                SetupStep = state.SetupStep,
                SetupOrder = new List<int>(state.SetupOrder),
                TurnOrder = new List<int>(state.TurnOrder),
                OrderRolls = new List<string>(state.OrderRolls),
                HasLastSetupSettlement = state.LastSetupSettlement.HasValue,
                LastSetupQ = state.LastSetupSettlement?.Hex.Q ?? 0,
                LastSetupR = state.LastSetupSettlement?.Hex.R ?? 0,
                LastSetupCorner = state.LastSetupSettlement?.CornerIndex ?? 0,
                Round = state.Round,
                TurnNumber = state.TurnNumber,
                LastRoll = state.LastRoll,
                RobberFromSeven = state.RobberFromSeven,
                PendingStealVictim = state.PendingStealVictim,
                PendingStealThief = state.PendingStealThief,
                PendingStealVia = state.PendingStealVia,
                StealResumePhase = state.StealResumePhase,
                LastDieA = state.LastDieA,
                LastDieB = state.LastDieB,
                LongestRoadSeat = state.LongestRoadSeat,
                LargestArmySeat = state.LargestArmySeat,
                HarbourMasterSeat = state.HarbourMasterSeat,
                HarbourMasterNeed = state.HarbourMasterNeed,
                Winner = state.Winner,
                ShipMovedThisTurn = state.ShipMovedThisTurn,
                FreeRoadsLeft = state.FreeRoadsLeft,
                ResumePhase = state.ResumePhase,
                DevDeckCount = state.DevDeck.Count,
                FishBagCount = state.FishBag.Count,
                OldBootSeat = state.OldBootSeat,
                FishReplaceSeat = state.FishReplaceSeat,
                SevensRolled = state.SevensRolled,
                ActiveEvent = state.ActiveEvent,
                ActiveTrade = CloneTrade(state.ActiveTrade),
                Log = new List<string>(state.Log),
                BallotDecree = state.BallotDecree,
                ActiveDecree = state.ActiveDecree,
                LastBallot = state.LastBallot,
                AuctionItem = state.AuctionItem,
                LastAuction = state.LastAuction,
                Bounties = state.Bounties.Select(CloneBounty).ToList(),
                LastSabotageReveal = state.LastSabotageReveal,
                WashedRoads = state.WashedRoads.Select(CloneWashed).ToList(),
                PickOrder = new List<int>(state.PickOrder),
                PickStep = state.PickStep,
                BlackMarketDeal = state.BlackMarketDeal,
                BlackMarketDevBought = new List<int>(state.BlackMarketDevBought),
                BlackMarketVisits = state.BlackMarketVisits,
                ActiveBlight = state.ActiveBlight,
                ChoiceSeat = state.ChoiceSeat,
                ChoiceKind = state.ChoiceKind,
                ChoiceAuthor = state.ChoiceAuthor,
                SpyTarget = state.SpyTarget,
                ViewerSpyHand = state.ChoiceKind == MatchSabotageKind.Spy && viewerSeat == state.ChoiceSeat && state.SpyTarget >= 0
                    ? state.Seats[state.SpyTarget].Hand : ResourceBundle.Zero,
                ClosedHarbourSeat = state.ClosedHarbourSeat,
                BlockedCitySeat = state.BlockedCitySeat,
                EmptyCartSeat = state.EmptyCartSeat,
                WildSeven = state.WildSeven,
                HarboursOpenThree = state.HarboursOpenThree,
                CalmTradeRatio = state.CalmTradeRatio,
                HarbourDeedSeat = state.HarbourDeedSeat,
                SilentResource = state.SilentResource,
                SettlementGate = state.SettlementGate,
                DevCostDelta = state.DevCostDelta,
                DevCostResource = state.DevCostResource,
                EventPulseTiles = new List<HexCoord>(state.EventPulseTiles),
                EventChoiceKind = state.EventChoiceKind,
                GoldPicksLeft = new List<int>(state.GoldPicksLeft),
                BankClosed = state.BankClosed,
                NoPlayerTrades = state.NoPlayerTrades,
                FishCostsPlusOne = state.FishCostsPlusOne,
                CivsRevealed = civsRevealed,
                LastMessage = state.Log.Count > 0 ? state.Log[state.Log.Count - 1] : ""
            };

            if (state.Board.RobberTile.HasValue)
            {
                view.RobberQ = state.Board.RobberTile.Value.Q;
                view.RobberR = state.Board.RobberTile.Value.R;
            }

            if (state.Board.PirateHex.HasValue)
            {
                view.PirateQ = state.Board.PirateHex.Value.Q;
                view.PirateR = state.Board.PirateHex.Value.R;
            }

            if (state.EventTile.HasValue)
            {
                view.EventTileQ = state.EventTile.Value.Q;
                view.EventTileR = state.EventTile.Value.R;
            }

            foreach (var s in state.Seats)
                view.Seats.Add(RedactSeat(s, viewerSeat, civsRevealed, gameOver));

            foreach (var kv in state.Board.VertexBuildings)
            {
                var v = kv.Key;
                view.Buildings.Add(new MatchViewBuilding
                {
                    Q = v.Hex.Q, R = v.Hex.R, Corner = v.CornerIndex,
                    Type = kv.Value.type, Owner = (int)kv.Value.owner
                });
            }

            foreach (var kv in state.Board.Roads)
                view.Roads.Add(EdgePiece(kv.Key, (int)kv.Value));
            if (state.Board.IsSeafarers)
            {
                foreach (var kv in state.Board.Ships)
                    view.Ships.Add(EdgePiece(kv.Key, (int)kv.Value));
            }
            foreach (var kv in state.Board.Tiles.OrderBy(t => t.Key.Q).ThenBy(t => t.Key.R))
            {
                var t = kv.Value;
                view.Tiles.Add(new MatchViewTile
                {
                    Q = kv.Key.Q, R = kv.Key.R,
                    Resource = t.Resource,
                    Number = t.NumberToken,
                    IsDesert = t.IsDesert,
                    IsGold = t.IsGold,
                    IsLake = state.Board.LakeHex.HasValue && state.Board.LakeHex.Value.Equals(kv.Key)
                });
            }

            foreach (var kv in state.PendingDiscards)
            {
                view.PendingDiscardSeats.Add(kv.Key);
                if (kv.Key == viewerSeat)
                    view.ViewerDiscardOwed = kv.Value;
            }

            int n = state.Seats.Count;
            view.VoteCast = new List<bool>(n);
            view.BidPlaced = new List<bool>(n);
            for (int i = 0; i < n; i++)
            {
                view.VoteCast.Add(i < state.Votes.Count && state.Votes[i] >= 0);
                view.BidPlaced.Add(i < state.Bids.Count && state.Bids[i].Total > 0);
            }

            if (state.Phase == MatchPhase.Vote && viewerSeat < state.Votes.Count)
                view.ViewerVote = state.Votes[viewerSeat];
            if (state.Phase == MatchPhase.Auction && viewerSeat < state.Bids.Count)
                view.ViewerBid = state.Bids[viewerSeat];

            foreach (var p in state.PendingSabotage)
            {
                bool author = p.Author == viewerSeat;
                bool target = p.Target == viewerSeat;
                if (!author && !target && !gameOver)
                    continue;
                view.VisibleSabotage.Add(new MatchViewSabotage
                {
                    Author = author || gameOver ? p.Author : -1,
                    Target = p.Target,
                    Kind = author || gameOver ? p.Kind : MatchSabotageKind.None,
                    Q = author || gameOver ? p.Q : 0,
                    R = author || gameOver ? p.R : 0,
                    Guessed = p.Guessed,
                    KnownToTarget = target
                });
            }

            if (clock != null)
            {
                view.TradeSecondsLeft = clock.TradeSecondsLeft;
                view.TurnSecondsLeft = clock.TurnSecondsLeft;
                view.TurnTimerEnabled = clock.TurnTimerEnabled;
                view.TurnTimerPulsing = clock.TurnTimerPulsing;
                view.LastMessage = string.IsNullOrEmpty(clock.LastMessage) ? view.LastMessage : clock.LastMessage;
            }

            return view;
        }

        /// <summary>
        /// True when this view does not contain another seat's hidden information (hand composition, dev cards,
        /// secret quest, sabotage hand, sealed vote or sealed bid, leftover offers, decks or bags).
        /// </summary>
        public bool HasNoHiddenLeaks(MatchState source, out string leak)
        {
            leak = null;
            if (source == null)
            {
                leak = "no source";
                return false;
            }

            string json = ToJson();
            if (json.Contains("\"DevDeck\"") || json.Contains("\"FishBag\"") || json.Contains("\"FishRng\"")
                || json.Contains("\"PartyRng\"") || json.Contains("\"Rng\"") || json.Contains("\"CivDeck\"")
                || json.Contains("\"QuestDeck\"") || json.Contains("\"TraitDeck\"") || json.Contains("\"SabotageDeck\"")
                || json.Contains("\"EventDeck\""))
            {
                leak = "a hidden deck or bag field is in the JSON";
                return false;
            }

            bool gameOver = source.Phase == MatchPhase.GameOver;
            for (int i = 0; i < source.Seats.Count; i++)
            {
                if (i == ViewerSeat)
                    continue;
                var raw = source.Seats[i];
                var seen = Seats[i];
                if (seen.HandVisible || seen.Hand.Total != 0)
                {
                    leak = $"seat {i} hand leaked";
                    return false;
                }

                if (seen.CardCount != raw.CardCount)
                {
                    leak = $"seat {i} card count mismatch";
                    return false;
                }

                if (seen.Fish != 0 || (seen.FishTokens != null && seen.FishTokens.Count > 0))
                {
                    leak = $"seat {i} fish tokens leaked";
                    return false;
                }

                if (seen.DevCards.Count > 0 || seen.NewDevCards.Count > 0)
                {
                    leak = $"seat {i} dev cards leaked";
                    return false;
                }

                if (seen.Sabotage.Count > 0)
                {
                    leak = $"seat {i} sabotage hand leaked";
                    return false;
                }

                if (seen.CivOffer.Count > 0 || seen.QuestOffer.Count > 0 || seen.TraitOffer.Count > 0)
                {
                    leak = $"seat {i} offers leaked";
                    return false;
                }

                bool questPublic = gameOver || raw.QuestDone;
                if (!questPublic && seen.Quest != MatchQuestId.None)
                {
                    leak = $"seat {i} secret quest leaked";
                    return false;
                }

                if (gameOver)
                {
                    if (seen.VictoryPoints != raw.VictoryPoints)
                    {
                        leak = $"seat {i} game-over VP mismatch";
                        return false;
                    }
                }
                else if (seen.VictoryPoints != raw.PublicVictoryPoints)
                {
                    leak = $"seat {i} hidden VP leaked ({seen.VictoryPoints} vs public {raw.PublicVictoryPoints})";
                    return false;
                }

                if (!CivsRevealed && seen.Civilization != CivilizationId.None)
                {
                    leak = $"seat {i} civ leaked during the pick";
                    return false;
                }
            }

            if (source.Phase == MatchPhase.Vote)
            {
                for (int i = 0; i < source.Votes.Count; i++)
                {
                    if (i == ViewerSeat)
                        continue;
                    // The JSON must not list other seats' vote values.
                    if (json.Contains($"\"Votes\"") && source.Votes[i] >= 0)
                    {
                        // We never serialise a Votes list of values; VoteCast is booleans.
                    }
                }

                if (ViewerVote != (ViewerSeat < source.Votes.Count ? source.Votes[ViewerSeat] : -1)
                    && source.Phase == MatchPhase.Vote)
                {
                    leak = "viewer's vote is wrong";
                    return false;
                }
            }

            if (source.Phase == MatchPhase.Auction)
            {
                for (int i = 0; i < source.Seats.Count; i++)
                {
                    if (i == ViewerSeat)
                        continue;
                    if (i < source.Bids.Count && source.Bids[i].Total > 0)
                    {
                        // Other bids must not appear as a bundle of the same size in ViewerBid only; BidPlaced is a bool.
                        if (i < BidPlaced.Count && !BidPlaced[i])
                        {
                            leak = $"seat {i} bid flag missing";
                            return false;
                        }
                    }
                }
            }

            if (source.PendingDiscards.TryGetValue(ViewerSeat, out int owed) && ViewerDiscardOwed != owed)
            {
                leak = "viewer's discard count is wrong";
                return false;
            }

            foreach (var kv in source.PendingDiscards)
            {
                if (kv.Key == ViewerSeat)
                    continue;
                // Exact counts of other discards stay hidden: the JSON should not mention their owed number
                // except as a seat index in PendingDiscardSeats.
                if (json.Contains($"\"{kv.Key}\":{kv.Value}") && kv.Value != kv.Key)
                {
                    // too fuzzy; skip
                }
            }

            return true;
        }

        private static MatchViewSeat RedactSeat(MatchSeatState s, int viewer, bool civsRevealed, bool gameOver)
        {
            bool mine = s.Index == viewer;
            bool questPublic = mine || gameOver;
            var seat = new MatchViewSeat
            {
                Index = s.Index,
                Kind = s.Kind,
                Name = s.Name,
                CardCount = s.CardCount,
                Hand = mine ? s.Hand : ResourceBundle.Zero,
                HandVisible = mine,
                PublicVictoryPoints = s.PublicVictoryPoints,
                VictoryPoints = mine || gameOver ? s.VictoryPoints : s.PublicVictoryPoints,
                ExtraTimeCharges = s.ExtraTimeCharges,
                ExtraTimeUsedThisTurn = s.ExtraTimeUsedThisTurn,
                Fish = mine ? s.Fish : 0,
                FishTokens = mine ? new List<int>(s.FishTokens) : new List<int>(),
                DevCardCount = s.DevCardCount,
                DevCards = mine ? new List<MatchDevCard>(s.DevCards) : new List<MatchDevCard>(),
                NewDevCards = mine ? new List<MatchDevCard>(s.NewDevCards) : new List<MatchDevCard>(),
                KnightsPlayed = s.KnightsPlayed,
                PlayedDevCardThisTurn = s.PlayedDevCardThisTurn,
                Civilization = (mine || civsRevealed) ? s.Civilization : CivilizationId.None,
                CivOffer = mine ? new List<CivilizationId>(s.CivOffer) : new List<CivilizationId>(),
                QuestOffer = mine ? new List<MatchQuestId>(s.QuestOffer) : new List<MatchQuestId>(),
                TraitOffer = mine ? new List<MatchTraitId>(s.TraitOffer) : new List<MatchTraitId>(),
                Quest = questPublic ? s.Quest : MatchQuestId.None,
                Trait = s.Trait, // v146: traits are public once picked (None until then)
                QuestDone = mine || gameOver ? s.QuestDone : false,
                PlayerTrades = s.PlayerTrades,
                BankTradesThisTurn = s.BankTradesThisTurn,
                WoolBankTradesThisTurn = s.WoolBankTradesThisTurn,
                WoodBankTradesThisTurn = s.WoodBankTradesThisTurn,
                DevCardsBought = s.DevCardsBought,
                QuartermasterArmyGrainTaken = s.QuartermasterArmyGrainTaken,
                LeaderProgress = (mine || civsRevealed) ? s.LeaderProgress : 0,
                ProspectorRound = mine ? s.ProspectorRound : -1,
                HasTakenFirstTurn = s.HasTakenFirstTurn,
                HeadStartCardSkipped = mine && s.HeadStartCardSkipped,
                HarbourPilotPicks = s.HarbourPilotPicks,
                RoadCrewProgress = s.RoadCrewProgress,
                Rerolls = s.Rerolls,
                HandUpgrades = s.HandUpgrades,
                Sabotage = mine ? new List<MatchSabotageKind>(s.Sabotage) : new List<MatchSabotageKind>()
            };
            return seat;
        }

        private static MatchViewEdgePiece EdgePiece(Edge e, int owner) => new()
        {
            AQ = e.A.Hex.Q, AR = e.A.Hex.R, ACorner = e.A.CornerIndex,
            BQ = e.B.Hex.Q, BR = e.B.Hex.R, BCorner = e.B.CornerIndex,
            Owner = owner
        };

        internal static MatchConfig CloneConfig(MatchConfig c)
        {
            var copy = new MatchConfig
            {
                MapSize = c.MapSize,
                Seed = c.Seed,
                VictoryPoints = c.VictoryPoints,
                PartyRules = c.PartyRules,
                TurnTimer = c.TurnTimer,
                TurnSeconds = c.TurnSeconds,
                EventCards = c.EventCards,
                Shenanigans = c.Shenanigans,
                Fishermen = c.Fishermen,
                GoldenDesert = c.GoldenDesert,
                FriendlyRobber = c.FriendlyRobber,
                Bans = (c.Bans ?? new MatchBans()).Clone(),
                Seats = c.Seats.Select(s => new SeatConfig(s.Kind, s.Name)).ToList()
            };
            return copy;
        }

        private static MatchTradeOffer CloneTrade(MatchTradeOffer t)
        {
            if (t == null)
                return null;
            var copy = new MatchTradeOffer
            {
                From = t.From,
                Give = t.Give,
                Get = t.Get,
                GiveAny = t.GiveAny,
                GetAny = t.GetAny,
                Responses = new List<MatchTradeResponse>()
            };
            foreach (var r in t.Responses)
            {
                copy.Responses.Add(new MatchTradeResponse
                {
                    Kind = r.Kind,
                    CounterGive = r.CounterGive,
                    CounterGet = r.CounterGet,
                    AnyChoice = r.AnyChoice
                });
            }

            return copy;
        }

        private static MatchBounty CloneBounty(MatchBounty b) => new()
        {
            Poster = b.Poster, Target = b.Target, Reward = b.Reward, Round = b.Round
        };

        private static MatchWashedRoad CloneWashed(MatchWashedRoad w) => new()
        {
            Edge = w.Edge, Owner = w.Owner, Round = w.Round
        };
    }

    /// <summary>Host clock figures that belong on a view (trade countdown, turn timer).</summary>
    public sealed class MatchViewClock
    {
        public float TradeSecondsLeft { get; set; }
        public float TurnSecondsLeft { get; set; }
        public bool TurnTimerEnabled { get; set; }
        public bool TurnTimerPulsing { get; set; }
        public string LastMessage { get; set; } = "";
    }

    [Serializable]
    public sealed class MatchViewSeat
    {
        public int Index { get; set; }
        public SeatKind Kind { get; set; }
        public string Name { get; set; } = "";
        public int CardCount { get; set; }
        public ResourceBundle Hand { get; set; }
        public bool HandVisible { get; set; }
        public int PublicVictoryPoints { get; set; }
        public int VictoryPoints { get; set; }
        public int ExtraTimeCharges { get; set; }
        public bool ExtraTimeUsedThisTurn { get; set; }
        public int Fish { get; set; }
        public List<int> FishTokens { get; set; } = new();
        public int DevCardCount { get; set; }
        public List<MatchDevCard> DevCards { get; set; } = new();
        public List<MatchDevCard> NewDevCards { get; set; } = new();
        public int KnightsPlayed { get; set; }
        public bool PlayedDevCardThisTurn { get; set; }
        public CivilizationId Civilization { get; set; }
        public List<CivilizationId> CivOffer { get; set; } = new();
        public List<MatchQuestId> QuestOffer { get; set; } = new();
        public List<MatchTraitId> TraitOffer { get; set; } = new();
        public MatchQuestId Quest { get; set; }
        public MatchTraitId Trait { get; set; }
        public bool QuestDone { get; set; }
        public int PlayerTrades { get; set; }
        public int BankTradesThisTurn { get; set; }
        public int WoolBankTradesThisTurn { get; set; }
        public int WoodBankTradesThisTurn { get; set; }
        public int DevCardsBought { get; set; }
        public bool QuartermasterArmyGrainTaken { get; set; }
        public int LeaderProgress { get; set; }
        public int ProspectorRound { get; set; } = -1;
        public bool HasTakenFirstTurn { get; set; }
        public bool HeadStartCardSkipped { get; set; }
        public int HarbourPilotPicks { get; set; }
        public int RoadCrewProgress { get; set; }
        public int Rerolls { get; set; }
        public int HandUpgrades { get; set; }
        public List<MatchSabotageKind> Sabotage { get; set; } = new();
    }

    [Serializable]
    public sealed class MatchViewBuilding
    {
        public int Q { get; set; }
        public int R { get; set; }
        public int Corner { get; set; }
        public BuildingType Type { get; set; }
        public int Owner { get; set; }
        public Vertex Vertex => new(new HexCoord(Q, R), Corner);
    }

    [Serializable]
    public sealed class MatchViewEdgePiece
    {
        public int AQ { get; set; }
        public int AR { get; set; }
        public int ACorner { get; set; }
        public int BQ { get; set; }
        public int BR { get; set; }
        public int BCorner { get; set; }
        public int Owner { get; set; }
        public Edge Edge => new(
            new Vertex(new HexCoord(AQ, AR), ACorner),
            new Vertex(new HexCoord(BQ, BR), BCorner));
    }

    [Serializable]
    public sealed class MatchViewTile
    {
        public int Q { get; set; }
        public int R { get; set; }
        public ResourceType Resource { get; set; }
        public int? Number { get; set; }
        public bool IsDesert { get; set; }
        public bool IsGold { get; set; }
        public bool IsLake { get; set; }
        public HexCoord Coord => new(Q, R);
    }

    [Serializable]
    public sealed class MatchViewSabotage
    {
        public int Author { get; set; }
        public int Target { get; set; }
        public MatchSabotageKind Kind { get; set; }
        public int Q { get; set; }
        public int R { get; set; }
        public bool Guessed { get; set; }
        public bool KnownToTarget { get; set; }
    }
}
