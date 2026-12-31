using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using CatanRoguelike.Core.Shop;
using NUnit.Framework;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Tests
{
    /// <summary>v156: Prospector, Harbour Pilot, Head Start, Tough Hide and Lucky Dice.</summary>
    public partial class MatchLeadersV152Tests
    {
        private static readonly MatchTraitId[] V156Traits =
        {
            MatchTraitId.Prospector, MatchTraitId.HarbourPilot, MatchTraitId.HeadStart,
            MatchTraitId.ToughHide, MatchTraitId.LuckyDice
        };

        private static ResourceBundle V156Unit(ResourceType r, int n = 1)
        {
            var b = ResourceBundle.Zero;
            b.Set(r, n);
            return b;
        }

        [TestCase(7)]
        [TestCase(8)]
        public void V156_Prospector_EmptyOwnRoll_GivesRandomResource_OncePerRound(int roll)
        {
            var seen = new HashSet<ResourceType>();
            var initial = new ResourceBundle { Wood = 1, Brick = 1, Wheat = 1, Sheep = 1, Stone = 0 };
            for (int seed = 1; seed <= 40; seed++)
            {
                var m = Game(CivilizationId.None);
                IsolateTile(m, ResourceType.Wood, 8);
                int me = m.State.CurrentSeat;
                int other = (me + 1) % 3;
                m.State.Seats[me].Trait = MatchTraitId.Prospector;
                m.State.Seats[other].Trait = MatchTraitId.Prospector;
                m.State.Seats[me].Hand = initial;
                m.State.PartyRng = new MatchRng(seed);
                var expected = MatchController.AllResources[new MatchRng(seed).Next(MatchController.AllResources.Length)];

                Roll(m, roll);
                var want = initial;
                want.Add(expected, 1);
                Eq(want, m.State.Seats[me].Hand, $"seed {seed}, roll {roll}");
                Eq(ResourceBundle.Zero, m.State.Seats[other].Hand, "another player's roll doesn't pay");
                seen.Add(expected);

                m.State.PendingDiscards.Clear();
                Roll(m, roll);
                Eq(want, m.State.Seats[me].Hand, "only once per round");

                m.State.PendingDiscards.Clear();
                m.State.Round++;
                Roll(m, roll);
                Assert.AreEqual(initial.Total + 2, m.State.Seats[me].Hand.Total, "pays again in the next round");
            }
            Assert.AreEqual(5, seen.Count, "any of the five resources can be given, including ones already held");
        }

        [Test]
        public void V156_Prospector_ProductiveRoll_GivesNoBonus()
        {
            var m = Game(CivilizationId.None);
            var h = IsolateTile(m, ResourceType.Wood, 8);
            m.State.Current.Trait = MatchTraitId.Prospector;
            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.Settlement, m.State.Current.Owner);
            Roll(m, 8);
            Eq(V156Unit(ResourceType.Wood), m.State.Current.Hand);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void V156_HarbourPilot_PaysEachOccupiedHarbourOnce_OnAnyoneExtremes(bool otherRoller)
        {
            var genericSeen = new HashSet<ResourceType>();
            for (int roll = 2; roll <= 12; roll++)
            {
                if (roll == 7)
                    continue;
                var m = Raw();
                foreach (var s in m.State.Seats)
                {
                    s.Civilization = CivilizationId.None;
                    s.Trait = MatchTraitId.None;
                    s.Hand = ResourceBundle.Zero;
                }
                m.State.Board.VertexBuildings.Clear();
                int pilot = m.State.CurrentSeat;
                int rival = (pilot + 1) % 3;
                m.State.Seats[pilot].Trait = MatchTraitId.HarbourPilot;
                var ports = m.State.Ports;
                var specific = ports.First(p => p.SpecificResource.HasValue);
                var generic = ports.Where(p => p.IsGeneric).First(p =>
                    !PortAccess.ServedVertices(m.State.Board, p).Intersect(PortAccess.ServedVertices(m.State.Board, specific)).Any());

                foreach (var v in PortAccess.ServedVertices(m.State.Board, specific))
                    m.State.Board.VertexBuildings[v] = (BuildingType.City, m.State.Seats[pilot].Owner);
                var genericCorners = PortAccess.ServedVertices(m.State.Board, generic);
                m.State.Board.VertexBuildings[genericCorners.Last()] = (BuildingType.Settlement, m.State.Seats[pilot].Owner);
                foreach (var p in ports.Where(p => !p.Vertex.Equals(specific.Vertex) && !p.Vertex.Equals(generic.Vertex)))
                {
                    var v = PortAccess.ServedVertices(m.State.Board, p)[0];
                    if (!m.State.Board.VertexBuildings.ContainsKey(v))
                        m.State.Board.VertexBuildings[v] = (BuildingType.Settlement, m.State.Seats[rival].Owner);
                }
                foreach (var t in m.State.Board.Tiles.Values)
                    if (t.NumberToken == roll)
                        t.NumberToken = 8;
                if (otherRoller)
                    m.State.CurrentSeat = rival;

                m.State.PartyRng = new MatchRng(100 + roll);
                var random = MatchController.AllResources[new MatchRng(100 + roll).Next(5)];
                Roll(m, roll);
                var want = ResourceBundle.Zero;
                if (MatchController.HarbourPilotTriggers(roll, !otherRoller))
                {
                    want.Add(specific.SpecificResource.Value, 2);
                    want.Add(random, 1);
                    genericSeen.Add(random);
                }
                Eq(want, m.State.Seats[pilot].Hand, $"roll {roll}, other roller {otherRoller}");
            }
        }

        [Test]
        public void V156_HarbourPilot_NoHarbourGivesNothing_AndTradesUseNormalRates()
        {
            var m = Raw();
            foreach (var s in m.State.Seats)
            {
                s.Civilization = CivilizationId.None;
                s.Trait = MatchTraitId.None;
                s.Hand = ResourceBundle.Zero;
            }
            var me = m.State.Current;
            me.Trait = MatchTraitId.HarbourPilot;
            m.State.Board.VertexBuildings.Clear();
            Roll(m, 2);
            Eq(ResourceBundle.Zero, me.Hand, "no harbour, no resource");

            m.State.Phase = MatchPhase.Main;
            me.Hand = new ResourceBundle { Wood = 8 };
            Assert.AreEqual(4, m.BankRatio(m.State.CurrentSeat, ResourceType.Wood));
            Assert.IsFalse(m.Apply(MatchCommand.HarbourPick(m.State.CurrentSeat, ResourceType.Stone)).Ok);
            Ok(m, MatchCommand.Trade(m.State.CurrentSeat, ResourceType.Wood, ResourceType.Stone));
            Assert.AreEqual(4, me.Hand.Wood);
            Assert.AreEqual(1, me.Hand.Stone);
            Assert.AreEqual(4, m.BankRatio(m.State.CurrentSeat, ResourceType.Wood));

            var port = m.State.Ports.First(p => p.SpecificResource.HasValue);
            m.State.Board.VertexBuildings[PortAccess.ServedVertices(m.State.Board, port)[0]] = (BuildingType.Settlement, me.Owner);
            Assert.AreEqual(2, m.BankRatio(m.State.CurrentSeat, port.SpecificResource.Value), "owned harbours keep their normal trade");
        }

        [Test]
        public void V156_HeadStart_StartsWithOneOfEach_AndIsNotProtected()
        {
            var m = new MatchController(Config());
            int holder = -1;
            for (int i = 0; m.IsSetup || m.State.IsPicking; i++)
            {
                Assert.Less(i, 200);
                var c = MatchAi.ChooseCommand(m);
                if (m.State.Phase == MatchPhase.QuestPick)
                {
                    Ok(m, c);
                    continue;
                }
                Ok(m, c);
            }
            // v159: Head Start is picked at round 3; advance to TraitPick and pick it there.
            for (int i = 0; m.State.Phase != MatchPhase.TraitPick && !m.IsOver && i < 2000; i++)
                Ok(m, MatchRunner.PendingResponse(m) ?? MatchAi.ChooseCommand(m));
            Assert.AreEqual(MatchPhase.TraitPick, m.State.Phase);
            var hsSeat = m.State.Seats[m.State.ActingSeat];
            hsSeat.TraitOffer[0] = MatchTraitId.HeadStart;
            var beforeHs = hsSeat.Hand;
            Ok(m, MatchCommand.PickTrait(hsSeat.Index, MatchTraitId.HeadStart));
            foreach (var r in MatchController.AllResources)
                Assert.AreEqual(beforeHs[r] + 1, hsSeat.Hand[r], r.ToString());
            var victim = m.State.Seats[(m.State.CurrentSeat + 1) % 3];
            victim.Trait = MatchTraitId.HeadStart;
            victim.Civilization = CivilizationId.ForestFolk;
            victim.HasTakenFirstTurn = false;
            victim.HeadStartCardSkipped = false;
            var h = IsolateTile(m, ResourceType.Brick, 8);
            m.State.Current.Civilization = CivilizationId.None;
            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.City, victim.Owner);
            Roll(m, 8);
            Eq(V156Unit(ResourceType.Brick, 2), victim.Hand, "the first production is kept");
            Roll(m, 8);
            Eq(V156Unit(ResourceType.Brick, 4), victim.Hand);

            victim.Hand = new ResourceBundle { Wood = 5, Brick = 5 };
            Roll(m, 7);
            Assert.IsTrue(m.State.PendingDiscards.ContainsKey(victim.Index), "discards even before the first turn");
            Assert.IsTrue(m.RobberVictims(m.State.CurrentSeat, h).Contains(victim.Index), "can be stolen from");
        }

        [Test]
        public void V156_ToughHide_EveryBlockedCityGivesOne()
        {
            var m = Game(CivilizationId.None);
            var h = IsolateTile(m, ResourceType.Brick, 8);
            var me = m.State.Current;
            me.Trait = MatchTraitId.ToughHide;
            var other = m.State.Seats[(me.Index + 1) % 3];
            m.State.Board.PlaceRobber(h);
            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.Settlement, me.Owner);
            m.State.Board.VertexBuildings[Corner(h, 2)] = (BuildingType.City, other.Owner);
            Roll(m, 8);
            Eq(ResourceBundle.Zero, me.Hand, "settlements remain blocked");
            Eq(ResourceBundle.Zero, other.Hand, "another player's unprotected city remains blocked");

            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.City, me.Owner);
            m.State.Board.VertexBuildings[Corner(h, 4)] = (BuildingType.City, me.Owner);
            Roll(m, 8);
            Eq(V156Unit(ResourceType.Brick, 2), me.Hand, "one per blocked city");
            foreach (var t in m.State.Board.Tiles.Values)
                if (!t.Coord.Equals(h) && t.NumberToken == 9)
                    t.NumberToken = 5;
            Roll(m, 9);
            Eq(V156Unit(ResourceType.Brick, 2), me.Hand, "a different number gives nothing");

            m.State.ActiveEvent = EventId.Storm;
            m.State.EventTile = h;
            Roll(m, 8);
            Eq(V156Unit(ResourceType.Brick, 2), me.Hand, "Storm still blocks the tile");
            m.State.ActiveEvent = EventId.None;

            var away = m.State.Board.Tiles.Values.First(t => !t.Coord.Equals(h)).Coord;
            m.State.Board.PlaceRobber(away);
            me.Hand = ResourceBundle.Zero;
            Roll(m, 8);
            Eq(V156Unit(ResourceType.Brick, 4), me.Hand, "unblocked cities produce normally");

            foreach (int cards in new[] { 7, 8, 9, 10, 11 })
            {
                me.Hand = V156Unit(ResourceType.Wood, cards);
                Assert.AreEqual(7, m.DiscardLimitFor(me.Index));
                Assert.AreEqual(cards > 7 ? cards / 2 : 0, m.DiscardOwed(me.Index), $"{cards} cards");
            }
        }
        [TestCase(false)]
        [TestCase(true)]
        public void V156_LuckyDice_TriggersAcrossRollers_AndGivesLeastHeld(bool otherRoller)
        {
            var ties = new HashSet<ResourceType>();
            for (int roll = 2; roll <= 12; roll++)
            {
                if (roll == 7)
                    continue;
                var m = Game(CivilizationId.None);
                IsolateTile(m, ResourceType.Wood, 8);
                var holder = m.State.Current;
                holder.Trait = MatchTraitId.LuckyDice;
                holder.Hand = new ResourceBundle { Wood = 0, Brick = 1, Wheat = 1, Sheep = 1, Stone = 1 };
                if (otherRoller)
                    m.State.CurrentSeat = (holder.Index + 1) % 3;
                Roll(m, roll);
                bool pays = roll == 2 || roll == 12 || (!otherRoller && (roll == 3 || roll == 11));
                Eq(new ResourceBundle { Wood = pays ? 1 : 0, Brick = 1, Wheat = 1, Sheep = 1, Stone = 1 },
                    holder.Hand, $"roll {roll}");
            }
            for (int seed = 1; seed <= 30; seed++)
            {
                var m = Game(CivilizationId.None);
                IsolateTile(m, ResourceType.Wood, 8);
                m.State.Current.Trait = MatchTraitId.LuckyDice;
                m.State.Current.Hand = new ResourceBundle { Wood = 1, Brick = 1, Wheat = 1 };
                m.State.PartyRng = new MatchRng(seed);
                Roll(m, 12);
                var hand = m.State.Current.Hand;
                Assert.AreEqual(4, hand.Total);
                Assert.AreEqual(1, hand.Sheep + hand.Stone);
                ties.Add(hand.Sheep == 1 ? ResourceType.Sheep : ResourceType.Stone);
            }
            Assert.AreEqual(2, ties.Count, "v161: Lucky Dice gives least-held (ties random)");
        }

        private static void V156Arrange(MatchController m)
        {
            // Assign all five traits directly so one roll exercises each changed trait in a deterministic position.
            for (int i = 0; i < 5; i++)
            {
                var s = m.State.Seats[i];
                s.Trait = V156Traits[i];
                s.Civilization = s.Trait == MatchTraitId.ToughHide ? CivilizationId.SunKingdom : CivilizationId.None;
                s.Quest = MatchQuestId.None;
                s.Hand = ResourceBundle.Zero;
                s.HasTakenFirstTurn = false;
                s.HeadStartCardSkipped = false;
                s.ProspectorRound = -1;
            }
            m.State.Board.VertexBuildings.Clear();
            var tiles = m.State.Board.Tiles.Values.Where(t => !t.IsDesert && !t.IsFishTile).ToList();
            var used = new HashSet<Vertex>();
            void Put(Vertex v, BuildingType type, int seat)
            {
                m.State.Board.VertexBuildings[v] = (type, m.State.Seats[seat].Owner);
                used.Add(v);
            }
            Put(PortAccess.ServedVertices(m.State.Board, m.State.Ports.First(p => p.SpecificResource.HasValue))[0],
                BuildingType.Settlement, 1);
            var generic = m.State.Ports.Where(p => p.IsGeneric).SelectMany(p => PortAccess.ServedVertices(m.State.Board, p))
                .First(v => !used.Contains(v));
            Put(generic, BuildingType.City, 1);

            var robbed = tiles[0];
            m.State.Board.PlaceRobber(robbed.Coord);
            robbed.NumberToken = 2;
            Put(Corner(robbed.Coord, 0), BuildingType.City, 3);
            Put(Corner(robbed.Coord, 3), BuildingType.City, 3);
            var open = tiles.First(t => !t.Coord.Equals(robbed.Coord) && !used.Contains(Corner(t.Coord, 0)));
            open.NumberToken = 12;
            Put(Corner(open.Coord, 0), BuildingType.City, 2);
            m.State.CurrentSeat = 0;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void V156_OnlineLoopback_AllChangedTraits_HaveMatchingHashes(bool fishermen)
        {
            LoopbackHub.Clear();
            const int seats = 5;
            var peers = new INetSession[seats];
            try
            {
                peers[0] = NetSessionFactory.HostLoopback("P1", seats, "v156-0");
                peers[0].SetRules(c =>
                {
                    c.Seed = 156;
                    c.PartyRules = true;
                    c.Fishermen = fishermen;
                    c.Shenanigans = false;
                    c.EventCards = false;
                    c.TurnTimer = false;
                });
                for (int i = 1; i < seats; i++)
                    peers[i] = NetSessionFactory.JoinLoopback(peers[0].JoinCode, "P" + (i + 1), "v156-" + i);
                foreach (var p in peers) p.SetReady(true);
                peers[0].StartMatch();
                var host = ((LoopbackSession)peers[0]).Runtime;
                var m = host.Match;
                int steps = 0;
                while (m.IsSetup || m.State.IsPicking)
                {
                    Assert.Less(steps++, 300);
                    var c = MatchAi.ChooseCommand(m);
                    if (m.State.Phase == MatchPhase.QuestPick)
                    {
                        var s = m.State.Seats[m.State.ActingSeat];
                        // Prefer a changed trait that nobody has taken yet.
                        foreach (var t in s.TraitOffer)
                            if (V156Traits.Contains(t) && !m.State.Seats.Any(o => o.Trait == t))
                            {
                                c = MatchCommand.PickQuestTrait(s.Index, s.QuestOffer[0], t);
                                break;
                            }
                    }
                    var result = host.SubmitFromSeat(c);
                    Assert.IsTrue(result.Ok, $"{c}: {result.Error}");
                }

                // First play a stretch with normally chosen traits, so the command log can be replayed.
                int naturalRolls = 0;
                while (!m.IsOver && naturalRolls < 40 && steps++ < 4000)
                {
                    var c = MatchAi.ChooseCommand(m);
                    var result = host.SubmitFromSeat(c);
                    Assert.IsTrue(result.Ok, $"{c}: {result.Error}");
                    if (c.Type == MatchCommandType.RollDice)
                    {
                        naturalRolls++;
                        V156CheckViews(host, m);
                    }
                }
                Assert.AreEqual(40, naturalRolls);
                var replayConfig = MatchConfig.Create(seats, seats, 156, m.State.Config.MapSize, partyRules: true);
                replayConfig.Fishermen = fishermen;
                replayConfig.Shenanigans = false;
                replayConfig.EventCards = false;
                replayConfig.TurnTimer = false;
                var replay = MatchController.Replay(replayConfig, host.CommandLog);
                Assert.AreEqual(m.State.ComputeHash(), replay.State.ComputeHash());
                Assert.AreEqual(m.State.PartyRng.State, replay.State.PartyRng.State);

                // Then force all five traits and script the rolls to exercise every new rule online.
                while (!m.IsOver && !m.State.IsPicking && m.State.Phase != MatchPhase.Roll)
                {
                    Assert.Less(steps++, 5000);
                    var c = MatchAi.ChooseCommand(m);
                    var result = host.SubmitFromSeat(c);
                    Assert.IsTrue(result.Ok, $"{c}: {result.Error}");
                }
                Assert.IsFalse(m.IsOver);
                V156Arrange(m);

                int[] rolls = { 2, 3, 11, 12, 7, 8, 7 };
                foreach (int roll in rolls)
                {
                    m.State.PendingDiscards.Clear();
                    for (int d = 1; ; d++)
                    {
                        var rng = new MatchRng(d);
                        if (rng.RollDie() + rng.RollDie() == roll)
                        {
                            m.State.Rng = new MatchRng(d);
                            break;
                        }
                    }
                    m.State.Phase = MatchPhase.Roll;
                    var before = m.State.Seats.Select(s => s.Hand.Total).ToArray();
                    var result = host.SubmitFromSeat(MatchCommand.Simple(MatchCommandType.RollDice, m.State.CurrentSeat));
                    Assert.IsTrue(result.Ok, result.Error);
                    Assert.AreEqual(roll, m.State.LastRoll);
                    if (roll == 2 || roll == 3 || roll == 11 || roll == 12)
                        Assert.GreaterOrEqual(m.State.Seats[1].Hand.Total - before[1], 2, "Harbour Pilot pays online");
                    if (roll == 2)
                        Assert.AreEqual(1, m.State.Seats[4].Hand.Total, "Lucky Dice pays on another player's 2");
                    V156CheckViews(host, m);
                }
                Assert.AreEqual(1, m.State.Seats[0].Hand.Total, "Prospector pays once in the round");
                Assert.IsFalse(m.State.Seats[2].HeadStartCardSkipped);
            }
            finally
            {
                foreach (var p in peers) p?.Dispose();
                LoopbackHub.Clear();
            }
        }

        private static void V156CheckViews(OnlineMatchHost host, MatchController m)
        {
            for (int i = 0; i < m.State.Seats.Count; i++)
            {
                var view = MatchView.FromJson(host.ViewFor(i).ToJson());
                Assert.AreEqual(m.State.ComputeHash(), view.StateHash);
                Assert.IsTrue(view.HasNoHiddenLeaks(m.State, out string leak), leak);
                var display = MatchViewSync.ForDisplay(view, m.State.Board);
                Eq(m.State.Seats[i].Hand, display.State.Seats[i].Hand);
                Assert.AreEqual(m.DiscardLimitFor(i), display.DiscardLimitFor(i));
                CollectionAssert.AreEqual(m.State.Ports.Select(p => (p.Vertex, p.SpecificResource)).ToArray(),
                    display.State.Ports.Select(p => (p.Vertex, p.SpecificResource)).ToArray());
            }
        }
    }
}
