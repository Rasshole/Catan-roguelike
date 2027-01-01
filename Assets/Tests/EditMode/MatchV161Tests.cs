using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public partial class MatchLeadersV152Tests
    {
        [Test]
        public void V161_SeaFolk_EverySecondFishDraw_GivesExtraToken_AndAiValuesFish()
        {
            var m = Game(CivilizationId.SeaFolk, fishermen: true);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            s.FishTokens.Clear();
            s.LeaderProgress = 0;
            m.State.FishBag.Clear();
            for (int i = 0; i < 10; i++) m.State.FishBag.Add(1);

            // v162: extra fish token every 2nd draw removed; 1 token per draw
            CallV155(m, "DrawFishToken", seat);
            Assert.AreEqual(1, s.FishTokenCount);
            CallV155(m, "DrawFishToken", seat);
            Assert.AreEqual(2, s.FishTokenCount);

            // AI placement values lake/fish higher for Sea Folk than another leader
            var lakeV = m.LakeCorners().First();
            int seaScore = MatchAi.PlacementScore(m, lakeV, seat);
            s.Civilization = CivilizationId.ForestFolk;
            int forestScore = MatchAi.PlacementScore(m, lakeV, seat);
            Assert.Greater(seaScore, forestScore, "Sea Folk AI values lake/fish tiles higher");
        }

        [Test]
        public void V161_Quests_SeaMaster_DevExpert_SwappedRoadBuilderHighway_AndCounters()
        {
            Assert.AreEqual("Sea Master", MatchPartyLibrary.Quest(MatchQuestId.Harbourmaster).Name);
            Assert.AreEqual("Long Road", MatchPartyLibrary.Quest(MatchQuestId.RoadBuilder).Name);
            Assert.AreEqual(5, MatchPartyLibrary.Quest(MatchQuestId.RoadBuilder).Target);
            Assert.AreEqual("Road Network", MatchPartyLibrary.Quest(MatchQuestId.Highway).Name);
            Assert.AreEqual(8, MatchPartyLibrary.Quest(MatchQuestId.Highway).Target);
            Assert.AreEqual("Development Expert", MatchPartyLibrary.Quest(MatchQuestId.OreBaron).Name);
            Assert.AreEqual(3, MatchPartyLibrary.Quest(MatchQuestId.OreBaron).Target);
            Assert.AreEqual(5, MatchPartyLibrary.Quest(MatchQuestId.OreEmpire).Target);
            Assert.AreEqual(5, MatchPartyLibrary.Quest(MatchQuestId.Trader).Target);
            Assert.AreEqual(4, MatchPartyLibrary.Quest(MatchQuestId.GrandArmy).Target);

            // Sea Master: any coastal / lake / harbour vertex counts
            var m = Game(CivilizationId.ForestFolk, fishermen: true);
            int seat = m.State.CurrentSeat;
            var s = m.State.Seats[seat];
            m.State.Board.VertexBuildings.Clear();
            var lake = m.LakeCorners();
            m.State.Board.VertexBuildings[lake[0]] = (BuildingType.Settlement, s.Owner);
            Assert.IsFalse(MatchPartyLibrary.Quest(MatchQuestId.Harbourmaster).IsComplete(m, seat));
            m.State.Board.VertexBuildings[lake[2]] = (BuildingType.City, s.Owner);
            Assert.IsFalse(MatchPartyLibrary.Quest(MatchQuestId.Harbourmaster).IsComplete(m, seat), "v163: 2 buildings on water is not enough");
            m.State.Board.VertexBuildings[lake[1]] = (BuildingType.Settlement, s.Owner);
            Assert.IsTrue(MatchPartyLibrary.Quest(MatchQuestId.Harbourmaster).IsComplete(m, seat), "v163: 3 buildings on water completes Sea Master");

            // Visual counters
            s.LeaderProgress = 2;
            var badge = MatchPartyLibrary.LeaderCounterBadge(s);
            Assert.IsTrue(badge.HasValue && badge.Value.text == "2/3" && badge.Value.ready);
            s.Trait = MatchTraitId.RoadCrew;
            s.RoadCrewProgress = 2;
            var tbadge = MatchPartyLibrary.TraitCounterBadge(s);
            Assert.IsTrue(tbadge.HasValue && tbadge.Value.text == "2/3" && tbadge.Value.ready);
        }
    }
}
