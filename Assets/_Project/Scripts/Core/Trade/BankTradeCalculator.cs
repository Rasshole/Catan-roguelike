using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Shop;

namespace CatanRoguelike.Core.Trade
{
    public static class BankTradeCalculator
    {
        public const int BankRate = 4;
        public const int GenericPortRate = 3;
        public const int SpecificPortRate = 2;

        public static int GetGiveRateForResource(GameState state, PlayerId player, ResourceType give)
        {
            var blocked = state.EventBlockedPortVertex;
            if (PortAccess.HasSpecificPort(state.Board, player, give, state.Ports, blocked))
                return SpecificPortRate;
            if (CivilizationRules.MerchantFirstTradeTwoToOne(state, player))
                return SpecificPortRate;
            if (give == ResourceType.Sheep && CivilizationRules.ShepherdFirstWoolAvailable(state, player))
                return SpecificPortRate;
            if (give == ResourceType.Wood && CivilizationRules.ForestFirstWoodAvailable(state, player))
                return SpecificPortRate;
            if (PortAccess.HasGenericPort(state.Board, player, state.Ports, blocked))
                return GenericPortRate;
            return CivilizationRules.BankRate(state, player, give, BankRate);
        }

        /// <summary>
        /// Cards paid for receiving <paramref name="receiveAmount"/>. For the Merchant Republic only the first
        /// exchanged card gets the daily 3:1 rate; further cards in the same trade use the normal or harbour rate.
        /// </summary>
        public static int GetPayAmount(GameState state, PlayerId player, ResourceType give, int receiveAmount)
        {
            int rate = GetGiveRateForResource(state, player, give);
            bool firstBonus = CivilizationRules.MerchantTradeAvailable(state, player)
                || (give == ResourceType.Sheep && CivilizationRules.ShepherdFirstWoolAvailable(state, player))
                || (give == ResourceType.Wood && CivilizationRules.ForestFirstWoodAvailable(state, player));
            if (receiveAmount <= 1 || !firstBonus)
                return rate * receiveAmount;
            int savedMerchant = state.MerchantBankTradeDay;
            int savedShepherd = state.ShepherdWoolTradeDay;
            int savedForest = state.ForestWoodTradeDay;
            try
            {
                CivilizationRules.RecordBankTrade(state, player, give);
                return rate + GetGiveRateForResource(state, player, give) * (receiveAmount - 1);
            }
            finally
            {
                state.MerchantBankTradeDay = savedMerchant;
                state.ShepherdWoolTradeDay = savedShepherd;
                state.ForestWoodTradeDay = savedForest;
            }
        }

        public static bool CanTrade(
            GameState state,
            PlayerId player,
            ResourceType give,
            ResourceType receive,
            int receiveAmount)
        {
            if (receiveAmount <= 0 || give == receive)
                return false;

            int pay = GetPayAmount(state, player, give, receiveAmount);
            var inv = player == PlayerId.Human ? state.PlayerInventory : state.AiInventory;
            return inv[give] >= pay;
        }

        public static bool TryExecute(
            GameState state,
            PlayerId player,
            ResourceType give,
            ResourceType receive,
            int receiveAmount)
        {
            if (!CanTrade(state, player, give, receive, receiveAmount))
                return false;

            int pay = GetPayAmount(state, player, give, receiveAmount);
            CivilizationRules.RecordBankTrade(state, player, give);

            if (player == PlayerId.Human)
            {
                var inv = state.PlayerInventory;
                inv.Set(give, inv[give] - pay);
                inv.Set(receive, inv[receive] + receiveAmount);
                state.PlayerInventory = inv;
            }
            else
            {
                var inv = state.AiInventory;
                inv.Set(give, inv[give] - pay);
                inv.Set(receive, inv[receive] + receiveAmount);
                state.AiInventory = inv;
            }

            return true;
        }
    }
}
