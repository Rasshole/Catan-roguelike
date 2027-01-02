using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Shop;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Core.Match
{
    public sealed partial class MatchController
    {
        public const int ChoiceGift = 0;
        public const int ChoiceMissedGain = 1;
        public const int ChoiceGold = 2;
        public const int ChoiceDemolish = 3;
        public const int ChoiceDev = 4;

        public int FishPaid(int cost) => State.FishCostsPlusOne ? cost + 1 : cost;

        private void RefreshHarbourMaster()
        {
            int need = State.HarbourMasterNeed > 0 ? State.HarbourMasterNeed : 3;
            var scores = State.Seats.Select(s => HarbourVictoryPoints(s.Index)).ToArray();
            int best = scores.Max();
            int? holder = State.HarbourMasterSeat;
            if (holder.HasValue && scores[holder.Value] < need)
                holder = null;
            if (best >= need)
            {
                var leaders = Enumerable.Range(0, scores.Length).Where(i => scores[i] == best).ToList();
                if (holder.HasValue && scores[holder.Value] == best) { }
                else if (leaders.Count == 1) holder = leaders[0];
                else if (holder.HasValue && scores[holder.Value] < best) holder = null;
            }
            if (holder != State.HarbourMasterSeat && holder.HasValue)
                AppendLog($"{State.Seats[holder.Value].Name} takes Harbour Master.");
            State.HarbourMasterSeat = holder;
        }

        public int HarbourVictoryPoints(int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            var seen = new HashSet<Vertex>();
            int vp = 0;
            foreach (var port in State.Ports)
            foreach (var vertex in PortAccess.ServedVertices(State.Board, port))
            {
                var v = VertexGraph.Canonicalize(vertex);
                if (!seen.Add(v))
                    continue;
                if (State.Board.VertexBuildings.TryGetValue(v, out var b) && b.owner == owner)
                    vp += b.type == BuildingType.City ? 2 : 1;
            }
            return vp;
        }

        private void ProduceGold(int roll, ResourceBundle[] gains)
        {
            State.GoldPicksLeft = State.Seats.Select(_ => 0).ToList();
            foreach (var tile in State.Board.Tiles.Values)
            {
                if (!tile.IsGold || tile.NumberToken != roll || tile.HasRobber)
                    continue;
                for (int corner = 0; corner < 6; corner++)
                {
                    var v = VertexGraph.Canonicalize(new Vertex(tile.Coord, corner));
                    if (!State.Board.VertexBuildings.TryGetValue(v, out var b))
                        continue;
                    int seat = MatchSeats.ToSeat(b.owner);
                    State.GoldPicksLeft[seat] += b.type == BuildingType.City ? 2 : 1;
                }
            }
            _ = gains;
        }

        private void ApplyFirstHarvest(ResourceBundle[] gains)
        {
            if (State.GotResourceThisRound.Count != State.Seats.Count)
                State.GotResourceThisRound = State.Seats.Select(_ => false).ToList();
            for (int i = 0; i < gains.Length; i++)
            {
                if (gains[i].Total <= 0)
                    continue;
                State.GotResourceThisRound[i] = true;
                if (!State.FirstHarvest)
                    continue;
                var first = AllResources.First(r => gains[i][r] > 0);
                gains[i].Add(first, 1);
                AppendLog($"{State.Seats[i].Name}'s first harvest gives +1 {first}.");
            }
        }

        private void BeginGoldChoiceOrFreeRoad()
        {
            if (State.GoldPicksLeft.Any(n => n > 0))
            {
                State.EventChoiceKind = ChoiceGold;
                State.GoldRollSeat = State.CurrentSeat;
                BeginSeatChoices(State.GoldPicksLeft.Select((n, i) => n > 0 ? i : -1).Where(i => i >= 0));
                return;
            }
            OfferFreeRoad();
        }

        private void OfferFreeRoad()
        {
            if (!State.FreeRoadEach || State.Phase != MatchPhase.Main)
                return;
            int seat = State.CurrentSeat;
            if (seat < State.FreeRoadUsed.Count && State.FreeRoadUsed[seat])
                return;
            if (!AnyFreePieceSpot(seat))
                return;
            while (State.FreeRoadUsed.Count < State.Seats.Count)
                State.FreeRoadUsed.Add(false);
            State.FreeRoadUsed[seat] = true;
            State.ResumePhase = MatchPhase.Main;
            State.FreeRoadsLeft = 1;
            State.Phase = MatchPhase.RoadBuilding;
            AppendLog($"{State.Current.Name} may place 1 free road.");
        }

        private void BeginSeatChoices(IEnumerable<int> seats)
        {
            State.PickOrder.Clear();
            State.PickOrder.AddRange(seats);
            State.PickStep = 0;
            if (State.PickOrder.Count == 0)
            {
                State.Phase = MatchPhase.Roll;
                return;
            }
            State.Phase = MatchPhase.EventChoice;
            State.CurrentSeat = State.PickOrder[0];
        }

        private bool ApplyMoreEvent(EventId id)
        {
            switch (id)
            {
                case EventId.BrickBoom:
                    State.BrickBoom = true;
                    PulseResource(ResourceType.Brick);
                    return true;
                case EventId.DiscardOne:
                    foreach (var seat in State.Seats.Where(s => s.Hand.Total > 0))
                    {
                        var lost = RandomHeld(seat.Hand);
                        Give(seat, lost, -1);
                        AppendLog($"{seat.Name} discards 1 {lost}.");
                    }
                    return true;
                case EventId.RobberHome:
                    ReturnRobberHome();
                    return true;
                case EventId.FreeRoadEach:
                    State.FreeRoadEach = true;
                    State.FreeRoadUsed = State.Seats.Select(_ => false).ToList();
                    return true;
                case EventId.CityGift:
                    foreach (var seat in State.Seats)
                        for (int i = 0; i < CountCities(seat.Index); i++)
                        {
                            var r = AllResources[State.PartyRng.Next(AllResources.Length)];
                            Give(seat, r, 1);
                            AppendLog($"{seat.Name} gains 1 {r} from a city.");
                        }
                    return true;
                case EventId.CityLoss:
                    foreach (var seat in State.Seats)
                        for (int i = 0; i < CountCities(seat.Index) && seat.Hand.Total > 0; i++)
                        {
                            var r = RandomHeld(seat.Hand);
                            Give(seat, r, -1);
                            AppendLog($"{seat.Name} loses 1 {r} from a city.");
                        }
                    return true;
                case EventId.NoPlayerTrades:
                    State.NoPlayerTrades = true;
                    return true;
                case EventId.BankClosed:
                    State.BankClosed = true;
                    return true;
                case EventId.ExtraFish:
                    State.ExtraFish = true;
                    return true;
                case EventId.RichToPoor:
                    GiveRichToPoor();
                    return true;
                case EventId.FirstHarvest:
                    State.FirstHarvest = true;
                    State.GotResourceThisRound = State.Seats.Select(_ => false).ToList();
                    return true;
                case EventId.LongRoadEight:
                    State.LongestRoadEight = true;
                    RefreshVictoryPoints();
                    return true;
                case EventId.ArmyFour:
                    State.ArmyNeedsFour = true;
                    RefreshVictoryPoints();
                    return true;
                case EventId.HarbourFour:
                    State.HarbourMasterNeed = 4;
                    RefreshVictoryPoints();
                    return true;
                case EventId.CostlySettlements:
                    State.CostlySettlements = true;
                    return true;
                case EventId.CostlyCities:
                    State.CostlyCities = true;
                    State.CityExtraResource = new[] { ResourceType.Wood, ResourceType.Brick, ResourceType.Sheep }[State.PartyRng.Next(3)];
                    AppendLog($"Cities also cost 1 {State.CityExtraResource}.");
                    return true;
                case EventId.RobberOffReds:
                    State.RobberOffReds = true;
                    MoveRobberOffReds();
                    return true;
                case EventId.NoSevens:
                    State.NoSevens = true;
                    JumpRobberForRound();
                    return true;
                case EventId.HighFish:
                    State.FishHighRoll = true;
                    State.FishCostsPlusOne = true;
                    return true;
                case EventId.Demolish:
                    State.EventChoiceKind = ChoiceDemolish;
                    BeginSeatChoices(Enumerable.Range(0, State.Seats.Count));
                    return true;
                case EventId.ClockwiseFields:
                    RotateResourcesClockwise();
                    return true;
                case EventId.SharedHands:
                    RedealHands();
                    return true;
                case EventId.PickDevelopment:
                    State.EventChoiceKind = ChoiceDev;
                    BeginSeatChoices(Enumerable.Range(0, State.Seats.Count));
                    return true;
                default:
                    return false;
            }
        }

        private void PulseResource(ResourceType resource)
        {
            foreach (var tile in State.Board.Tiles.Values.Where(t => t.Resource == resource))
                State.EventPulseTiles.Add(tile.Coord);
        }

        private ResourceType RandomHeld(ResourceBundle hand)
        {
            int pick = State.PartyRng.Next(hand.Total);
            foreach (var r in AllResources)
            {
                if (pick < hand[r])
                    return r;
                pick -= hand[r];
            }
            return ResourceType.Wood;
        }

        private void ReturnRobberHome()
        {
            var home = State.Board.Tiles.Values.FirstOrDefault(t => t.IsDesert || t.IsGold)
                       ?? State.Board.Tiles.Values.OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R).First();
            State.Board.PlaceRobber(home.Coord);
            State.EventPulseTiles.Add(home.Coord);
            AppendLog("The robber returns home. No steal.");
        }

        private void GiveRichToPoor()
        {
            int most = State.Seats.Max(s => s.CardCount);
            int fewest = State.Seats.Min(s => s.CardCount);
            var rich = State.Seats.First(s => s.CardCount == most);
            var poor = State.Seats.First(s => s.CardCount == fewest);
            if (rich.Index == poor.Index || rich.Hand.Total == 0)
                return;
            var card = RandomHeld(rich.Hand);
            Give(rich, card, -1);
            Give(poor, card, 1);
            AppendLog($"{rich.Name} gives 1 {card} to {poor.Name}.");
        }

        private void MoveRobberOffReds()
        {
            if (!State.Board.RobberTile.HasValue)
                return;
            if (!State.Board.TryGetTile(State.Board.RobberTile.Value, out var tile) || tile.NumberToken is not (6 or 8))
                return;
            var dest = State.Board.Tiles.Values
                .Where(t => t.NumberToken is not (6 or 8) && t.Coord != tile.Coord && !IsFishingGround(t.Coord))
                .OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R).FirstOrDefault();
            if (dest != null)
                State.Board.PlaceRobber(dest.Coord);
        }

        private void JumpRobberForRound()
        {
            var tiles = State.Board.Tiles.Values
                .Where(t => t.Coord != State.Board.RobberTile && !IsFishingGround(t.Coord)
                            && (!State.RobberOffReds || t.NumberToken is not (6 or 8)))
                .OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R).ToList();
            if (tiles.Count > 0)
            {
                var hex = tiles[State.PartyRng.Next(tiles.Count)].Coord;
                State.Board.PlaceRobber(hex);
                State.EventPulseTiles.Add(hex);
                AppendLog("The robber jumps to a random tile.");
            }
            foreach (var seat in State.Seats.Where(s => s.Civilization == CatanRoguelike.Core.Civilizations.CivilizationId.NorthernRaiders && s.LeaderProgress < 5))
            {
                var target = State.Seats.Where(o => o.Index != seat.Index && o.CardCount > 0)
                    .OrderByDescending(o => o.CardCount).ThenBy(o => o.Index).FirstOrDefault();
                if (target == null)
                    continue;
                TakeRandom(target, seat);
                seat.LeaderProgress++;
                AppendLog($"{seat.Name} raids {target.Name}.");
            }
        }

        private void RotateResourcesClockwise()
        {
            var tiles = State.Board.Tiles.Values
                .Where(t => !t.IsDesert && !t.IsFishTile && !t.IsGold)
                .OrderBy(t => Math.Atan2(t.Coord.R + t.Coord.Q / 2.0, t.Coord.Q))
                .ThenBy(t => t.Coord.Q).ThenBy(t => t.Coord.R)
                .ToList();
            if (tiles.Count < 2)
                return;
            var resources = tiles.Select(t => t.Resource).ToList();
            for (int i = 0; i < tiles.Count; i++)
            {
                tiles[i].Resource = resources[(i - 1 + resources.Count) % resources.Count];
                State.EventPulseTiles.Add(tiles[i].Coord);
            }
            AppendLog("Each tile's resource moves one step clockwise. Numbers stay.");
        }

        private void RedealHands()
        {
            var pool = new List<ResourceType>();
            foreach (var seat in State.Seats)
            {
                foreach (var r in AllResources)
                    for (int i = 0; i < seat.Hand[r]; i++)
                        pool.Add(r);
                seat.Hand = ResourceBundle.Zero;
            }
            ShuffleInPlace(pool);
            int n = State.Seats.Count;
            for (int i = 0; i < pool.Count; i++)
                Give(State.Seats[i % n], pool[i], 1);
            AppendLog("All hands are pooled and dealt back evenly.");
        }

        private void MaybeAwakenGold()
        {
            if (!State.Config.GoldenDesert || State.GoldAwake || State.Round < 5)
                return;
            var desert = State.Board.Tiles.Values.FirstOrDefault(t => t.IsDesert);
            if (desert == null)
                return;
            desert.IsDesert = false;
            desert.IsGold = true;
            var numbers = new[] { 2, 3, 4, 5, 6, 8, 9, 10, 11, 12 };
            desert.NumberToken = numbers[State.PartyRng.Next(numbers.Length)];
            State.GoldAwake = true;
            State.EventPulseTiles.Add(desert.Coord);
            AppendLog($"The desert becomes gold on {desert.NumberToken}.");
        }

        public bool BeginMissedHarvestChoices()
        {
            if (!State.FirstHarvest)
                return false;
            var missed = Enumerable.Range(0, State.Seats.Count)
                .Where(i => i >= State.GotResourceThisRound.Count || !State.GotResourceThisRound[i])
                .ToList();
            State.FirstHarvest = false;
            if (missed.Count == 0)
                return false;
            State.EventChoiceKind = ChoiceMissedGain;
            State.PendingRoundEvent = true;
            BeginSeatChoices(missed);
            return true;
        }

        private MatchCommandResult ResolveEventChoice(MatchCommand c)
        {
            if (c.Seat != State.ActingSeat)
                return MatchCommandResult.Rejected("Not your pick.");
            switch (State.EventChoiceKind)
            {
                case ChoiceDemolish:
                    return ResolveDemolish(c);
                case ChoiceDev:
                    return ResolveDevPick(c);
                case ChoiceGold:
                    return ResolveGoldPick(c);
                default:
                    return ResolveGift(c);
            }
        }

        private MatchCommandResult ResolveDemolish(MatchCommand c)
        {
            var owner = MatchSeats.ToPlayerId(c.Seat);
            var v = VertexGraph.Canonicalize(c.Vertex);
            if (!State.Board.VertexBuildings.TryGetValue(v, out var b) || b.owner != owner)
                return MatchCommandResult.Rejected("Choose one of your buildings.");
            bool hasSettlement = CountSettlements(c.Seat) > 0;
            if (hasSettlement && b.type != BuildingType.Settlement)
                return MatchCommandResult.Rejected("Choose a settlement to destroy.");
            if (!hasSettlement && b.type != BuildingType.City)
                return MatchCommandResult.Rejected("Choose a city. It becomes a settlement.");
            if (b.type == BuildingType.City && !hasSettlement)
                State.Board.VertexBuildings[v] = (BuildingType.Settlement, owner);
            else
                State.Board.VertexBuildings.Remove(v);
            AppendLog($"{State.Seats[c.Seat].Name} loses a building.");
            RefreshVictoryPoints();
            return AdvanceEventChoice();
        }

        private MatchCommandResult ResolveDevPick(MatchCommand c)
        {
            var card = (MatchDevCard)c.Pick;
            if (card == MatchDevCard.VictoryPoint || !Enum.IsDefined(typeof(MatchDevCard), card)
                || (State.Config.Bans != null && State.Config.Bans.DevBanned(card)))
                return MatchCommandResult.Rejected("Choose a development card that is not a victory point.");
            State.Seats[c.Seat].NewDevCards.Add(card);
            AppendLog($"{State.Seats[c.Seat].Name} takes {card}.");
            return AdvanceEventChoice();
        }

        private MatchCommandResult ResolveGoldPick(MatchCommand c)
        {
            if (!AllResources.Contains(c.Receive))
                return MatchCommandResult.Rejected("Pick a resource.");
            Give(State.Seats[c.Seat], c.Receive, 1);
            State.GoldPicksLeft[c.Seat]--;
            AppendLog($"{State.Seats[c.Seat].Name} takes 1 {c.Receive} from gold.");
            if (State.GoldPicksLeft[c.Seat] > 0)
                return MatchCommandResult.Accepted;
            return AdvanceEventChoice();
        }

        private MatchCommandResult AdvanceEventChoice()
        {
            State.PickStep++;
            if (State.EventChoiceKind == ChoiceGold)
            {
                while (State.PickStep < State.PickOrder.Count && State.GoldPicksLeft[State.PickOrder[State.PickStep]] <= 0)
                    State.PickStep++;
            }
            if (State.PickStep < State.PickOrder.Count)
            {
                State.CurrentSeat = State.PickOrder[State.PickStep];
                return MatchCommandResult.Accepted;
            }
            State.PickOrder.Clear();
            State.PickStep = 0;
            int kind = State.EventChoiceKind;
            State.EventChoiceKind = ChoiceGift;
            if (kind == ChoiceGold)
            {
                State.Phase = MatchPhase.Main;
                State.CurrentSeat = State.GoldRollSeat;
                OfferFreeRoad();
                return MatchCommandResult.Accepted;
            }
            if (State.PendingRoundEvent)
            {
                State.PendingRoundEvent = false;
                State.Phase = MatchPhase.Roll;
                State.CurrentSeat = FirstSeat();
                if (EventsOn)
                    DrawEvent();
                return MatchCommandResult.Accepted;
            }
            State.Phase = MatchPhase.Roll;
            State.CurrentSeat = FirstSeat();
            return MatchCommandResult.Accepted;
        }
    }
}
