using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Core.Match
{
    public sealed partial class MatchController
    {
        public int FirstSeat() => State.TurnOrder.Count > 0 ? State.TurnOrder[0] : 0;

        public int NextSeat(int seat)
        {
            if (State.TurnOrder.Count == 0)
                return (seat + 1) % State.Seats.Count;
            int i = State.TurnOrder.IndexOf(seat);
            return State.TurnOrder[(i + 1) % State.TurnOrder.Count];
        }

        private void RollStartingOrder()
        {
            State.TurnOrder.Clear();
            State.TurnOrder.AddRange(RankByRoll(Enumerable.Range(0, State.Seats.Count).ToList()));
            AppendLog("Starting order: " + string.Join(", ", State.TurnOrder.Select(s => State.Seats[s].Name)) + ".");
            foreach (var line in State.OrderRolls)
                AppendLog(FormatOrderRoll(line));
        }

        public string OpeningRollText()
        {
            if (State.OrderRolls.Count == 0)
                return "";
            var lines = State.OrderRolls.Select((line, i) =>
                (i == 0 ? "Opening rolls: " : "Tie reroll: ") + FormatOrderRoll(line));
            string order = State.TurnOrder.Count == 0
                ? ""
                : " Order: " + string.Join(", ", State.TurnOrder.Select(s => State.Seats[s].Name)) + ".";
            return string.Join("  ", lines) + order;
        }

        public string FormatOrderRoll(string line) =>
            string.Join(", ", line.Split(',').Select(part =>
            {
                var bits = part.Trim().Split(':');
                int seat = int.Parse(bits[0]);
                return $"{State.Seats[seat].Name} rolled {bits[1]}";
            }));

        private List<int> RankByRoll(List<int> seats)
        {
            if (seats.Count <= 1)
                return seats;
            var rolls = seats.Select(seat => (seat, roll: State.Rng.RollDie())).ToList();
            State.OrderRolls.Add(string.Join(", ", rolls.Select(r => $"{r.seat}:{r.roll}")));
            var ranked = new List<int>();
            foreach (var group in rolls.GroupBy(r => r.roll).OrderByDescending(g => g.Key))
            {
                var tied = group.Select(r => r.seat).ToList();
                ranked.AddRange(tied.Count == 1 ? tied : RankByRoll(tied));
            }

            return ranked;
        }

        public const int ChoiceScout = 1;
        public const int ChoiceTithe = 2;

        public static readonly MatchDevCard[] OtherDevCards =
        {
            MatchDevCard.RoadBuilding, MatchDevCard.YearOfPlenty, MatchDevCard.Monopoly,
            MatchDevCard.Scout, MatchDevCard.HarbourDeed, MatchDevCard.Tithe, MatchDevCard.Festival,
            MatchDevCard.Watchtower, MatchDevCard.Mason, MatchDevCard.Courier, MatchDevCard.Joker
        };

        public static string DevCardText(MatchDevCard card) => card switch
        {
            MatchDevCard.Knight => "Move the robber and steal 1 card.",
            MatchDevCard.VictoryPoint => "Worth 1 victory point. It stays hidden until you win.",
            MatchDevCard.RoadBuilding => "Place 2 free roads or ships.",
            MatchDevCard.YearOfPlenty => "Take any 2 resources from the bank.",
            MatchDevCard.Monopoly => "Take every card of one resource from the other players.",
            MatchDevCard.Scout => "Look at the top 3 development cards. Put 2 on the bottom and 1 on top.",
            MatchDevCard.HarbourDeed => "All of your trades this turn are 2:1.",
            MatchDevCard.Tithe => "Every other player with 5 or more cards gives you 1 resource of their choice.",
            MatchDevCard.Festival => "Take 1 of each resource you do not hold.",
            MatchDevCard.Watchtower => "The robber cannot be placed next to your buildings until your next turn. If it is already on one of your tiles, it moves to the desert, or off the board if there is no desert.",
            MatchDevCard.Mason => "Spend any 4 resources to upgrade a settlement to a city.",
            MatchDevCard.Courier => "Draw 1 development card.",
            MatchDevCard.Joker => "At the start of your turn it becomes a random development card, never a victory point. It shows as a Joker and changes again next turn.",
            _ => ""
        };

        public bool CanPlayJoker(int seat)
        {
            if (seat != State.CurrentSeat || (State.Phase != MatchPhase.Main && State.Phase != MatchPhase.Roll))
                return false;
            var s = State.Seats[seat];
            return !s.PlayedDevCardThisTurn && s.DevCards.Contains(MatchDevCard.Joker) && s.JokerForms.Count > 0
                   && State.ActiveTrade == null;
        }

        private void BeginSeatTurn()
        {
            if (State.WatchtowerSeat == State.CurrentSeat)
                State.WatchtowerSeat = -1;
            TransformJokers(State.Current);
            if (State.Current.SecondJokerTurn >= 0 && State.TurnNumber >= State.Current.SecondJokerTurn)
            {
                GrantJoker(State.Current);
                State.Current.SecondJokerTurn = -1;
                AppendLog($"{State.Current.Name} draws the second Joker.");
            }
        }

        private void TransformJokers(MatchSeatState seat)
        {
            int n = seat.DevCards.Count(c => c == MatchDevCard.Joker);
            seat.JokerForms.Clear();
            var faces = OtherDevCards.Where(c => c != MatchDevCard.Joker).Concat(new[] { MatchDevCard.Knight })
                .Where(c => State.Config.Bans == null || !State.Config.Bans.DevBanned(c)).ToArray();
            if (faces.Length == 0)
                faces = new[] { MatchDevCard.Knight };
            for (int i = 0; i < n; i++)
            {
                var face = faces[State.Rng.Next(faces.Length)];
                seat.JokerForms.Add(face);
                AppendLog($"{seat.Name}'s Joker becomes {face} this turn.");
            }
        }

        private void GrantJoker(MatchSeatState seat)
        {
            int i = State.DevDeck.LastIndexOf(MatchDevCard.Joker);
            if (i >= 0)
                State.DevDeck.RemoveAt(i);
            seat.DevCards.Add(MatchDevCard.Joker);
        }

        private void ReceiveResources(MatchSeatState seat, ResourceType r, int n)
        {
            for (int i = 0; i < n; i++)
                ReceiveOne(seat, r);
        }

        private void ReceiveOne(MatchSeatState seat, ResourceType r)
        {
            if (State.EmptyCartSeat == seat.Index && State.TurnNumber <= State.EmptyCartUntil && State.EmptyCartLeft > 0)
            {
                State.EmptyCartLeft--;
                if (State.EmptyCartLeft <= 0)
                    State.EmptyCartSeat = -1;
                AppendLog($"Empty Cart blocks 1 {r} from {seat.Name}.");
                return;
            }

            if (State.DivertSeat == seat.Index && State.DivertAuthor >= 0)
            {
                int author = State.DivertAuthor;
                State.DivertSeat = -1;
                State.DivertAuthor = -1;
                AppendLog($"Divert: {seat.Name}'s {r} goes to {State.Seats[author].Name}.");
                ReceiveOne(State.Seats[author], r);
                return;
            }

            var hand = seat.Hand;
            hand.Add(r, 1);
            seat.Hand = hand;
            if (seat.Civilization == CivilizationId.GamblersDen && seat.GamblerRound != State.Round && State.Rng.Next(5) == 0)
            {
                seat.GamblerRound = State.Round;
                var bonus = seat.Hand;
                bonus.Add(r, 1);
                seat.Hand = bonus;
                AppendLog($"{seat.Name}'s Gamblers Den pays +1 {r}.");
            }
        }

        private void PayCityShare()
        {
            if (!PartyRules)
                return;
            foreach (var seat in State.Seats)
            {
                if (seat.Trait != MatchTraitId.CityShare)
                    continue;
                var r = AllResources[State.PartyRng.Next(AllResources.Length)];
                Give(seat, r, 1);
                AppendLog($"{seat.Name}'s City Share finds 1 {r}.");
            }
        }

        public bool WatchtowerBlocks(HexCoord hex) =>
            State.WatchtowerSeat >= 0 && TouchesSeat(hex, State.WatchtowerSeat);

        private MatchCommandResult PlayJoker(MatchCommand c)
        {
            if (!CanPlayJoker(c.Seat))
                return MatchCommandResult.Rejected("You can't play the Joker now.");
            var face = State.Current.JokerForms[0];
            var copy = c;
            _playingJoker = true;
            MatchCommandResult result;
            try
            {
                result = PlayDevCard(copy, face);
            }
            finally
            {
                _playingJoker = false;
            }

            if (!result.Ok)
                return result;
            State.Current.DevCards.Remove(MatchDevCard.Joker);
            if (State.Current.JokerForms.Count > 0)
                State.Current.JokerForms.RemoveAt(0);
            return result;
        }

        private MatchCommandResult PlayNewDevCard(MatchCommand c, MatchDevCard card)
        {
            var seat = State.Current;
            switch (card)
            {
                case MatchDevCard.Scout:
                {
                    int take = Math.Min(3, State.DevDeck.Count);
                    if (take == 0)
                        return MatchCommandResult.Rejected("The development deck is empty.");
                    State.ScoutPeek.Clear();
                    for (int i = 0; i < take; i++)
                        State.ScoutPeek.Add(State.DevDeck[State.DevDeck.Count - 1 - i]);
                    State.ChoiceSeat = c.Seat;
                    State.CardChoiceKind = ChoiceScout;
                    State.CardChoiceResume = State.Phase;
                    State.Phase = MatchPhase.CardChoice;
                    AppendLog($"{seat.Name} played Scout and looks at the top {take} development cards.");
                    return MatchCommandResult.Accepted;
                }
                case MatchDevCard.HarbourDeed:
                    State.HarbourDeedSeat = c.Seat;
                    AppendLog($"{seat.Name} played Harbour Deed. Their trades are 2:1 this turn.");
                    return MatchCommandResult.Accepted;
                case MatchDevCard.Tithe:
                {
                    var payers = State.Seats.Where(s => s.Index != c.Seat && s.Hand.Total >= 5).Select(s => s.Index).ToList();
                    if (payers.Count == 0)
                    {
                        AppendLog($"{seat.Name} played Tithe. Nobody holds 5 cards.");
                        return MatchCommandResult.Accepted;
                    }

                    State.PickOrder.Clear();
                    State.PickOrder.AddRange(payers);
                    State.PickStep = 0;
                    State.ChoiceSeat = payers[0];
                    State.CardChoiceKind = ChoiceTithe;
                    State.CardChoiceResume = State.Phase;
                    State.Phase = MatchPhase.CardChoice;
                    AppendLog($"{seat.Name} played Tithe.");
                    return MatchCommandResult.Accepted;
                }
                case MatchDevCard.Festival:
                    foreach (var r in AllResources)
                        if (seat.Hand[r] == 0)
                            Give(seat, r, 1);
                    AppendLog($"{seat.Name} played Festival.");
                    return MatchCommandResult.Accepted;
                case MatchDevCard.Watchtower:
                    State.WatchtowerSeat = c.Seat;
                    if (State.Board.RobberTile.HasValue && TouchesSeat(State.Board.RobberTile.Value, c.Seat))
                    {
                        var desert = State.Board.Tiles.Values.FirstOrDefault(t => t.IsDesert);
                        if (desert != null)
                            State.Board.PlaceRobber(desert.Coord);
                        else
                            State.Board.ClearRobber();
                    }

                    AppendLog($"{seat.Name} played Watchtower.");
                    return MatchCommandResult.Accepted;
                case MatchDevCard.Mason:
                {
                    var v = VertexGraph.Canonicalize(c.Vertex);
                    if (CountCities(c.Seat) >= BuildingPieceLimits.MaxCities)
                        return MatchCommandResult.Rejected("No cities left.");
                    if (!_placement.CanUpgradeToCity(State.Board, v, seat.Owner))
                        return MatchCommandResult.Rejected("Upgrade one of your settlements.");
                    if (!CanUpgradeCityNow(c.Seat))
                        return MatchCommandResult.Rejected("Build one more settlement before upgrading to a city.");
                    if (c.Offer.Total != 4 || !seat.Hand.CanAfford(c.Offer))
                        return MatchCommandResult.Rejected("Mason spends any 4 resources.");
                    var hand = seat.Hand;
                    hand.Pay(c.Offer);
                    seat.Hand = hand;
                    State.Board.VertexBuildings[v] = (BuildingType.City, seat.Owner);
                    RecordLeaderBuild(seat, LeaderBuild.City);
                    AppendLog($"{seat.Name} played Mason and built a city.");
                    PayCityShare();
                    return MatchCommandResult.Accepted;
                }
                case MatchDevCard.Courier:
                    if (State.DevDeck.Count == 0)
                        return MatchCommandResult.Rejected("The development deck is empty.");
                    var drawn = State.DevDeck[State.DevDeck.Count - 1];
                    State.DevDeck.RemoveAt(State.DevDeck.Count - 1);
                    seat.NewDevCards.Add(drawn);
                    AppendLog($"{seat.Name} played Courier and drew a development card.");
                    return MatchCommandResult.Accepted;
                default:
                    return MatchCommandResult.Rejected($"You can't play {card} now.");
            }
        }

        private MatchCommandResult ResolveCardChoice(MatchCommand c)
        {
            if (c.Seat != State.ChoiceSeat)
                return MatchCommandResult.Rejected("Not your choice.");
            if (State.CardChoiceKind == ChoiceScout)
            {
                if (c.Pick < 0 || c.Pick >= State.ScoutPeek.Count)
                    return MatchCommandResult.Rejected("Choose which card stays on top.");
                var keep = State.ScoutPeek[c.Pick];
                var bottom = State.ScoutPeek.Where((_, i) => i != c.Pick).ToList();
                for (int i = 0; i < State.ScoutPeek.Count; i++)
                    State.DevDeck.RemoveAt(State.DevDeck.Count - 1);
                for (int i = bottom.Count - 1; i >= 0; i--)
                    State.DevDeck.Insert(0, bottom[i]);
                State.DevDeck.Add(keep);
                State.ScoutPeek.Clear();
                State.ChoiceSeat = -1;
                State.Phase = State.CardChoiceResume;
                AppendLog($"{State.Seats[c.Seat].Name} puts 1 Scout card on top and the rest on the bottom.");
                return MatchCommandResult.Accepted;
            }

            if (State.CardChoiceKind == ChoiceTithe)
            {
                var payer = State.Seats[c.Seat];
                if (payer.Hand[c.Receive] <= 0)
                    return MatchCommandResult.Rejected("Give a resource you hold.");
                Give(payer, c.Receive, -1);
                Give(State.Current, c.Receive, 1);
                AppendLog($"{payer.Name} gives 1 {c.Receive} as Tithe.");
                State.PickStep++;
                if (State.PickStep >= State.PickOrder.Count)
                {
                    State.ChoiceSeat = -1;
                    State.Phase = State.CardChoiceResume;
                }
                else
                    State.ChoiceSeat = State.PickOrder[State.PickStep];
                return MatchCommandResult.Accepted;
            }

            return MatchCommandResult.Rejected("Nothing to choose.");
        }
    }
}
