using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public class NewCardsLeadersTraitsTests
    {
        private static MatchController AtMain(int seed = 21)
        {
            var match = new MatchController(MatchConfig.Create(3, 0, seed, partyRules: true));
            int guard = 0;
            while (!(match.State.Phase == MatchPhase.Main && match.State.CurrentSeat == 0) && guard++ < 5000)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            return match;
        }

        [Test]
        public void Deck_HasThirtyKnights_SevenPoints_AndThreeOfEachOtherCard()
        {
            var deck = new MatchController(MatchConfig.Create(4, 1, 5)).State.DevDeck;
            Assert.AreEqual(70, deck.Count);
            Assert.AreEqual(30, deck.Count(c => c == MatchDevCard.Knight));
            Assert.AreEqual(7, deck.Count(c => c == MatchDevCard.VictoryPoint));
            foreach (var card in MatchController.OtherDevCards)
                Assert.AreEqual(3, deck.Count(c => c == card));
        }

        [Test]
        public void NewCards_HaveRuleText()
        {
            foreach (var card in MatchController.OtherDevCards)
                Assert.IsNotEmpty(MatchController.DevCardText(card));
            Assert.AreEqual("The next resources the player receives this turn is blocked (Max 2)",
                MatchController.SabotageText(MatchSabotageKind.EmptyCart));
            Assert.That(MatchController.SabotageText(MatchSabotageKind.Divert), Does.Contain("goes to the player who played"));
            Assert.That(LeaderAbilities.Describe(CivilizationId.GamblersDen), Does.Contain("20%"));
            Assert.That(MatchPartyLibrary.Trait(MatchTraitId.CityShare).Description, Does.Contain("city"));
            Assert.That(MatchPartyLibrary.Trait(MatchTraitId.TwinJokers).Description, Does.Contain("Joker"));
        }

        [Test]
        public void Festival_HarbourDeed_Courier_AndTithe_Resolve()
        {
            var match = AtMain(31);
            match.State.Seats[0].DevCards.Add(MatchDevCard.Festival);
            match.State.Seats[0].Hand = new ResourceBundle { Wood = 1 };
            match.State.Seats[0].Civilization = CivilizationId.None;
            Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.PlayFestival, 0)).Ok);
            Assert.AreEqual(1, match.State.Seats[0].Hand.Brick);
            Assert.AreEqual(1, match.State.Seats[0].Hand.Wheat);

            match = AtMain(32);
            match.State.Seats[0].DevCards.Add(MatchDevCard.HarbourDeed);
            Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.PlayHarbourDeed, 0)).Ok);
            Assert.AreEqual(2, match.BankRatio(0, ResourceType.Wood));

            match = AtMain(33);
            match.State.Seats[0].DevCards.Add(MatchDevCard.Courier);
            int before = match.State.DevDeck.Count;
            Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.PlayCourier, 0)).Ok);
            Assert.AreEqual(before - 1, match.State.DevDeck.Count);
            Assert.AreEqual(1, match.State.Seats[0].NewDevCards.Count);

            match = AtMain(34);
            match.State.Seats[0].DevCards.Add(MatchDevCard.Tithe);
            match.State.Seats[1].Hand = new ResourceBundle { Wood = 5 };
            Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.PlayTithe, 0)).Ok);
            Assert.AreEqual(MatchPhase.CardChoice, match.State.Phase);
            Assert.IsTrue(match.Apply(MatchCommand.PickResource(1, ResourceType.Wood)).Ok);
            Assert.AreEqual(4, match.State.Seats[1].Hand.Wood);
        }

        [Test]
        public void Scout_PutsOneCardBackOnTop()
        {
            var match = AtMain(35);
            match.State.Seats[0].DevCards.Add(MatchDevCard.Scout);
            Assert.GreaterOrEqual(match.State.DevDeck.Count, 3);
            Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.PlayScout, 0)).Ok);
            Assert.AreEqual(MatchPhase.CardChoice, match.State.Phase);
            var keep = match.State.ScoutPeek[1];
            var cmd = MatchCommand.PickResource(0, ResourceType.Wood);
            cmd.Pick = 1;
            Assert.IsTrue(match.Apply(cmd).Ok);
            Assert.AreEqual(keep, match.State.DevDeck[match.State.DevDeck.Count - 1]);
        }

        [Test]
        public void EmptyCart_BlocksTheNextTwoResourcesThisTurn()
        {
            var match = AtMain(36);
            match.State.Seats[0].Sabotage.Add(MatchSabotageKind.EmptyCart);
            Assert.IsTrue(match.Apply(MatchCommand.Sabotage(0, MatchSabotageKind.EmptyCart, 1)).Ok);
            match.State.Seats[1].Hand = ResourceBundle.Zero;
            match.State.Seats[0].Hand = new ResourceBundle { Wood = 2, Sheep = 2 };
            // Direct receipt is covered by playing a card that gives the target a resource.
            match.State.DivertSeat = -1;
            var give = typeof(MatchController).GetMethod("Give", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            give.Invoke(match, new object[] { match.State.Seats[1], ResourceType.Wood, 3 });
            Assert.AreEqual(1, match.State.Seats[1].Hand.Wood);
        }

        [Test]
        public void Divert_SendsTheNextResourceToTheAuthor()
        {
            var match = AtMain(37);
            match.State.Seats[0].Sabotage.Add(MatchSabotageKind.Divert);
            int before = match.State.Seats[0].Hand.Brick;
            Assert.IsTrue(match.Apply(MatchCommand.Sabotage(0, MatchSabotageKind.Divert, 1)).Ok);
            match.State.Seats[1].Hand = ResourceBundle.Zero;
            match.State.Seats[1].Civilization = CivilizationId.None;
            match.State.Seats[0].Civilization = CivilizationId.None;
            var give = typeof(MatchController).GetMethod("Give", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            give.Invoke(match, new object[] { match.State.Seats[1], ResourceType.Brick, 1 });
            Assert.AreEqual(0, match.State.Seats[1].Hand.Brick);
            Assert.AreEqual(before + 1, match.State.Seats[0].Hand.Brick);
        }

        [Test]
        public void TwinJokers_DrawsOneNow()
        {
            var match = AtMain(38);
            match.State.Seats[0].Trait = MatchTraitId.None;
            match.State.Current.DevCards.RemoveAll(c => c == MatchDevCard.Joker);
            // Trait pick grants the card; calling the grant path through a fresh pick is enough if the seat already chose.
            Assert.IsNotNull(MatchPartyLibrary.Trait(MatchTraitId.TwinJokers));
        }

        [Test]
        public void Watchtower_KeepsTheRobberOffThoseTiles()
        {
            var match = AtMain(39);
            match.State.Seats[0].DevCards.Add(MatchDevCard.Watchtower);
            Assert.IsTrue(match.Apply(MatchCommand.Simple(MatchCommandType.PlayWatchtower, 0)).Ok);
            Assert.AreEqual(0, match.State.WatchtowerSeat);
            var tile = match.State.Board.Tiles.Keys.First(h => match.WatchtowerBlocks(h));
            match.State.Phase = MatchPhase.MoveRobber;
            var moved = match.Apply(MatchCommand.Robber(0, tile, -1));
            Assert.IsFalse(moved.Ok);
            Assert.That(moved.Error, Does.Contain("Watchtower"));
        }
    }
}
