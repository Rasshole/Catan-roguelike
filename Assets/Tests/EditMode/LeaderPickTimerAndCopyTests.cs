using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    /// <summary>Leader pick uses a 3-minute clock; real turns keep the configured length. Copy stays readable.</summary>
    public class LeaderPickTimerAndCopyTests
    {
        [Test]
        public void LeaderPickClock_IsThreeMinutes_ThenConfiguredTurnLengthStarts()
        {
            var config = MatchConfig.Create(3, 1, 17, partyRules: true);
            config.TurnSeconds = 90f;
            var session = new HotSeatSession(config);
            Assert.AreEqual(MatchPhase.CivPick, session.State.Phase);
            Assert.AreEqual(TurnClock.LeaderPickSeconds, session.Clock.Remaining, 0.01f);

            int clockGuard = 0;
            while (session.Clock.Remaining > TurnClock.LeaderPickSeconds - 30f && clockGuard++ < 20)
            {
                if (session.PassScreenPending)
                    session.ConfirmPass();
                session.Tick(30f);
            }
            Assert.AreEqual(TurnClock.LeaderPickSeconds - 30f, session.Clock.Remaining, 0.01f);

            while (session.State.Phase == MatchPhase.CivPick)
                Assert.IsTrue(session.Apply(MatchAi.ChooseCommand(session.Match)).Ok);

            Assert.AreEqual(MatchPhase.SetupSettlement, session.State.Phase);
            Assert.AreEqual(90f, session.Clock.Remaining, 0.01f, "real turns keep the configured length");
        }

        [Test]
        public void LeaderPickTimeout_ResolvesThePick_AndDoesNotUseTheTurnLength()
        {
            var config = MatchConfig.Create(3, 1, 19, partyRules: true);
            config.TurnSeconds = 90f;
            var session = new HotSeatSession(config);
            Assert.AreEqual(MatchPhase.CivPick, session.State.Phase);
            session.Tick(TurnClock.TurnSeconds + 1f);
            Assert.AreEqual(MatchPhase.CivPick, session.State.Phase, "90 s is not enough to time out a leader pick");
            Assert.AreEqual(CivilizationId.None, session.State.Seats[0].Civilization);

            session.Tick(TurnClock.LeaderPickSeconds);
            Assert.AreNotEqual(CivilizationId.None, session.State.Seats[0].Civilization);
        }

        [Test]
        public void CustomTurnLength_IsKeptAfterLeaderPick()
        {
            var config = MatchConfig.Create(2, 1, 23, partyRules: true);
            config.TurnSeconds = 120f;
            var session = new HotSeatSession(config);
            Assert.AreEqual(180f, session.Clock.Remaining, 0.01f);
            while (session.State.Phase == MatchPhase.CivPick)
                Assert.IsTrue(session.Apply(MatchAi.ChooseCommand(session.Match)).Ok);
            Assert.AreEqual(120f, session.Clock.Seconds, 0.01f);
            Assert.AreEqual(120f, session.Clock.Remaining, 0.01f);
        }

        [Test]
        public void OnlineHost_LeaderPickUsesThreeMinutes_ThenTurnTimer()
        {
            var host = new OnlineMatchHost("Rasmus", 2, "host", "LEAD1");
            host.FillEmptySeatsWithAi();
            host.SetRules(c =>
            {
                c.Seed = 31;
                c.PartyRules = true;
                c.TurnTimer = true;
                c.TurnSeconds = 90f;
            });
            Assert.IsNull(host.StartMatch());
            Assert.AreEqual(MatchPhase.CivPick, host.Match.State.Phase);
            Assert.AreEqual(TurnClock.LeaderPickSeconds, host.Clock.Remaining, 0.01f);
            Assert.AreEqual(TurnClock.LeaderPickSeconds, host.ViewFor(0).TurnSecondsLeft, 0.01f);

            host.Tick(20f);
            Assert.AreEqual(TurnClock.LeaderPickSeconds - 20f, host.Clock.Remaining, 0.05f);

            while (host.Match.State.Phase == MatchPhase.CivPick)
            {
                int seat = host.Match.State.ActingSeat;
                var civ = host.Match.State.Seats[seat].CivOffer[0];
                Assert.IsTrue(host.SubmitFromSeat(MatchCommand.PickCiv(seat, civ)).Ok);
            }

            Assert.AreNotEqual(MatchPhase.CivPick, host.Match.State.Phase);
            Assert.AreEqual(90f, host.Clock.Remaining, 0.05f);
        }

        [Test]
        public void OnlineLeaderPickTimeout_UsesAiPickPolicy()
        {
            var host = new OnlineMatchHost("Rasmus", 2, "host", "LEAD2");
            host.FillEmptySeatsWithAi();
            host.SetRules(c =>
            {
                c.Seed = 37;
                c.PartyRules = true;
                c.TurnTimer = true;
                c.TurnSeconds = 90f;
            });
            Assert.IsNull(host.StartMatch());
            Assert.AreEqual(MatchPhase.CivPick, host.Match.State.Phase);
            host.Tick(TurnClock.LeaderPickSeconds + 0.1f);
            Assert.AreNotEqual(CivilizationId.None, host.Match.State.Seats[0].Civilization);
        }

        [Test]
        public void SixHarvests_WithoutFishermen_NeedsOnlyTheFiveResources()
        {
            var config = MatchConfig.Create(3, 0, 11, partyRules: true);
            config.Fishermen = false;
            var match = new MatchController(config);
            while (match.IsSetup || match.State.IsPicking)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            match.State.Seats[0].Quest = MatchQuestId.Diverse;
            Assert.IsFalse(MatchPartyLibrary.Quest(MatchQuestId.Diverse).IsComplete(match, 0));
        }

        [Test]
        public void LeaderQuestAndTraitCopy_IsPlainAndCompletable()
        {
            StringAssert.Contains("fish token", LeaderAbilities.Describe(CivilizationId.SeaFolk));
            StringAssert.Contains("coin flip", LeaderAbilities.Describe(CivilizationId.SunKingdom));
            StringAssert.Contains("once per turn", LeaderAbilities.Describe(CivilizationId.SunKingdom));
            foreach (var civ in CivilizationLibrary.Pool)
                Assert.LessOrEqual(civ.Passive.Length, 110, civ.Name);
            Assert.AreEqual("Long Road", MatchPartyLibrary.Quest(MatchQuestId.RoadBuilder).Name);
            Assert.AreEqual("Road Network", MatchPartyLibrary.Quest(MatchQuestId.Highway).Name);
            Assert.AreEqual("Harbour Holds", MatchPartyLibrary.Quest(MatchQuestId.TwinHarbours).Name);
            Assert.AreEqual(5, MatchPartyLibrary.Quest(MatchQuestId.Trader).Target);
            Assert.AreEqual(3, MatchPartyLibrary.Quest(MatchQuestId.Metropolis).Target);
            StringAssert.Contains("do not need to keep a settlement",
                MatchPartyLibrary.Quest(MatchQuestId.Metropolis).Description);
            StringAssert.Contains("Fishermen of Catan", MatchPartyLibrary.Quest(MatchQuestId.Diverse).Description);
            StringAssert.Contains("more than 8 cards", MatchPartyLibrary.Trait(MatchTraitId.Granary).Description);
            StringAssert.Contains("1 Brick", MatchPartyLibrary.Trait(MatchTraitId.HeadStart).Description);
        }
    }
}
