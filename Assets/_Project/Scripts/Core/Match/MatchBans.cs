using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Events;

namespace CatanRoguelike.Core.Match
{
    public enum MatchBanCategory
    {
        Leaders = 0,
        Traits = 1,
        Quests = 2,
        DevelopmentCards = 3,
        SabotageCards = 4,
        Events = 5,
        Decrees = 6
    }

    /// <summary>Host bans for one match. A banned category or entry does not appear in that game.</summary>
    [Serializable]
    public sealed class MatchBans
    {
        public List<MatchBanCategory> Categories { get; set; } = new();
        public List<CivilizationId> Leaders { get; set; } = new();
        public List<MatchTraitId> Traits { get; set; } = new();
        public List<MatchQuestId> Quests { get; set; } = new();
        public List<MatchDevCard> DevelopmentCards { get; set; } = new();
        public List<MatchSabotageKind> SabotageCards { get; set; } = new();
        public List<EventId> Events { get; set; } = new();
        public List<MatchDecreeId> Decrees { get; set; } = new();

        public bool CategoryBanned(MatchBanCategory category) => Categories != null && Categories.Contains(category);

        public bool LeaderBanned(CivilizationId id) => CategoryBanned(MatchBanCategory.Leaders) || Leaders.Contains(id);
        public bool TraitBanned(MatchTraitId id) => CategoryBanned(MatchBanCategory.Traits) || Traits.Contains(id);
        public bool QuestBanned(MatchQuestId id) => CategoryBanned(MatchBanCategory.Quests) || Quests.Contains(id);
        public bool DevBanned(MatchDevCard id) => CategoryBanned(MatchBanCategory.DevelopmentCards) || DevelopmentCards.Contains(id);
        public bool SabotageBanned(MatchSabotageKind id) => CategoryBanned(MatchBanCategory.SabotageCards) || SabotageCards.Contains(id);
        public bool EventBanned(EventId id) => CategoryBanned(MatchBanCategory.Events) || Events.Contains(id);
        public bool DecreeBanned(MatchDecreeId id) => CategoryBanned(MatchBanCategory.Decrees) || Decrees.Contains(id);

        public MatchBans Clone() => new()
        {
            Categories = new List<MatchBanCategory>(Categories ?? new List<MatchBanCategory>()),
            Leaders = new List<CivilizationId>(Leaders ?? new List<CivilizationId>()),
            Traits = new List<MatchTraitId>(Traits ?? new List<MatchTraitId>()),
            Quests = new List<MatchQuestId>(Quests ?? new List<MatchQuestId>()),
            DevelopmentCards = new List<MatchDevCard>(DevelopmentCards ?? new List<MatchDevCard>()),
            SabotageCards = new List<MatchSabotageKind>(SabotageCards ?? new List<MatchSabotageKind>()),
            Events = new List<EventId>(Events ?? new List<EventId>()),
            Decrees = new List<MatchDecreeId>(Decrees ?? new List<MatchDecreeId>())
        };

        public string Summary()
        {
            int n = (Categories?.Count ?? 0) + (Leaders?.Count ?? 0) + (Traits?.Count ?? 0) + (Quests?.Count ?? 0)
                    + (DevelopmentCards?.Count ?? 0) + (SabotageCards?.Count ?? 0) + (Events?.Count ?? 0) + (Decrees?.Count ?? 0);
            return n == 0 ? "Nothing banned" : n + " ban" + (n == 1 ? "" : "s");
        }
    }

    public static class MatchBanRules
    {
        public static readonly MatchSabotageKind[] SabotagePool =
        {
            MatchSabotageKind.Blight, MatchSabotageKind.WashedOutRoad, MatchSabotageKind.SpoiledGrain,
            MatchSabotageKind.ClosedHarbour, MatchSabotageKind.BlockedCity, MatchSabotageKind.Toll,
            MatchSabotageKind.Spy, MatchSabotageKind.Tax, MatchSabotageKind.FalseTrail, MatchSabotageKind.EmptyCart,
            MatchSabotageKind.Divert
        };

        public static readonly MatchDecreeId[] DecreePool =
        {
            MatchDecreeId.PortsThreeToOne, MatchDecreeId.NoDesertRobber, MatchDecreeId.RichestDiscardsToSeven
        };

        public static readonly MatchDevCard[] DevPool =
        {
            MatchDevCard.Knight, MatchDevCard.VictoryPoint, MatchDevCard.RoadBuilding, MatchDevCard.YearOfPlenty,
            MatchDevCard.Monopoly, MatchDevCard.Scout, MatchDevCard.HarbourDeed, MatchDevCard.Tithe, MatchDevCard.Festival,
            MatchDevCard.Watchtower, MatchDevCard.Mason, MatchDevCard.Courier, MatchDevCard.Joker
        };

        /// <summary>
        /// Rejects a start that cannot be played. Leaders, quests, traits, the development deck, events,
        /// sabotage, and decrees must each keep at least one legal choice when that part of the game is on.
        /// Quests and traits also need one remaining entry per seat, because those picks are unique.
        /// </summary>
        public static string StartBlock(MatchConfig config)
        {
            var bans = config.Bans ?? new MatchBans();
            if (DevPool.All(bans.DevBanned))
                return "Ban at least one development card. The deck cannot be empty.";
            if (!config.PartyRules)
                return null;
            if (CivilizationLibrary.Available(config.Fishermen).All(c => bans.LeaderBanned(c.Id)))
                return "Civ pick needs at least one leader.";
            if (MatchPartyLibrary.Quests.All(q => bans.QuestBanned(q.Id)))
                return "Quest pick needs at least one quest.";
            if (MatchPartyLibrary.Quests.Count(q => !bans.QuestBanned(q.Id)) < config.SeatCount)
                return "Quest pick needs one quest for each seat.";
            int traits = MatchPartyLibrary.Traits.Count(t => TraitAllowed(bans, t.Id));
            if (traits < config.SeatCount)
                return "Trait pick needs one trait for each seat.";
            if (config.EventCards && MatchPartyLibrary.Events.All(e => bans.EventBanned(e.Id)))
                return "Event cards need at least one event.";
            if (config.Shenanigans && SabotagePool.All(bans.SabotageBanned))
                return "Sabotage needs at least one sabotage card.";
            bool decreeCanAppear = config.EventCards && !bans.EventBanned(EventId.Decree);
            if (decreeCanAppear && DecreePool.All(bans.DecreeBanned))
                return "Decree needs at least one decree.";
            return null;
        }

        public static bool TraitAllowed(MatchBans bans, MatchTraitId id) =>
            !bans.TraitBanned(id) && !(id == MatchTraitId.TwinJokers && bans.DevBanned(MatchDevCard.Joker));
    }
}
