using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Leaders;
using CatanRoguelike.Core.Map;
using NUnit.Framework;
using UnityEngine;

namespace CatanRoguelike.Tests
{
    /// <summary>v135: every civ's leader has its own passive and its own portrait.</summary>
    public class LeaderTraitsV135Tests
    {
        private static GameState State(CivilizationId civ)
        {
            var state = new GameState(MapPresets.CreateBoard());
            state.Civilization = civ;
            state.Leader = CivilizationLibrary.Get(civ).Leader;
            return state;
        }

        [Test]
        public void AllTenCivs_HaveDistinctLeaderTitleAndPassive()
        {
            var pool = CivilizationLibrary.Pool;
            Assert.AreEqual(10, pool.Select(c => c.LeaderAbility).Distinct().Count());
            Assert.AreEqual(10, pool.Select(c => c.LeaderTitle).Distinct().Count());
            Assert.AreNotEqual(CivilizationLibrary.Get(CivilizationId.SunKingdom).LeaderAbility,
                CivilizationLibrary.Get(CivilizationId.SeaFolk).LeaderAbility);
        }

        [Test]
        public void AllTenCivs_HaveAPortraitTexture()
        {
            foreach (var civ in CivilizationLibrary.Pool)
            {
                string key = string.IsNullOrEmpty(civ.PortraitKey) ? civ.Id.ToString() : civ.PortraitKey;
                var tex = Resources.Load<Texture2D>("Art/Leaders/" + key);
                Assert.IsNotNull(tex, $"{civ.Name}: Art/Leaders/{key}");
            }

            foreach (var id in new[] { "SeaFolk", "SteppeNomads", "HighlandClans", "ShepherdKingdom", "Academy", "SunKingdom" })
                Assert.IsNotNull(Resources.Load<Texture2D>("Art/Leaders/" + id), id);
        }

        [Test]
        public void ArchetypePassive_OnlyAppliesToTheArchetypeCiv()
        {
            // Sea Folk and Sun Kingdom have the Merchant perk pool but NOT the Merchant shop discount.
            Assert.IsFalse(LeaderTraits.HasArchetypePassive(State(CivilizationId.SeaFolk), LeaderId.Merchant));
            Assert.IsFalse(LeaderTraits.HasArchetypePassive(State(CivilizationId.SunKingdom), LeaderId.Merchant));
            Assert.IsTrue(LeaderTraits.HasArchetypePassive(State(CivilizationId.MerchantRepublic), LeaderId.Merchant));
            Assert.IsTrue(LeaderTraits.HasArchetypePassive(State(CivilizationId.NorthernRaiders), LeaderId.Warlord));
            Assert.AreEqual(1, ModifierService.GetKnightStealAmount(State(CivilizationId.HighlandClans), PlayerId.Human));
            Assert.AreEqual(1, ModifierService.GetKnightStealAmount(State(CivilizationId.NorthernRaiders), PlayerId.Human));

            // Legacy (no civ chosen): the leader archetype passive applies as before.
            var legacy = new GameState(MapPresets.CreateBoard()) { Leader = LeaderId.Merchant };
            Assert.IsTrue(LeaderTraits.HasArchetypePassive(legacy, LeaderId.Merchant));
        }

        [Test]
        public void MorningTraits_GiveFishWoolAndScarcest()
        {
            var sea = State(CivilizationId.SeaFolk);
            sea.FishermenOfCatanEnabled = true;
            sea.FishBagRemaining = new System.Collections.Generic.List<int> { 2, 1 };
            Assert.IsNotNull(LeaderTraits.OnMorning(sea));
            CollectionAssert.AreEqual(new[] { 2 }, sea.PlayerFishTokens);

            foreach (var civ in CivilizationLibrary.Pool.Where(c => c.Id != CivilizationId.SeaFolk))
            {
                var state = State(civ.Id);
                Assert.IsNull(LeaderTraits.OnMorning(state), civ.Name);
                Assert.AreEqual(0, state.PlayerInventory.Total, civ.Name);
                Assert.AreEqual(0, state.PlayerFishTokens.Count, civ.Name);
            }
        }

        [Test]
        public void SevenAndDiceTraits()
        {
            foreach (var civ in CivilizationLibrary.Pool)
            {
                var state = State(civ.Id);
                Assert.IsNull(LeaderTraits.OnSevenRolled(state), civ.Name);
                Assert.AreEqual(0, state.PlayerInventory.Total, civ.Name);
                Assert.AreEqual(0, LeaderTraits.DiceBonus(state, PlayerId.Human, new[] { 2, 7, 12 }).Total, civ.Name);
                Assert.AreEqual(0, LeaderTraits.DiceBonus(state, PlayerId.Ai, new[] { 2 }).Total, civ.Name);
            }
        }
    }
}
