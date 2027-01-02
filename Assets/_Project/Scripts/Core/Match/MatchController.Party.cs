using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Core.Match
{
    /// <summary>
    /// v136 party rules (pass-and-play step 4): civ pick before placement, secret quest + trait pick after placement
    /// (last placer first), civ/trait rule modifiers and an event card each round. Only active when
    /// <see cref="MatchConfig.PartyRules"/> is on; every random draw uses <see cref="MatchState.PartyRng"/>.
    /// </summary>
    public sealed partial class MatchController
    {
        /// <summary>v159: traits are chosen at the start of round 3 (State.Round == 2, display Round 3).</summary>
        public const int TraitPickRound = 2;
        /// <summary>v165: from round 8 (State.Round >= 7), Prospector also triggers on other players' rolls.</summary>
        public const int ProspectorAnyTurnRound = 7;

        /// <summary>v160: Sun Kingdom cannot pair with Tough Hide, and Forest Folk cannot pair with Road Crew.</summary>
        public static bool IsTraitAllowedFor(CivilizationId civ, MatchTraitId trait) =>
            !(civ == CivilizationId.SunKingdom && trait == MatchTraitId.ToughHide)
            && !(civ == CivilizationId.ForestFolk && trait == MatchTraitId.RoadCrew);

        private bool _questsRevealed;

        // ---------- civ pick ----------

        /// <summary>v143: with shenanigans off the ballot, auction and chaos cards stay out of the deck.</summary>
        private IEnumerable<EventId> EventPool() =>
            MatchPartyLibrary.Events.Select(e => e.Id)
                .Where(id => !IsSpecialEvent(id))
                .Where(id => State.Config.Bans == null || !State.Config.Bans.EventBanned(id));

        internal static bool IsSpecialEvent(EventId id) => id switch
        {
            EventId.ResourceSwap or EventId.NumberSwap or EventId.WildSeven or EventId.BrokenRoads
                or EventId.SilentResource or EventId.FreeDevelopment or EventId.RobberHangover
                or EventId.OpenHarbours or EventId.RerollNumber or EventId.CostlyDevelopment
                or EventId.CheapDevelopment or EventId.SettlementFirst or EventId.HotNumbers
                or             EventId.GreatReshuffle or EventId.LongRoadEight or EventId.ArmyFour or EventId.HarbourFour
                or EventId.CostlySettlements or EventId.CostlyCities or EventId.RobberOffReds
                or EventId.NoSevens or EventId.HighFish
                or EventId.Demolish or EventId.ClockwiseFields or EventId.SharedHands
                or EventId.PickDevelopment => true,
            _ => false
        };

        internal static bool IsBigEvent(EventId id) =>
            id is EventId.Demolish or EventId.ClockwiseFields or EventId.SharedHands
                or EventId.PickDevelopment or EventId.GreatReshuffle;

        private void BeginCivPick()
        {
            // Shuffle the full pool so later party draws keep the same random sequence, then drop unavailable leaders.
            State.CivDeck.AddRange(Shuffled(CivilizationLibrary.Pool.Select(c => c.Id))
                .Where(c => CivilizationLibrary.IsAvailable(c, State.Config.Fishermen))
                .Where(c => !State.Config.Bans.LeaderBanned(c)));
            State.QuestDeck.AddRange(Shuffled(MatchPartyLibrary.Quests.Select(q => q.Id).Where(q => !State.Config.Bans.QuestBanned(q))));
            State.TraitDeck.AddRange(Shuffled(MatchPartyLibrary.Traits.Select(t => t.Id).Where(t => MatchBanRules.TraitAllowed(State.Config.Bans, t))));
            State.EventDeck.AddRange(Shuffled(EventPool()));
            State.EventDeckNatural = State.EventDeck.Count;
            State.PickOrder.Clear();
            for (int i = 0; i < State.Seats.Count; i++)
                State.PickOrder.Add(i);
            State.PickStep = 0;
            State.Phase = MatchPhase.CivPick;
            State.CurrentSeat = State.PickOrder[0];
            DealCivOffer(State.Current);
            AppendLog("Each player picks a civilization in secret.");
        }

        private List<T> Shuffled<T>(IEnumerable<T> items)
        {
            var list = items.ToList();
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = State.PartyRng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }

            return list;
        }

        /// <summary>v153: remove Sea Folk from a match without Fishermen, replacing any stale choice or offer.</summary>
        private void EnforceCivilizationAvailability()
        {
            if (IsDisplayOnly || !PartyRules || State.Config.Fishermen)
                return;
            if (!State.CivDeck.Contains(CivilizationId.SeaFolk)
                && !State.Seats.Any(s => s.Civilization == CivilizationId.SeaFolk
                                         || s.CivOffer.Contains(CivilizationId.SeaFolk)))
                return;

            State.CivDeck.RemoveAll(c => c == CivilizationId.SeaFolk);
            foreach (var seat in State.Seats)
            {
                if (seat.Civilization == CivilizationId.SeaFolk)
                {
                    var candidates = UnusedCivilizations(seat);
                    if (candidates.Count > 0)
                    {
                        // Use the deck order already shuffled by the host: deterministic and no extra random draw.
                        var replacement = State.CivDeck.FirstOrDefault(c => candidates.Contains(c));
                        if (replacement == CivilizationId.None)
                            replacement = candidates[0];
                        State.CivDeck.Remove(replacement);
                        seat.Civilization = replacement;
                        seat.LeaderProgress = 0;
                        AppendLog("A civilization was replaced because Fishermen of Catan is off.");
                    }
                }

                for (int i = 0; i < seat.CivOffer.Count; i++)
                {
                    if (seat.CivOffer[i] != CivilizationId.SeaFolk)
                        continue;
                    var candidates = UnusedCivilizations(seat);
                    var replacement = State.CivDeck.FirstOrDefault(c => candidates.Contains(c));
                    if (replacement == CivilizationId.None && candidates.Count > 0)
                        replacement = candidates[0];
                    if (replacement == CivilizationId.None)
                    {
                        seat.CivOffer.RemoveAt(i--);
                        continue;
                    }
                    State.CivDeck.Remove(replacement);
                    seat.CivOffer[i] = replacement;
                }
            }
        }

        private List<CivilizationId> UnusedCivilizations(MatchSeatState seat)
        {
            var used = new HashSet<CivilizationId>();
            foreach (var s in State.Seats)
            {
                used.Add(s.Civilization);
                foreach (var c in s.CivOffer)
                    used.Add(c);
            }
            return CivilizationLibrary.Available(false).Select(c => c.Id).Where(c => !used.Contains(c)).ToList();
        }

        private void DealCivOffer(MatchSeatState seat)
        {
            seat.CivOffer.Clear();
            if (!State.Config.Fishermen)
                State.CivDeck.RemoveAll(c => !CivilizationLibrary.IsAvailable(c, false));
            int n = System.Math.Min(MatchPartyLibrary.CivOfferSize, State.CivDeck.Count);
            seat.CivOffer.AddRange(State.CivDeck.Take(n));
            State.CivDeck.RemoveRange(0, n);
        }

        private MatchCommandResult PickCivilization(MatchCommand c)
        {
            if (State.Phase != MatchPhase.CivPick)
                return MatchCommandResult.Rejected("Not picking civilizations now.");
            var seat = State.Seats[c.Seat];
            var civ = (CivilizationId)c.Pick;
            if (!CivilizationLibrary.IsAvailable(civ, State.Config.Fishermen))
                return MatchCommandResult.Rejected("The Sea Folk are only available with Fishermen of Catan.");
            if (!seat.CivOffer.Contains(civ))
                return MatchCommandResult.Rejected("Pick one of the offered civilizations.");
            seat.Civilization = civ;
            State.CivDeck.AddRange(seat.CivOffer.Where(o => o != civ
                && CivilizationLibrary.IsAvailable(o, State.Config.Fishermen)));
            seat.CivOffer.Clear();

            State.PickStep++;
            if (State.PickStep >= State.PickOrder.Count)
            {
                AppendLog("Civilizations: " + string.Join(", ", State.Seats.Select(s =>
                    $"{s.Name} – {CivilizationLibrary.Get(s.Civilization)?.Name}")) + ".");
                State.Phase = MatchPhase.SetupSettlement;
                State.CurrentSeat = State.SetupOrder[0];
                AppendLog($"{State.Current.Name} places a settlement.");
            }
            else
            {
                State.CurrentSeat = State.PickOrder[State.PickStep];
                DealCivOffer(State.Current);
            }

            return MatchCommandResult.Accepted;
        }

        // ---------- quest + trait pick ----------

        private void BeginQuestPick()
        {
            // Reverse placement order: the last seat of the first placement round picks first (compensation).
            State.PickOrder.Clear();
            for (int i = State.Seats.Count - 1; i >= 0; i--)
                State.PickOrder.Add(i);
            State.PickStep = 0;
            State.Phase = MatchPhase.QuestPick;
            State.CurrentSeat = State.PickOrder[0];
            DealQuestOffer(State.Current);
            AppendLog("Setup complete. Secret quests are dealt – last placer picks first.");
        }

        private void DealQuestOffer(MatchSeatState seat)
        {
            int idx = seat.Index;
            var deck = State.QuestDeck;
            var defs = deck.Select(MatchPartyLibrary.Quest).Where(q => q != null && !q.IsComplete(this, idx)).ToList();
            var plausible = defs.Where(q => q.Plausible(this, idx)).ToList();
            var chosen = new List<MatchQuestDefinition>();

            void Take(IEnumerable<MatchQuestDefinition> from)
            {
                var q = from.FirstOrDefault(x => !chosen.Contains(x));
                if (q != null && chosen.Count < MatchPartyLibrary.QuestOfferSize)
                    chosen.Add(q);
            }

            // One pool: offer the next fitting quests, with no easier/harder split.
            Take(plausible);
            while (chosen.Count < MatchPartyLibrary.QuestOfferSize && defs.Any(q => !chosen.Contains(q)))
                Take(defs);

            seat.QuestOffer.Clear();
            seat.QuestOffer.AddRange(chosen
                .OrderBy(q => q.Plausible(this, idx) ? 0 : 1)
                .ThenBy(q => deck.IndexOf(q.Id))
                .Select(q => q.Id));
            foreach (var q in seat.QuestOffer)
                deck.Remove(q);

        }

        private MatchCommandResult PickQuest(MatchCommand c)
        {
            if (State.Phase != MatchPhase.QuestPick)
                return MatchCommandResult.Rejected("Not picking quests now.");
            var seat = State.Seats[c.Seat];
            var quest = (MatchQuestId)c.Pick;
            if (!seat.QuestOffer.Contains(quest))
                return MatchCommandResult.Rejected("Pick one of the offered quests.");
            seat.Quest = quest;
            State.QuestDeck.AddRange(seat.QuestOffer.Where(q => q != quest));
            seat.QuestOffer.Clear();
            AppendLog($"{seat.Name} chose a secret quest.");
            State.PickStep++;
            if (State.PickStep >= State.PickOrder.Count)
            {
                State.CurrentSeat = 0;
                State.TurnNumber = 1;
                State.Phase = MatchPhase.Roll;
                AppendLog($"Quests chosen. {State.Current.Name} rolls first.");
                BeginSeatTurn();
                // v142 seat-edge compensation: the sims show the first seat losing ~3 points of win rate (it gets the
                // last pick of the setup snake's second round), so it takes 1 card of its scarcest resource.
                var first = State.Seats[0];
                var bonus = LeastHeld(first.Hand);
                Give(first, bonus, 1);
                AppendLog($"{first.Name} takes 1 {bonus} for going first.");
            }
            else
            {
                State.CurrentSeat = State.PickOrder[State.PickStep];
                DealQuestOffer(State.Current);
            }

            return MatchCommandResult.Accepted;
        }

        // ---------- v159: round 3 trait pick ----------

        private void BeginTraitPick()
        {
            State.PickOrder.Clear();
            for (int i = 0; i < State.Seats.Count; i++)
                State.PickOrder.Add(i);
            State.PickStep = 0;
            State.Phase = MatchPhase.TraitPick;
            State.CurrentSeat = State.PickOrder[0];
            DealTraitOffer(State.Current);
            AppendLog("Round 3: each player picks a trait.");
        }

        private void DealTraitOffer(MatchSeatState seat)
        {
            seat.TraitOffer.Clear();
            for (int i = 0; i < State.TraitDeck.Count && seat.TraitOffer.Count < MatchPartyLibrary.TraitOfferSize; i++)
            {
                var t = State.TraitDeck[i];
                if (!IsTraitAllowedFor(seat.Civilization, t))
                    continue;
                seat.TraitOffer.Add(t);
                State.TraitDeck.RemoveAt(i);
                i--;
            }
        }

        private MatchCommandResult PickTrait(MatchCommand c)
        {
            if (State.Phase != MatchPhase.TraitPick)
                return MatchCommandResult.Rejected("Not picking traits now.");
            var seat = State.Seats[c.Seat];
            var trait = (MatchTraitId)c.Pick;
            if (!seat.TraitOffer.Contains(trait) || !IsTraitAllowedFor(seat.Civilization, trait))
                return MatchCommandResult.Rejected("Pick one of the offered traits.");
            seat.Trait = trait;
            State.TraitDeck.AddRange(seat.TraitOffer.Where(t => t != trait));
            seat.TraitOffer.Clear();
            if (trait == MatchTraitId.HeadStart)
            {
                Give(seat, ResourceType.Wood, 1);
                Give(seat, ResourceType.Brick, 1);
                Give(seat, ResourceType.Wheat, 1);
                Give(seat, ResourceType.Sheep, 1);
                Give(seat, ResourceType.Stone, 1);
            }

            if (trait == MatchTraitId.Quartermaster)
                TryQuartermasterGrain(seat);
            if (trait == MatchTraitId.TwinJokers)
            {
                GrantJoker(seat);
                seat.SecondJokerTurn = State.TurnNumber + 3;
                AppendLog($"{seat.Name} draws a Joker. Another Joker arrives in 3 turns.");
            }

            AppendLog($"{seat.Name} chose {MatchPartyLibrary.Trait(trait)?.Name ?? trait.ToString()}.");
            State.PickStep++;
            if (State.PickStep >= State.PickOrder.Count)
            {
                State.CurrentSeat = 0;
                State.Phase = MatchPhase.Roll;
                AppendLog($"Traits chosen. {State.Current.Name} rolls.");
                TransformJokers(State.Current);
                if (EventsOn)
                    DrawEvent();
                MaybeOpenBlackMarket();
            }
            else
            {
                State.CurrentSeat = State.PickOrder[State.PickStep];
                DealTraitOffer(State.Current);
            }

            return MatchCommandResult.Accepted;
        }

        // ---------- civ / trait triggers ----------

        private void OnSevenParty()
        {
            foreach (var seat in State.Seats)
            {
                bool own = seat.Index == State.CurrentSeat;
                if (seat.Trait == MatchTraitId.Granary)
                    Give(seat, ResourceType.Wheat, 1);
                if (seat.Trait == MatchTraitId.ToughHide && ToughHidePaysOn(State.SevensRolled))
                {
                    var r = RandomTraitResource();
                    Give(seat, r, 1);
                    AppendLog($"{seat.Name}'s Tough Hide finds 1 {r}.");
                }
                // v160: a 7 produces nothing; Prospector triggers on own turn, and from round 6 on anyone's roll (once/round).
                bool prospectorEligible = own || State.Round >= ProspectorAnyTurnRound;
                if (seat.Trait == MatchTraitId.Prospector && prospectorEligible && seat.ProspectorRound != State.Round)
                {
                    Give(seat, RandomTraitResource(), 1);
                    seat.ProspectorRound = State.Round;
                }
                switch (seat.Civilization)
                {
                    case CivilizationId.NorthernRaiders:
                    {
                        var target = State.Seats.Where(o => o.Index != seat.Index && o.CardCount > 0)
                            .OrderByDescending(o => o.CardCount).ThenBy(o => o.Index).FirstOrDefault();
                        if (target != null && seat.LeaderProgress < 5)
                        {
                            TakeRandom(target, seat);
                            seat.LeaderProgress++;
                            AppendLog($"{seat.Name} raids {target.Name}.");
                        }

                        break;
                    }
                }
            }
        }

        private void OnRollParty(int roll, ResourceBundle[] gained)
        {
            foreach (var seat in State.Seats)
            {
                bool own = seat.Index == State.CurrentSeat;
                if (seat.Trait == MatchTraitId.LuckyDice && LuckyDiceTriggers(roll, own))
                    Give(seat, LeastHeldRandom(seat.Hand, State.PartyRng), 1);
                if (seat.Trait == MatchTraitId.HarbourPilot && HarbourPilotTriggers(roll, own))
                    PayHarbourPilot(seat);
                bool prospectorEligible = own || State.Round >= ProspectorAnyTurnRound;
                if (seat.Trait == MatchTraitId.Prospector && prospectorEligible && gained[seat.Index].Total == 0 && seat.ProspectorRound != State.Round)
                {
                    Give(seat, RandomTraitResource(), 1);
                    seat.ProspectorRound = State.Round;
                }
            }
        }

        /// <summary>v164 Quartermaster: once per game, 1 Grain when this seat has played more Knights than every other seat.</summary>
        private void TryQuartermasterGrain(MatchSeatState seat)
        {
            if (seat == null || seat.Trait != MatchTraitId.Quartermaster || seat.QuartermasterArmyGrainTaken)
                return;
            if (seat.KnightsPlayed < 1)
                return;
            if (State.Seats.Any(o => o.Index != seat.Index && o.KnightsPlayed >= seat.KnightsPlayed))
                return;
            Give(seat, ResourceType.Wheat, 1);
            seat.QuartermasterArmyGrainTaken = true;
            AppendLog($"{seat.Name}'s Quartermaster brings 1 Grain.");
        }

        /// <summary>v144 Tough Hide: every second 7 of the match (the 2nd, 4th, ...), by anyone, pays 1 least-held resource.</summary>
        public static bool ToughHidePaysOn(int sevensRolled) => sevensRolled > 0 && sevensRolled % 2 == 0;

        /// <summary>v156 Lucky Dice: anyone's 2 or 12, plus the holder's own 3 or 11, pays 1 least-held resource.</summary>
        public static bool LuckyDiceTriggers(int roll, bool ownTurn = true) =>
            roll == 2 || roll == 12 || (ownTurn && (roll == 3 || roll == 11));

        /// <summary>v165 Harbour Pilot: anyone's 2, 3, 11 or 12, plus the holder's own 4 or 10.</summary>
        public static bool HarbourPilotTriggers(int roll, bool ownTurn) =>
            roll == 2 || roll == 3 || roll == 11 || roll == 12 || (ownTurn && (roll == 4 || roll == 10));

        private ResourceType RandomTraitResource() => AllResources[State.PartyRng.Next(AllResources.Length)];

        /// <summary>
        /// v159 Harbour Pilot: 1 card per occupied harbour (2 if occupied by a city). Matches have no limited resource bank,
        /// as with the other traits and normal production.
        /// </summary>
        private void PayHarbourPilot(MatchSeatState seat)
        {
            foreach (var port in State.Ports)
            {
                bool hasCity = false;
                bool hasSettlement = false;
                foreach (var v in Shop.PortAccess.ServedVertices(State.Board, port))
                {
                    if (!State.Board.VertexBuildings.TryGetValue(v, out var b) || b.owner != seat.Owner)
                        continue;
                    if (b.type == BuildingType.City) hasCity = true;
                    else if (b.type == BuildingType.Settlement) hasSettlement = true;
                }
                if (!hasCity && !hasSettlement)
                    continue;
                int amount = hasCity ? 2 : 1;
                if (port.SpecificResource.HasValue)
                {
                    var r = port.SpecificResource.Value;
                    Give(seat, r, amount);
                    AppendLog($"{seat.Name}'s Harbour Pilot brings {amount} {EventText.ResourceName(r)}.");
                }
                else
                {
                    for (int i = 0; i < amount; i++)
                    {
                        var r = RandomTraitResource();
                        Give(seat, r, 1);
                        AppendLog($"{seat.Name}'s Harbour Pilot brings 1 {EventText.ResourceName(r)}.");
                    }
                }
            }
        }

        /// <summary>The resource held least; ties are broken uniformly with <paramref name="rng"/> (one draw only on a tie).</summary>
        public static ResourceType LeastHeldRandom(ResourceBundle hand, MatchRng rng)
        {
            int min = AllResources.Min(r => hand[r]);
            var tied = AllResources.Where(r => hand[r] == min).ToList();
            return tied.Count == 1 ? tied[0] : tied[rng.Next(tied.Count)];
        }

        public static ResourceType LeastHeld(ResourceBundle hand) =>
            AllResources.OrderBy(r => hand[r]).ThenBy(r => (int)r).First();

        private static ResourceType MostHeld(ResourceBundle hand) =>
            AllResources.OrderByDescending(r => hand[r]).ThenBy(r => (int)r).First();

        private void Give(MatchSeatState seat, ResourceType r, int n)
        {
            if (n > 0)
            {
                ReceiveResources(seat, r, n);
                return;
            }

            var h = seat.Hand;
            h.Add(r, n);
            seat.Hand = h;
        }

        /// <summary>Removes one random card from <paramref name="from"/>; gives it to <paramref name="to"/> (or the bank).</summary>
        private void TakeRandom(MatchSeatState from, MatchSeatState to)
        {
            var hand = from.Hand;
            int pick = State.PartyRng.Next(hand.Total);
            foreach (var r in AllResources)
            {
                if (pick < hand[r])
                {
                    Give(from, r, -1);
                    if (to != null)
                        Give(to, r, 1);
                    return;
                }

                pick -= hand[r];
            }
        }

        // ---------- events ----------

        /// <summary>Flip the next event card (start of every round from round 2).</summary>
        private void DrawEvent()
        {
            if (State.EventDeck.Count == 0)
            {
                State.EventDeck.AddRange(Shuffled(EventPool()));
                State.EventDeckNatural = State.EventDeck.Count;
            }

            bool forced = State.EventDeck.Count > State.EventDeckNatural;
            var id = State.EventDeck[State.EventDeck.Count - 1];
            State.EventDeck.RemoveAt(State.EventDeck.Count - 1);
            if (!forced && State.EventDeckNatural > 0)
                State.EventDeckNatural--;
            State.EventsDrawn++;
            // The first event of the game is never permanent. Later natural draws are permanent about 3 times a game.
            if (!forced && State.EventsDrawn > 1 && State.PartyRng.Next(8) < 3)
                id = PickSpecialEvent();
            State.ActiveEvent = id;
            State.EventTile = null;
            State.EventPulseTiles.Clear();
            var def = MatchPartyLibrary.Event(id);
            switch (id)
            {
                case EventId.Storm:
                {
                    var tiles = State.Board.Tiles.Values.Where(t => !t.IsDesert && t.NumberToken.HasValue)
                        .OrderBy(t => t.Coord.Q).ThenBy(t => t.Coord.R).ToList();
                    if (tiles.Count > 0)
                        State.EventTile = tiles[State.PartyRng.Next(tiles.Count)].Coord;
                    break;
                }
                case EventId.BanditRaid:
                {
                    var busiest = State.Board.Tiles.Values
                        .Where(t => t.Coord != State.Board.RobberTile && !State.Board.SeaFishGrounds.ContainsKey(t.Coord))
                        .OrderByDescending(t => BuildingsOn(t.Coord)).ThenBy(t => t.Coord.Q).ThenBy(t => t.Coord.R)
                        .FirstOrDefault();
                    if (busiest != null)
                        State.Board.PlaceRobber(busiest.Coord);
                    break;
                }
                case EventId.ResourceLevy:
                    foreach (var seat in State.Seats.Where(s => s.CardCount >= 8))
                        Give(seat, MostHeld(seat.Hand), -1);
                    break;
                case EventId.RoyalPatronage:
                {
                    int min = State.Seats.Min(s => s.PublicVictoryPoints);
                    foreach (var seat in State.Seats.Where(s => s.PublicVictoryPoints == min))
                        Give(seat, LeastHeld(seat.Hand), 1);
                    break;
                }
                case EventId.HarvestFestival:
                    foreach (var seat in State.Seats)
                        Give(seat, ResourceType.Wheat, 1);
                    break;
                case EventId.Chaos:
                    DoChaos();
                    break;
                default:
                    ApplySpecialEvent(id);
                    break;
            }

            AppendLog($"Event – {def?.Name}: {def?.Description}");
            // v141: a Decree opens a secret ballot, the Night Market a sealed-bid auction (both before the first roll).
            if (id == EventId.Decree)
                ApplyDecreeWithoutVote();
            else if (id == EventId.NightMarket)
                BeginAuction();
        }

        private int BuildingsOn(HexCoord hex)
        {
            int n = 0;
            for (int c = 0; c < 6; c++)
                if (State.Board.VertexBuildings.ContainsKey(VertexGraph.Canonicalize(new Vertex(hex, c))))
                    n++;
            return n;
        }

        // ---------- quests + win ----------

        /// <summary>Secret-quest progress of a seat (0..Target), for the owner's private readout.</summary>
        public int QuestProgress(int seat)
        {
            var def = MatchPartyLibrary.Quest(State.Seats[seat].Quest);
            return def == null ? 0 : State.Seats[seat].QuestDone ? def.Target : def.CurrentProgress(this, seat);
        }

        private void AfterPartyCommand()
        {
            if (!IsOver && !State.IsPicking)
            {
                bool changed = false;
                foreach (var seat in State.Seats)
                {
                    if (seat.Quest == MatchQuestId.None || seat.QuestDone)
                        continue;
                    if (MatchPartyLibrary.Quest(seat.Quest)?.IsComplete(this, seat.Index) == true)
                    {
                        seat.QuestDone = true;
                        changed = true;
                    }
                }

                if (changed)
                    RefreshVictoryPoints();
                if (!IsPregame && State.Current.VictoryPoints >= VictoryTarget(State.CurrentSeat))
                {
                    State.Winner = State.CurrentSeat;
                    State.Phase = MatchPhase.GameOver;
                    AppendLog($"{State.Current.Name} wins with {State.Current.VictoryPoints} VP!");
                }
            }

            if (IsOver && !_questsRevealed)
            {
                _questsRevealed = true;
                foreach (var seat in State.Seats)
                {
                    var q = MatchPartyLibrary.Quest(seat.Quest);
                    if (q != null)
                        AppendLog($"{seat.Name}'s quest: {q.Name} ({q.Points} VP) – {(seat.QuestDone ? "done" : "missed")}.");
                }
            }
        }
    }
}
