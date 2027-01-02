using System;

namespace CatanRoguelike.Core.Civilizations
{
    /// <summary>v152: one small ability per leader, shared by single-player and pass-and-play / online.</summary>
    public static class LeaderAbilities
    {
        public static string Describe(CivilizationId civ, bool singlePlayer = false) => civ switch
        {
            CivilizationId.SeaFolk =>
                "Your fish tokens favour bigger hauls: 28% one fish, 37% two fish, 35% three fish.",
            CivilizationId.ForestFolk => singlePlayer
                ? "Every 3rd road after setup costs no Lumber. At 8 roads, your first Lumber bank trade each day is 2:1."
                : "Every 3rd road after setup costs no Lumber. At 8 roads, your first Lumber bank trade each turn is 2:1.",
            CivilizationId.MerchantRepublic => singlePlayer
                ? "Days 1–7: first bank trade each day is 3:1. From day 8: first trade 2:1, later trades 3:1."
                : "Rounds 1–7: first bank trade each turn is 3:1. From round 8: first trade 2:1, later trades 3:1.",
            CivilizationId.SteppeNomads =>
                "Your first two settlements after setup each cost 1 less Brick.",
            CivilizationId.HighlandClans =>
                "Your first two cities each cost 1 less Ore.",
            CivilizationId.ShepherdKingdom => singlePlayer
                ? "Your first Wool bank trade each day is 2:1. Later Wool bank trades that day are 3:1."
                : "Your first Wool bank trade each turn is 2:1. Later Wool bank trades that turn are 3:1.",
            CivilizationId.Academy => singlePlayer
                ? "Every third night, draw 1 extra card."
                : "Your 2nd and 3rd development cards cost 1 less Grain. The first card is full price.",
            CivilizationId.NorthernRaiders => singlePlayer
                ? "Up to 5 times per game, when a 7 is rolled, steal 1 random resource from your opponent."
                : "Up to 5 times per game: on any 7, steal 1 random card from the opponent holding the most cards.",
            CivilizationId.SunKingdom =>
                "Blocked cities still pay 1, once per turn (coin flip if two). A blocked settlement is a coin flip for 1 or 0.",
            CivilizationId.GamblersDen =>
                "Each time you draw a resource, 20% chance to get +1 of that resource, at most once per round.",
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
            CivilizationId.GamblersDen => "LUCK",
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
