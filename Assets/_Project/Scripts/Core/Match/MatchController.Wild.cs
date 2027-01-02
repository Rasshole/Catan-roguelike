using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Yield;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Core.Match
{
    /// <summary>Permanent events, calm events, and the newer sabotage cards.</summary>
    public sealed partial class MatchController
    {
        private int FullRoundUntil() => State.TurnNumber + State.Seats.Count;

        private void ExpireTimedEffects()
        {
            if (State.ActiveBlight != null && State.TurnNumber >= State.BlightUntil)
                State.ActiveBlight = null;
            if (State.ClosedHarbourSeat >= 0 && State.TurnNumber >= State.ClosedHarbourUntil)
                State.ClosedHarbourSeat = -1;
            if (State.BlockedCitySeat >= 0 && State.TurnNumber >= State.BlockedCityUntil)
                State.BlockedCitySeat = -1;
            if (State.EmptyCartSeat >= 0 && State.TurnNumber > State.EmptyCartUntil)
            {
                State.EmptyCartSeat = -1;
                State.EmptyCartLeft = 0;
            }
            if (State.WatchtowerSeat >= 0 && State.CurrentSeat == State.WatchtowerSeat && State.Phase == MatchPhase.Roll
                && State.TurnNumber > 0)
            {
                // Cleared at the start of the watchtower player's next turn, in BeginSeatTurn.
            }
        }

        public bool CanUpgradeCityNow(int seat)
        {
            if (!State.SettlementGate)
                return true;
            if (seat < State.SettlementsAtGate.Count && CountSettlements(seat) > State.SettlementsAtGate[seat])
                return true;
            return !ValidSettlements(seat).Any();
        }

        private void ApplyEmptyCart(ResourceBundle[] gains)
        {
            // Empty Cart now blocks the next resources the target receives, in ReceiveResources.
        }

        private void TryAutoWildSeven()
        {
            if (!State.WildSeven || State.Phase != MatchPhase.MoveRobber)
                return;
            int roller = State.CurrentSeat;
            var tiles = State.Board.Tiles.Values
                .Where(t => t.Coord != State.Board.RobberTile && !IsFishingGround(t.Coord) && !TouchesSeat(t.Coord, roller))
                .OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R).ToList();
            if (tiles.Count == 0)
                return;
            var hex = tiles[State.PartyRng.Next(tiles.Count)].Coord;
            State.Board.PlaceRobber(hex);
            var victims = RobberVictims(roller, hex).ToList();
            if (victims.Count > 0)
                StealOne(roller, victims[State.PartyRng.Next(victims.Count)], "Wild Seven");
            State.RobberFromSeven = false;
            State.Phase = State.ResumePhase;
            State.ResumePhase = MatchPhase.Main;
            AppendLog($"Wild Seven: the robber jumps to a random tile and steals a random card.");
        }

        private bool TouchesSeat(HexCoord hex, int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            for (int c = 0; c < 6; c++)
            {
                var v = VertexGraph.Canonicalize(new Vertex(hex, c));
                if (State.Board.VertexBuildings.TryGetValue(v, out var b) && b.owner == owner)
                    return true;
            }
            return false;
        }

        private EventId PickSpecialEvent()
        {
            var pool = new List<EventId>
            {
                EventId.ResourceSwap, EventId.NumberSwap, EventId.WildSeven, EventId.BrokenRoads,
                EventId.SilentResource, EventId.FreeDevelopment, EventId.RobberHangover, EventId.OpenHarbours,
                EventId.RerollNumber, EventId.CostlyDevelopment, EventId.CheapDevelopment,
                EventId.SettlementFirst, EventId.HotNumbers
            };
            pool.Add(EventId.LongRoadEight);
            pool.Add(EventId.ArmyFour);
            pool.Add(EventId.HarbourFour);
            pool.Add(EventId.CostlySettlements);
            pool.Add(EventId.CostlyCities);
            pool.Add(EventId.RobberOffReds);
            pool.Add(EventId.NoSevens);
            pool.Add(EventId.HighFish);
            // Crazier events are rarer, and Great Reshuffle only after turn 6.
            pool.RemoveAll(id => State.Config.Bans != null && State.Config.Bans.EventBanned(id));
            if (State.PartyRng.Next(6) == 0)
            {
                var big = new List<EventId> { EventId.Demolish, EventId.ClockwiseFields, EventId.SharedHands, EventId.PickDevelopment };
                if (State.TurnNumber > 6)
                    big.Add(EventId.GreatReshuffle);
                big.RemoveAll(id => State.Config.Bans != null && State.Config.Bans.EventBanned(id));
                if (big.Count > 0)
                    return big[State.PartyRng.Next(big.Count)];
            }
            if (State.TurnNumber > 6 && State.PartyRng.Next(12) == 0
                && (State.Config.Bans == null || !State.Config.Bans.EventBanned(EventId.GreatReshuffle)))
                return EventId.GreatReshuffle;
            if (pool.Count == 0)
                return State.ActiveEvent;
            return pool[State.PartyRng.Next(pool.Count)];
        }

        private void ApplySpecialEvent(EventId id)
        {
            if (ApplyMoreEvent(id))
                return;
            switch (id)
            {
                case EventId.SharedGift:
                    BeginEventChoice();
                    break;
                case EventId.TwoForOne:
                    OpenCalmTrade(2);
                    break;
                case EventId.OneForOne:
                    OpenCalmTrade(1);
                    break;
                case EventId.ResourceSwap:
                    SwapResources();
                    break;
                case EventId.NumberSwap:
                    SwapNumbers();
                    break;
                case EventId.WildSeven:
                    State.WildSeven = true;
                    break;
                case EventId.BrokenRoads:
                    BreakOneRoadEach();
                    break;
                case EventId.SilentResource:
                    State.SilentResource = AllResources[State.PartyRng.Next(AllResources.Length)];
                    AppendLog($"{State.SilentResource} produces nothing this round.");
                    break;
                case EventId.FreeDevelopment:
                    DealFreeDevelopment();
                    break;
                case EventId.RobberHangover:
                    State.RobberHangover = true;
                    break;
                case EventId.OpenHarbours:
                    State.HarboursOpenThree = true;
                    break;
                case EventId.RerollNumber:
                    RerollOneNumber();
                    break;
                case EventId.CostlyDevelopment:
                    State.DevCostDelta = 1;
                    State.DevCostResource = AllResources[State.PartyRng.Next(AllResources.Length)];
                    AppendLog($"Development cards cost 1 extra {State.DevCostResource}.");
                    break;
                case EventId.CheapDevelopment:
                    CheapenDevelopment();
                    break;
                case EventId.SettlementFirst:
                    State.SettlementGate = true;
                    State.SettlementsAtGate = State.Seats.Select(s => CountSettlements(s.Index)).ToList();
                    break;
                case EventId.HotNumbers:
                    SwapHotNumbers();
                    break;
                case EventId.GreatReshuffle:
                    GreatReshuffle();
                    break;
            }
        }

        private void BeginEventChoice()
        {
            State.PickOrder.Clear();
            for (int i = 0; i < State.Seats.Count; i++)
                State.PickOrder.Add(i);
            State.PickStep = 0;
            State.Phase = MatchPhase.EventChoice;
            State.CurrentSeat = State.PickOrder[0];
        }

        private void OpenCalmTrade(int ratio)
        {
            State.CalmTradeRatio = ratio;
            State.CalmTradeUsed = State.Seats.Select(_ => false).ToList();
        }

        private bool Swappable(HexTileData tile) =>
            !tile.IsDesert && !tile.IsFishTile && tile.NumberToken.HasValue
            && tile.NumberToken != 2 && tile.NumberToken != 3 && tile.NumberToken != 11 && tile.NumberToken != 12;

        private void SwapResources()
        {
            var tiles = State.Board.Tiles.Values.Where(Swappable).ToList();
            var resources = tiles.Select(t => t.Resource).Distinct().OrderBy(r => (int)r).ToList();
            if (resources.Count < 2)
                return;
            var a = resources[State.PartyRng.Next(resources.Count)];
            var rest = resources.Where(r => r != a).ToList();
            var b = rest[State.PartyRng.Next(rest.Count)];
            foreach (var tile in tiles)
            {
                if (tile.Resource == a) tile.Resource = b;
                else if (tile.Resource == b) tile.Resource = a;
                else continue;
                State.EventPulseTiles.Add(tile.Coord);
            }
            AppendLog($"{a} and {b} swap on the board.");
        }

        private void SwapNumbers()
        {
            var tiles = State.Board.Tiles.Values.Where(Swappable).ToList();
            var numbers = tiles.Select(t => t.NumberToken.Value).Distinct().OrderBy(n => n).ToList();
            if (numbers.Count < 2)
                return;
            int a = numbers[State.PartyRng.Next(numbers.Count)];
            var rest = numbers.Where(n => n != a).ToList();
            int b = rest[State.PartyRng.Next(rest.Count)];
            foreach (var tile in tiles)
            {
                if (tile.NumberToken == a) tile.NumberToken = b;
                else if (tile.NumberToken == b) tile.NumberToken = a;
                else continue;
                State.EventPulseTiles.Add(tile.Coord);
            }
            AppendLog($"Numbers {a} and {b} swap.");
        }

        private void BreakOneRoadEach()
        {
            foreach (var seat in State.Seats)
            {
                var roads = WashableRoads(seat.Index).ToList();
                if (roads.Count == 0)
                    continue;
                var edge = roads[State.PartyRng.Next(roads.Count)];
                State.Board.DisabledRoads.Add(edge);
                State.WashedRoads.Add(new MatchWashedRoad { Edge = edge, Owner = seat.Index, Round = State.Round });
                AppendLog($"{seat.Name}'s road is broken and must be repaired.");
            }
            RefreshVictoryPoints();
        }

        private void DealFreeDevelopment()
        {
            foreach (var seat in State.Seats)
            {
                if (State.DevDeck.Count == 0)
                    break;
                var card = State.DevDeck[State.DevDeck.Count - 1];
                State.DevDeck.RemoveAt(State.DevDeck.Count - 1);
                seat.NewDevCards.Add(card);
            }
        }

        private void RerollOneNumber()
        {
            var tiles = State.Board.Tiles.Values
                .Where(t => !t.IsDesert && !t.IsFishTile && t.NumberToken.HasValue)
                .OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R).ToList();
            if (tiles.Count == 0)
                return;
            var tile = tiles[State.PartyRng.Next(tiles.Count)];
            int old = tile.NumberToken.Value;
            var pool = new[] { 2, 3, 4, 5, 6, 8, 9, 10, 11, 12 }.Where(n => n != old).ToList();
            tile.NumberToken = pool[State.PartyRng.Next(pool.Count)];
            State.EventTile = tile.Coord;
            State.EventPulseTiles.Add(tile.Coord);
            AppendLog($"A {old} is rerolled to {tile.NumberToken}.");
        }

        private void CheapenDevelopment()
        {
            var cost = MatchCivRules.DevCardCost(State.Seats[0].Civilization, State.Seats[0].Trait, State.Seats[0].LeaderProgress);
            var paid = AllResources.Where(r => cost[r] > 0).ToList();
            if (paid.Count == 0)
                paid = AllResources.ToList();
            State.DevCostDelta = -1;
            State.DevCostResource = paid[State.PartyRng.Next(paid.Count)];
            AppendLog($"Development cards cost 1 less {State.DevCostResource}.");
        }

        private void SwapHotNumbers()
        {
            var hot = State.Board.Tiles.Values
                .Where(t => !t.IsFishTile && t.NumberToken.HasValue && NumberTokenLibrary.IsRedNumber(t.NumberToken.Value))
                .OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R).ToList();
            var others = State.Board.Tiles.Values
                .Where(t => !t.IsFishTile && t.NumberToken.HasValue && !NumberTokenLibrary.IsRedNumber(t.NumberToken.Value))
                .OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R).ToList();
            foreach (var tile in hot)
            {
                if (others.Count == 0)
                    break;
                int i = State.PartyRng.Next(others.Count);
                var other = others[i];
                others.RemoveAt(i);
                int a = tile.NumberToken.Value;
                tile.NumberToken = other.NumberToken;
                other.NumberToken = a;
                State.EventPulseTiles.Add(tile.Coord);
                State.EventPulseTiles.Add(other.Coord);
            }
            AppendLog("Every 6 and 8 swaps with another number.");
        }

        private void GreatReshuffle()
        {
            var land = State.Board.Tiles.Values.Where(t => !t.IsDesert && !t.IsFishTile).OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R).ToList();
            var resources = land.Select(t => t.Resource).ToList();
            var numbers = land.Where(t => t.NumberToken.HasValue).Select(t => t.NumberToken.Value).ToList();
            ShuffleInPlace(resources);
            ShuffleInPlace(numbers);
            int n = 0;
            foreach (var tile in land)
            {
                tile.Resource = resources[n];
                if (tile.NumberToken.HasValue && n < numbers.Count)
                    tile.NumberToken = numbers[n];
                State.EventPulseTiles.Add(tile.Coord);
                n++;
            }

            var fish = State.Board.Tiles.Values.Where(t => t.IsFishTile && t.NumberToken.HasValue)
                .Concat(State.Board.SeaFishGrounds.Values.Where(t => t.NumberToken.HasValue))
                .OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R).ToList();
            var fishNumbers = fish.Select(t => t.NumberToken.Value).ToList();
            ShuffleInPlace(fishNumbers);
            for (int i = 0; i < fish.Count; i++)
            {
                fish[i].NumberToken = fishNumbers[i];
                State.EventPulseTiles.Add(fish[i].Coord);
            }
            AppendLog("The board is reshuffled. Harbours and fish tokens stay put.");
        }

        private void ShuffleInPlace<T>(List<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = State.PartyRng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        private MatchCommandResult ResolveChoice(MatchCommand c)
        {
            if (State.Phase == MatchPhase.EventChoice)
                return ResolveEventChoice(c);
            if (State.Phase == MatchPhase.SabotageChoice)
                return ResolveSabotageChoice(c);
            if (State.Phase == MatchPhase.CardChoice)
                return ResolveCardChoice(c);
            return MatchCommandResult.Rejected("Nothing to choose.");
        }

        private MatchCommandResult ResolveGift(MatchCommand c)
        {
            if (c.Seat != State.ActingSeat)
                return MatchCommandResult.Rejected("Not your pick.");
            if (!AllResources.Contains(c.Receive))
                return MatchCommandResult.Rejected("Pick a resource.");
            Give(State.Seats[c.Seat], c.Receive, 1);
            AppendLog($"{State.Seats[c.Seat].Name} takes 1 {c.Receive}.");
            return AdvanceEventChoice();
        }

        private MatchCommandResult ResolveSabotageChoice(MatchCommand c)
        {
            if (c.Seat != State.ChoiceSeat)
                return MatchCommandResult.Rejected("Not your choice.");
            if (State.ChoiceKind == MatchSabotageKind.Toll)
            {
                if (c.Receive != ResourceType.Wood && c.Receive != ResourceType.Brick)
                    return MatchCommandResult.Rejected("Pay Wood or Brick.");
                var target = State.Seats[c.Seat];
                if (target.Hand[c.Receive] <= 0)
                    return MatchCommandResult.Rejected($"You have no {c.Receive}.");
                Give(target, c.Receive, -1);
                Give(State.Seats[State.ChoiceAuthor], c.Receive, 1);
                AppendLog($"{target.Name} pays 1 {c.Receive} to {State.Seats[State.ChoiceAuthor].Name}.");
            }
            else if (State.ChoiceKind == MatchSabotageKind.Spy)
            {
                var target = State.Seats[State.SpyTarget];
                if (target.Hand[c.Receive] <= 0)
                    return MatchCommandResult.Rejected("Pick a card they hold.");
                Give(target, c.Receive, -1);
                Give(State.Seats[c.Seat], c.Receive, 1);
                AppendLog($"{State.Seats[c.Seat].Name} spies and takes 1 {c.Receive}.");
            }
            else
                return MatchCommandResult.Rejected("Unknown choice.");

            State.ChoiceSeat = -1;
            State.ChoiceKind = MatchSabotageKind.None;
            State.SpyTarget = -1;
            State.Phase = MatchPhase.Main;
            return MatchCommandResult.Accepted;
        }
    }
}
