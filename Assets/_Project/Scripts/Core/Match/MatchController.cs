using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Shop;
using CatanRoguelike.Core.Victory;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;
using Edge = CatanRoguelike.Core.Hex.HexMath.Edge;

using CatanRoguelike.Core.Trade;

namespace CatanRoguelike.Core.Match
{
    /// <summary>
    /// v134 Phase 1: authoritative rules for an N-player (2–5 seats) classic match on the roguelike board.
    /// Every state change goes through <see cref="Apply"/> with a serializable <see cref="MatchCommand"/>; accepted
    /// commands are appended to <see cref="CommandLog"/>. Same config + same log ⇒ same <see cref="MatchState.ComputeHash"/>.
    /// Humans and AIs act the same way: AI seats just get their commands from <see cref="MatchAi"/>.
    /// </summary>
    public sealed partial class MatchController
    {
        public static readonly ResourceBundle RoadCost = new() { Wood = 1, Brick = 1 };
        public static readonly ResourceBundle SettlementCost = new() { Wood = 1, Brick = 1, Wheat = 1, Sheep = 1 };
        public static readonly ResourceBundle CityCost = new() { Wheat = 2, Stone = 3 };
        public const int BankTradeRatio = 4;
        public const int DiscardLimit = 7;
        public const int LongestRoadMinimum = 5;
        public const int LongestRoadPoints = 2;
        public static readonly ResourceBundle DevCardCost = new() { Wheat = 1, Sheep = 1, Stone = 1 };
        public const int LargestArmyMinimum = 3;
        public const int LargestArmyPoints = 2;
        public const int HarbourMasterPoints = 2;

        public int LongestRoadNeed => State.LongestRoadEight ? 8 : LongestRoadMinimum;
        public int LargestArmyNeed => State.ArmyNeedsFour ? 4 : LargestArmyMinimum;
        public int HarbourMasterNeed => State.HarbourMasterNeed > 0 ? State.HarbourMasterNeed : 3;

        public bool HoldsLongestRoad(int seat) =>
            State.LongestRoadSeat == seat
            && RouteCalculator.LongestTradeRouteLength(State.Board, State.Seats[seat].Owner) >= LongestRoadNeed;

        public bool HoldsLargestArmy(int seat) =>
            State.LargestArmySeat == seat && State.Seats[seat].KnightsPlayed >= LargestArmyNeed;

        public bool HoldsHarbourMaster(int seat)
        {
            if (State.HarbourMasterSeat != seat)
                return false;
            int mine = HarbourVictoryPoints(seat);
            if (mine < HarbourMasterNeed)
                return false;
            return State.Seats.All(s => s.Index == seat || HarbourVictoryPoints(s.Index) <= mine);
        }
        public const int RoadBuildingRoads = 2;

        private readonly PlacementValidator _placement = new();
        private bool _playingJoker;
        private readonly List<MatchCommand> _log = new();

        public MatchState State { get; }
        /// <summary>v149: a client-side controller rebuilt from a redacted view. It must never be applied as authority.</summary>
        public bool IsDisplayOnly { get; }

        public IReadOnlyList<MatchCommand> CommandLog => _log;
        public PlacementValidator Placement => _placement;

        public event Action<MatchCommand> CommandApplied;

        public MatchController(MatchConfig config)
        {
            config.Validate();
            // v137: every match shuffles its terrain per seed, like dealing the tiles at a real table.
            var board = MapPresets.CreateBoard(config.MapSize, config.Seed, new MapGenerationOptions(fishermenOfCatan: config.Fishermen, shuffleTerrain: true, goldenDesert: config.GoldenDesert));
            State = new MatchState(config, board)
            {
                Rng = new MatchRng(config.Seed, 0x5EA7), PartyRng = new MatchRng(config.Seed, 0x9A27)
            };
            for (int i = 0; i < config.SeatCount; i++)
            {
                State.Seats.Add(new MatchSeatState
                {
                    Index = i,
                    Kind = config.Seats[i].Kind,
                    Name = string.IsNullOrEmpty(config.Seats[i].Name) ? $"Player {i + 1}" : config.Seats[i].Name,
                    Hand = ResourceBundle.Zero,
                    ExtraTimeCharges = TurnClock.StartingCharges
                });
            }

            if (config.Fishermen)
                SetUpFishermen();

            // v135: harbours (same discovery as the single-player board, so the 3D view and the rules agree).
            State.Ports.AddRange(PortAccess.DiscoverPorts(board));
            // Same development deck for every table: 30 Knights, 7 VP, and 3 of every other card.
            if (!config.Bans.DevBanned(MatchDevCard.Knight))
                AddCards(MatchDevCard.Knight, 30);
            if (!config.Bans.DevBanned(MatchDevCard.VictoryPoint))
                AddCards(MatchDevCard.VictoryPoint, 7);
            foreach (var card in OtherDevCards)
                if (!config.Bans.DevBanned(card))
                    AddCards(card, 3);
            for (int i = State.DevDeck.Count - 1; i > 0; i--)
            {
                int j = State.Rng.Next(i + 1);
                (State.DevDeck[i], State.DevDeck[j]) = (State.DevDeck[j], State.DevDeck[i]);
            }

            RollStartingOrder();
            // Snake setup follows the rolled order, then back again.
            for (int i = 0; i < State.TurnOrder.Count; i++) State.SetupOrder.Add(State.TurnOrder[i]);
            for (int i = State.TurnOrder.Count - 1; i >= 0; i--) State.SetupOrder.Add(State.TurnOrder[i]);
            State.Phase = MatchPhase.SetupSettlement;
            State.CurrentSeat = State.SetupOrder[0];
            if (config.PartyRules)
                BeginCivPick();
            else
                AppendLog($"{State.Current.Name} places a settlement.");
        }

        private void AddCards(MatchDevCard card, int count)
        {
            for (int i = 0; i < count; i++)
                State.DevDeck.Add(card);
        }

        /// <summary>Rebuild a match from its config and an ordered command log (replay / reconnect).</summary>
        /// <summary>v149: wrap an already-hydrated display state (clients only).</summary>
        public static MatchController ForDisplay(MatchState state)
        {
            if (state == null)
                throw new ArgumentNullException(nameof(state));
            return new MatchController(state);
        }

        private MatchController(MatchState state)
        {
            State = state;
            IsDisplayOnly = true;
        }

        public static MatchController Replay(MatchConfig config, IEnumerable<MatchCommand> log)
        {
            var controller = new MatchController(config);
            foreach (var command in log)
            {
                var result = controller.Apply(command);
                if (!result.Ok)
                    throw new InvalidOperationException($"Replay diverged at {command}: {result.Error}");
            }

            return controller;
        }

        public bool IsSetup => State.Phase == MatchPhase.SetupSettlement || State.Phase == MatchPhase.SetupRoad;
        /// <summary>v136: before the first roll (civ pick, placement, quest pick).</summary>
        public bool IsPregame => IsSetup || State.IsPicking;
        public bool PartyRules => State.Config.PartyRules;
        /// <summary>v143 setup screen: party event cards (one per round) on.</summary>
        public bool EventsOn => PartyRules && State.Config.EventCards;
        /// <summary>v143 setup screen: sabotage, bounties, saboteur guesses (and the Decree/Night Market/Chaos events).</summary>
        public bool ShenanigansOn => PartyRules && State.Config.Shenanigans;
        public bool IsOver => State.Phase == MatchPhase.GameOver;

        private static MatchCommandResult NoShenanigans() =>
            MatchCommandResult.Rejected("Shenanigans are switched off for this match.");

        public MatchCommandResult Apply(MatchCommand command)
        {
            if (IsDisplayOnly)
                return MatchCommandResult.Rejected("This client cannot apply commands; send them to the host.");
            if (command == null)
                return MatchCommandResult.Rejected("No command.");
            if (IsOver)
                return MatchCommandResult.Rejected("The match is over.");
            if (command.Seat < 0 || command.Seat >= State.Seats.Count)
                return MatchCommandResult.Rejected("Unknown seat.");
            if (State.FishReplaceSeat >= 0 && command.Type != MatchCommandType.ResolveFishOverflow
                && command.Type != MatchCommandType.UseExtraTime)
                return MatchCommandResult.Rejected($"{State.Seats[State.FishReplaceSeat].Name} decides whether to replace a fish token first.");
            if (State.HarbourPickSeat >= 0 && command.Type != MatchCommandType.ChooseHarbourPilotResource
                && command.Type != MatchCommandType.UseExtraTime)
                return MatchCommandResult.Rejected($"{State.Seats[State.HarbourPickSeat].Name} picks a Harbour Pilot resource first.");
            if (State.PendingStealVictim >= 0 && command.Type != MatchCommandType.ChooseStolenResource
                && command.Type != MatchCommandType.UseExtraTime)
                return MatchCommandResult.Rejected($"{State.Seats[State.PendingStealVictim].Name} chooses which card is stolen first.");
            if (command.Type == MatchCommandType.RespondTrade)
            {
                // Any other seat may answer the open offer.
                if (State.ActiveTrade == null)
                    return MatchCommandResult.Rejected("No open trade offer.");
                if (command.Seat == State.ActiveTrade.From)
                    return MatchCommandResult.Rejected("You can't answer your own offer.");
            }
            else if (command.Type == MatchCommandType.ResolveFishOverflow)
            {
                if (command.Seat != State.FishReplaceSeat)
                    return MatchCommandResult.Rejected("Only the player at 7 fish tokens may replace one.");
            }
            else if (command.Seat != State.ActingSeat)
                return MatchCommandResult.Rejected($"Not seat {command.Seat}'s turn (seat {State.ActingSeat} acts).");

            // Only stale offers or choices are repaired; normal matches leave the hash and random state untouched.
            if (command.Type == MatchCommandType.PickCivilization)
            {
                if (!CivilizationLibrary.IsAvailable((CivilizationId)command.Pick, State.Config.Fishermen))
                    return MatchCommandResult.Rejected("The Sea Folk are only available with Fishermen of Catan.");
            }
            if (State.Phase == MatchPhase.CivPick)
                EnforceCivilizationAvailability();

            var result = command.Type switch
            {
                MatchCommandType.PlaceSetupSettlement => SetupSettlement(command),
                MatchCommandType.PlaceSetupRoad => SetupRoad(command),
                MatchCommandType.RollDice => Roll(command),
                MatchCommandType.MoveRobber => MoveRobber(command),
                MatchCommandType.BuildRoad => BuildRoad(command),
                MatchCommandType.BuildSettlement => BuildSettlement(command),
                MatchCommandType.BuildCity => BuildCity(command),
                MatchCommandType.BankTrade => BankTrade(command),
                MatchCommandType.BankTradeBatch => BankTradeBatch(command),
                MatchCommandType.FishForCard => FishForCard(command),
                MatchCommandType.UseExtraTime => UseExtraTime(command),
                MatchCommandType.EndTurn => EndTurn(command),
                MatchCommandType.BuyDevCard => BuyDevCard(command),
                MatchCommandType.PlayKnight => PlayDevCard(command, MatchDevCard.Knight),
                MatchCommandType.PlayRoadBuilding => PlayDevCard(command, MatchDevCard.RoadBuilding),
                MatchCommandType.PlayYearOfPlenty => PlayDevCard(command, MatchDevCard.YearOfPlenty),
                MatchCommandType.PlayMonopoly => PlayDevCard(command, MatchDevCard.Monopoly),
                MatchCommandType.PlayScout => PlayDevCard(command, MatchDevCard.Scout),
                MatchCommandType.PlayHarbourDeed => PlayDevCard(command, MatchDevCard.HarbourDeed),
                MatchCommandType.PlayTithe => PlayDevCard(command, MatchDevCard.Tithe),
                MatchCommandType.PlayFestival => PlayDevCard(command, MatchDevCard.Festival),
                MatchCommandType.PlayWatchtower => PlayDevCard(command, MatchDevCard.Watchtower),
                MatchCommandType.PlayMason => PlayDevCard(command, MatchDevCard.Mason),
                MatchCommandType.PlayCourier => PlayDevCard(command, MatchDevCard.Courier),
                MatchCommandType.PlayJoker => PlayJoker(command),
                MatchCommandType.Discard => Discard(command),
                MatchCommandType.ProposeTrade => ProposeTrade(command),
                MatchCommandType.RespondTrade => RespondTrade(command),
                MatchCommandType.ConfirmTrade => ConfirmTrade(command),
                MatchCommandType.CancelTrade => CancelTrade(command),
                MatchCommandType.PickCivilization => PickCivilization(command),
                MatchCommandType.PickQuest => PickQuest(command),
                MatchCommandType.PickTrait => PickTrait(command),
                MatchCommandType.CastVote => CastVote(command),
                MatchCommandType.PlaceBid => PlaceBid(command),
                MatchCommandType.PostBounty => ShenanigansOn ? PostBounty(command) : NoShenanigans(),
                MatchCommandType.BuySabotage => ShenanigansOn ? BuySabotage(command) : NoShenanigans(),
                MatchCommandType.PlaySabotage => ShenanigansOn ? PlaySabotage(command) : NoShenanigans(),
                MatchCommandType.GuessSaboteur => ShenanigansOn ? GuessSaboteur(command) : NoShenanigans(),
                MatchCommandType.RerollToken => RerollToken(command),
                MatchCommandType.ChooseHarbourPilotResource => ChooseHarbourPilotResource(command),
                MatchCommandType.ChooseStolenResource => ChooseStolenResource(command),
                MatchCommandType.LeaveBlackMarket => LeaveBlackMarket(command),
                MatchCommandType.BuyMarketDevCard => BuyMarketDevCard(command),
                MatchCommandType.BuyMarketSabotage => BuyMarketSabotage(command),
                MatchCommandType.BuyMarketReroll => BuyMarketReroll(command),
                MatchCommandType.BuyMarketHandUpgrade => BuyMarketHandUpgrade(command),
                MatchCommandType.RepairRoad => RepairRoad(command),
                MatchCommandType.ResolveChoice => ResolveChoice(command),
                MatchCommandType.BuildShip => BuildShip(command),
                MatchCommandType.MoveShip => MoveShip(command),
                MatchCommandType.MovePirate => MovePirate(command),
                MatchCommandType.SpendFish => SpendFish(command),
                MatchCommandType.ResolveFishOverflow => ResolveFishOverflow(command),
                MatchCommandType.PassOldBoot => PassOldBoot(command),
                _ => MatchCommandResult.Rejected("Unknown command.")
            };

            if (result.Ok)
            {
                if (PartyRules)
                    AfterPartyCommand();
                _log.Add(command);
                CommandApplied?.Invoke(command);
            }

            return result;
        }

        // ---------- queries ----------

        public IEnumerable<Vertex> ValidSetupSettlements() =>
            _placement.GetValidSettlementSpots(State.Board, State.Current.Owner, true).Where(IsOnSetupLand);

        public IEnumerable<Edge> ValidSetupRoads()
        {
            if (!State.LastSetupSettlement.HasValue)
                return Enumerable.Empty<Edge>();
            var v = State.LastSetupSettlement.Value;
            return VertexGraph.GetAdjacentVertices(v)
                .Select(a => NormalizeEdge(new Edge(v, a)))
                .Where(e => _placement.CanPlaceRoad(State.Board, e, State.Current.Owner, true));
        }

        // Network-local queries: only vertices/edges touching the seat's own pieces can be valid, so scan those
        // instead of the whole board (same rules as PlacementValidator, much cheaper on 30-37 tile maps).
        public IEnumerable<Vertex> ValidSettlements(int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            var result = new List<Vertex>();
            foreach (var v in NetworkVertices(owner, roadsOnly: true))
                if (_placement.CanPlaceSettlement(State.Board, v, owner, false))
                    result.Add(v);
            return result;
        }

        public IEnumerable<Edge> ValidRoads(int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            var seen = new HashSet<Edge>();
            var result = new List<Edge>();
            foreach (var v in NetworkVertices(owner, roadsOnly: false))
            foreach (var adj in VertexGraph.GetAdjacentVertices(v))
            {
                var e = NormalizeEdge(new Edge(v, adj));
                if (seen.Add(e) && _placement.CanPlaceRoad(State.Board, e, owner, false))
                    result.Add(e);
            }

            return result;
        }

        private List<Vertex> NetworkVertices(PlayerId owner, bool roadsOnly)
        {
            var seen = new HashSet<Vertex>();
            var list = new List<Vertex>();
            foreach (var kv in State.Board.Roads)
            {
                if (kv.Value != owner || State.Board.DisabledRoads.Contains(kv.Key))
                    continue;
                foreach (var end in new[] { kv.Key.A, kv.Key.B })
                {
                    var c = VertexGraph.Canonicalize(end);
                    if (seen.Add(c))
                        list.Add(c);
                }
            }

            // v145 Seafarers: ship ends reach new coasts too.
            foreach (var kv in State.Board.Ships)
            {
                if (kv.Value != owner)
                    continue;
                foreach (var end in new[] { kv.Key.A, kv.Key.B })
                {
                    var c = VertexGraph.Canonicalize(end);
                    if (seen.Add(c))
                        list.Add(c);
                }
            }

            if (!roadsOnly)
                foreach (var kv in State.Board.VertexBuildings)
                    if (kv.Value.owner == owner && seen.Add(kv.Key))
                        list.Add(kv.Key);
            return list;
        }

        public IEnumerable<Vertex> UpgradableSettlements(int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            return State.Board.VertexBuildings
                .Where(kv => kv.Value.owner == owner && kv.Value.type == BuildingType.Settlement)
                .Select(kv => kv.Key);
        }

        /// <summary>v156: Head Start no longer protects against discards or stealing.</summary>
        public bool IsHeadStartProtected(int seat) => false;

        public IEnumerable<int> RobberVictims(int seat, HexCoord hex)
        {
            var victims = new SortedSet<int>();
            for (int c = 0; c < 6; c++)
            {
                var v = VertexGraph.Canonicalize(new Vertex(hex, c));
                if (State.Board.VertexBuildings.TryGetValue(v, out var b))
                {
                    int s = MatchSeats.ToSeat(b.owner);
                    if (s != seat && CanBeRobbed(s))
                        victims.Add(s);
                }
            }

            return victims;
        }

        /// <summary>v166: Sun Kingdom can be stolen from again.</summary>
        public bool IsStealProtected(int seat) => false;

        /// <summary>v160: Sun Kingdom + Tough Hide combo removed; no seat is immune to the robber.</summary>
        public bool IsRobberImmune(int seat) => false;

        /// <summary>Robber and pirate: a seat with cards that is not protected from stealing.</summary>
        private bool CanBeRobbed(int s) =>
            State.Seats[s].CardCount > 0 && !IsStealProtected(s);

        /// <summary>v135: bank rate for giving <paramref name="give"/>: 2 with that resource's harbour, 3 with a generic one, else 4.</summary>
        public int BankRatio(int seat, ResourceType give)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            var s = State.Seats[seat];
            int best = BankTradeRatio;
            // v163: Merchant Republic rounds 1-7 first trade 3:1; from round 8 (State.Round >= 7) first trade 2:1, further trades 3:1.
            // Shepherd Kingdom first Wool trade each turn 2:1, further Wool trades 3:1.
            if (s.Civilization == CivilizationId.MerchantRepublic)
            {
                if (State.Round >= 7)
                    best = Math.Min(best, s.BankTradesThisTurn == 0 ? 2 : 3);
                else if (s.BankTradesThisTurn == 0)
                    best = Math.Min(best, 3);
            }
            if (s.Civilization == CivilizationId.ShepherdKingdom && give == ResourceType.Sheep)
                best = Math.Min(best, s.WoolBankTradesThisTurn == 0 ? 2 : 3);
            if (s.Civilization == CivilizationId.ForestFolk && give == ResourceType.Wood
                && s.WoodBankTradesThisTurn == 0 && CountRoads(seat) >= 8)
                best = Math.Min(best, 2);
            if (State.ActiveEvent == EventId.MarketDay) best = Math.Min(best, 3);
            if (CalmTradeOpen(seat))
                best = Math.Min(best, State.CalmTradeRatio);
            if (State.HarbourDeedSeat == seat)
                best = Math.Min(best, 2);
            const int generic = 3;
            // v142 Harbour Tariff decree: the harbours are closed today.
            // Closed Harbour sabotage: that seat cannot use harbours for a full round.
            bool closed = State.ActiveDecree == MatchDecreeId.PortsThreeToOne
                          || (State.ClosedHarbourSeat == seat && State.TurnNumber < State.ClosedHarbourUntil);
            foreach (var port in State.Ports)
            {
                if (closed)
                    break;
                if (!PortAccess.PlayerControlsPort(State.Board, owner, port))
                    continue;
                if (port.SpecificResource == give)
                    best = Math.Min(best, State.HarboursOpenThree ? 3 : 2);
                if (port.IsGeneric)
                    best = Math.Min(best, generic);
            }

            return best;
        }

        private bool CalmTradeOpen(int seat) =>
            State.CalmTradeRatio > 0 && seat >= 0 && seat < State.CalmTradeUsed.Count && !State.CalmTradeUsed[seat];

        private void ConsumeCalmTrade(int seat)
        {
            if (CalmTradeOpen(seat))
                State.CalmTradeUsed[seat] = true;
        }

        /// <summary>Bank rate after <paramref name="planned"/> further bank trades this turn (AI planning; does not change state).</summary>
        public int BankRatioAfter(int seat, ResourceType give, int planned)
        {
            if (planned <= 0)
                return BankRatio(seat, give);
            var s = State.Seats[seat];
            int saved = s.BankTradesThisTurn;
            int savedWool = s.WoolBankTradesThisTurn;
            int savedWood = s.WoodBankTradesThisTurn;
            try
            {
                s.BankTradesThisTurn = saved + planned;
                if (give == ResourceType.Sheep)
                    s.WoolBankTradesThisTurn = savedWool + planned;
                if (give == ResourceType.Wood)
                    s.WoodBankTradesThisTurn = savedWood + planned;
                return BankRatio(seat, give);
            }
            finally
            {
                s.BankTradesThisTurn = saved;
                s.WoolBankTradesThisTurn = savedWool;
                s.WoodBankTradesThisTurn = savedWood;
            }
        }

        // v136: per-seat build costs (civilization + trait modifiers; the classic costs when party rules are off).
        public ResourceBundle RoadCostFor(int seat)
        {
            var c = MatchCivRules.RoadCost(State.Seats[seat].Civilization, State.Seats[seat].Trait, State.Seats[seat].LeaderProgress);
            if (IsNextRoadCrewPieceFree(seat))
                c = default;
            return c;
        }

        /// <summary>v159 Road Crew: every 3rd post-setup road or ship is free, with no limit. Setup roads don't count.</summary>
        public const int RoadCrewFreeEvery = 3;

        /// <summary>All post-setup roads and ships built by this seat (fish and other free pieces count; setup does not).</summary>
        public int RoadCrewPiecesBuilt(int seat) => State.Seats[seat].RoadCrewProgress;

        /// <summary>v159 Road Crew: true when the next road or ship this seat builds is free.</summary>
        public bool IsNextRoadCrewPieceFree(int seat) =>
            State.Seats[seat].Trait == MatchTraitId.RoadCrew
            && (RoadCrewPiecesBuilt(seat) + 1) % RoadCrewFreeEvery == 0;

        private void RecordRoadCrewPiece(int seat)
        {
            State.Seats[seat].RoadCrewProgress++;
        }
        public ResourceBundle SettlementCostFor(int seat)
        {
            var c = MatchCivRules.SettlementCost(State.Seats[seat].Civilization, State.Seats[seat].Trait, State.Seats[seat].LeaderProgress);
            if (State.CostlySettlements)
                c.Stone += 1;
            return c;
        }
        public ResourceBundle CityCostFor(int seat)
        {
            var s = State.Seats[seat];
            var c = MatchCivRules.CityCost(s.Civilization, s.Trait);
            if (s.Civilization == CivilizationId.HighlandClans && s.LeaderProgress < 2 && CountCities(seat) < 2)
                c.Stone = System.Math.Max(0, c.Stone - 1);
            if (State.CostlyCities)
                c.Add(State.CityExtraResource, 1);
            return c;
        }
        public ResourceBundle DevCardCostFor(int seat)
        {
            var c = MatchCivRules.DevCardCost(State.Seats[seat].Civilization, State.Seats[seat].Trait, State.Seats[seat].LeaderProgress);
            if (State.DevCostDelta != 0)
            {
                int next = c[State.DevCostResource] + State.DevCostDelta;
                c.Set(State.DevCostResource, System.Math.Max(0, next));
            }
            return c;
        }

        private enum LeaderBuild { Road, Settlement, City, DevCard }

        private void RecordLeaderBuild(MatchSeatState s, LeaderBuild kind)
        {
            var c = s.Civilization;
            if ((kind == LeaderBuild.Road && c == CivilizationId.ForestFolk)
                || (kind == LeaderBuild.Settlement && c == CivilizationId.SteppeNomads)
                || (kind == LeaderBuild.City && c == CivilizationId.HighlandClans)
                || (kind == LeaderBuild.DevCard && c == CivilizationId.Academy))
                s.LeaderProgress++;
        }

        /// <summary>v160: hand size above which a 7 forces a discard (Granary raises normal limit to 8).</summary>
        public int DiscardLimitFor(int seat) =>
            DiscardLimit + State.Seats[seat].HandUpgrades + State.Seats[seat].Trait switch
            {
                MatchTraitId.Granary => 1,
                _ => 0,
            };

        /// <summary>v136: cards owed on a 7 (0 = none).</summary>
        public int DiscardOwed(int seat)
        {
            var s = State.Seats[seat];
            if (s.CardCount <= DiscardLimitFor(seat) || IsHeadStartProtected(seat))
                return 0;
            return s.CardCount / 2;
        }

        /// <summary>Whether <paramref name="seat"/> may play <paramref name="card"/> now (owned since before this turn, one per turn).</summary>
        public bool CanPlayDevCard(int seat, MatchDevCard card)
        {
            if (card == MatchDevCard.VictoryPoint || card == MatchDevCard.Joker || seat != State.CurrentSeat)
                return false;
            if (State.Phase != MatchPhase.Main && State.Phase != MatchPhase.Roll)
                return false;
            var s = State.Seats[seat];
            return !s.PlayedDevCardThisTurn && s.DevCards.Contains(card) && State.ActiveTrade == null;
        }

        public bool CanBuyDevCard(int seat) =>
            seat == State.CurrentSeat && State.Phase == MatchPhase.Main && State.DevDeck.Count > 0
            && State.Seats[seat].Hand.CanAfford(DevCardCostFor(seat));

        public int CountRoads(int seat) => State.Board.CountRoads(MatchSeats.ToPlayerId(seat));
        public int CountSettlements(int seat) => State.Board.CountBuildings(MatchSeats.ToPlayerId(seat), BuildingType.Settlement);
        public int CountCities(int seat) => State.Board.CountBuildings(MatchSeats.ToPlayerId(seat), BuildingType.City);

        // ---------- setup ----------

        private MatchCommandResult SetupSettlement(MatchCommand c)
        {
            if (State.Phase != MatchPhase.SetupSettlement)
                return MatchCommandResult.Rejected("Not placing a setup settlement now.");
            var v = VertexGraph.Canonicalize(c.Vertex);
            if (!_placement.CanPlaceSettlement(State.Board, v, State.Current.Owner, true))
                return MatchCommandResult.Rejected("Invalid settlement spot.");
            if (!IsOnSetupLand(v))
                return MatchCommandResult.Rejected("Start on the home island.");

            State.Board.VertexBuildings[v] = (BuildingType.Settlement, State.Current.Owner);
            State.LastSetupSettlement = v;
            bool secondRound = State.SetupStep >= State.Seats.Count;
            if (secondRound)
            {
                var hand = State.Current.Hand;
                foreach (var hex in VertexGraph.GetHexesForVertex(v))
                {
                    if (State.Board.TryGetTile(hex, out var tile) && !tile.IsDesert)
                        hand.Add(tile.Resource, 1);
                }

                State.Current.Hand = hand;
            }

            State.Phase = MatchPhase.SetupRoad;
            RefreshVictoryPoints();
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult SetupRoad(MatchCommand c)
        {
            if (State.Phase != MatchPhase.SetupRoad)
                return MatchCommandResult.Rejected("Not placing a setup road now.");
            var e = NormalizeEdge(c.Edge);
            if (!ValidSetupRoads().Contains(e))
                return MatchCommandResult.Rejected("Setup road must touch the settlement you just placed.");

            State.Board.Roads[e] = State.Current.Owner;
            State.LastSetupSettlement = null;
            State.SetupStep++;
            if (State.SetupStep >= State.SetupOrder.Count && PartyRules)
            {
                BeginQuestPick();
            }
            else if (State.SetupStep >= State.SetupOrder.Count)
            {
                State.CurrentSeat = FirstSeat();
                State.TurnNumber = 1;
                State.Phase = MatchPhase.Roll;
                AppendLog($"Setup complete. {State.Current.Name} rolls first.");
                BeginSeatTurn();
            }
            else
            {
                State.CurrentSeat = State.SetupOrder[State.SetupStep];
                State.Phase = MatchPhase.SetupSettlement;
            }

            RefreshVictoryPoints();
            return MatchCommandResult.Accepted;
        }

        // ---------- turn ----------

        private MatchCommandResult Roll(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Roll)
                return MatchCommandResult.Rejected("Already rolled.");
            if (ShenanigansOn)
                OnDawnSabotage();
            int dieA = State.Rng.RollDie();
            int dieB = State.Rng.RollDie();
            int roll = dieA + dieB;
            if (State.NoSevens)
            {
                int guard = 0;
                while (roll == 7 && guard++ < 24)
                {
                    dieA = State.Rng.RollDie();
                    dieB = State.Rng.RollDie();
                    roll = dieA + dieB;
                }
            }
            State.LastRoll = roll;
            State.LastFishRoll = roll;
            if (State.FishHighRoll)
            {
                int fish = State.Rng.RollDie() + State.Rng.RollDie();
                State.LastFishRoll = System.Math.Max(roll, fish);
                AppendLog($"Fish is rolled twice: {roll} and {fish}. The higher roll, {State.LastFishRoll}, is used.");
            }
            State.LastDieA = dieA; // v143: the two faces, for the dice animation (presentation only, not hashed)
            State.LastDieB = dieB;
            AppendLog($"{State.Current.Name} rolled {roll}.");
            if (roll == 7)
            {
                State.SevensRolled++;
                State.RobberFromSeven = true;
                State.PendingDiscards.Clear();
                if (PartyRules)
                    OnSevenParty();
                foreach (var seat in State.Seats)
                {
                    int owed = DiscardOwed(seat.Index);
                    if (owed > 0)
                        State.PendingDiscards[seat.Index] = owed;
                }
                State.ResumePhase = MatchPhase.Main;
                State.Phase = State.PendingDiscards.Count > 0 ? MatchPhase.Discard : MatchPhase.MoveRobber;
                if (State.Phase == MatchPhase.MoveRobber)
                    TryAutoWildSeven();
                if (State.PendingDiscards.Count > 0)
                    AppendLog("Seven! " + string.Join(", ",
                        State.PendingDiscards.Select(kv => $"{State.Seats[kv.Key].Name} discards {kv.Value}")) + ".");
            }
            else
            {
                var gained = Produce(roll);
                if (PartyRules)
                    OnRollParty(roll, gained);
                State.Phase = MatchPhase.Main;
                BeginGoldChoiceOrFreeRoad();
            }

            return MatchCommandResult.Accepted;
        }

        private ResourceBundle[] Produce(int roll)
        {
            var gains = new ResourceBundle[State.Seats.Count];
            var sunBlocked = new List<ResourceType>[State.Seats.Count];
            for (int i = 0; i < sunBlocked.Length; i++)
                sunBlocked[i] = new List<ResourceType>();
            foreach (var tile in State.Board.Tiles.Values)
            {
                if (tile.IsDesert || tile.IsGold || tile.NumberToken != roll)
                    continue;
                // v136 events: Storm silences one hex, Famine all grain; Gold Rush / Good Harvest double ore / grain.
                if (State.ActiveEvent == EventId.Storm && State.EventTile == tile.Coord)
                    continue;
                if (State.ActiveEvent == EventId.Famine && tile.Resource == ResourceType.Wheat)
                    continue;
                if (State.SilentResource.HasValue && tile.Resource == State.SilentResource.Value)
                    continue;
                int factor = State.ActiveEvent == EventId.GoldRush && tile.Resource == ResourceType.Stone
                             || State.ActiveEvent == EventId.GoodHarvest && tile.Resource == ResourceType.Wheat ? 2 : 1;
                int brickBonus = State.BrickBoom && tile.Resource == ResourceType.Brick ? 1 : 0;
                for (int corner = 0; corner < 6; corner++)
                {
                    var v = VertexGraph.Canonicalize(new Vertex(tile.Coord, corner));
                    if (!State.Board.VertexBuildings.TryGetValue(v, out var b))
                        continue;
                    int seat = MatchSeats.ToSeat(b.owner);
                    var civ = State.Seats[seat].Civilization;
                    bool tough = PartyRules && State.Seats[seat].Trait == MatchTraitId.ToughHide;
                    bool blocked = tile.HasRobber && !IsRobberImmune(seat);
                    bool sun = civ == CivilizationId.SunKingdom;
                    if (blocked && sun && b.type == BuildingType.Settlement)
                    {
                        // v166: a blocked Sun Kingdom settlement is 50/50 to yield 1 or 0.
                        if (State.Rng.Next(2) == 0)
                            gains[seat].Add(tile.Resource, 1);
                        continue;
                    }
                    if (blocked && (b.type != BuildingType.City || (!tough && !sun)))
                        continue;
                    // v141 Blight: this hex produces nothing for the target on this roll.
                    if (State.ActiveBlight != null && State.ActiveBlight.Target == seat && State.ActiveBlight.Hex == tile.Coord)
                        continue;
                    bool cityAsSettlement = State.BlockedCitySeat == seat && State.TurnNumber < State.BlockedCityUntil
                        && b.type == BuildingType.City
                        && v.Hex.Q == State.BlockedCityQ && v.Hex.R == State.BlockedCityR && v.CornerIndex == State.BlockedCityCorner;
                    if (State.RobberHangover && State.HangoverTile == tile.Coord && State.HangoverRound == State.Round
                        && State.Rng.Next(2) == 0)
                        continue;
                    if (blocked)
                    {
                        // Tough Hide: every blocked city yields 1.
                        // Sun Kingdom: collect blocked cities, then pay 1 total after the roll.
                        if (sun && !tough)
                        {
                            sunBlocked[seat].Add(tile.Resource);
                            continue;
                        }
                        gains[seat].Add(tile.Resource, 1);
                        continue;
                    }
                    int amount = MatchCivRules.HitAmount(civ, tile.Resource, b.type == BuildingType.City && !cityAsSettlement ? 2 : 1) * factor + brickBonus;
                    gains[seat].Add(tile.Resource, amount);
                }
            }

            for (int i = 0; i < sunBlocked.Length; i++)
            {
                var distinct = sunBlocked[i].Distinct().ToList();
                if (distinct.Count == 0)
                    continue;
                var pick = distinct.Count == 1 ? distinct[0] : distinct[State.Rng.Next(distinct.Count)];
                gains[i].Add(pick, 1);
            }

            ProduceGold(roll, gains);

            if (State.Config.Fishermen)
                ProduceFish(State.FishHighRoll ? State.LastFishRoll : roll);

            ApplyEmptyCart(gains);
            ApplyFirstHarvest(gains);

            for (int i = 0; i < gains.Length; i++)
            {
                foreach (var r in AllResources)
                    if (gains[i][r] > 0)
                        Give(State.Seats[i], r, gains[i][r]);
            }

            return gains;
        }

        /// <summary>v135: a seat that owes a discard (hand over 7 on a 7) picks exactly half its cards.</summary>
        private MatchCommandResult Discard(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Discard || !State.PendingDiscards.TryGetValue(c.Seat, out int owed))
                return MatchCommandResult.Rejected("Nothing to discard.");
            if (!IsValidBundle(c.Offer) || c.Offer.Total != owed)
                return MatchCommandResult.Rejected($"Discard exactly {owed} cards.");
            var seat = State.Seats[c.Seat];
            var hand = seat.Hand;
            if (!hand.CanAfford(c.Offer))
                return MatchCommandResult.Rejected("You don't have those cards.");
            hand.Pay(c.Offer);
            seat.Hand = hand;
            State.PendingDiscards.Remove(c.Seat);
            AppendLog($"{seat.Name} discarded {owed}.");
            if (State.PendingDiscards.Count == 0)
            {
                State.Phase = MatchPhase.MoveRobber;
                TryAutoWildSeven();
            }
            return MatchCommandResult.Accepted;
        }

        /// <summary>Largest-piles-first discard of <paramref name="count"/> cards (AI / timeout policy).</summary>
        public static ResourceBundle SuggestDiscard(ResourceBundle hand, int count)
        {
            var discard = ResourceBundle.Zero;
            for (int i = 0; i < count; i++)
            {
                var largest = AllResources.OrderByDescending(r => hand[r] - discard[r]).ThenBy(r => (int)r).First();
                discard.Add(largest, 1);
            }

            return discard;
        }

        private static bool IsValidBundle(ResourceBundle b) =>
            b.Wood >= 0 && b.Brick >= 0 && b.Wheat >= 0 && b.Sheep >= 0 && b.Stone >= 0;

        /// <summary>Friendly robber protects a seat at 2 public VP, or 3 if that seat holds the old boot.</summary>
        public bool FriendlyRobberBlocks(HexCoord hex)
        {
            for (int corner = 0; corner < 6; corner++)
            {
                var v = VertexGraph.Canonicalize(new Vertex(hex, corner));
                if (!State.Board.VertexBuildings.TryGetValue(v, out var building))
                    continue;
                int seat = MatchSeats.ToSeat(building.owner);
                int limit = State.OldBootSeat == seat ? 3 : 2;
                if (State.Seats[seat].PublicVictoryPoints <= limit)
                    return true;
            }
            return false;
        }

        public bool CanPlaceRobber(HexCoord hex)
        {
            if (!State.Board.TryGetTile(hex, out _))
                return false;
            if (State.Board.RobberTile == hex)
                return false;
            if (State.RobberOffReds && State.Board.TryGetTile(hex, out var redTile) && redTile.NumberToken is 6 or 8)
                return false;
            if (IsFishingGround(hex))
                return false;
            if (State.ActiveDecree == MatchDecreeId.NoDesertRobber && State.Board.TryGetTile(hex, out var dt) && dt.IsDesert)
                return false;
            if (State.Config.FriendlyRobber && FriendlyRobberBlocks(hex))
                return false;
            if (WatchtowerBlocks(hex))
                return false;
            return true;
        }

        private MatchCommandResult MoveRobber(MatchCommand c)
        {
            if (State.Phase != MatchPhase.MoveRobber)
                return MatchCommandResult.Rejected("No robber to move.");
            var hex = c.Hex;
            if (!State.Board.TryGetTile(hex, out _))
                return MatchCommandResult.Rejected("Robber must go on a land hex.");
            if (State.Board.RobberTile == hex)
                return MatchCommandResult.Rejected("Robber must move to a different hex.");
            if (State.RobberOffReds && State.Board.TryGetTile(hex, out var redTile) && redTile.NumberToken is 6 or 8)
                return MatchCommandResult.Rejected("The robber may not stand on a 6 or 8.");
            if (IsFishingGround(hex))
                return MatchCommandResult.Rejected("The robber can't go on a fishing ground.");
            if (State.ActiveDecree == MatchDecreeId.NoDesertRobber && State.Board.TryGetTile(hex, out var dt) && dt.IsDesert)
                return MatchCommandResult.Rejected("Today's decree: the robber can't enter a desert.");
            if (State.Config.FriendlyRobber && FriendlyRobberBlocks(hex))
                return MatchCommandResult.Rejected("Friendly robber: that hex touches a player with too few points.");
            if (WatchtowerBlocks(hex))
                return MatchCommandResult.Rejected("Watchtower: the robber cannot be placed next to that player's buildings.");
            var victims = RobberVictims(c.Seat, hex).ToList();
            if (c.Victim >= 0 && !victims.Contains(c.Victim))
                return MatchCommandResult.Rejected("That player can't be robbed there.");
            if (c.Victim < 0 && victims.Count > 0)
                return MatchCommandResult.Rejected("Choose a player to steal from.");

            State.Board.PlaceRobber(hex);
            if (c.Victim >= 0)
                StealOne(c.Seat, c.Victim, null);

            State.RobberFromSeven = false;
            if (State.PendingStealVictim < 0)
            {
                State.Phase = State.ResumePhase;
                State.ResumePhase = MatchPhase.Main;
            }
            else
                State.StealResumePhase = State.ResumePhase;
            return MatchCommandResult.Accepted;
        }

        /// <summary>Robber or pirate steal: one random card from <paramref name="victimSeat"/> to <paramref name="seat"/>.</summary>
        private void StealOne(int seat, int victimSeat, string via)
        {
            var victim = State.Seats[victimSeat];
            if (IsStealProtected(victimSeat))
                return;
            var vHand = victim.Hand;
            int pick = State.Rng.Next(vHand.Total);
            foreach (var r in AllResources)
            {
                if (pick < vHand[r])
                {
                    vHand.Add(r, -1);
                    victim.Hand = vHand;
                    var mine = State.Seats[seat].Hand;
                    mine.Add(r, 1);
                    State.Seats[seat].Hand = mine;
                    break;
                }

                pick -= vHand[r];
            }

            AppendLog(via == null
                ? $"{State.Seats[seat].Name} robbed {victim.Name}."
                : $"{State.Seats[seat].Name}'s {via} robbed {victim.Name}.");
            if (PartyRules)
                ClaimBounties(seat, victimSeat);
        }

        private static int DistinctHeld(ResourceBundle hand) =>
            AllResources.Count(r => hand[r] > 0);

        private MatchCommandResult ChooseStolenResource(MatchCommand c)
        {
            if (State.PendingStealVictim != c.Seat)
                return MatchCommandResult.Rejected("You are not choosing a stolen card.");
            var victim = State.Seats[c.Seat];
            if (victim.Hand[c.Receive] <= 0)
                return MatchCommandResult.Rejected("Choose a resource you hold.");
            int thief = State.PendingStealThief;
            string via = State.PendingStealVia;
            var resume = State.StealResumePhase;
            GiveCard(victim, c.Receive, -1);
            GiveCard(State.Seats[thief], c.Receive, 1);
            State.PendingStealVictim = -1;
            State.PendingStealThief = -1;
            State.PendingStealVia = null;
            AppendLog(via == null
                ? $"{State.Seats[thief].Name} robbed {victim.Name}."
                : $"{State.Seats[thief].Name}'s {via} robbed {victim.Name}.");
            if (PartyRules)
                ClaimBounties(thief, victim.Index);
            State.Phase = resume;
            State.ResumePhase = MatchPhase.Main;
            return MatchCommandResult.Accepted;
        }

        private static void GiveCard(MatchSeatState seat, ResourceType r, int n)
        {
            var h = seat.Hand;
            h.Add(r, n);
            seat.Hand = h;
        }

        private MatchCommandResult BuildRoad(MatchCommand c)
        {
            bool free = State.Phase == MatchPhase.RoadBuilding;
            if (State.Phase != MatchPhase.Main && !free)
                return MatchCommandResult.Rejected("Roll first.");
            if (State.ActiveTrade != null)
                return MatchCommandResult.Rejected("Close the trade offer first.");
            if (!free && HasBrokenRoad(c.Seat))
                return MatchCommandResult.Rejected("Repair your washed-out road before building a new one.");
            var e = NormalizeEdge(c.Edge);
            if (CountRoads(c.Seat) >= BuildingPieceLimits.MaxRoads)
                return MatchCommandResult.Rejected("No roads left.");
            if (!_placement.CanPlaceRoad(State.Board, e, State.Current.Owner))
                return MatchCommandResult.Rejected("Invalid road.");
            var cost = free ? default : RoadCostFor(c.Seat);
            if (!free && !TryPay(cost))
                return MatchCommandResult.Rejected("Can't afford a road.");
            RecordRoadCrewPiece(c.Seat);
            State.Board.Roads[e] = State.Current.Owner;
            RecordLeaderBuild(State.Current, LeaderBuild.Road);
            if (free)
            {
                State.FreeRoadsLeft--;
                if (State.FreeRoadsLeft <= 0 || !AnyFreePieceSpot(c.Seat))
                    FinishRoadBuilding();
            }

            AfterBuild();
            return MatchCommandResult.Accepted;
        }

        private void FinishRoadBuilding()
        {
            State.FreeRoadsLeft = 0;
            State.Phase = State.ResumePhase;
            State.ResumePhase = MatchPhase.Main;
        }

        // ---------- v135: development cards ----------

        private MatchCommandResult BuyDevCard(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Main)
                return MatchCommandResult.Rejected("Roll first.");
            if (State.ActiveTrade != null)
                return MatchCommandResult.Rejected("Close the trade offer first.");
            if (State.DevDeck.Count == 0)
                return MatchCommandResult.Rejected("The development deck is empty.");
            if (!TryPay(DevCardCostFor(c.Seat)))
                return MatchCommandResult.Rejected("Can't afford a development card.");
            var card = State.DevDeck[State.DevDeck.Count - 1];
            State.DevDeck.RemoveAt(State.DevDeck.Count - 1);
            State.Current.NewDevCards.Add(card);
            State.Current.DevCardsBought++;
            RecordLeaderBuild(State.Current, LeaderBuild.DevCard);
            AppendLog($"{State.Current.Name} bought a development card.");
            AfterBuild();
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult PlayDevCard(MatchCommand c, MatchDevCard card)
        {
            if (!_playingJoker && !CanPlayDevCard(c.Seat, card))
            {
                if (State.Current.PlayedDevCardThisTurn)
                    return MatchCommandResult.Rejected("Only one development card per turn.");
                return MatchCommandResult.Rejected(State.Current.NewDevCards.Contains(card) && !State.Current.DevCards.Contains(card)
                    ? "Cards bought this turn can be played next turn."
                    : $"You can't play {card} now.");
            }

            var seat = State.Current;
            var resume = State.Phase;
            switch (card)
            {
                case MatchDevCard.Knight:
                    State.RobberFromSeven = false;
                    seat.KnightsPlayed++;
                    if (PartyRules)
                        TryQuartermasterGrain(seat);
                    State.ResumePhase = resume;
                    State.Phase = MatchPhase.MoveRobber;
                    AppendLog($"{seat.Name} played a Knight.");
                    break;
                case MatchDevCard.RoadBuilding:
                {
                    // v145: any two pieces, roads and ships mixed.
                    if (!AnyFreePieceSpot(c.Seat))
                        return MatchCommandResult.Rejected(SeafarersOn ? "No room for a road or ship." : "No room for a road.");
                    State.ResumePhase = resume;
                    State.FreeRoadsLeft = Math.Min(RoadBuildingRoads, FreePiecesInSupply(c.Seat));
                    State.Phase = MatchPhase.RoadBuilding;
                    AppendLog($"{seat.Name} played Road Building.");
                    break;
                }
                case MatchDevCard.YearOfPlenty:
                {
                    Give(seat, c.Give, 1);
                    Give(seat, c.Receive, 1);
                    AppendLog($"{seat.Name} played Year of Plenty.");
                    break;
                }
                case MatchDevCard.Monopoly:
                {
                    int taken = 0;
                    foreach (var other in State.Seats)
                    {
                        if (other.Index == seat.Index || other.Hand[c.Receive] == 0)
                            continue;
                        int n = other.Hand[c.Receive];
                        taken += n;
                        Give(other, c.Receive, -n);
                    }

                    if (taken > 0)
                        Give(seat, c.Receive, taken);
                    AppendLog($"{seat.Name} played Monopoly on {c.Receive} (+{taken}).");
                    break;
                }
                default:
                {
                    var played = PlayNewDevCard(c, card);
                    if (!played.Ok)
                        return played;
                    break;
                }
            }

            if (!_playingJoker)
                seat.DevCards.Remove(card);
            seat.PlayedDevCardThisTurn = true;
            AfterBuild();
            return MatchCommandResult.Accepted;
        }

        // ---------- v135: player trading (offer / counter-offer board) ----------

        private MatchCommandResult ProposeTrade(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Main && State.Phase != MatchPhase.BlackMarket)
                return MatchCommandResult.Rejected("Roll first.");
            if (State.NoPlayerTrades)
                return MatchCommandResult.Rejected("No player trades this round.");
            if (State.Phase == MatchPhase.BlackMarket && c.Seat != State.ActingSeat)
                return MatchCommandResult.Rejected("Only the player at the Black Market may trade.");
            if (!IsValidBundle(c.Offer) || !IsValidBundle(c.Request))
                return MatchCommandResult.Rejected("Invalid cards.");
            if (c.GiveAny < 0 || c.GetAny < 0 || c.GiveAny > TradeWildcards.MaxWildcards || c.GetAny > TradeWildcards.MaxWildcards)
                return MatchCommandResult.Rejected("Invalid wildcard count.");
            if (c.GiveAny > 0 && c.GetAny > 0)
                return MatchCommandResult.Rejected("Wildcards go on one side of a trade only.");
            if (c.Offer.Total + c.GiveAny == 0 || c.Request.Total + c.GetAny == 0)
                return MatchCommandResult.Rejected("Offer at least one card and ask for at least one.");
            if (AllResources.Any(r => c.Offer[r] > 0 && c.Request[r] > 0))
                return MatchCommandResult.Rejected("Don't offer and ask for the same resource.");
            var offerer = State.Seats[c.Seat];
            if (!offerer.Hand.CanAfford(c.Offer))
                return MatchCommandResult.Rejected("You don't have the cards you offer.");
            if (c.GiveAny > 0 && OffererWildPool(offerer.Hand, c.Offer, c.Request).Total < c.GiveAny)
                return MatchCommandResult.Rejected("Not enough other cards to back the wildcard.");
            State.ActiveTrade = new MatchTradeOffer
            {
                From = c.Seat, Give = c.Offer, Get = c.Request, GiveAny = c.GiveAny, GetAny = c.GetAny
            };
            for (int i = 0; i < State.Seats.Count; i++)
                State.ActiveTrade.Responses.Add(new MatchTradeResponse
                {
                    Kind = i == c.Seat ? TradeResponseKind.Declined : TradeResponseKind.Pending
                });
            AppendLog($"{offerer.Name} offers a trade.");
            return MatchCommandResult.Accepted;
        }

        /// <summary>
        /// v139: what an offerer's give wildcards may become — their hand minus the cards already offered, never a
        /// resource they ask for in the same trade.
        /// </summary>
        public static ResourceBundle OffererWildPool(ResourceBundle offererHand, ResourceBundle give, ResourceBundle get) =>
            TradeWildcards.Pool(offererHand, give, get);

        /// <summary>
        /// v139: what the offerer may take for their get wildcards — the partner's hand minus the cards the partner
        /// already gives, never a resource the offerer hands over (offered or picked by the partner).
        /// </summary>
        public static ResourceBundle PartnerWildPool(ResourceBundle partnerHand, MatchTradeOffer trade, ResourceBundle anyChoice) =>
            TradeWildcards.Pool(partnerHand, trade.Get, trade.Give, anyChoice);

        /// <summary>v139: the open offer's pool for the accepter's wildcard pick (from the offerer's hand).</summary>
        public ResourceBundle AcceptWildPool(MatchTradeOffer trade) =>
            OffererWildPool(State.Seats[trade.From].Hand, trade.Give, trade.Get);

        /// <summary>v139: whether <paramref name="seat"/> could accept the open offer (cards + wildcard backing).</summary>
        public bool CanAcceptTrade(int seat, MatchTradeOffer trade, ResourceBundle anyChoice)
        {
            var hand = State.Seats[seat].Hand;
            if (!hand.CanAfford(trade.Get))
                return false;
            if (trade.GiveAny > 0 && !TradeWildcards.Fits(anyChoice, AcceptWildPool(trade), trade.GiveAny))
                return false;
            if (trade.GiveAny == 0 && anyChoice.Total != 0)
                return false;
            return trade.GetAny == 0 || PartnerWildPool(hand, trade, anyChoice).Total >= trade.GetAny;
        }

        private MatchCommandResult RespondTrade(MatchCommand c)
        {
            var trade = State.ActiveTrade;
            var responder = State.Seats[c.Seat];
            var response = trade.Responses[c.Seat];
            switch (c.Response)
            {
                case TradeResponseKind.Accepted:
                    if (!IsValidBundle(c.Choice))
                        return MatchCommandResult.Rejected("Invalid wildcard pick.");
                    if (!responder.Hand.CanAfford(trade.Get))
                        return MatchCommandResult.Rejected("You don't have the cards they ask for.");
                    if (trade.GiveAny > 0 && !TradeWildcards.Fits(c.Choice, AcceptWildPool(trade), trade.GiveAny))
                        return MatchCommandResult.Rejected($"Pick {trade.GiveAny} card(s) they can give.");
                    if (trade.GiveAny == 0 && c.Choice.Total != 0)
                        return MatchCommandResult.Rejected("There is no wildcard to pick for.");
                    if (trade.GetAny > 0 && PartnerWildPool(responder.Hand, trade, c.Choice).Total < trade.GetAny)
                        return MatchCommandResult.Rejected("You don't have enough other cards for their wildcard.");
                    response.Kind = TradeResponseKind.Accepted;
                    response.AnyChoice = c.Choice;
                    break;
                case TradeResponseKind.Declined:
                    response.Kind = TradeResponseKind.Declined;
                    response.AnyChoice = ResourceBundle.Zero;
                    break;
                case TradeResponseKind.Countered:
                    if (!IsValidBundle(c.Offer) || !IsValidBundle(c.Request) || c.Offer.Total == 0 || c.Request.Total == 0)
                        return MatchCommandResult.Rejected("A counter needs cards on both sides.");
                    if (AllResources.Any(r => c.Offer[r] > 0 && c.Request[r] > 0))
                        return MatchCommandResult.Rejected("Don't offer and ask for the same resource.");
                    if (!responder.Hand.CanAfford(c.Request))
                        return MatchCommandResult.Rejected("You don't have the cards you counter with.");
                    response.Kind = TradeResponseKind.Countered;
                    response.CounterGive = c.Offer;
                    response.CounterGet = c.Request;
                    response.AnyChoice = ResourceBundle.Zero;
                    break;
                default:
                    return MatchCommandResult.Rejected("Accept, decline or counter.");
            }

            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult ConfirmTrade(MatchCommand c)
        {
            var trade = State.ActiveTrade;
            if (trade == null || trade.From != c.Seat)
                return MatchCommandResult.Rejected("No offer of yours is open.");
            if (c.Victim < 0 || c.Victim >= State.Seats.Count || c.Victim == c.Seat)
                return MatchCommandResult.Rejected("Pick a trade partner.");
            if (!IsValidBundle(c.Choice))
                return MatchCommandResult.Rejected("Invalid wildcard pick.");
            var response = trade.Responses[c.Victim];
            var me = State.Seats[c.Seat];
            var partner = State.Seats[c.Victim];
            ResourceBundle give, get;
            if (response.Kind == TradeResponseKind.Accepted)
            {
                // Re-check the wildcard backing against the hands as they are now.
                if (trade.GiveAny > 0 && !TradeWildcards.Fits(response.AnyChoice, AcceptWildPool(trade), trade.GiveAny))
                    return MatchCommandResult.Rejected("You no longer have the cards they picked.");
                if (trade.GetAny > 0)
                {
                    if (!TradeWildcards.Fits(c.Choice, PartnerWildPool(partner.Hand, trade, response.AnyChoice), trade.GetAny))
                        return MatchCommandResult.Rejected($"Pick {trade.GetAny} card(s) they can give.");
                }
                else if (c.Choice.Total != 0)
                    return MatchCommandResult.Rejected("There is no wildcard to pick for.");

                give = trade.Give;
                give.Add(response.AnyChoice);
                get = trade.Get;
                get.Add(c.Choice);
            }
            else if (response.Kind == TradeResponseKind.Countered)
            {
                if (c.Choice.Total != 0)
                    return MatchCommandResult.Rejected("A counter has no wildcards.");
                give = response.CounterGive;
                get = response.CounterGet;
            }
            else
                return MatchCommandResult.Rejected("That player hasn't accepted.");

            if (!me.Hand.CanAfford(give) || !partner.Hand.CanAfford(get))
                return MatchCommandResult.Rejected("Someone no longer has the cards.");
            var mh = me.Hand;
            mh.Pay(give);
            mh.Add(get);
            me.Hand = mh;
            var ph = partner.Hand;
            ph.Pay(get);
            ph.Add(give);
            partner.Hand = ph;
            State.ActiveTrade = null;
            me.PlayerTrades++;
            partner.PlayerTrades++;
            AppendLog($"{me.Name} traded with {partner.Name}.");
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult CancelTrade(MatchCommand c)
        {
            if (State.ActiveTrade == null || State.ActiveTrade.From != c.Seat)
                return MatchCommandResult.Rejected("No offer of yours is open.");
            State.ActiveTrade = null;
            AppendLog($"{State.Seats[c.Seat].Name} withdrew the trade offer.");
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult BuildSettlement(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Main)
                return MatchCommandResult.Rejected("Roll first.");
            var v = VertexGraph.Canonicalize(c.Vertex);
            if (CountSettlements(c.Seat) >= BuildingPieceLimits.MaxSettlements)
                return MatchCommandResult.Rejected("No settlements left.");
            if (!_placement.CanPlaceSettlement(State.Board, v, State.Current.Owner))
                return MatchCommandResult.Rejected("Invalid settlement spot.");
            if (State.ActiveTrade != null)
                return MatchCommandResult.Rejected("Close the trade offer first.");
            if (!TryPay(SettlementCostFor(c.Seat)))
                return MatchCommandResult.Rejected("Can't afford a settlement.");
            State.Board.VertexBuildings[v] = (BuildingType.Settlement, State.Current.Owner);
            RecordLeaderBuild(State.Current, LeaderBuild.Settlement);
            AppendLog($"{State.Current.Name} built a settlement.");
            AfterBuild();
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult BuildCity(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Main)
                return MatchCommandResult.Rejected("Roll first.");
            var v = VertexGraph.Canonicalize(c.Vertex);
            if (CountCities(c.Seat) >= BuildingPieceLimits.MaxCities)
                return MatchCommandResult.Rejected("No cities left.");
            if (!_placement.CanUpgradeToCity(State.Board, v, State.Current.Owner))
                return MatchCommandResult.Rejected("Upgrade one of your settlements.");
            if (!CanUpgradeCityNow(c.Seat))
                return MatchCommandResult.Rejected("Build one more settlement before upgrading to a city.");
            if (State.ActiveTrade != null)
                return MatchCommandResult.Rejected("Close the trade offer first.");
            if (!TryPay(CityCostFor(c.Seat)))
                return MatchCommandResult.Rejected("Can't afford a city.");
            State.Board.VertexBuildings[v] = (BuildingType.City, State.Current.Owner);
            RecordLeaderBuild(State.Current, LeaderBuild.City);
            AppendLog($"{State.Current.Name} built a city.");
            PayCityShare();
            AfterBuild();
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult BankTrade(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Main)
                return MatchCommandResult.Rejected("Roll first.");
            if (State.BankClosed)
                return MatchCommandResult.Rejected("The bank is closed this round.");
            if (c.Give == c.Receive)
                return MatchCommandResult.Rejected("Pick two different resources.");
            var hand = State.Current.Hand;
            int ratio = BankRatio(c.Seat, c.Give);
            if (hand[c.Give] < ratio)
                return MatchCommandResult.Rejected($"Need {ratio} {c.Give}.");
            hand.Add(c.Give, -ratio);
            State.Current.Hand = hand;
            Give(State.Current, c.Receive, 1);
            State.Current.BankTradesThisTurn++;
            ConsumeCalmTrade(c.Seat);
            if (c.Give == ResourceType.Sheep)
                State.Current.WoolBankTradesThisTurn++;
            if (c.Give == ResourceType.Wood)
                State.Current.WoodBankTradesThisTurn++;
            return MatchCommandResult.Accepted;
        }

        /// <summary>
        /// v143: how many cards a multi-batch bank trade buys. Give-resources are spent in a fixed order, one batch at a
        /// time at the rate that applies at that moment (so "first trade of the turn" perks like Merchant Republic or
        /// Harbour Pilot count once, exactly as the same trades made one by one). Returns -1 when any give-resource
        /// isn't spent in exact whole batches.
        /// </summary>
        public int BankBatchCards(int seat, ResourceBundle give) => BankBatchCards(seat, give, out _, out _);

        private int BankBatchCards(int seat, ResourceBundle give, out int woolCards, out int woodCards)
        {
            var s = State.Seats[seat];
            int saved = s.BankTradesThisTurn;
            int savedWool = s.WoolBankTradesThisTurn;
            int savedWood = s.WoodBankTradesThisTurn;
            int cards = 0;
            woolCards = 0;
            woodCards = 0;
            try
            {
                foreach (var r in AllResources)
                {
                    int left = give[r];
                    if (left < 0)
                        return -1;
                    while (left > 0)
                    {
                        int rate = BankRatio(seat, r);
                        if (left < rate)
                            return -1;
                        left -= rate;
                        cards++;
                        s.BankTradesThisTurn++;
                        if (r == ResourceType.Sheep)
                        {
                            woolCards++;
                            s.WoolBankTradesThisTurn++;
                        }
                        if (r == ResourceType.Wood)
                        {
                            woodCards++;
                            s.WoodBankTradesThisTurn++;
                        }
                    }
                }
            }
            finally
            {
                s.BankTradesThisTurn = saved;
                s.WoolBankTradesThisTurn = savedWool;
                s.WoodBankTradesThisTurn = savedWood;
            }

            return cards;
        }

        private MatchCommandResult BankTradeBatch(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Main)
                return MatchCommandResult.Rejected("Roll first.");
            if (State.BankClosed)
                return MatchCommandResult.Rejected("The bank is closed this round.");
            if (c.Seat != State.CurrentSeat)
                return MatchCommandResult.Rejected("Not your turn.");
            var give = c.Offer;
            var get = c.Request;
            if (give.Total <= 0 || get.Total <= 0)
                return MatchCommandResult.Rejected("Pick what to give and what to get.");
            foreach (var r in AllResources)
            {
                if (get[r] < 0)
                    return MatchCommandResult.Rejected("Bad request.");
                if (give[r] > 0 && get[r] > 0)
                    return MatchCommandResult.Rejected("Give and get different resources.");
            }

            var hand = State.Current.Hand;
            if (!hand.CanAfford(give))
                return MatchCommandResult.Rejected("Not enough cards.");
            int cards = BankBatchCards(c.Seat, give, out int woolCards, out int woodCards);
            if (cards <= 0)
                return MatchCommandResult.Rejected("Give whole batches at your bank rates.");
            if (cards != get.Total)
                return MatchCommandResult.Rejected($"That buys {cards} card(s), not {get.Total}.");
            hand.Pay(give);
            State.Current.Hand = hand;
            foreach (var r in AllResources)
                if (get[r] > 0)
                    Give(State.Current, r, get[r]);
            State.Current.BankTradesThisTurn += cards;
            ConsumeCalmTrade(c.Seat);
            State.Current.WoolBankTradesThisTurn += woolCards;
            State.Current.WoodBankTradesThisTurn += woodCards;
            AppendLog($"{State.Current.Name} traded {give.Total} cards with the bank for {get.Total}.");
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult UseExtraTime(MatchCommand c)
        {
            if (IsPregame || State.Phase == MatchPhase.GameOver)
                return MatchCommandResult.Rejected("Extra time is for normal turns.");
            var seat = State.Current;
            if (seat.ExtraTimeUsedThisTurn)
                return MatchCommandResult.Rejected("Already used extra time this turn.");
            if (seat.ExtraTimeCharges <= 0)
                return MatchCommandResult.Rejected("No extra-time charges.");
            seat.ExtraTimeCharges--;
            seat.ExtraTimeUsedThisTurn = true;
            AppendLog($"{seat.Name} used extra time (+{(int)TurnClock.ExtraTimeSeconds} s).");
            return MatchCommandResult.Accepted;
        }

        private MatchCommandResult EndTurn(MatchCommand c)
        {
            if (State.Phase != MatchPhase.Main)
                return MatchCommandResult.Rejected(State.Phase == MatchPhase.Roll ? "Roll first." : "Finish the robber first.");
            if (State.OldBootSeat == c.Seat && !State.BootPassOpen
                && State.Seats.Any(o => CanOfferOldBoot(c.Seat, o.Index)))
            {
                State.BootPassOpen = true;
                AppendLog($"{State.Seats[c.Seat].Name} may pass the old boot before ending the turn.");
                return MatchCommandResult.Accepted;
            }
            State.BootPassOpen = false;
            State.Current.ExtraTimeUsedThisTurn = false;
            // v135: cards bought this turn become playable; any open offer lapses.
            State.Current.DevCards.AddRange(State.Current.NewDevCards);
            State.Current.NewDevCards.Clear();
            State.Current.PlayedDevCardThisTurn = false;
            State.Current.BankTradesThisTurn = 0;
            State.Current.WoolBankTradesThisTurn = 0;
            State.Current.WoodBankTradesThisTurn = 0;
            State.Current.HasTakenFirstTurn = true;
            if (State.HarbourDeedSeat == State.CurrentSeat)
                State.HarbourDeedSeat = -1;
            State.ShipMovedThisTurn = false;
            State.ShipsBuiltThisTurn.Clear();
            if (State.ActiveTrade != null)
                AppendLog($"{State.Seats[State.ActiveTrade.From].Name}'s trade offer lapsed.");
            State.ActiveTrade = null;
            State.CurrentSeat = NextSeat(State.CurrentSeat);
            State.TurnNumber++;
            ExpireTimedEffects();
            // v141: the night (event draw) may open a ballot or auction, which then hands over to the roll.
            State.Phase = MatchPhase.Roll;
            BeginSeatTurn();
            if (State.CurrentSeat == FirstSeat())
            {
                State.Round++;
                if (State.Round % TurnClock.RoundsPerNewCharge == 0)
                {
                    foreach (var seat in State.Seats)
                        seat.ExtraTimeCharges++;
                    AppendLog($"Round {State.Round}: everyone gains an extra-time charge.");
                }

                if (PartyRules)
                {
                    BeginNight();
                    if (State.Round == TraitPickRound)
                        BeginTraitPick();
                    else if (!BeginMissedHarvestChoices() && EventsOn)
                        DrawEvent();
                }

                MaybeOpenBlackMarket();
            }

            return MatchCommandResult.Accepted;
        }

        // ---------- helpers ----------

        public static readonly ResourceType[] AllResources =
        {
            ResourceType.Wood, ResourceType.Brick, ResourceType.Wheat, ResourceType.Sheep, ResourceType.Stone
        };

        private bool TryPay(ResourceBundle cost)
        {
            var hand = State.Current.Hand;
            if (!hand.CanAfford(cost))
                return false;
            hand.Pay(cost);
            State.Current.Hand = hand;
            return true;
        }

        /// <summary>v144: true when <paramref name="v"/> is a harbour pier corner.</summary>
        public bool IsPortVertex(Vertex v) => State.Ports.Any(p => PortAccess.Serves(State.Board, p, v));

        private MatchCommandResult ChooseHarbourPilotResource(MatchCommand c) =>
            MatchCommandResult.Rejected("Harbour Pilot no longer gives a resource of choice.");

        private void AfterBuild()
        {
            RefreshVictoryPoints();
            if (State.Current.VictoryPoints >= VictoryTarget(State.CurrentSeat))
            {
                State.Winner = State.CurrentSeat;
                State.Phase = MatchPhase.GameOver;
                AppendLog($"{State.Current.Name} wins with {State.Current.VictoryPoints} VP!");
            }
        }

        /// <summary>Recompute longest road, largest army and VP (for edited states, e.g. tests and tooling).</summary>
        public void RecomputeScores() => RefreshVictoryPoints();

        private void RefreshVictoryPoints()
        {
            // Longest road: ≥5 and strictly longer than everyone else; the holder keeps it on ties.
            // v145 Seafarers: Longest Trade Route (roads + ships); identical to Longest Road without ships.
            var lengths = State.Seats.Select(s => RouteCalculator.LongestTradeRouteLength(State.Board, s.Owner)).ToArray();
            int? holder = State.LongestRoadSeat;
            int best = lengths.Max();
            int roadNeed = State.LongestRoadEight ? 8 : LongestRoadMinimum;
            if (holder.HasValue && lengths[holder.Value] < roadNeed)
                holder = null;
            if (best >= roadNeed)
            {
                var leaders = Enumerable.Range(0, lengths.Length).Where(i => lengths[i] == best).ToList();
                if (holder.HasValue && lengths[holder.Value] == best) { }
                else if (leaders.Count == 1) holder = leaders[0];
                else if (holder.HasValue && lengths[holder.Value] < best) holder = null;
            }

            if (holder != State.LongestRoadSeat && holder.HasValue)
                AppendLog($"{State.Seats[holder.Value].Name} takes {(SeafarersOn ? "Longest Trade Route" : "Longest Road")}.");
            State.LongestRoadSeat = holder;

            // v135 Largest Army: ≥3 knights and strictly more than the holder.
            int? army = State.LargestArmySeat;
            foreach (var seat in State.Seats)
            {
                if (seat.KnightsPlayed < (State.ArmyNeedsFour ? 4 : LargestArmyMinimum))
                    continue;
                if (!army.HasValue || seat.KnightsPlayed > State.Seats[army.Value].KnightsPlayed)
                    army = seat.Index;
            }

            if (army != State.LargestArmySeat && army.HasValue)
                AppendLog($"{State.Seats[army.Value].Name} takes Largest Army.");
            State.LargestArmySeat = army;
            RefreshHarbourMaster();

            foreach (var seat in State.Seats)
            {
                int vp = State.Board.CountBuildings(seat.Owner, BuildingType.Settlement)
                         + 2 * State.Board.CountBuildings(seat.Owner, BuildingType.City);
                if (State.LongestRoadSeat == seat.Index)
                    vp += LongestRoadPoints;
                if (State.LargestArmySeat == seat.Index)
                    vp += LargestArmyPoints;
                if (State.HarbourMasterSeat == seat.Index)
                    vp += HarbourMasterPoints;
                vp += seat.HiddenVictoryPoints;
                if (State.OldBootSeat == seat.Index)
                    vp -= 1;
                seat.VictoryPoints = vp;
            }
        }

        private void AppendLog(string line)
        {
            State.Log.Add(line);
            if (State.Log.Count > 200)
                State.Log.RemoveAt(0);
        }

        public static Edge NormalizeEdge(Edge edge) =>
            new(VertexGraph.Canonicalize(edge.A), VertexGraph.Canonicalize(edge.B));
    }
}
