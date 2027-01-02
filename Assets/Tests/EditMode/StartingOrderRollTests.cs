using System.Linq;
using CatanRoguelike.Core.Match;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public class StartingOrderRollTests
    {
        [Test]
        public void SameSeed_RollsTheSameStartingOrder()
        {
            var a = new MatchController(MatchConfig.Create(4, 0, 17));
            var b = new MatchController(MatchConfig.Create(4, 0, 17));
            CollectionAssert.AreEqual(a.State.TurnOrder, b.State.TurnOrder);
            CollectionAssert.AreEqual(a.State.OrderRolls, b.State.OrderRolls);
            Assert.AreEqual(4, a.State.TurnOrder.Distinct().Count());
            Assert.IsNotEmpty(a.State.OrderRolls);
            Assert.AreEqual(a.State.TurnOrder[0], a.State.CurrentSeat);
        }

        [Test]
        public void PartyPickAndSetup_FollowTheRolledOrder()
        {
            var match = new MatchController(MatchConfig.Create(3, 0, 19, partyRules: true));
            Assert.AreEqual(MatchPhase.CivPick, match.State.Phase);
            Assert.AreEqual(match.State.TurnOrder[0], match.State.ActingSeat);
            Assert.That(match.State.Log, Has.Some.Contains("rolled"));
            Assert.That(match.State.OrderRolls, Has.Some.Contains(":"));
            var replay = new MatchController(MatchConfig.Create(3, 0, 19, partyRules: true));
            CollectionAssert.AreEqual(match.State.TurnOrder, replay.State.TurnOrder);
        }
    }
}
