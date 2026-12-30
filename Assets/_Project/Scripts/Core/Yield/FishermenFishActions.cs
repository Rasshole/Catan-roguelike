using System;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Cards;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Map;

namespace CatanRoguelike.Core.Yield
{
    public static class FishermenFishActions
    {
        public static bool TrySpend(
            GameState state,
            PlayerId player,
            FishermenSpendAction action,
            ResourceType? resource = null,
            System.Collections.Generic.IReadOnlyList<int> tokens = null,
            CardEngine cards = null)
        {
            if (!FishermenRules.IsEnabled(state))
                return false;

            int cost = CivilizationRules.FishCost(state, player, action);
            if ((player == PlayerId.Human ? state.PlayerFish : state.AiFish) < cost)
                return false;
            if (action == FishermenSpendAction.DrawResource
                && (resource == null || !state.Bank.CanWithdraw(resource.Value, 1)))
                return false;
            if (action == FishermenSpendAction.StealFromOpponent)
            {
                var target = player == PlayerId.Human ? PlayerId.Ai : PlayerId.Human;
                if (CivilizationRules.Is(state, target, CivilizationId.SunKingdom))
                    return false;
            }
            if (!FishTokenBag.TryPay(state, player, cost, tokens))
                return false;

            switch (action)
            {
                case FishermenSpendAction.MoveRobberOffBoard:
                    state.Board.ClearRobber();
                    break;
                case FishermenSpendAction.StealFromOpponent:
                    StealOneResource(state, player);
                    break;
                case FishermenSpendAction.FreeRoad:
                    if (player == PlayerId.Human)
                        state.FreeRoadCharges++;
                    break;
                case FishermenSpendAction.DrawResource:
                    if (resource == null || !GrantChosenBankResource(state, player, resource.Value))
                        return false;
                    break;
                case FishermenSpendAction.DrawDevelopmentCard:
                    cards?.DrawToHand(state, player, 1);
                    break;
            }

            return true;
        }

        private static void StealOneResource(GameState state, PlayerId player)
        {
            var victim = player == PlayerId.Human ? PlayerId.Ai : PlayerId.Human;
            if (CivilizationRules.Is(state, victim, CivilizationId.SunKingdom))
                return;
            var inv = state.GetInventory(victim);
            var types = new[] { ResourceType.Wood, ResourceType.Brick, ResourceType.Wheat, ResourceType.Sheep, ResourceType.Stone };
            int seed = state.FishermenRunSeed ^ (state.Board?.DayNumber ?? 0) ^ 0x57EA;
            var rng = new Random(seed);
            for (int i = types.Length - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (types[i], types[j]) = (types[j], types[i]);
            }

            foreach (var type in types)
            {
                if (inv[type] <= 0)
                    continue;
                inv.Add(type, -1);
                state.SetInventory(victim, inv);
                var thief = state.GetInventory(player);
                thief.Add(type, 1);
                state.SetInventory(player, thief);
                return;
            }
        }

        private static bool GrantChosenBankResource(GameState state, PlayerId player, ResourceType type)
        {
            if (!state.Bank.TryWithdraw(type, 1))
                return false;
            var inv = state.GetInventory(player);
            inv.Add(type, 1);
            state.SetInventory(player, inv);
            return true;
        }
    }
}
