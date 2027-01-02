using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Yield;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;
using Edge = CatanRoguelike.Core.Hex.HexMath.Edge;

using CatanRoguelike.Core.Trade;
using CatanRoguelike.Core.Shop;

namespace CatanRoguelike.Core.Match
{
    /// <summary>
    /// v134 Phase 1: deterministic AI for match seats. It never touches state; it only proposes the next
    /// <see cref="MatchCommand"/>, which goes through <see cref="MatchController.Apply"/> like a human's.
    /// Also used as the timeout policy (a human's timer runs out) and as a scripted stand-in human in tests.
    /// </summary>
    public static partial class MatchAi
    {
        public static MatchCommand ChooseCommand(MatchController match)
        {
            var state = match.State;
            int seat = state.ActingSeat;
            if (state.FishReplaceSeat >= 0)
            {
                int who = state.FishReplaceSeat;
                int i = CatanRoguelike.Core.Yield.FishermenTokens.SuggestReplaceDiscard(state.Seats[who].FishTokens);
                return i >= 0
                    ? MatchCommand.FishOverflow(who, new[] { state.Seats[who].FishTokens[i] })
                    : MatchCommand.FishOverflowKeep(who);
            }
            if (state.HarbourPickSeat == seat && seat >= 0)
                return MatchCommand.HarbourPick(seat, HarbourPilotPick(match, seat));
            switch (state.Phase)
            {
                case MatchPhase.SetupSettlement:
                    return MatchCommand.AtVertex(MatchCommandType.PlaceSetupSettlement, seat,
                        Best(match.ValidSetupSettlements(), v => PlacementScore(match, v, seat)));
                case MatchPhase.SetupRoad:
                    return MatchCommand.AtEdge(MatchCommandType.PlaceSetupRoad, seat,
                        Best(match.ValidSetupRoads(), e => RoadScore(match, e, seat)));
                case MatchPhase.Roll:
                    return ChooseGuess(match, seat) ?? ChooseKnight(match, seat, preRoll: true)
                        ?? MatchCommand.Simple(MatchCommandType.RollDice, seat);
                case MatchPhase.Vote:
                    return ChooseVote(match, seat);
                case MatchPhase.Auction:
                    return ChooseBid(match, seat);
                case MatchPhase.StealPick:
                    return MatchCommand.StolenPick(seat, MostHeldSteal(state.Seats[seat].Hand));
                case MatchPhase.Discard:
                    return MatchCommand.DiscardCards(seat,
                        MatchController.SuggestDiscard(state.Seats[seat].Hand, state.PendingDiscards[seat]));
                case MatchPhase.RoadBuilding:
                    if (match.SeafarersOn)
                        return ChooseFreePiece(match, seat); // v145: roads or ships, mixed
                    return MatchCommand.AtEdge(MatchCommandType.BuildRoad, seat,
                        Best(match.ValidRoads(seat), e => RoadScore(match, e, seat)));
                case MatchPhase.MoveRobber:
                    return ChooseRobber(match, seat);
                case MatchPhase.Main:
                {
                    var action = ChooseMainAction(match, seat);
                    if (action != null)
                        return action;
                    if (state.OldBootSeat == seat)
                    {
                        var to = state.Seats.Where(o => match.CanOfferOldBoot(seat, o.Index))
                            .OrderByDescending(o => o.PublicVictoryPoints).ThenBy(o => o.Index).FirstOrDefault();
                        if (to != null && state.BootPassOpen)
                            return MatchCommand.PassBoot(seat, to.Index);
                    }
                    return MatchCommand.Simple(MatchCommandType.EndTurn, seat);
                }
                case MatchPhase.CivPick:
                {
                    var civ = state.Seats[seat].CivOffer.FirstOrDefault(c =>
                        CatanRoguelike.Core.Civilizations.CivilizationLibrary.IsAvailable(c, state.Config.Fishermen));
                    return MatchCommand.PickCiv(seat, civ);
                }
                case MatchPhase.QuestPick:
                {
                    // v159: pick secret quest (traits are chosen at round 3).
                    var me = state.Seats[seat];
                    var quest = me.QuestOffer.OrderByDescending(q => QuestOutlook(match, seat, q)).ThenBy(q => (int)q).First();
                    return MatchCommand.PickQuest(seat, quest);
                }
                case MatchPhase.TraitPick:
                {
                    var me = state.Seats[seat];
                    return MatchCommand.PickTrait(seat, me.TraitOffer[0]);
                }
                case MatchPhase.BlackMarket:
                    return ChooseBlackMarket(match, seat);
                case MatchPhase.EventChoice:
                case MatchPhase.SabotageChoice:
                case MatchPhase.CardChoice:
                    return ChooseResource(match, seat);
                default:
                    return null;
            }
        }

        private static MatchCommand ChooseResource(MatchController match, int seat)
        {
            var state = match.State;
            if (state.Phase == MatchPhase.SabotageChoice && state.ChoiceKind == MatchSabotageKind.Toll)
            {
                var hand = state.Seats[seat].Hand;
                var pay = hand.Wood >= hand.Brick ? ResourceType.Wood : ResourceType.Brick;
                if (hand[pay] <= 0)
                    pay = hand.Wood > 0 ? ResourceType.Wood : ResourceType.Brick;
                return MatchCommand.PickResource(seat, pay);
            }

            if (state.Phase == MatchPhase.SabotageChoice && state.ChoiceKind == MatchSabotageKind.Spy)
            {
                var hand = state.Seats[state.SpyTarget].Hand;
                var take = MatchController.AllResources.OrderByDescending(r => hand[r]).ThenBy(r => (int)r).First();
                return MatchCommand.PickResource(seat, take);
            }

            if (state.Phase == MatchPhase.EventChoice && state.EventChoiceKind == MatchController.ChoiceDemolish)
            {
                var owner = MatchSeats.ToPlayerId(seat);
                var buildings = state.Board.VertexBuildings.Where(kv => kv.Value.owner == owner).Select(kv => kv.Key).ToList();
                bool settlement = match.CountSettlements(seat) > 0;
                var pick = buildings.First(v => state.Board.VertexBuildings[v].type == (settlement ? BuildingType.Settlement : BuildingType.City));
                return MatchCommand.PickVertex(seat, pick);
            }
            if (state.Phase == MatchPhase.EventChoice && state.EventChoiceKind == MatchController.ChoiceDev)
                return MatchCommand.PickDev(seat, MatchDevCard.Knight);

            if (state.Phase == MatchPhase.CardChoice && state.CardChoiceKind == MatchController.ChoiceScout)
            {
                var pick = MatchCommand.PickResource(seat, ResourceType.Wood);
                pick.Pick = 0;
                return pick;
            }

            var mine = state.Seats[seat].Hand;
            var want = MatchController.AllResources.OrderBy(r => mine[r]).ThenBy(r => (int)r).First(r => mine[r] > 0 || state.Phase != MatchPhase.CardChoice);
            return MatchCommand.PickResource(seat, want);
        }

        /// <summary>v164: Sun Kingdom gives up the resource it holds most of.</summary>
        private static ResourceType MostHeldSteal(ResourceBundle hand) =>
            MatchController.AllResources.OrderByDescending(r => hand[r]).ThenBy(r => (int)r).First(r => hand[r] > 0);

        /// <summary>v139: default pick for the offerer's get wildcards when confirming with <paramref name="partner"/>.</summary>
        public static ResourceBundle ChooseConfirmWildcards(MatchController match, int partner)
        {
            var trade = match.State.ActiveTrade;
            if (trade == null || trade.GetAny == 0)
                return ResourceBundle.Zero;
            var pool = MatchController.PartnerWildPool(match.State.Seats[partner].Hand, trade, trade.Responses[partner].AnyChoice);
            return TradeWildcards.PickForNeed(pool, trade.GetAny, match.State.Seats[trade.From].Hand);
        }

        private static MatchCommand ChooseMainAction(MatchController match, int seat)
        {
            var state = match.State;
            var hand = state.Seats[seat].Hand;
            if (state.ActiveTrade != null)
                return state.ActiveTrade.From == seat ? ResolveOwnOffer(match, seat) : null;

            var knight = ChooseKnight(match, seat, preRoll: false);
            if (knight != null)
                return knight;

            if (match.HasBrokenRoad(seat) && hand.CanAfford(match.RoadCostFor(seat)))
                return MatchCommand.Repair(seat);

            // v146 Fishermen: shed the old boot, chase the robber off our own hex.
            var fishMove = ChooseFishFirst(match, seat);
            if (fishMove != null)
                return fishMove;

            var spots = match.CountSettlements(seat) < BuildingPieceLimits.MaxSettlements
                ? match.ValidSettlements(seat).ToList()
                : new List<Vertex>();
            if (spots.Count > 0 && hand.CanAfford(match.SettlementCostFor(seat)))
                return MatchCommand.AtVertex(MatchCommandType.BuildSettlement, seat,
                    Best(spots, v => PlacementScore(match, v, seat)));

            var upgradable = match.CountCities(seat) < BuildingPieceLimits.MaxCities
                ? match.UpgradableSettlements(seat).ToList()
                : new List<Vertex>();
            if (upgradable.Count > 0 && match.CanUpgradeCityNow(seat) && hand.CanAfford(match.CityCostFor(seat)))
                return MatchCommand.AtVertex(MatchCommandType.BuildCity, seat,
                    Best(upgradable, v => VertexScore(state, v, seat)
                                          + QuestStepWorth * QuestBuildGain(match, seat, v, BuildingType.City)
                                          + ToughHideCityBonus(match, v, seat)
                                          + HarbourPilotCityBonus(match, v, seat)));

            // v145 Seafarers: sail the open ship closer to a spot (free, once a turn).
            var sail = spots.Count == 0 ? ChooseShipMove(match, seat) : null;
            if (sail != null)
                return sail;

            // Roads only when they lead somewhere: no free spot yet, or racing for longest road.
            bool wantsRoad = false;
            bool questRoads = WantsQuestRoads(match, seat);
            // v145: a ship toward a spot across the water when no road leads anywhere better.
            int shipScore = 0;
            var ship = spots.Count == 0 ? BestShip(match, seat, out shipScore) : null;
            int roadBest = 0;
            if ((spots.Count == 0 || questRoads) && match.CountRoads(seat) < BuildingPieceLimits.MaxRoads)
            {
                var land = match.ValidRoads(seat).ToList();
                if (land.Count > 0)
                    roadBest = RoadScore(match, Best(land, e => RoadScore(match, e, seat)), seat);
            }

            if (ship.HasValue && shipScore > roadBest)
            {
                if (match.CanPlayDevCard(seat, MatchDevCard.RoadBuilding))
                    return MatchCommand.Simple(MatchCommandType.PlayRoadBuilding, seat);
                if (hand.CanAfford(match.ShipCostFor(seat)))
                    return MatchCommand.Ship(seat, ship.Value);
            }

            if ((spots.Count == 0 || questRoads) && match.CountRoads(seat) < BuildingPieceLimits.MaxRoads
                && !(ship.HasValue && shipScore > roadBest))
            {
                var roads = match.ValidRoads(seat).ToList();
                if (roads.Count > 0)
                {
                    var best = Best(roads, e => RoadScore(match, e, seat));
                    wantsRoad = RoadScore(match, best, seat) > 0;
                    if (wantsRoad && match.CanPlayDevCard(seat, MatchDevCard.RoadBuilding))
                        return MatchCommand.Simple(MatchCommandType.PlayRoadBuilding, seat);
                    if (wantsRoad && hand.CanAfford(match.RoadCostFor(seat)))
                        return MatchCommand.AtEdge(MatchCommandType.BuildRoad, seat, best);
                    if (wantsRoad && match.CanSpendFish(seat, MatchController.FishSpendRoad))
                        return MatchCommand.SpendFish(seat, MatchController.FishSpendRoad);
                }
            }

            // v135 development cards: Monopoly when the table holds 3+ of something we lack,
            // Year of Plenty toward the current build, buy cards with spare grain/wool/ore.
            if (match.CanPlayDevCard(seat, MatchDevCard.Monopoly))
            {
                var target = MatchController.AllResources
                    .OrderByDescending(r => state.Seats.Where(o => o.Index != seat).Sum(o => o.Hand[r]))
                    .ThenBy(r => (int)r).First();
                if (state.Seats.Where(o => o.Index != seat).Sum(o => o.Hand[target]) >= 3)
                    return MatchCommand.Card(MatchCommandType.PlayMonopoly, seat, target, target);
            }

            if (match.CanPlayDevCard(seat, MatchDevCard.Festival))
                return MatchCommand.Simple(MatchCommandType.PlayFestival, seat);
            if (match.CanPlayDevCard(seat, MatchDevCard.Courier) && state.DevDeck.Count > 0)
                return MatchCommand.Simple(MatchCommandType.PlayCourier, seat);
            if (match.CanPlayDevCard(seat, MatchDevCard.HarbourDeed))
                return MatchCommand.Simple(MatchCommandType.PlayHarbourDeed, seat);
            if (match.CanPlayDevCard(seat, MatchDevCard.Tithe)
                && state.Seats.Any(o => o.Index != seat && o.Hand.Total >= 5))
                return MatchCommand.Simple(MatchCommandType.PlayTithe, seat);
            if (match.CanPlayDevCard(seat, MatchDevCard.Scout) && state.DevDeck.Count > 0)
                return MatchCommand.Simple(MatchCommandType.PlayScout, seat);
            if (match.CanPlayDevCard(seat, MatchDevCard.Watchtower))
                return MatchCommand.Simple(MatchCommandType.PlayWatchtower, seat);
            if (match.CanPlayDevCard(seat, MatchDevCard.Mason) && hand.Total >= 4
                && match.CountCities(seat) < BuildingPieceLimits.MaxCities && match.CanUpgradeCityNow(seat))
            {
                var city = match.UpgradableSettlements(seat).FirstOrDefault();
                if (match.UpgradableSettlements(seat).Any())
                {
                    var pay = MatchController.SuggestDiscard(hand, 4);
                    var cmd = MatchCommand.AtVertex(MatchCommandType.PlayMason, seat, city);
                    cmd.Offer = pay;
                    return cmd;
                }
            }

            if (match.CanPlayJoker(seat))
            {
                var face = state.Seats[seat].JokerForms[0];
                if (face == MatchDevCard.Knight)
                    return MatchCommand.Simple(MatchCommandType.PlayJoker, seat);
                if (face == MatchDevCard.Festival || face == MatchDevCard.Courier || face == MatchDevCard.HarbourDeed
                    || face == MatchDevCard.Watchtower || face == MatchDevCard.Scout || face == MatchDevCard.Tithe
                    || face == MatchDevCard.RoadBuilding)
                    return MatchCommand.Simple(MatchCommandType.PlayJoker, seat);
                if (face == MatchDevCard.YearOfPlenty || face == MatchDevCard.Monopoly)
                {
                    var res = MatchController.AllResources.OrderBy(r => hand[r]).First();
                    return MatchCommand.Card(MatchCommandType.PlayJoker, seat, res, res);
                }
            }

            if (match.CanPlayDevCard(seat, MatchDevCard.YearOfPlenty))
            {
                var cost = spots.Count > 0 ? match.SettlementCostFor(seat)
                    : upgradable.Count > 0 ? match.CityCostFor(seat) : match.DevCardCostFor(seat);
                var needs = new List<ResourceType>();
                var h = hand;
                foreach (var r in MatchController.AllResources)
                    for (int i = h[r]; i < cost[r] && needs.Count < 2; i++)
                        needs.Add(r);
                if (needs.Count > 0)
                    return MatchCommand.Card(MatchCommandType.PlayYearOfPlenty, seat, needs[0],
                        needs.Count > 1 ? needs[1] : needs[0]);
            }

            // v142: buy a development card when the cards are worth more as a card than toward the next builds
            // (or the hand is at risk on a 7) — players buy knights to chase the army and guard against the robber.
            if (match.CanBuyDevCard(seat))
            {
                var after = hand;
                after.Pay(match.DevCardCostFor(seat));
                var me = match.State.Seats[seat];
                bool knightQuest = !me.QuestDone && (me.Quest == MatchQuestId.Knighthood || me.Quest == MatchQuestId.GrandArmy);
                double worth = DevCardWorth + (knightQuest ? 1.5 : 0.0);
                if (hand.Total > match.DiscardLimitFor(seat)
                    || HandValue(match, seat, after) + worth >= HandValue(match, seat, hand))
                    return MatchCommand.Simple(MatchCommandType.BuyDevCard, seat);
            }

            // v141 shenanigans (party rules): rerolls, bounties, sabotage.
            var mischief = ChooseShenanigan(match, seat);
            if (mischief != null)
                return mischief;

            // v142: ask the table first (1-for-1 beats the bank), at most twice a turn.
            var proposal = ChooseProposal(match, seat);
            if (proposal != null)
                return proposal;

            // Bank trade 4:1 toward the current goal (capped per turn so a flipping goal can never loop).
            ResourceBundle goal;
            if (spots.Count > 0)
                goal = match.SettlementCostFor(seat);
            else if (upgradable.Count > 0
                     && (Deficit(hand, match.CityCostFor(seat)) <= Deficit(hand, match.RoadCostFor(seat)) + 1
                         || match.CountRoads(seat) >= BuildingPieceLimits.MaxRoads))
                goal = match.CityCostFor(seat);
            else if (ship.HasValue && shipScore > roadBest)
                goal = match.ShipCostFor(seat); // v145
            else
                goal = match.RoadCostFor(seat);
            // v143 Fishermen: fish buy the missing card (bounded by the fish held, so this can't loop).
            if (match.CanFishForCard(seat))
            {
                foreach (var need in MatchController.AllResources)
                {
                    if (hand[need] < goal[need])
                        return MatchCommand.Fish(seat, need);
                }
            }

            var fishLate = ChooseFishLate(match, seat);
            if (fishLate != null)
                return fishLate;

            if (match.State.BankClosed || TradesThisTurn(match, seat) >= MaxBankTradesPerTurn)
                return null;
            foreach (var need in MatchController.AllResources)
            {
                if (hand[need] >= goal[need])
                    continue;
                var available = MatchController.AllResources
                    .Where(r => r != need && hand[r] - goal[r] >= match.BankRatio(seat, r));
                var ranked = IsMerchantFirstTrade(match, seat)
                    ? available.OrderByDescending(r => match.BankRatioAfter(seat, r, 1) - match.BankRatio(seat, r))
                        .ThenByDescending(r => hand[r] - goal[r])
                    : available.OrderByDescending(r => hand[r] - goal[r]);
                var give = ranked.ThenBy(r => (int)r)
                    .Cast<ResourceType?>().FirstOrDefault();
                if (!give.HasValue)
                    continue;
                var batch = PlanBankBatch(match, seat, hand, goal);
                if (batch != null)
                    return batch;
                return MatchCommand.Trade(seat, give.Value, need);
            }

            return null;
        }

        /// <summary>v146 Fishermen: pass the old boot to the leader; 2 fish to lift the robber off our own hex.</summary>
        private static MatchCommand ChooseFishFirst(MatchController match, int seat)
        {
            var state = match.State;
            if (!state.Config.Fishermen)
                return null;
            if (state.OldBootSeat == seat && state.BootPassOpen)
            {
                var to = state.Seats.Where(o => match.CanPassOldBoot(seat, o.Index))
                    .OrderByDescending(o => o.PublicVictoryPoints).ThenBy(o => o.Index).FirstOrDefault();
                if (to != null)
                    return MatchCommand.PassBoot(seat, to.Index);
            }

            if (state.Board.RobberTile is HexCoord robber && TouchesSeat(state, robber, seat)
                && !match.IsRobberImmune(seat)
                && match.CanSpendFish(seat, MatchController.FishSpendRobberOff))
                return MatchCommand.SpendFish(seat, MatchController.FishSpendRobberOff);
            return null;
        }

        /// <summary>v146 Fishermen: 7 fish for a development card; exactly 3 fish rob a card-rich leader.</summary>
        private static MatchCommand ChooseFishLate(MatchController match, int seat)
        {
            var state = match.State;
            if (!state.Config.Fishermen)
                return null;
            if (match.CanSpendFish(seat, MatchController.FishSpendDevCard))
                return MatchCommand.SpendFish(seat, MatchController.FishSpendDevCard);
            if (state.Seats[seat].Fish == MatchController.FishSpendSteal && match.CanSpendFish(seat, MatchController.FishSpendSteal))
            {
                var victim = state.Seats.Where(o => o.Index != seat && o.CardCount >= 5 && !match.IsStealProtected(o.Index))
                    .OrderByDescending(o => o.PublicVictoryPoints).ThenByDescending(o => o.CardCount).ThenBy(o => o.Index)
                    .FirstOrDefault();
                if (victim != null)
                    return MatchCommand.SpendFish(seat, MatchController.FishSpendSteal, victim.Index);
            }

            return null;
        }

        /// <summary>
        /// v143: plan the same greedy one-for-one bank trades the AI would make in sequence, and if there are two or
        /// more, fold them into one <see cref="MatchCommandType.BankTradeBatch"/> (validated with the controller's
        /// own per-batch rates so first-trade perks count exactly like single trades).
        /// </summary>
        private static MatchCommand PlanBankBatch(MatchController match, int seat, ResourceBundle hand, ResourceBundle goal)
        {
            var give = new ResourceBundle();
            var get = new ResourceBundle();
            var sim = hand;
            int room = MaxBankTradesPerTurn - TradesThisTurn(match, seat);
            bool merchant = IsMerchantFirstTrade(match, seat);
            for (int guard = 0; guard < room; guard++)
            {
                var need = MatchController.AllResources.Where(r => sim[r] < goal[r] && give[r] == 0)
                    .Cast<ResourceType?>().FirstOrDefault();
                if (!need.HasValue)
                    break;
                int planned = merchant ? get.Total : 0;
                var candidates = MatchController.AllResources
                    .Where(r => r != need.Value && get[r] == 0 && sim[r] - goal[r] >= match.BankRatioAfter(seat, r, planned));
                var ordered = merchant && planned == 0
                    // Use the Merchant Republic's 3:1 on a resource that would otherwise cost 4.
                    ? candidates.OrderByDescending(r => match.BankRatioAfter(seat, r, 1) - match.BankRatio(seat, r))
                        .ThenByDescending(r => sim[r] - goal[r])
                    : candidates.OrderByDescending(r => sim[r] - goal[r]);
                var from = ordered.ThenBy(r => (int)r)
                    .Cast<ResourceType?>().FirstOrDefault();
                if (!from.HasValue)
                    break;
                int rate = match.BankRatioAfter(seat, from.Value, planned);
                sim.Add(from.Value, -rate);
                sim.Add(need.Value, 1);
                give.Add(from.Value, rate);
                get.Add(need.Value, 1);
            }

            if (get.Total < 2 || match.BankBatchCards(seat, give) != get.Total || !hand.CanAfford(give))
                return null;
            return MatchCommand.BankBatch(seat, give, get);
        }

        private static bool IsMerchantFirstTrade(MatchController match, int seat) =>
            match.State.Seats[seat].Civilization == CatanRoguelike.Core.Civilizations.CivilizationId.MerchantRepublic
            && match.State.Seats[seat].BankTradesThisTurn == 0;

        public const int MaxBankTradesPerTurn = 3;

        /// <summary>v142: how much a face-down development card is worth in <see cref="HandValue"/> terms.</summary>
        public const double DevCardWorth = 2.0;

        private static int TradesThisTurn(MatchController match, int seat) =>
            ThisTurn(match).Count(c => c.Seat == seat && (c.Type == MatchCommandType.BankTrade || c.Type == MatchCommandType.BankTradeBatch));

        private static int Deficit(ResourceBundle hand, ResourceBundle cost) =>
            MatchController.AllResources.Sum(r => System.Math.Max(0, cost[r] - hand[r]));

        /// <summary>
        /// v142 robber: the leader's (and other high scorers') best-producing hexes, never a hex with our own pieces
        /// unless there is no other choice; bounties make a target juicier. Steals from the bounty target, else the leader.
        /// </summary>
        public static MatchCommand ChooseRobber(MatchController match, int seat)
        {
            var state = match.State;
            int leader = Leader(state, seat);
            HexCoord bestHex = default;
            int bestScore = int.MinValue;
            foreach (var tile in state.Board.Tiles.Values.OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R))
            {
                if (state.Board.RobberTile == tile.Coord || state.Board.SeaFishGrounds.ContainsKey(tile.Coord))
                    continue;
                if (match.WatchtowerBlocks(tile.Coord))
                    continue;
                if (state.RobberOffReds && tile.NumberToken is 6 or 8)
                    continue;
                if (tile.IsDesert && state.ActiveDecree == MatchDecreeId.NoDesertRobber)
                    continue;
                if (state.Config.FriendlyRobber && match.FriendlyRobberBlocks(tile.Coord))
                    continue;
                int pips = tile.IsDesert ? 0 : NumberTokenLibrary.GetPipWeight(tile.NumberToken ?? 0);
                int score = 0;
                for (int c = 0; c < 6; c++)
                {
                    var v = VertexGraph.Canonicalize(new Vertex(tile.Coord, c));
                    if (!state.Board.VertexBuildings.TryGetValue(v, out var b))
                        continue;
                    int owner = MatchSeats.ToSeat(b.owner);
                    int weight = (b.type == BuildingType.City ? 2 : 1) * (pips + 1);
                    if (owner == seat)
                    {
                        score -= 1000;
                        continue;
                    }

                    var o = state.Seats[owner];
                    // Tough Hide and Sun Kingdom cities still yield 1 when robbed; Sun Kingdom + Tough Hide ignore the robber.
                    if (b.type == BuildingType.City && ((match.PartyRules && o.Trait == MatchTraitId.ToughHide)
                        || o.Civilization == CatanRoguelike.Core.Civilizations.CivilizationId.SunKingdom))
                        weight = pips + 1;
                    if (match.IsRobberImmune(owner))
                        weight = 0;
                    score += weight * (1 + o.PublicVictoryPoints) + (owner == leader ? 3 * weight : 0);
                    bool stealable = o.CardCount > 0 && !match.IsStealProtected(owner);
                    if (stealable)
                        score += 2;
                    // v141: a bounty on a robbable owner is worth chasing.
                    if (stealable)
                        score += 6 * match.BountiesOn(owner).Where(x => x.Poster != seat).Sum(x => x.Reward.Total);
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestHex = tile.Coord;
                }
            }

            int victim = match.RobberVictims(seat, bestHex)
                .OrderByDescending(s => match.BountiesOn(s).Any(b => b.Poster != seat))
                .ThenByDescending(s => s == leader)
                .ThenByDescending(s => state.Seats[s].PublicVictoryPoints)
                .ThenByDescending(s => state.Seats[s].CardCount)
                .ThenBy(s => s)
                .DefaultIfEmpty(-1).First();
            return ChoosePirate(match, seat, null, bestScore) ?? MatchCommand.Robber(seat, bestHex, victim);
        }

        /// <summary>
        /// v142 settlement spot: production (<see cref="VertexScore"/>) plus resources we don't produce yet and a
        /// harbour that suits what we produce.
        /// </summary>
        public static int PlacementScore(MatchController match, Vertex v, int seat)
        {
            var state = match.State;
            int score = VertexScore(state, v, seat) + QuestStepWorth * QuestBuildGain(match, seat, v, BuildingType.Settlement);
            var owner = MatchSeats.ToPlayerId(seat);
            var produced = new Dictionary<ResourceType, int>();
            foreach (var kv in state.Board.VertexBuildings)
            {
                if (kv.Value.owner != owner)
                    continue;
                foreach (var hex in VertexGraph.GetHexesForVertex(kv.Key))
                    if (state.Board.TryGetTile(hex, out var t) && !t.IsDesert)
                        produced[t.Resource] = (produced.TryGetValue(t.Resource, out int had) ? had : 0)
                                               + NumberTokenLibrary.GetPipWeight(t.NumberToken ?? 0);
            }

            var fresh = new HashSet<ResourceType>();
            foreach (var hex in VertexGraph.GetHexesForVertex(v))
                if (state.Board.TryGetTile(hex, out var t) && !t.IsDesert && !produced.ContainsKey(t.Resource)
                    && (t.NumberToken ?? 0) > 0)
                    fresh.Add(t.Resource);
            score += 3 * fresh.Count;

            var cv = VertexGraph.Canonicalize(v);
            foreach (var port in state.Ports)
            {
                if (!PortAccess.Serves(state.Board, port, cv))
                    continue;
                if (port.IsGeneric)
                    score += 3;
                else if (port.SpecificResource.HasValue)
                    score += 1 + System.Math.Min(6, produced.TryGetValue(port.SpecificResource.Value, out int made) ? made : 0);
                // v156 Harbour Pilot: a new harbour pays on 6 of 36 rolls.
                if (match.PartyRules && state.Seats[seat].Trait == MatchTraitId.HarbourPilot
                    && !PortAccess.PlayerControlsPort(state.Board, owner, port))
                    score += 6;
            }

            // v161 AI fix: score coastal fish grounds and the lake when Fishermen is enabled
            // (previously scored 0 for every leader, leaving Sea Folk blind to fish tiles).
            if (state.Config.Fishermen)
            {
                int fishMult = match.PartyRules && state.Seats[seat].Civilization == CatanRoguelike.Core.Civilizations.CivilizationId.SeaFolk ? 3 : 1;
                if (match.LakeCorners().Contains(cv))
                    score += 5 * fishMult;
                foreach (var kv in state.Board.SeaFishGrounds)
                {
                    if (kv.Value.IsFishTile && MatchController.FishingCorners(state.Board, kv.Key).Contains(cv))
                        score += NumberTokenLibrary.GetPipWeight(kv.Value.NumberToken ?? 0) * fishMult;
                }
            }

            return score;
        }

        /// <summary>v159 quest pick: all quests are 1 VP; weigh progress + plausibility with deterministic variety so AI explores all quests.</summary>
        public static double QuestOutlook(MatchController match, int seat, MatchQuestId id)
        {
            var q = MatchPartyLibrary.Quest(id);
            if (q == null)
                return -1;
            double progress = q.Target > 0 ? (double)q.CurrentProgress(match, seat) / q.Target : 0;
            double baseRate = 0.42;
            uint h = unchecked((uint)(match.State.Config.Seed * 374761393 + seat * 668265263 + (int)id * 2246822519u));
            h ^= h >> 13;
            h *= 1274126177u;
            h ^= h >> 16;
            double variety = (h % 1000) / 1000.0 * 0.28;
            double chance = baseRate + 0.55 * progress + variety;
            if (!q.Plausible(match, seat))
                chance *= 0.3;
            return q.Points * System.Math.Min(1.2, chance);
        }

        /// <summary>v159 Harbour Pilot: upgrading a harbour settlement to a city doubles its payout.</summary>
        private static int HarbourPilotCityBonus(MatchController match, Vertex v, int seat)
        {
            if (!match.PartyRules || match.State.Seats[seat].Trait != MatchTraitId.HarbourPilot)
                return 0;
            return match.IsPortVertex(v) ? 10 : 0;
        }

        /// <summary>v156: a Tough Hide city still produces on a robbed tile, so upgrading there is worth a little more.</summary>
        private static int ToughHideCityBonus(MatchController match, Vertex v, int seat)
        {
            if (!match.PartyRules || match.State.Seats[seat].Trait != MatchTraitId.ToughHide)
                return 0;
            int bonus = 0;
            foreach (var hex in VertexGraph.GetHexesForVertex(v))
                if (match.State.Board.TryGetTile(hex, out var tile) && tile.HasRobber && !tile.IsDesert)
                    bonus += 3 * NumberTokenLibrary.GetPipWeight(tile.NumberToken ?? 0);
            return bonus;
        }

        /// <summary>Production value of a vertex: pip weight sum + a bonus per distinct resource.</summary>
        public static int VertexScore(MatchState state, Vertex v, int seat)
        {
            int score = 0;
            var kinds = new HashSet<ResourceType>();
            foreach (var hex in VertexGraph.GetHexesForVertex(v))
            {
                if (!state.Board.TryGetTile(hex, out var tile) || tile.IsDesert)
                    continue;
                score += 3 * NumberTokenLibrary.GetPipWeight(tile.NumberToken ?? 0);
                kinds.Add(tile.Resource);
            }

            return score + 2 * kinds.Count;
        }

        private static int RoadScore(MatchController match, Edge e, int seat)
        {
            var state = match.State;
            var owner = MatchSeats.ToPlayerId(seat);
            int best = WantsQuestRoads(match, seat) ? QuestRoadScore(match, e, seat) : 0;
            foreach (var end in new[] { e.A, e.B })
            {
                if (match.Placement.CanPlaceSettlement(state.Board, end, owner, true))
                    best = System.Math.Max(best, 2 * VertexScore(state, end, seat));
                foreach (var next in VertexGraph.GetAdjacentVertices(end))
                {
                    var n = VertexGraph.Canonicalize(next);
                    if (match.Placement.CanPlaceSettlement(state.Board, n, owner, true))
                        best = System.Math.Max(best, VertexScore(state, n, seat));
                }
            }

            return best;
        }

        private static T Best<T>(IEnumerable<T> options, System.Func<T, int> score)
        {
            // Deterministic: highest score, ties broken by the stable string order of the option.
            return options
                .Select(o => (o, s: score(o), k: o.ToString()))
                .OrderByDescending(x => x.s)
                .ThenBy(x => x.k, System.StringComparer.Ordinal)
                .First().o;
        }

        /// <summary>v144: score per quest-progress step (times the quest's points) a build would add.</summary>
        public const int QuestStepWorth = 6;

        /// <summary>v144 quest pursuit: progress steps × points a settlement/city at <paramref name="v"/> would add.</summary>
        public static int QuestBuildGain(MatchController match, int seat, Vertex v, BuildingType type)
        {
            var me = match.State.Seats[seat];
            if (!match.PartyRules || me.QuestDone || !IsBoardQuest(me.Quest))
                return 0;
            var q = MatchPartyLibrary.Quest(me.Quest);
            if (q == null)
                return 0;
            var board = match.State.Board;
            var cv = VertexGraph.Canonicalize(v);
            bool had = board.VertexBuildings.TryGetValue(cv, out var old);
            int before = q.CurrentProgress(match, seat);
            board.VertexBuildings[cv] = (type, me.Owner);
            int after = q.CurrentProgress(match, seat);
            if (had)
                board.VertexBuildings[cv] = old;
            else
                board.VertexBuildings.Remove(cv);
            return System.Math.Max(0, after - before) * q.Points;
        }

        /// <summary>Quests whose progress depends on where buildings stand (the others don't need a board probe).</summary>
        private static bool IsBoardQuest(MatchQuestId id) =>
            id is MatchQuestId.Diverse or MatchQuestId.Breadbasket or MatchQuestId.OreBaron or MatchQuestId.OreEmpire
                or MatchQuestId.Harbourmaster or MatchQuestId.TwinHarbours or MatchQuestId.Expansion
                or MatchQuestId.Metropolis;

        /// <summary>v159: build extra roads when pursuing a road-based quest (Five Harvests no longer requires roads).</summary>
        public static bool WantsQuestRoads(MatchController match, int seat)
        {
            var me = match.State.Seats[seat];
            if (!match.PartyRules || me.QuestDone)
                return false;
            return me.Quest switch
            {
                MatchQuestId.RoadBuilder => MatchPartyLibrary.LongestRoad(match, seat) < 5,
                MatchQuestId.Highway => match.CountRoads(seat) + match.CountShips(seat) < 8,
                MatchQuestId.TwinHarbours => false,
                _ => false
            };
        }

        /// <summary>
        /// v159: score bonus for a road that advances a road-based quest (Road Builder, Highway, Harbour Road, Sprawl).
        /// </summary>
        private static int QuestRoadScore(MatchController match, Edge e, int seat)
        {
            var me = match.State.Seats[seat];
            var board = match.State.Board;
            var owner = MatchSeats.ToPlayerId(seat);
            var key = MatchController.NormalizeEdge(e);
            if (board.Roads.ContainsKey(key))
                return 0;
            if (me.Quest == MatchQuestId.Highway)
                return 20;
            int before = MatchPartyLibrary.LongestRoad(match, seat);
            board.Roads[key] = owner;
            int after = MatchPartyLibrary.LongestRoad(match, seat);
            var group = OwnGroup(board, owner, key.A);
            board.Roads.Remove(key);
            if (after > before)
                return 30;

            // Breadth-first distance from the new road's group to any own piece outside it.
            var targets = new HashSet<Vertex>();
            foreach (var kv in board.VertexBuildings)
                if (kv.Value.owner == owner && !group.Contains(VertexGraph.Canonicalize(kv.Key)))
                    targets.Add(VertexGraph.Canonicalize(kv.Key));
            if (targets.Count == 0)
                return 0;
            var dist = new Dictionary<Vertex, int>();
            var queue = new Queue<Vertex>();
            foreach (var t in targets)
            {
                dist[t] = 0;
                queue.Enqueue(t);
            }

            int best = int.MaxValue;
            while (queue.Count > 0)
            {
                var v = queue.Dequeue();
                if (dist[v] >= 6)
                    break;
                if (v.Equals(VertexGraph.Canonicalize(key.A)) || v.Equals(VertexGraph.Canonicalize(key.B)))
                    best = System.Math.Min(best, dist[v]);
                foreach (var n0 in VertexGraph.GetAdjacentVertices(v))
                {
                    var n = VertexGraph.Canonicalize(n0);
                    if (dist.ContainsKey(n))
                        continue;
                    var edge = MatchController.NormalizeEdge(new Edge(v, n));
                    if (board.Roads.TryGetValue(edge, out var o) && o != owner)
                        continue;
                    if (board.VertexBuildings.TryGetValue(n, out var b) && b.owner != owner)
                        continue;
                    if (!VertexGraph.GetHexesForVertex(n).Any(h => board.TryGetTile(h, out _)))
                        continue;
                    dist[n] = dist[v] + 1;
                    queue.Enqueue(n);
                }
            }

            return best == int.MaxValue ? 0 : System.Math.Max(0, 30 - 5 * best);
        }

        /// <summary>Vertices reachable from <paramref name="start"/> over the owner's roads (rival buildings cut).</summary>
        private static HashSet<Vertex> OwnGroup(BoardState board, PlayerId owner, Vertex start)
        {
            var seen = new HashSet<Vertex> { VertexGraph.Canonicalize(start) };
            var stack = new Stack<Vertex>(seen);
            while (stack.Count > 0)
            {
                var v = stack.Pop();
                if (board.VertexBuildings.TryGetValue(v, out var b) && b.owner != owner)
                    continue;
                foreach (var n0 in VertexGraph.GetAdjacentVertices(v))
                {
                    var n = VertexGraph.Canonicalize(n0);
                    if (seen.Contains(n))
                        continue;
                    if (board.Roads.TryGetValue(MatchController.NormalizeEdge(new Edge(v, n)), out var o) && o == owner)
                    {
                        seen.Add(n);
                        stack.Push(n);
                    }
                }
            }

            return seen;
        }

        /// <summary>v144 Harbour Pilot: the resource furthest short of the AI's next build (least held if none is short).</summary>
        public static ResourceType HarbourPilotPick(MatchController match, int seat)
        {
            var hand = match.State.Seats[seat].Hand;
            var goal = PrimaryGoal(match, seat);
            ResourceType best = MatchController.LeastHeld(hand);
            int bestShort = 0;
            foreach (var r in MatchController.AllResources)
            {
                int shortBy = goal[r] - hand[r];
                if (shortBy > bestShort)
                {
                    bestShort = shortBy;
                    best = r;
                }
            }

            return best;
        }
    }

    /// <summary>Drives AI seats until a human must act (or the match ends).</summary>
    public static class MatchRunner
    {
        /// <summary>Apply AI commands while the acting seat is an AI. Returns the number of commands applied.</summary>
        public static int AdvanceAi(MatchController match, int maxCommands = 100000)
        {
            int applied = 0;
            while (!match.IsOver && applied < maxCommands)
            {
                var command = PendingAiResponse(match);
                if (command == null)
                {
                    // v142: an AI's offer waits until the humans at the table have answered.
                    if (!match.State.Acting.IsAi || MatchAi.AwaitingHumanAnswer(match))
                        break;
                    command = MatchAi.ChooseCommand(match);
                }

                var result = match.Apply(command);
                if (!result.Ok)
                    throw new System.InvalidOperationException($"AI proposed an invalid command {command}: {result.Error}");
                applied++;
            }

            return applied;
        }

        /// <summary>v135: an AI seat that still owes an answer to the open trade offer, answered by the policy.</summary>
        public static MatchCommand PendingAiResponse(MatchController match)
        {
            var trade = match.State.ActiveTrade;
            if (trade == null || match.State.HarbourPickSeat >= 0)
                return null;
            for (int i = 0; i < match.State.Seats.Count; i++)
                if (i != trade.From && match.State.Seats[i].IsAi && trade.Responses[i].Kind == TradeResponseKind.Pending)
                    return MatchAi.ChooseTradeResponse(match, i);
            return null;
        }

        public static bool HasAiWork(MatchController match)
        {
            if (match.IsOver)
                return false;
            int overflow = match.State.FishReplaceSeat;
            if (overflow >= 0)
                return match.State.Seats[overflow].IsAi;
            return (match.State.Acting.IsAi && !MatchAi.AwaitingHumanAnswer(match)) || PendingAiResponse(match) != null;
        }

        /// <summary>v142: any seat (AI or a scripted stand-in human) that still owes an answer, answered by the policy.</summary>
        public static MatchCommand PendingResponse(MatchController match)
        {
            var trade = match.State.ActiveTrade;
            if (trade == null)
                return null;
            for (int i = 0; i < match.State.Seats.Count; i++)
                if (i != trade.From && trade.Responses[i].Kind == TradeResponseKind.Pending)
                    return MatchAi.ChooseTradeResponse(match, i);
            return null;
        }

        /// <summary>
        /// Play the whole match, using <see cref="MatchAi"/> for every seat (humans included, as scripted stand-ins).
        /// Stops at a winner or after <paramref name="maxTurns"/> turns.
        /// </summary>
        public static void RunToEnd(MatchController match, int maxTurns = 2000)
        {
            int guard = 0;
            while (!match.IsOver && match.State.TurnNumber <= maxTurns && guard++ < 1000000)
            {
                var command = PendingResponse(match) ?? MatchAi.ChooseCommand(match);
                var result = match.Apply(command);
                if (!result.Ok)
                    throw new System.InvalidOperationException($"Policy proposed an invalid command {command}: {result.Error}");
            }
        }

        /// <summary>A human's turn timer ran out: resolve forced choices with the AI policy, then end the turn.</summary>
        public static void ResolveTimeout(MatchController match)
        {
            int seat = match.State.ActingSeat;
            // v144: an owed Harbour Pilot pick is auto-picked first.
            int pickGuard = 0;
            while (match.State.HarbourPickSeat == seat && pickGuard++ < 16)
                if (!match.Apply(MatchAi.ChooseCommand(match)).Ok)
                    break;
            if (MatchAi.AwaitingHumanAnswer(match))
            {
                // v142: the humans ran out of time to answer an AI's offer: their silence is a no.
                var trade = match.State.ActiveTrade;
                for (int i = 0; i < match.State.Seats.Count; i++)
                    if (i != trade.From && trade.Responses[i].Kind == TradeResponseKind.Pending)
                        match.Apply(MatchCommand.Respond(i, TradeResponseKind.Declined));
                return;
            }

            if (match.State.ActiveTrade != null)
                match.Apply(MatchCommand.Simple(MatchCommandType.CancelTrade, match.State.ActiveTrade.From));
            if (match.State.Phase == MatchPhase.Discard || match.State.IsBallot)
            {
                // Only the timed-out discarder is resolved; the next one gets their own clock.
                match.Apply(MatchAi.ChooseCommand(match));
                return;
            }

            int guard = 0;
            while (!match.IsOver && match.State.CurrentSeat == seat && match.State.ActingSeat == seat && guard++ < 64)
            {
                MatchCommand command = MatchAi.ChooseCommand(match);
                if (!match.Apply(command).Ok)
                    break;
            }

            pickGuard = 0;
            while (!match.IsOver && match.State.HarbourPickSeat == seat && pickGuard++ < 16)
                if (!match.Apply(MatchAi.ChooseCommand(match)).Ok)
                    break;
        }
    }
}
