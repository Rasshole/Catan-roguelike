using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using NUnit.Framework;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Tests
{
    /// <summary>v157: Road Crew, Tough Hide, Head Start, Ore Empire and Sun Kingdom.</summary>
    public partial class MatchLeadersV152Tests
    {
        private static void V157BuildRoad(MatchController m)
        {
            int seat = m.State.CurrentSeat;
            Ok(m, MatchCommand.AtEdge(MatchCommandType.BuildRoad, seat, m.ValidRoads(seat).First()));
        }

        [Test]
        public void V157_RoadCrew_IgnoresSetupRoadBuildingAndFishRoads()
        {
            var m = Game(CivilizationId.ForestFolk, fishermen: true);
            var me = m.State.Current;
            me.Trait = MatchTraitId.RoadCrew;
            me.Quest = MatchQuestId.None;
            Assert.AreEqual(0, m.RoadCrewPiecesBuilt(me.Index), "setup");

            me.Hand = new ResourceBundle { Wood = 1, Brick = 1 };
            V157BuildRoad(m);
            Assert.AreEqual(1, m.RoadCrewPiecesBuilt(me.Index), "a discounted but paid road counts");

            // v159: Road Building and fish roads DO count toward Road Crew (only setup roads don't).
            me.DevCards.Add(MatchDevCard.RoadBuilding);
            Ok(m, MatchCommand.Simple(MatchCommandType.PlayRoadBuilding, me.Index));
            V157BuildRoad(m);
            V157BuildRoad(m);
            Assert.AreEqual(MatchPhase.Main, m.State.Phase);
            Assert.AreEqual(3, m.RoadCrewPiecesBuilt(me.Index));

            me.SetFishTokens(3, 2);
            Ok(m, MatchCommand.SpendFish(me.Index, MatchController.FishSpendRoad));
            V157BuildRoad(m);
            Assert.AreEqual(MatchPhase.Main, m.State.Phase);
            Assert.AreEqual(4, m.RoadCrewPiecesBuilt(me.Index));

            me.Hand = new ResourceBundle { Wood = 1, Brick = 1 };
            V157BuildRoad(m);
            Assert.AreEqual(5, m.RoadCrewPiecesBuilt(me.Index));
            Assert.IsTrue(m.IsNextRoadCrewPieceFree(me.Index), "6th post-setup road is free");
            me.Hand = ResourceBundle.Zero;
            V157BuildRoad(m);
            Assert.AreEqual(6, m.RoadCrewPiecesBuilt(me.Index));
            Assert.IsFalse(m.IsNextRoadCrewPieceFree(me.Index));
        }

        [Test]
        public void V157_ToughHide_EverySecondSeven_GivesLeastHeld_RandomTies()
        {
            var seen = new HashSet<ResourceType>();
            var m = Game(CivilizationId.None);
            var holder = m.State.Seats[(m.State.CurrentSeat + 1) % 3];
            holder.Trait = MatchTraitId.ToughHide;
            holder.Hand = new ResourceBundle { Wood = 1, Brick = 1, Wheat = 1, Sheep = 1, Stone = 0 };
            m.State.SevensRolled = 0;
            Roll(m, 7);
            Eq(new ResourceBundle { Wood = 1, Brick = 1, Wheat = 1, Sheep = 1, Stone = 0 }, holder.Hand, "first 7");
            Roll(m, 7);
            Assert.AreEqual(5, holder.Hand.Total, "v161: second 7 gives 1 random resource");

            for (int seed = 1; seed <= 60; seed++)
            {
                m = Game(CivilizationId.None);
                holder = m.State.Current;
                holder.Trait = MatchTraitId.ToughHide;
                holder.Hand = new ResourceBundle { Wood = 1, Brick = 1, Wheat = 1 };
                m.State.SevensRolled = 3;
                m.State.PartyRng = new MatchRng(seed);
                Roll(m, 7);
                Assert.AreEqual(4, holder.Hand.Total);
                foreach (var r in MatchController.AllResources)
                    if (holder.Hand[r] > (r == ResourceType.Wood || r == ResourceType.Brick || r == ResourceType.Wheat ? 1 : 0))
                        seen.Add(r);
            }
            Assert.AreEqual(5, seen.Count, "v161: Tough Hide gives any random resource");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void V158_SunKingdom_OnlyComboPreventsStealingAndBlocking(bool combo)
        {
            var m = Game(CivilizationId.NorthernRaiders, fishermen: true);
            int thief = m.State.CurrentSeat;
            var sun = m.State.Seats[(thief + 1) % 3];
            var other = m.State.Seats[(thief + 2) % 3];
            sun.Civilization = CivilizationId.SunKingdom;
            sun.Trait = combo ? MatchTraitId.ToughHide : MatchTraitId.None;
            Assert.IsFalse(m.IsRobberImmune(sun.Index), "v160: combo removed");

            var h = IsolateTile(m, ResourceType.Brick, 8);
            m.State.Board.PlaceRobber(h);
            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.Settlement, sun.Owner);
            m.State.Board.VertexBuildings[Corner(h, 3)] = (BuildingType.City, sun.Owner);
            Roll(m, 8);
            Assert.AreEqual(1, sun.Hand.Brick, "v160: blocked city saves 1 resource (no combo)");

            if (combo)
            {
                // v160: combo removed; Sun Kingdom + Tough Hide cannot be combined and has no robber immunity.
                sun.Hand = new ResourceBundle { Wood = 6 };
                other.Hand = ResourceBundle.Zero;
                m.State.SevensRolled = 0;
                Roll(m, 7);
                Assert.AreEqual(1, m.State.Current.LeaderProgress, "v160: Northern Raiders can raid Sun Kingdom");
                Assert.AreEqual(5, sun.Hand.Wood);
                return;
            }

            if (!combo)
            {
                sun.Trait = MatchTraitId.HeadStart; // another trait doesn't protect Sun Kingdom
                sun.Hand = new ResourceBundle { Wood = 6 };
                other.Hand = new ResourceBundle { Brick = 1 };
                Roll(m, 7);
                Assert.AreEqual(1, m.State.Current.LeaderProgress, "Northern Raiders can raid Sun Kingdom alone");
                Assert.AreEqual(5, sun.Hand.Wood, "raided 1 Wood");

                var tile = m.State.Board.Tiles.Values.First(t => !t.Coord.Equals(h) && t.HasRobber == false).Coord;
                m.State.Board.PlaceRobber(tile);
                m.State.PendingDiscards.Clear();
                sun.Hand = new ResourceBundle { Wood = 4 };
                m.State.Phase = MatchPhase.MoveRobber;
                m.State.ResumePhase = MatchPhase.Main;
                CollectionAssert.Contains(m.RobberVictims(thief, h).ToList(), sun.Index);
                Ok(m, MatchCommand.Robber(thief, h, sun.Index));
                Assert.AreEqual(3, sun.Hand.Wood, "v164: robber can steal from Sun Kingdom");

                m.State.Board.PlaceRobber(tile);
                m.State.Current.DevCards.Add(MatchDevCard.Knight);
                m.State.Phase = MatchPhase.Main;
                Ok(m, MatchCommand.Simple(MatchCommandType.PlayKnight, thief));
                Assert.AreEqual(MatchPhase.MoveRobber, m.State.Phase);
                Ok(m, MatchCommand.Robber(thief, h, sun.Index));
                Assert.AreEqual(2, sun.Hand.Wood, "Knight steals from Sun Kingdom alone");

                m.State.Phase = MatchPhase.Main;
                other.Hand = ResourceBundle.Zero;
                m.State.Current.SetFishTokens(3);
                Assert.IsTrue(m.CanSpendFish(thief, MatchController.FishSpendSteal));
                Ok(m, MatchCommand.SpendFish(thief, MatchController.FishSpendSteal, sun.Index));
                Assert.AreEqual(1, sun.Hand.Wood, "3 fish steal from Sun Kingdom alone");
                return;
            }

            sun.Hand = new ResourceBundle { Wood = 6 };
            other.Hand = ResourceBundle.Zero;
            m.State.SevensRolled = 0;
            Roll(m, 7);
            Assert.AreEqual(0, m.State.Current.LeaderProgress, "Northern Raiders found nobody to raid");
            Assert.AreEqual(6, sun.Hand.Total);

            var away = m.State.Board.Tiles.Values.First(t => !t.Coord.Equals(h) && t.HasRobber == false).Coord;
            m.State.Board.PlaceRobber(away);
            m.State.PendingDiscards.Clear();
            m.State.Phase = MatchPhase.MoveRobber;
            m.State.ResumePhase = MatchPhase.Main;
            Assert.IsEmpty(m.RobberVictims(thief, h));
            Assert.IsFalse(m.Apply(MatchCommand.Robber(thief, h, sun.Index)).Ok);
            Ok(m, MatchCommand.Robber(thief, h, -1));
            Assert.AreEqual(h, m.State.Board.RobberTile);
            Assert.AreEqual(6, sun.Hand.Total, "the only adjacent player loses nothing");

            // Knight uses the same robber move.
            sun.Hand = new ResourceBundle { Wood = 6 };
            m.State.Current.DevCards.Add(MatchDevCard.Knight);
            m.State.Phase = MatchPhase.Main;
            Ok(m, MatchCommand.Simple(MatchCommandType.PlayKnight, thief));
            Assert.AreEqual(MatchPhase.MoveRobber, m.State.Phase);
            Ok(m, MatchCommand.Robber(thief, away, -1));

            m.State.Phase = MatchPhase.Main;
            m.State.Current.SetFishTokens(3);
            Assert.IsFalse(m.CanSpendFish(thief, MatchController.FishSpendSteal), "no stealable opponent");
            other.Hand = new ResourceBundle { Brick = 1 };
            Assert.IsTrue(m.CanSpendFish(thief, MatchController.FishSpendSteal));
            Assert.IsFalse(m.Apply(MatchCommand.SpendFish(thief, MatchController.FishSpendSteal, sun.Index)).Ok);
            Assert.AreEqual(3, m.State.Current.Fish, "a refused steal doesn't spend fish");
            Assert.AreEqual(6, sun.Hand.Total);

            // Raiders choose the unprotected player even though Sun Kingdom holds more.
            m.State.Phase = MatchPhase.Main;
            m.State.SevensRolled = 2;
            Roll(m, 7);
            Assert.AreEqual(1, m.State.Current.LeaderProgress);
            Assert.AreEqual(6, sun.Hand.Total);
            Assert.AreEqual(0, other.Hand.Total);
        }

        [Test]
        public void V157_HeadStart_ReceivesFirstProduction_AndOreEmpireNeedsThree()
        {
            var m = Game(CivilizationId.None);
            var h = IsolateTile(m, ResourceType.Stone, 8);
            var me = m.State.Current;
            me.Trait = MatchTraitId.HeadStart;
            me.Quest = MatchQuestId.OreEmpire;
            m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.City, me.Owner);
            m.State.Board.VertexBuildings[Corner(h, 2)] = (BuildingType.Settlement, me.Owner);
            var q = MatchPartyLibrary.Quest(MatchQuestId.OreEmpire);
            Assert.AreEqual(1, q.Points);

            int ore = MatchPartyLibrary.BuildingsBordering(m, me.Index, ResourceType.Stone);
            Assert.AreEqual(2, ore);
            Assert.IsFalse(q.IsComplete(m, me.Index));
            Roll(m, 8);
            Assert.AreEqual(3, me.Hand.Stone, "first production is paid in full");
            m.State.Board.VertexBuildings[Corner(h, 4)] = (BuildingType.City, me.Owner);
            Assert.IsTrue(q.IsComplete(m, me.Index), "v162: 5 VP completes Ore Empire");
            m.State.Board.VertexBuildings[Corner(h, 2)] = (BuildingType.City, me.Owner);
            Assert.IsTrue(q.IsComplete(m, me.Index), "v161: 3 cities = 6 VP on ore");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void V157_SunKingdomCombo_LakeFishAreNotBlocked(bool combo)
        {
            var m = Game(CivilizationId.SunKingdom, fishermen: true);
            var me = m.State.Current;
            me.Trait = combo ? MatchTraitId.ToughHide : MatchTraitId.None;
            m.State.Board.VertexBuildings.Clear();
            var lake = m.State.Board.LakeHex.Value;
            m.State.Board.VertexBuildings[m.LakeCorners()[0]] = (BuildingType.City, me.Owner);
            foreach (var s in m.State.Seats)
                s.FishTokens.Clear();
            m.State.Board.PlaceRobber(lake);
            Roll(m, 2);
            Assert.AreEqual(0, me.FishTokens.Count, "v160: Sun Kingdom + Tough Hide combo removed");
        }

        [Test]
        public void V157_OnlineLoopback_ChangedRulesAndCombo_HaveMatchingHashes()
        {
            LoopbackHub.Clear();
            const int seats = 4;
            var peers = new INetSession[seats];
            try
            {
                peers[0] = NetSessionFactory.HostLoopback("P1", seats, "v157-0");
                peers[0].SetRules(c =>
                {
                    c.Seed = 157;
                    c.PartyRules = true;
                    c.Fishermen = true;
                    c.Shenanigans = false;
                    c.EventCards = false;
                    c.TurnTimer = false;
                });
                for (int i = 1; i < seats; i++)
                    peers[i] = NetSessionFactory.JoinLoopback(peers[0].JoinCode, "P" + (i + 1), "v157-" + i);
                foreach (var p in peers) p.SetReady(true);
                peers[0].StartMatch();
                var host = ((LoopbackSession)peers[0]).Runtime;
                var m = host.Match;
                int steps = 0;
                int rolls = 0;
                while (!m.IsOver && rolls < 40)
                {
                    Assert.Less(steps++, 4000);
                    var c = MatchAi.ChooseCommand(m);
                    if (m.State.Phase == MatchPhase.CivPick)
                    {
                        var s = m.State.Seats[m.State.ActingSeat];
                        if (s.CivOffer.Contains(CivilizationId.SunKingdom))
                            c = MatchCommand.PickCiv(s.Index, CivilizationId.SunKingdom);
                    }
                    if (m.State.Phase == MatchPhase.QuestPick)
                    {
                        var s = m.State.Seats[m.State.ActingSeat];
                        var wanted = new[] { MatchTraitId.RoadCrew, MatchTraitId.ToughHide, MatchTraitId.HeadStart };
                        foreach (var t in s.TraitOffer)
                            if (wanted.Contains(t))
                            {
                                c = MatchCommand.PickQuestTrait(s.Index,
                                    s.QuestOffer.Contains(MatchQuestId.OreEmpire) ? MatchQuestId.OreEmpire : s.QuestOffer[0], t);
                                break;
                            }
                    }
                    var result = host.SubmitFromSeat(c);
                    Assert.IsTrue(result.Ok, $"{c}: {result.Error}");
                    if (c.Type == MatchCommandType.RollDice || c.Type == MatchCommandType.BuildRoad)
                    {
                        if (c.Type == MatchCommandType.RollDice) rolls++;
                        V157CheckViews(host, m);
                    }
                }
                Assert.AreEqual(40, rolls);
                var cfg = MatchConfig.Create(seats, seats, 157, m.State.Config.MapSize, partyRules: true);
                cfg.Fishermen = true;
                cfg.Shenanigans = false;
                cfg.EventCards = false;
                cfg.TurnTimer = false;
                var replay = MatchController.Replay(cfg, host.CommandLog);
                Assert.AreEqual(m.State.ComputeHash(), replay.State.ComputeHash());
                CollectionAssert.AreEqual(m.State.Seats.Select(s => s.RoadCrewProgress).ToArray(),
                    replay.State.Seats.Select(s => s.RoadCrewProgress).ToArray());

                // Force all changed rules onto the online board.
                while (!m.IsOver && m.State.Phase != MatchPhase.Roll)
                {
                    Assert.Less(steps++, 5000);
                    var c = MatchAi.ChooseCommand(m);
                    var r = host.SubmitFromSeat(c);
                    Assert.IsTrue(r.Ok, $"{c}: {r.Error}");
                }
                Assert.IsFalse(m.IsOver);
                foreach (var s in m.State.Seats)
                {
                    s.Civilization = CivilizationId.None;
                    s.Trait = MatchTraitId.None;
                    s.Quest = MatchQuestId.None;
                    s.RoadCrewProgress = 0;
                    s.Hand = Rich;
                    s.HasTakenFirstTurn = true;
                }
                int current = m.State.CurrentSeat;
                var me = m.State.Current;
                var sun = m.State.Seats[(current + 1) % seats];
                var hide = m.State.Seats[(current + 2) % seats];
                me.Trait = MatchTraitId.RoadCrew;
                sun.Civilization = CivilizationId.SunKingdom;
                sun.Trait = MatchTraitId.ToughHide;
                hide.Civilization = CivilizationId.SunKingdom;

                var h = IsolateTile(m, ResourceType.Brick, 8);
                m.State.Board.PlaceRobber(h);
                m.State.Board.VertexBuildings[Corner(h, 0)] = (BuildingType.City, sun.Owner);
                m.State.Board.VertexBuildings[Corner(h, 3)] = (BuildingType.City, hide.Owner);
                m.State.Board.VertexBuildings[Corner(h, 5)] = (BuildingType.City, hide.Owner);

                void Send(MatchCommand c)
                {
                    var r = host.SubmitFromSeat(c);
                    Assert.IsTrue(r.Ok, $"{c}: {r.Error}");
                    V157CheckViews(host, m);
                }
                void RollOnline(int roll)
                {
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
                    Send(MatchCommand.Simple(MatchCommandType.RollDice, current));
                }

                RollOnline(8);
                Assert.AreEqual(1, sun.Hand.Brick, "v160: combo removed");
                Assert.AreEqual(1, hide.Hand.Total, "Sun Kingdom saves 1 resource per roll");

                var away = m.State.Board.Tiles.Values.First(t => !t.Coord.Equals(h) && !t.IsFishTile).Coord;
                m.State.Phase = MatchPhase.MoveRobber;
                m.State.ResumePhase = MatchPhase.Main;
                m.State.Board.PlaceRobber(away);
                CollectionAssert.AreEquivalent(new[] { sun.Index, hide.Index }, m.RobberVictims(current, h).ToList(),
                    "v160: both can be robbed since combo is removed");
                Send(MatchCommand.Robber(current, h, hide.Index));
                Assert.AreEqual(0, hide.Hand.Total, "online robber steals from Sun Kingdom alone");

                sun.Hand = new ResourceBundle { Wood = 1, Brick = 1, Wheat = 1, Sheep = 1 };
                m.State.SevensRolled = 1;
                RollOnline(7);
                Assert.AreEqual(5, sun.Hand.Total, "v161: Tough Hide gives 1 random resource");
                m.State.PendingDiscards.Clear();

                m.State.Phase = MatchPhase.Main;
                me.Hand = new ResourceBundle { Wood = 2, Brick = 2 };
                for (int i = 0; i < 3; i++)
                    Send(MatchCommand.AtEdge(MatchCommandType.BuildRoad, current, m.ValidRoads(current).First()));
                Assert.AreEqual(0, me.Hand.Total);
                Assert.AreEqual(3, me.RoadCrewProgress);
            }
            finally
            {
                foreach (var p in peers) p?.Dispose();
                LoopbackHub.Clear();
            }
        }

        private static void V157CheckViews(OnlineMatchHost host, MatchController m)
        {
            for (int i = 0; i < m.State.Seats.Count; i++)
            {
                var view = MatchView.FromJson(host.ViewFor(i).ToJson());
                Assert.AreEqual(m.State.ComputeHash(), view.StateHash);
                Assert.IsTrue(view.HasNoHiddenLeaks(m.State, out string leak), leak);
                var display = MatchViewSync.ForDisplay(view, m.State.Board);
                Eq(m.State.Seats[i].Hand, display.State.Seats[i].Hand);
                for (int j = 0; j < m.State.Seats.Count; j++)
                {
                    Assert.AreEqual(m.State.Seats[j].RoadCrewProgress, display.State.Seats[j].RoadCrewProgress);
                    Assert.AreEqual(m.IsNextRoadCrewPieceFree(j), display.IsNextRoadCrewPieceFree(j));
                }
            }
        }
    }
}
