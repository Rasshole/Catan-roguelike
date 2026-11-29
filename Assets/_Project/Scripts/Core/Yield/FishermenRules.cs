using CatanRoguelike.Core;

namespace CatanRoguelike.Core.Yield
{
    public enum FishermenSpendAction
    {
        MoveRobberOffBoard = 2,
        StealFromOpponent = 3,
        DrawResource = 4,
        FreeRoad = 5,
        DrawDevelopmentCard = 7
    }

    /// <summary>Official Traders &amp; Barbarians Fishermen of Catan spend costs (lake version).</summary>
    public static class FishermenRules
    {
        public static int GetFishCost(FishermenSpendAction action) => (int)action;

        public static bool CanSpend(int fishBalance, FishermenSpendAction action) =>
            fishBalance >= GetFishCost(action);

        public static bool IsEnabled(GameState state) =>
            state != null && state.FishermenOfCatanEnabled;
    }
}
