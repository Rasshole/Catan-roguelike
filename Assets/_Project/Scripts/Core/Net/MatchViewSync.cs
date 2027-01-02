using System.Collections.Generic;
using CatanRoguelike.Core;
using System.Linq;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Core.Net
{
    /// <summary>
    /// v149: rebuild a display-only <see cref="MatchState"/> (and a non-authoritative controller) from a
    /// <see cref="MatchView"/> so the table HUD on a client can keep using the same Valid*/Can* queries.
    /// </summary>
    public static class MatchViewSync
    {
        public static MatchController ForDisplay(MatchView view, BoardState board)
        {
            if (view == null)
                throw new System.ArgumentNullException(nameof(view));
            var state = new MatchState(view.Config, board ?? new BoardState());
            // Clients need the same harbours as the host to show the best bank rate (2:1 ports beat the Merchant's 3:1).
            if (board != null)
                state.Ports.AddRange(CatanRoguelike.Core.Shop.PortAccess.DiscoverPorts(board));
            Apply(state, view);
            return MatchController.ForDisplay(state);
        }

        public static void Apply(MatchState state, MatchView view)
        {
            if (state == null || view == null)
                return;
            state.Phase = view.Phase;
            state.CurrentSeat = view.CurrentSeat;
            state.SetupStep = view.SetupStep;
            state.SetupOrder.Clear();
            state.SetupOrder.AddRange(view.SetupOrder ?? new List<int>());
            state.TurnOrder.Clear();
            state.TurnOrder.AddRange(view.TurnOrder ?? new List<int>());
            state.OrderRolls.Clear();
            state.OrderRolls.AddRange(view.OrderRolls ?? new List<string>());
            state.LastSetupSettlement = view.HasLastSetupSettlement
                ? new Vertex(new HexCoord(view.LastSetupQ, view.LastSetupR), view.LastSetupCorner)
                : null;
            state.Round = view.Round;
            state.TurnNumber = view.TurnNumber;
            state.LastRoll = view.LastRoll;
            state.RobberFromSeven = view.RobberFromSeven;
            state.PendingStealVictim = view.PendingStealVictim;
            state.PendingStealThief = view.PendingStealThief;
            state.PendingStealVia = view.PendingStealVia;
            state.StealResumePhase = view.StealResumePhase;
            state.LastDieA = view.LastDieA;
            state.LastDieB = view.LastDieB;
            state.LongestRoadSeat = view.LongestRoadSeat;
            state.LargestArmySeat = view.LargestArmySeat;
            state.HarbourMasterSeat = view.HarbourMasterSeat;
            state.HarbourMasterNeed = view.HarbourMasterNeed > 0 ? view.HarbourMasterNeed : 3;
            state.Winner = view.Winner;
            state.FreeRoadsLeft = view.FreeRoadsLeft;
            state.ResumePhase = view.ResumePhase;
            state.ShipMovedThisTurn = view.ShipMovedThisTurn;
            state.OldBootSeat = view.OldBootSeat;
            state.FishReplaceSeat = view.FishReplaceSeat;
            state.SevensRolled = view.SevensRolled;
            state.ActiveEvent = view.ActiveEvent;
            state.ActiveTrade = view.ActiveTrade;
            state.BallotDecree = view.BallotDecree;
            state.ActiveDecree = view.ActiveDecree;
            state.LastBallot = view.LastBallot;
            state.AuctionItem = view.AuctionItem;
            state.LastAuction = view.LastAuction;
            state.LastSabotageReveal = view.LastSabotageReveal;
            state.PickStep = view.PickStep;
            state.BlackMarketDeal = view.BlackMarketDeal;
            state.BlackMarketVisits = view.BlackMarketVisits;
            state.ActiveBlight = view.ActiveBlight;
            state.ChoiceSeat = view.ChoiceSeat;
            state.ChoiceKind = view.ChoiceKind;
            state.ChoiceAuthor = view.ChoiceAuthor;
            state.SpyTarget = view.SpyTarget;
            state.ClosedHarbourSeat = view.ClosedHarbourSeat;
            state.BlockedCitySeat = view.BlockedCitySeat;
            state.EmptyCartSeat = view.EmptyCartSeat;
            state.WildSeven = view.WildSeven;
            state.HarboursOpenThree = view.HarboursOpenThree;
            state.CalmTradeRatio = view.CalmTradeRatio;
            state.HarbourDeedSeat = view.HarbourDeedSeat;
            state.SilentResource = view.SilentResource;
            state.SettlementGate = view.SettlementGate;
            state.DevCostDelta = view.DevCostDelta;
            state.DevCostResource = view.DevCostResource;
            state.EventPulseTiles.Clear();
            if (view.EventPulseTiles != null)
                state.EventPulseTiles.AddRange(view.EventPulseTiles);
            state.EventChoiceKind = view.EventChoiceKind;
            state.GoldPicksLeft.Clear();
            if (view.GoldPicksLeft != null)
                state.GoldPicksLeft.AddRange(view.GoldPicksLeft);
            state.BankClosed = view.BankClosed;
            state.NoPlayerTrades = view.NoPlayerTrades;
            state.FishCostsPlusOne = view.FishCostsPlusOne;
            state.BlackMarketDevBought.Clear();
            if (view.BlackMarketDevBought != null)
                state.BlackMarketDevBought.AddRange(view.BlackMarketDevBought);
            state.PickOrder.Clear();
            state.PickOrder.AddRange(view.PickOrder ?? new List<int>());
            if (view.EventTileQ.HasValue && view.EventTileR.HasValue)
                state.EventTile = new HexCoord(view.EventTileQ.Value, view.EventTileR.Value);
            else
                state.EventTile = null;

            ApplyBoard(state.Board, view);
            ApplySeats(state, view);
            ApplyBags(state, view);
            ApplySecrets(state, view);
            if (view.ChoiceKind == MatchSabotageKind.Spy && view.SpyTarget >= 0 && view.SpyTarget < state.Seats.Count
                && view.ViewerSeat == view.ChoiceSeat)
                state.Seats[view.SpyTarget].Hand = view.ViewerSpyHand;

            state.Log.Clear();
            if (view.Log != null)
                state.Log.AddRange(view.Log);

            state.Bounties.Clear();
            if (view.Bounties != null)
                state.Bounties.AddRange(view.Bounties);
            state.WashedRoads.Clear();
            if (view.WashedRoads != null)
                state.WashedRoads.AddRange(view.WashedRoads);
        }

        private static void ApplyBoard(BoardState board, MatchView view)
        {
            if (board == null)
                return;
            if (view.Tiles != null)
            {
                foreach (var tile in view.Tiles)
                {
                    if (!board.Tiles.TryGetValue(tile.Coord, out var data))
                    {
                        data = new HexTileData(tile.Coord, tile.Resource, isCoastal: false);
                        board.Tiles[tile.Coord] = data;
                    }

                    data.Resource = tile.Resource;
                    data.NumberToken = tile.Number;
                    data.IsDesert = tile.IsDesert;
                    data.IsGold = tile.IsGold;
                    if (tile.IsLake)
                        board.LakeHex = tile.Coord;
                }
            }

            board.VertexBuildings.Clear();
            if (view.Buildings != null)
            {
                foreach (var b in view.Buildings)
                    board.VertexBuildings[b.Vertex] = (b.Type, (PlayerId)b.Owner);
            }

            board.Roads.Clear();
            if (view.Roads != null)
            {
                foreach (var r in view.Roads)
                    board.Roads[r.Edge] = (PlayerId)r.Owner;
            }

            board.Ships.Clear();
            if (view.Ships != null)
            {
                foreach (var s in view.Ships)
                    board.Ships[s.Edge] = (PlayerId)s.Owner;
            }

            if (view.RobberQ.HasValue && view.RobberR.HasValue)
                board.PlaceRobber(new HexCoord(view.RobberQ.Value, view.RobberR.Value));
            else
                board.ClearRobber();
            board.PirateHex = view.PirateQ.HasValue && view.PirateR.HasValue
                ? new HexCoord(view.PirateQ.Value, view.PirateR.Value)
                : (HexCoord?)null;
        }

        private static void ApplySeats(MatchState state, MatchView view)
        {
            while (state.Seats.Count < view.Seats.Count)
            {
                int i = state.Seats.Count;
                state.Seats.Add(new MatchSeatState { Index = i, Hand = ResourceBundle.Zero });
            }

            for (int i = 0; i < view.Seats.Count; i++)
            {
                var src = view.Seats[i];
                var dst = state.Seats[i];
                dst.Index = src.Index;
                dst.Kind = src.Kind;
                dst.Name = src.Name;
                dst.Hand = src.Hand;
                // Other seats only publish a count. Park it on Wood so CardCount (Hand.Total) stays correct.
                if (!src.HandVisible && src.Hand.Total == 0 && src.CardCount > 0)
                    dst.Hand = new ResourceBundle { Wood = src.CardCount };
                dst.VictoryPoints = src.VictoryPoints;
                dst.ExtraTimeCharges = src.ExtraTimeCharges;
                dst.ExtraTimeUsedThisTurn = src.ExtraTimeUsedThisTurn;
                dst.FishTokens.Clear();
                if (src.FishTokens != null && src.FishTokens.Count > 0)
                    dst.FishTokens.AddRange(src.FishTokens);
                else if (src.Fish > 0)
                    dst.Fish = src.Fish; // fallback: that many 1-fish tokens
                dst.DevCards.Clear();
                dst.DevCards.AddRange(src.DevCards ?? new List<MatchDevCard>());
                dst.NewDevCards.Clear();
                dst.NewDevCards.AddRange(src.NewDevCards ?? new List<MatchDevCard>());
                // Pad hidden dev-card counts so DevCardCount matches what everyone can see.
                while (dst.DevCardCount < src.DevCardCount)
                    dst.DevCards.Add(MatchDevCard.Knight);
                dst.KnightsPlayed = src.KnightsPlayed;
                dst.PlayedDevCardThisTurn = src.PlayedDevCardThisTurn;
                dst.Civilization = src.Civilization;
                dst.CivOffer.Clear();
                dst.CivOffer.AddRange(src.CivOffer ?? new List<CatanRoguelike.Core.Civilizations.CivilizationId>());
                dst.QuestOffer.Clear();
                dst.QuestOffer.AddRange(src.QuestOffer ?? new List<MatchQuestId>());
                dst.TraitOffer.Clear();
                dst.TraitOffer.AddRange(src.TraitOffer ?? new List<MatchTraitId>());
                dst.Quest = src.Quest;
                dst.Trait = src.Trait;
                dst.QuestDone = src.QuestDone;
                dst.PlayerTrades = src.PlayerTrades;
                dst.BankTradesThisTurn = src.BankTradesThisTurn;
                dst.WoolBankTradesThisTurn = src.WoolBankTradesThisTurn;
                dst.WoodBankTradesThisTurn = src.WoodBankTradesThisTurn;
                dst.DevCardsBought = src.DevCardsBought;
                dst.QuartermasterArmyGrainTaken = src.QuartermasterArmyGrainTaken;
                dst.LeaderProgress = src.LeaderProgress;
                dst.ProspectorRound = src.ProspectorRound;
                dst.HasTakenFirstTurn = src.HasTakenFirstTurn;
                dst.HeadStartCardSkipped = src.HeadStartCardSkipped;
                dst.HarbourPilotPicks = src.HarbourPilotPicks;
                dst.RoadCrewProgress = src.RoadCrewProgress;
                dst.Rerolls = src.Rerolls;
                dst.HandUpgrades = src.HandUpgrades;
                dst.Sabotage.Clear();
                dst.Sabotage.AddRange(src.Sabotage ?? new List<MatchSabotageKind>());
            }
        }

        private static void ApplyBags(MatchState state, MatchView view)
        {
            state.DevDeck.Clear();
            for (int i = 0; i < view.DevDeckCount; i++)
                state.DevDeck.Add(MatchDevCard.Knight);
            state.FishBag.Clear();
            for (int i = 0; i < view.FishBagCount; i++)
                state.FishBag.Add(1);
            state.PendingDiscards.Clear();
            if (view.PendingDiscardSeats != null)
            {
                foreach (int seat in view.PendingDiscardSeats)
                    state.PendingDiscards[seat] = seat == view.ViewerSeat ? view.ViewerDiscardOwed : 1;
            }
        }

        private static void ApplySecrets(MatchState state, MatchView view)
        {
            int n = view.Seats.Count;
            state.Votes.Clear();
            state.Bids.Clear();
            for (int i = 0; i < n; i++)
            {
                bool voted = view.VoteCast != null && i < view.VoteCast.Count && view.VoteCast[i];
                state.Votes.Add(i == view.ViewerSeat ? view.ViewerVote : voted ? 0 : -1);
                if (i == view.ViewerSeat)
                    state.Bids.Add(view.ViewerBid);
                else
                    state.Bids.Add(default);
            }

            state.PendingSabotage.Clear();
            if (view.VisibleSabotage == null)
                return;
            foreach (var s in view.VisibleSabotage)
            {
                if (s.Kind == MatchSabotageKind.None && s.Author < 0)
                    continue;
                state.PendingSabotage.Add(new MatchSabotage
                {
                    Author = s.Author < 0 ? 0 : s.Author,
                    Target = s.Target,
                    Kind = s.Kind,
                    Q = s.Q,
                    R = s.R,
                    Guessed = s.Guessed
                });
            }
        }
    }
}
