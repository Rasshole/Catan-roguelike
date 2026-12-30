using System;

namespace CatanRoguelike.Core.Civilizations
{
    /// <summary>v152: one small ability per leader, shared by single-player and pass-and-play / online.</summary>
    public static class LeaderAbilities
    {
        public static string Describe(CivilizationId civ, bool singlePlayer = false) => civ switch
        {
            CivilizationId.SeaFolk => singlePlayer
                ? "Each morning, draw 1 random fish token (max 7 held). No Fishermen: bank trades Lumber at 3:1."
                : "Start of your turn: draw 1 random fish token (max 7 held). No Fishermen: bank trades Lumber at 3:1.",
            CivilizationId.ForestFolk => "Every second road you build after setup costs 1 less Lumber.",
            CivilizationId.MerchantRepublic => "Trade Grain with the bank at 3:1, even without a harbour.",
            CivilizationId.SteppeNomads => "The first two settlements you build after setup cost 1 less Brick.",
            CivilizationId.HighlandClans => "Your first city costs 1 less Ore.",
            CivilizationId.ShepherdKingdom => "Trade Wool with the bank at 3:1, even without a harbour.",
            CivilizationId.Brickwrights => "Every second road you build after setup costs 1 less Brick.",
            CivilizationId.Academy => singlePlayer
                ? "Every third night, draw 1 extra card."
                : "The first two development cards you buy cost 1 less Grain.",
            CivilizationId.NorthernRaiders => singlePlayer
                ? "Twice per game: when a 7 is rolled, steal 1 random resource from your opponent."
                : "Twice per game: when you roll a 7, steal 1 random resource from the opponent with the most resource cards.",
            CivilizationId.SunKingdom => singlePlayer
                ? "If the robber blocks your city on a matching roll, gain 1 of that resource (once per morning at most)."
                : "If the robber blocks your city on a matching roll, gain 1 of that resource (once per roll at most).",
            _ => ""
        };

        public static string Kind(CivilizationId civ) => civ switch
        {
            CivilizationId.SeaFolk => "FISHING",
            CivilizationId.ForestFolk or CivilizationId.Brickwrights => "ROADS",
            CivilizationId.MerchantRepublic or CivilizationId.ShepherdKingdom => "TRADE",
            CivilizationId.SteppeNomads => "SETTLEMENTS",
            CivilizationId.HighlandClans => "CITIES",
            CivilizationId.Academy => "CARDS",
            CivilizationId.NorthernRaiders => "RAIDING",
            CivilizationId.SunKingdom => "DEFENCE",
            _ => ""
        };

        private static int Less(int n) => Math.Max(0, n - 1);

        /// <summary>Discount for the next road. <paramref name="progress"/> counts roads built after setup.</summary>
        public static ResourceBundle Road(CivilizationId civ, int progress, ResourceBundle c)
        {
            if (progress % 2 != 1)
                return c;
            if (civ == CivilizationId.ForestFolk) c.Wood = Less(c.Wood);
            if (civ == CivilizationId.Brickwrights) c.Brick = Less(c.Brick);
            return c;
        }

        public static ResourceBundle Settlement(CivilizationId civ, int progress, ResourceBundle c)
        {
            if (civ == CivilizationId.SteppeNomads && progress < 2)
                c.Brick = Less(c.Brick);
            return c;
        }

        public static ResourceType? TradeResource(CivilizationId civ, bool fishermen) => civ switch
        {
            CivilizationId.MerchantRepublic => ResourceType.Wheat,
            CivilizationId.ShepherdKingdom => ResourceType.Sheep,
            CivilizationId.SeaFolk when !fishermen => ResourceType.Wood,
            _ => (ResourceType?)null
        };

        public static CivilizationId ForLegacy(Leaders.LeaderId leader) => leader switch
        {
            Leaders.LeaderId.Merchant => CivilizationId.MerchantRepublic,
            Leaders.LeaderId.Pioneer => CivilizationId.ForestFolk,
            Leaders.LeaderId.Warlord => CivilizationId.NorthernRaiders,
            Leaders.LeaderId.Architect => CivilizationId.HighlandClans,
            _ => CivilizationId.None
        };
    }
}
