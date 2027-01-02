using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public class ScoreboardRobberRoadVisualTests
    {
        [TearDown]
        public void TearDown() => LoopbackHub.Clear();

        [Test]
        public void Scoreboard_KeepsRolledOrder_AndGuestSeesTheSameOrder()
        {
            var match = new MatchController(MatchConfig.Create(4, 4, 17));
            CollectionAssert.AreEqual(match.State.TurnOrder, match.State.ScoreboardOrder());
            int first = match.State.TurnOrder[0];
            match.State.CurrentSeat = match.NextSeat(first);
            CollectionAssert.AreEqual(match.State.TurnOrder, match.State.ScoreboardOrder(),
                "the list does not rotate when the current player changes");
            Assert.AreEqual(first, match.State.ScoreboardOrder()[0]);

            LoopbackHub.Clear();
            var host = NetSessionFactory.HostLoopback("Host", 3, "h");
            var guest = NetSessionFactory.JoinLoopback(host.JoinCode, "Guest", "g");
            host.SetRules(c => { c.Seed = 17; c.TurnTimer = false; });
            host.FillEmptySeatsWithAi();
            guest.SetReady(true);
            host.SetReady(true);
            host.StartMatch();
            CollectionAssert.AreEqual(host.HostMatch.State.TurnOrder, host.LatestView.TurnOrder);
            CollectionAssert.AreEqual(host.HostMatch.State.TurnOrder, guest.LatestView.TurnOrder);
            var guestDisplay = MatchViewSync.ForDisplay(guest.LatestView, host.HostMatch.State.Board);
            CollectionAssert.AreEqual(host.HostMatch.State.ScoreboardOrder(), guestDisplay.State.ScoreboardOrder());
            host.Dispose();
            guest.Dispose();
        }

        [Test]
        public void RobberShade_DarkensLegalHoverAndOccupiedTile_ThenClearsTheOldTile()
        {
            var match = AfterSetup();
            match.State.Phase = MatchPhase.MoveRobber;
            match.State.CurrentSeat = match.State.ActingSeat;
            var occupied = match.State.Board.RobberTile ?? match.State.Board.Tiles.Keys.First();
            match.State.Board.PlaceRobber(occupied);
            var legal = match.State.Board.Tiles.Keys.First(h => match.CanPlaceRobber(h));
            var other = match.State.Board.Tiles.Keys.First(h => match.CanPlaceRobber(h) && !h.Equals(legal));

            Assert.IsTrue(RobberTileShade.Dark(match, occupied, null, false), "occupied tile stays dark for everyone");
            Assert.IsTrue(RobberTileShade.Dark(match, legal, legal, true), "legal hover darkens for the mover");
            Assert.IsFalse(RobberTileShade.Dark(match, legal, legal, false), "hover shade is local to the mover");
            Assert.IsFalse(RobberTileShade.Dark(match, other, legal, true), "previous hover clears");
            Assert.IsFalse(match.CanPlaceRobber(occupied), "occupied tile is not a legal hover");
            Assert.IsTrue(RobberTileShade.Dark(match, occupied, occupied, true), "occupied tile stays dark under the cursor");

            match.State.Board.PlaceRobber(legal);
            Assert.IsFalse(RobberTileShade.Dark(match, occupied, null, false), "old tile loses stale shade");
            Assert.IsTrue(RobberTileShade.Dark(match, legal, null, false));
        }

        [Test]
        public void PaidRoad_HidesWhenBroke_FreeRoadsStayVisible()
        {
            var setup = new MatchController(MatchConfig.Create(3, 3, 8));
            int setupSeat = setup.State.ActingSeat;
            setup.State.Seats[setupSeat].Hand = ResourceBundle.Zero;
            Assert.IsTrue(setup.Apply(MatchCommand.AtVertex(MatchCommandType.PlaceSetupSettlement, setupSeat,
                setup.ValidSetupSettlements().First())).Ok);
            Assert.IsNotEmpty(MatchBoardPick.Targets(setup, MatchBuildMode.Auto).edges, "setup roads stay visible with no resources");

            var match = AfterSetup();
            int seat = match.State.CurrentSeat;
            match.State.Phase = MatchPhase.Main;
            match.State.Seats[seat].Hand = new ResourceBundle { Wood = 1, Brick = 1 };
            var edge = match.ValidRoads(seat).First();
            Assert.IsNotEmpty(MatchBoardPick.Targets(match, MatchBuildMode.Road).edges);
            Assert.IsTrue(match.Apply(MatchCommand.AtEdge(MatchCommandType.BuildRoad, seat, edge)).Ok);
            Assert.AreEqual(0, match.State.Seats[seat].Hand.Total);
            Assert.IsEmpty(MatchBoardPick.Targets(match, MatchBuildMode.Road).edges, "no paid road looks placeable after the last resources");
            Assert.IsFalse(match.Apply(MatchCommand.AtEdge(MatchCommandType.BuildRoad, seat, match.ValidRoads(seat).First())).Ok);

            match.State.Phase = MatchPhase.RoadBuilding;
            match.State.FreeRoadsLeft = 2;
            Assert.IsNotEmpty(MatchBoardPick.Targets(match, MatchBuildMode.Auto).edges, "Road Building stays visible with no resources");

            var view = MatchView.ForSeat(match.State, seat);
            var display = MatchViewSync.ForDisplay(view, match.State.Board);
            display.State.Phase = MatchPhase.Main;
            display.State.CurrentSeat = seat;
            display.State.Seats[seat].Hand = ResourceBundle.Zero;
            Assert.IsEmpty(MatchBoardPick.Targets(display, MatchBuildMode.Road).edges, "guest highlight follows synced empty hand");
        }

        private static MatchController AfterSetup()
        {
            var match = new MatchController(MatchConfig.Create(3, 3, 8));
            int guard = 0;
            while (match.IsSetup && guard++ < 40)
                Assert.IsTrue(match.Apply(MatchAi.ChooseCommand(match)).Ok);
            return match;
        }
    }
}
