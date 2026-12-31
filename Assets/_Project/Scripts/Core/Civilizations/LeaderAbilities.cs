using System;

namespace CatanRoguelike.Core.Civilizations
{
    /// <summary>v152: one small ability per leader, shared by single-player and pass-and-play / online.</summary>
    public static class LeaderAbilities
    {
        public static string Describe(CivilizationId civ, bool singlePlayer = false) => civ switch
        {
            CivilizationId.SeaFolk => "Your fish tokens: 20% one, 45% two, 35% three fish.",
            CivilizationId.ForestFolk => singlePlayer
                ? "Every 3rd road after setup costs no Lumber. At 10 roads, first Lumber bank trade each day is 2:1."
                : "Every 3rd road after setup costs no Lumber. At 10 roads, first Lumber bank trade each turn is 2:1.",
            CivilizationId.MerchantRepublic => singlePlayer
                ? "Days 1–6: first bank trade each day is 3:1. From day 7: first trade is 2:1, further trades 3:1."
                : "Rounds 1–6: first bank trade each turn is 3:1. From round 7: first trade is 2:1, further trades 3:1.",
            CivilizationId.SteppeNomads => "The first two settlements you build after setup cost 1 less Brick.",
            CivilizationId.HighlandClans => "Your first 2 cities cost 1 less Ore.",
            CivilizationId.ShepherdKingdom => singlePlayer
                ? "First Wool bank trade each day is 2:1; further Wool trades are 3:1."
                : "First Wool bank trade each turn is 2:1; further Wool trades are 3:1.",
            CivilizationId.Academy => singlePlayer
                ? "Every third night, draw 1 extra card."
                : "Your 2nd and 4th development cards cost 1 less Grain.",
            CivilizationId.NorthernRaiders => singlePlayer
                ? "Up to 4 times per game: when a 7 is rolled, steal 1 random resource from your opponent."
                : "Up to 4 times per game: when anyone rolls a 7, steal 1 random resource from the opponent with the most resource cards.",
            CivilizationId.SunKingdom => singlePlayer
                ? "If the robber blocks your city on a matching roll, gain 1 of that resource (once per morning at most)."
                : "If the robber blocks your city on a matching roll, gain 1 of that resource (once per roll).",
            _ => ""
        };

        public static string Kind(CivilizationId civ) => civ switch
        {
            CivilizationId.SeaFolk => "FISHING",
            CivilizationId.ForestFolk => "ROADS",
            CivilizationId.MerchantRepublic or CivilizationId.ShepherdKingdom => "TRADE",
            CivilizationId.SteppeNomads => "SETTLEMENTS",
            CivilizationId.HighlandClans => "CITIES",
            CivilizationId.Academy => "CARDS",
            CivilizationId.NorthernRaiders => "RAIDING",
            CivilizationId.SunKingdom => "DEFENCE",
            _ => ""
        };

        private static int Less(int n) => Math.Max(0, n - 1);

        /// <summary>Discount for the next road. <paramref name="progress"/> counts roads+settlements after setup for Forest Folk.</summary>
        public static ResourceBundle Road(CivilizationId civ, int progress, ResourceBundle c)
        {
            if (civ == CivilizationId.ForestFolk && progress % 3 == 2)
                c.Wood = 0;
            return c;
        }

        public static ResourceBundle Settlement(CivilizationId civ, int progress, ResourceBundle c)
        {
            if (civ == CivilizationId.SteppeNomads && progress < 2)
                c.Brick = Less(c.Brick);
            return c;
        }

        public static ResourceType? TradeResource(CivilizationId civ) => civ switch
        {
            CivilizationId.ShepherdKingdom => ResourceType.Sheep,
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
