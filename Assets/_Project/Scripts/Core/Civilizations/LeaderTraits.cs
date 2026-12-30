using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Leaders;
using CatanRoguelike.Core.Map;

namespace CatanRoguelike.Core.Civilizations
{
    /// <summary>
    /// v135: every civilization's leader has their OWN passive, so no two civ cards share leader text.
    /// The four "archetype" civs (Merchant Republic, Forest Folk, Brickwrights, Northern Raiders) keep their
    /// archetype's classic passive (<see cref="LeaderLibrary"/>); the other six have a signature trait here.
    /// The archetype (<see cref="CivilizationDefinition.Leader"/>) still supplies the level-up perk pool and unlock.
    /// Human player only; pure functions of the state (unit-testable).
    /// </summary>
    public static class LeaderTraits
    {
        public sealed class Trait
        {
            public string Title { get; }
            public string Description { get; }
            /// <summary>True when the trait IS the archetype's classic passive (rules read <see cref="GameState.Leader"/>).</summary>
            public bool IsArchetypePassive { get; }

            public Trait(string title, string description, bool isArchetypePassive)
            {
                Title = title;
                Description = description;
                IsArchetypePassive = isArchetypePassive;
            }
        }

        private static Trait Archetype(LeaderId id) =>
            new(LeaderLibrary.Get(id).Name, LeaderLibrary.Get(id).PassiveDescription, true);

        public static readonly IReadOnlyDictionary<CivilizationId, Trait> ByCivilization =
            new Dictionary<CivilizationId, Trait>
            {
                [CivilizationId.MerchantRepublic] = Archetype(LeaderId.Merchant),
                [CivilizationId.ForestFolk] = Archetype(LeaderId.Pioneer),
                [CivilizationId.Brickwrights] = new("The Architect", LeaderAbilities.Describe(CivilizationId.Brickwrights, true), true),
                [CivilizationId.NorthernRaiders] = Archetype(LeaderId.Warlord),
                [CivilizationId.SeaFolk] = new("The Tidecaller", LeaderAbilities.Describe(CivilizationId.SeaFolk, true), false),
                [CivilizationId.SteppeNomads] = new("The Horse Lord", LeaderAbilities.Describe(CivilizationId.SteppeNomads, true), false),
                [CivilizationId.HighlandClans] = new("The Clan Muster", LeaderAbilities.Describe(CivilizationId.HighlandClans, true), false),
                [CivilizationId.ShepherdKingdom] = new("The Good Harvest", LeaderAbilities.Describe(CivilizationId.ShepherdKingdom, true), false),
                [CivilizationId.Academy] = new("The Scholar", LeaderAbilities.Describe(CivilizationId.Academy, true), false),
                [CivilizationId.SunKingdom] = new("The Sun Tithe", LeaderAbilities.Describe(CivilizationId.SunKingdom, true), false),
            };

        public static Trait Get(CivilizationId id) =>
            ByCivilization.TryGetValue(id, out var t) ? t : null;

        /// <summary>
        /// Whether the archetype passive of <paramref name="leader"/> applies: the state's leader is that archetype
        /// AND (no civilization chosen — legacy/tests — or the civ's trait IS the archetype passive).
        /// </summary>
        public static bool HasArchetypePassive(GameState state, LeaderId leader)
        {
            if (state == null || state.Leader != leader)
                return false;
            var trait = Get(state.Civilization);
            return trait == null || trait.IsArchetypePassive;
        }

        /// <summary>Morning gains, applied once per day before production. Returns a log line or null.</summary>
        public static string OnMorning(GameState state)
        {
            if (state == null || state.Civilization != CivilizationId.SeaFolk
                || !CatanRoguelike.Core.Yield.FishermenRules.IsEnabled(state))
                return null;
            CatanRoguelike.Core.Yield.FishTokenBag.EnsureInitialized(state, state.FishermenRunSeed);
            int drawn = CatanRoguelike.Core.Yield.FishTokenBag.TryGiveToken(state, PlayerId.Human,
                state.FishermenRunSeed, allowReplace: false);
            if (drawn < 0)
                return null;
            if (drawn == 0)
                return "Tide-Queen Maren fished up the old boot.";
            return $"Tide-Queen Maren: drew a {drawn}-fish token.";
        }

        /// <summary>v152: leader bonuses no longer stack on 7s.</summary>
        public static string OnSevenRolled(GameState state) => null;

        /// <summary>v152: leader bonuses no longer stack on dice rolls.</summary>
        public static ResourceBundle DiceBonus(GameState state, PlayerId player, IReadOnlyList<int> diceRolls) =>
            ResourceBundle.Zero;

        /// <summary>Lowest-held productive resource; ties go to the first in <see cref="ResourceTypes.Productive"/>.</summary>
        public static ResourceType ScarcestResource(ResourceBundle inv)
        {
            var best = ResourceTypes.Productive.First();
            foreach (var r in ResourceTypes.Productive)
            {
                if (inv[r] < inv[best])
                    best = r;
            }

            return best;
        }
    }
}
