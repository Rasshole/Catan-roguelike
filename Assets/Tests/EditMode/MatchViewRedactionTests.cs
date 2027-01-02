using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    /// <summary>
    /// v149 Phase 5: each seat's view hides other hands, secret quests, sabotage cards and sealed votes / bids,
    /// and the JSON snapshot must not carry decks, bags or RNG state.
    /// </summary>
    public class MatchViewRedactionTests
    {
        private static MatchConfig Party(int seats, int seed, MapSize map = MapSize.Large)
        {
            var c = MatchConfig.Create(seats, seats, seed, map, partyRules: true);
            c.Fishermen = true;
            c.Shenanigans = true;
            c.EventCards = true;
            return c;
        }

        [Test]
        public void ForSeat_HidesOtherHandsQuestsAndDecks()
        {
            var match = new MatchController(Party(4, 19));
            MatchRunner.RunToEnd(match, 400);
            Assert.IsTrue(match.IsOver);
            // Mid-game snapshot: replay until there is at least one hidden quest and a non-empty hand.
            var mid = ReplayUntil(Party(4, 19), log => log.Count >= 20
                && log.Any(c => c.Type == MatchCommandType.PickQuest));
            for (int viewer = 0; viewer < 4; viewer++)
            {
                var view = MatchView.ForSeat(mid.State, viewer);
                Assert.IsTrue(view.HasNoHiddenLeaks(mid.State, out string leak), leak);
                string json = view.ToJson();
                Assert.IsFalse(json.Contains("\"DevDeck\""), "dev deck order stays on the host");
                Assert.IsFalse(json.Contains("\"FishBag\""));
                Assert.IsFalse(json.Contains("\"SabotageDeck\""));
                Assert.IsFalse(json.Contains("\"QuestDeck\""));
                Assert.AreEqual(viewer, view.ViewerSeat);
                Assert.AreEqual(mid.State.ComputeHash(), view.StateHash);
                Assert.IsTrue(view.Viewer.HandVisible);
                Assert.AreEqual(mid.State.Seats[viewer].Hand.Total, view.Viewer.Hand.Total);
                Assert.AreEqual(mid.State.Seats[viewer].Quest, view.Viewer.Quest);
                for (int i = 0; i < 4; i++)
                {
                    if (i == viewer)
                        continue;
                    Assert.IsFalse(view.Seats[i].HandVisible);
                    Assert.AreEqual(0, view.Seats[i].Hand.Total);
                    Assert.AreEqual(mid.State.Seats[i].CardCount, view.Seats[i].CardCount);
                    Assert.AreEqual(0, view.Seats[i].DevCards.Count);
                    Assert.AreEqual(0, view.Seats[i].Sabotage.Count);
                    if (!mid.State.Seats[i].QuestDone)
                        Assert.AreEqual(MatchQuestId.None, view.Seats[i].Quest);
                    Assert.AreEqual(mid.State.Seats[i].PublicVictoryPoints, view.Seats[i].VictoryPoints);
                    // v146: traits stay public once picked.
                    Assert.AreEqual(mid.State.Seats[i].Trait, view.Seats[i].Trait);
                }

                var again = MatchView.FromJson(json);
                Assert.AreEqual(view.StateHash, again.StateHash);
                Assert.AreEqual(view.Viewer.Quest, again.Viewer.Quest);
                Assert.IsTrue(again.HasNoHiddenLeaks(mid.State, out leak), leak);
            }
        }

        [Test]
        public void CivPick_HidesOtherCivilizationsUntilEveryoneHasChosen()
        {
            var match = new MatchController(Party(3, 7));
            Assert.AreEqual(MatchPhase.CivPick, match.State.Phase);
            var first = MatchAi.ChooseCommand(match);
            int picker = first.Seat;
            Assert.IsTrue(match.Apply(first).Ok);
            int other = match.State.ActingSeat;
            var view0 = MatchView.ForSeat(match.State, picker);
            var view1 = MatchView.ForSeat(match.State, other);
            Assert.IsFalse(view0.CivsRevealed);
            Assert.AreEqual(first.Pick, (int)view0.Seats[picker].Civilization);
            Assert.AreEqual(CivilizationId.None, view1.Seats[picker].Civilization);
            Assert.AreEqual(0, view0.Seats[other].CivOffer.Count);
            Assert.Greater(view1.Seats[other].CivOffer.Count, 0);
            Assert.IsTrue(view0.HasNoHiddenLeaks(match.State, out string leak), leak);
            Assert.IsTrue(view1.HasNoHiddenLeaks(match.State, out leak), leak);
        }

        [Test]
        public void GameOver_RevealsQuestsAndScores()
        {
            var match = new MatchController(Party(3, 11));
            MatchRunner.RunToEnd(match);
            Assert.IsTrue(match.IsOver);
            var view = MatchView.ForSeat(match.State, 0);
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(match.State.Seats[i].Quest, view.Seats[i].Quest);
                Assert.AreEqual(match.State.Seats[i].VictoryPoints, view.Seats[i].VictoryPoints);
            }
        }

        private static MatchController ReplayUntil(MatchConfig config, System.Func<IReadOnlyList<MatchCommand>, bool> pred)
        {
            var full = new MatchController(config);
            MatchRunner.RunToEnd(full, 800);
            var log = full.CommandLog.ToList();
            for (int n = 1; n <= log.Count; n++)
            {
                var slice = log.Take(n).ToList();
                if (!pred(slice))
                    continue;
                return MatchController.Replay(config, slice);
            }

            return MatchController.Replay(config, log);
        }
    }
}
