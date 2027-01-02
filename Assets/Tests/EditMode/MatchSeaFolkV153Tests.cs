using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using CatanRoguelike.Core.Save;
using CatanRoguelike.Core.Turn;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    /// <summary>v153: Sea Folk can only be picked when Fishermen of Catan is on.</summary>
    public class MatchSeaFolkV153Tests
    {
        private static MatchConfig Config(int seed, bool fishermen, int humans = 5)
        {
            var c = MatchConfig.Create(5, humans, seed, partyRules: true);
            c.Fishermen = fishermen;
            return c;
        }

        private static GameController Solo(int seed, bool fishermen)
        {
            var g = new GameController(seed, MapSize.Small)
            {
                CivilizationPickEnabled = true,
                UnlockAll = true,
                FishermenMapOption = fishermen
            };
            g.SelectMap(MapSize.Small);
            Assert.AreEqual(GamePhase.RunSelectCivilization, g.State.Phase);
            return g;
        }

        private static List<CivilizationId> PickAll(MatchController m)
        {
            var seen = new List<CivilizationId>();
            for (int i = 0; m.State.Phase == MatchPhase.CivPick; i++)
            {
                Assert.Less(i, 10);
                var seat = m.State.Seats[m.State.ActingSeat];
                Assert.AreEqual(MatchPartyLibrary.CivOfferSize, seat.CivOffer.Count);
                seen.AddRange(seat.CivOffer);
                var r = m.Apply(MatchAi.ChooseCommand(m));
                Assert.IsTrue(r.Ok, r.Error);
            }
            return seen;
        }

        [Test]
        public void SinglePlayerPick_ExcludesSeaFolkWithoutFishermen_AndOffersItWithFishermen()
        {
            bool shownWith = false;
            for (int seed = 0; seed < 60; seed++)
            {
                var off = Solo(seed, false);
                Assert.AreEqual(3, off.State.CivilizationOffer.Count);
                CollectionAssert.DoesNotContain(off.State.CivilizationOffer, CivilizationId.SeaFolk);

                var on = Solo(seed, true);
                if (!on.State.CivilizationOffer.Contains(CivilizationId.SeaFolk))
                    continue;
                shownWith = true;
                Assert.IsTrue(on.ChooseCivilization(CivilizationId.SeaFolk));
                Assert.AreEqual(CivilizationId.SeaFolk, on.State.Civilization);
            }
            Assert.IsTrue(shownWith);
        }

        [Test]
        public void SinglePlayerPick_RejectsStaleSeaFolkOffer()
        {
            var g = Solo(3, false);
            g.State.CivilizationOffer[0] = CivilizationId.SeaFolk;
            Assert.IsFalse(g.ChooseCivilization(CivilizationId.SeaFolk));
            Assert.AreEqual(CivilizationId.None, g.State.Civilization);
            Assert.AreEqual(GamePhase.RunSelectCivilization, g.State.Phase);
        }

        [Test]
        public void SinglePlayerSaves_ReplaceUnavailableSeaFolk()
        {
            var pending = Solo(4, true);
            pending.State.CivilizationOffer[0] = CivilizationId.SeaFolk;
            pending.State.FishermenOfCatanEnabled = false;
            var loaded = GameController.FromSave(SaveGame.Serialize(pending));
            Assert.AreEqual(3, loaded.State.CivilizationOffer.Count);
            CollectionAssert.DoesNotContain(loaded.State.CivilizationOffer, CivilizationId.SeaFolk);

            var chosen = Solo(5, true);
            chosen.State.CivilizationOffer[0] = CivilizationId.SeaFolk;
            Assert.IsTrue(chosen.ChooseCivilization(CivilizationId.SeaFolk));
            var keep = GameController.FromSave(SaveGame.Serialize(chosen));
            Assert.AreEqual(CivilizationId.SeaFolk, keep.State.Civilization);

            chosen.State.FishermenOfCatanEnabled = false;
            var migrated = GameController.FromSave(SaveGame.Serialize(chosen));
            Assert.AreNotEqual(CivilizationId.SeaFolk, migrated.State.Civilization);
            Assert.AreNotEqual(CivilizationId.None, migrated.State.Civilization);
            Assert.AreEqual(CivilizationLibrary.Get(migrated.State.Civilization).Leader, migrated.State.Leader);
        }

        [Test]
        public void PassAndPlay_FiveSeats_GetUniqueLeaders_WithoutSeaFolkWhenOff()
        {
            Assert.AreEqual(9, CivilizationLibrary.Available(false).Count);
            Assert.AreEqual(10, CivilizationLibrary.Available(true).Count);
            var allOff = new HashSet<CivilizationId>();
            bool seenOn = false;
            for (int seed = 0; seed < 30; seed++)
            {
                var off = new HotSeatSession(Config(seed, false));
                allOff.UnionWith(off.State.CivDeck.Concat(off.State.Seats.SelectMany(s => s.CivOffer)));
                CollectionAssert.DoesNotContain(PickAll(off.Match), CivilizationId.SeaFolk);
                var picked = off.State.Seats.Select(s => s.Civilization).ToList();
                Assert.AreEqual(5, picked.Distinct().Count());
                CollectionAssert.DoesNotContain(picked, CivilizationId.None);
                CollectionAssert.DoesNotContain(picked, CivilizationId.SeaFolk);

                var on = new HotSeatSession(Config(seed, true));
                if (PickAll(on.Match).Contains(CivilizationId.SeaFolk))
                    seenOn = true;
            }
            Assert.AreEqual(9, allOff.Count);
            CollectionAssert.DoesNotContain(allOff.ToList(), CivilizationId.SeaFolk);
            Assert.IsTrue(seenOn);
        }

        [Test]
        public void MatchPick_RejectsSeaFolkWhenOff_AndAcceptsItWhenOn()
        {
            foreach (bool fishermen in new[] { false, true })
            {
                var m = new MatchController(Config(7, fishermen));
                var seat = m.State.Seats[m.State.ActingSeat];
                if (!seat.CivOffer.Contains(CivilizationId.SeaFolk))
                {
                    m.State.CivDeck.Remove(CivilizationId.SeaFolk);
                    seat.CivOffer[0] = CivilizationId.SeaFolk;
                }
                var before = m.State.ComputeHash();
                var r = m.Apply(MatchCommand.PickCiv(seat.Index, CivilizationId.SeaFolk));
                Assert.AreEqual(fishermen, r.Ok);
                if (fishermen)
                    Assert.AreEqual(CivilizationId.SeaFolk, seat.Civilization);
                else
                {
                    Assert.AreEqual(CivilizationId.None, seat.Civilization);
                    Assert.AreEqual(before, m.State.ComputeHash());
                }
            }
        }

        [Test]
        public void AiAndTimeout_OnlyPickAvailableLeaders_FiveSeats()
        {
            bool aiPickedSeaFolk = false;
            for (int seed = 0; seed < 40; seed++)
            {
                foreach (bool fishermen in new[] { false, true })
                {
                    var m = new MatchController(Config(seed, fishermen, humans: 0));
                    PickAll(m);
                    Assert.AreEqual(5, m.State.Seats.Select(s => s.Civilization).Distinct().Count());
                    if (m.State.Seats.Any(s => s.Civilization == CivilizationId.SeaFolk))
                    {
                        Assert.IsTrue(fishermen);
                        aiPickedSeaFolk = true;
                    }
                }
            }
            Assert.IsTrue(aiPickedSeaFolk);

            var stale = new MatchController(Config(8, false));
            var current = stale.State.Seats[stale.State.ActingSeat];
            current.CivOffer.Insert(0, CivilizationId.SeaFolk);
            var ai = MatchAi.ChooseCommand(stale);
            Assert.AreNotEqual((int)CivilizationId.SeaFolk, ai.Pick);

            // A fully AI match also lets the timeout policy finish the pick.
            var timeout = new MatchController(Config(9, false, humans: 0));
            var timed = timeout.State.Seats[timeout.State.ActingSeat];
            timed.CivOffer.Insert(0, CivilizationId.SeaFolk);
            MatchRunner.ResolveTimeout(timeout);
            Assert.AreNotEqual(CivilizationId.SeaFolk, timed.Civilization);
            Assert.AreNotEqual(CivilizationId.None, timed.Civilization);
        }

        private static OnlineMatchHost Host(int seed)
        {
            var host = new OnlineMatchHost("Rasmus", 5, "host", "ABCDE");
            host.FillEmptySeatsWithAi();
            host.SetRules(c => { c.Seed = seed; c.PartyRules = true; });
            return host;
        }

        [Test]
        public void OnlineLobby_ToggleDeterminesWhichLeadersAreDealt()
        {
            int seed = Enumerable.Range(0, 100).First(n =>
                new MatchController(Config(n, true)).State.Seats[0].CivOffer.Contains(CivilizationId.SeaFolk));

            var on = Host(seed);
            Assert.IsTrue(on.Draft.Fishermen);
            Assert.IsNull(on.StartMatch());
            var onView = MatchView.ForSeat(on.Match.State, 0);
            CollectionAssert.Contains(onView.Seats[0].CivOffer, CivilizationId.SeaFolk);

            var off = Host(seed);
            Assert.IsTrue(off.Draft.Fishermen);
            off.SetRules(c => c.Fishermen = false);
            Assert.IsNull(off.StartMatch());
            var m = off.Match;
            Assert.IsFalse(m.State.Config.Fishermen);
            var view = MatchView.FromJson(MatchView.ForSeat(m.State, 0).ToJson());
            Assert.AreEqual(3, view.Seats[0].CivOffer.Count);
            CollectionAssert.DoesNotContain(view.Seats[0].CivOffer, CivilizationId.SeaFolk);

            var rejected = off.Submit("host", MatchCommand.PickCiv(0, CivilizationId.SeaFolk));
            Assert.IsFalse(rejected.Ok);
            var accepted = off.Submit("host", MatchCommand.PickCiv(0, view.Seats[0].CivOffer[0]));
            Assert.IsTrue(accepted.Ok, accepted.Error);
            Assert.AreEqual(5, m.State.Seats.Count(s => s.Civilization != CivilizationId.None));
            Assert.IsFalse(m.State.Seats.Any(s => s.Civilization == CivilizationId.SeaFolk));

            var again = Host(seed);
            again.SetRules(c => c.Fishermen = false);
            again.SetRules(c => c.Fishermen = true);
            Assert.IsNull(again.StartMatch());
            CollectionAssert.Contains(again.Match.State.Seats[0].CivOffer, CivilizationId.SeaFolk);
        }

        [Test]
        public void StaleSeaFolkChoicesAndOffers_AreRerolledDeterministically()
        {
            MatchController Make()
            {
                var m = new MatchController(Config(11, false));
                // Model a stale state from before Fishermen was switched off.
                var first = m.State.Seats[0];
                Assert.IsTrue(m.Apply(MatchCommand.PickCiv(first.Index, first.CivOffer[0])).Ok);
                m.State.CivDeck.Add(first.Civilization);
                first.Civilization = CivilizationId.SeaFolk;

                var second = m.State.Seats[m.State.ActingSeat];
                m.State.CivDeck.Add(second.CivOffer[0]);
                second.CivOffer[0] = CivilizationId.SeaFolk;
                return m;
            }

            var a = Make();
            var b = Make();
            foreach (var m in new[] { a, b })
            {
                var second = m.State.Seats[m.State.ActingSeat];
                // Pick another offered card; the stale state is repaired before the command applies.
                var other = second.CivOffer[1];
                var r = m.Apply(MatchCommand.PickCiv(second.Index, other));
                Assert.IsTrue(r.Ok, r.Error);
                Assert.AreEqual(other, second.Civilization);
                PickAll(m);
                var picked = m.State.Seats.Select(s => s.Civilization).ToList();
                Assert.AreEqual(5, picked.Distinct().Count());
                CollectionAssert.DoesNotContain(picked, CivilizationId.SeaFolk);
                CollectionAssert.DoesNotContain(m.State.CivDeck, CivilizationId.SeaFolk);
            }
            Assert.AreEqual(a.State.ComputeHash(), b.State.ComputeHash());
        }

        [Test]
        public void OnlineReplay_AndViews_HaveSameHashWithoutFishermen()
        {
            var original = Config(21, false, humans: 0);
            var m = new MatchController(original);
            PickAll(m);
            var replay = MatchController.Replay(Config(21, false, humans: 0), m.CommandLog);
            Assert.AreEqual(m.State.ComputeHash(), replay.State.ComputeHash());

            var pending = new MatchController(Config(22, false));
            var view = MatchView.FromJson(MatchView.ForSeat(pending.State, 0).ToJson());
            Assert.AreEqual(pending.State.ComputeHash(), view.StateHash);
            var display = MatchViewSync.ForDisplay(view, pending.State.Board);
            CollectionAssert.AreEqual(pending.State.Seats[0].CivOffer, display.State.Seats[0].CivOffer);
        }

        [Test]
        public void SeaFolkDescription_HasNoTradeFallback()
        {
            foreach (bool single in new[] { false, true })
            {
                var text = LeaderAbilities.Describe(CivilizationId.SeaFolk, single);
                StringAssert.Contains("fish token", text);
                StringAssert.DoesNotContain("3:1", text);
                StringAssert.DoesNotContain("No Fishermen", text);
            }
            var match = new MatchController(Config(23, false));
            match.State.Seats[0].Civilization = CivilizationId.SeaFolk;
            match.State.Ports.Clear();
            Assert.AreEqual(4, match.BankRatio(0, ResourceType.Wood));
        }
    }
}
