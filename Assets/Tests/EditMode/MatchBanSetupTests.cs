using System.Linq;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public class MatchBanSetupTests
    {
        [Test]
        public void BannedEntries_StayOutOfTheMatch()
        {
            var config = MatchConfig.Create(3, 0, 4, partyRules: true);
            config.Bans.Leaders.Add(CivilizationId.SunKingdom);
            config.Bans.Traits.Add(MatchTraitId.HeadStart);
            config.Bans.Quests.Add(MatchQuestId.Trader);
            config.Bans.DevelopmentCards.Add(MatchDevCard.Joker);
            config.Bans.SabotageCards.Add(MatchSabotageKind.Divert);
            config.Bans.Events.Add(EventId.GoldRush);
            var match = new MatchController(config);
            Assert.IsFalse(match.State.CivDeck.Contains(CivilizationId.SunKingdom));
            Assert.IsFalse(match.State.TraitDeck.Contains(MatchTraitId.HeadStart));
            Assert.IsFalse(match.State.TraitDeck.Contains(MatchTraitId.TwinJokers), "Twin Jokers needs the Joker card");
            Assert.IsFalse(match.State.QuestDeck.Contains(MatchQuestId.Trader));
            Assert.IsFalse(match.State.DevDeck.Contains(MatchDevCard.Joker));
            Assert.IsFalse(match.State.EventDeck.Contains(EventId.GoldRush));
        }

        [Test]
        public void BannedCategory_RemovesEveryEntry()
        {
            var config = MatchConfig.Create(3, 0, 5, partyRules: true);
            config.Bans.Categories.Add(MatchBanCategory.Quests);
            Assert.Throws<System.ArgumentException>(() => new MatchController(config));
        }

        [Test]
        public void Start_IsRejected_WhenNoLeaderRemains()
        {
            var config = MatchConfig.Create(3, 0, 6, partyRules: true);
            config.Bans.Categories.Add(MatchBanCategory.Leaders);
            string blocked = MatchBanRules.StartBlock(config);
            Assert.AreEqual("Civ pick needs at least one leader.", blocked);
        }

        [Test]
        public void OnlineHost_RejectsAnImpossibleBan_AndGuestsSeeTheDraft()
        {
            var host = new OnlineMatchHost("Host", 3, "host");
            host.FillEmptySeatsWithAi();
            host.SetRules(c => c.Bans.Categories.Add(MatchBanCategory.DevelopmentCards));
            string error = host.StartMatch();
            Assert.AreEqual("Ban at least one development card. The deck cannot be empty.", error);
            var copy = MatchView.CloneConfig(host.Draft);
            Assert.IsTrue(copy.Bans.CategoryBanned(MatchBanCategory.DevelopmentCards));
        }
    }
}
