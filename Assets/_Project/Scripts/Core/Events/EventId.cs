namespace CatanRoguelike.Core.Events
{
    public enum EventId
    {
        None,
        Storm,
        Famine,
        GoldRush,
        MarketDay,
        GoodHarvest,
        BanditRaid,
        PortBlockade,
        ResourceLevy,

        // v131 (appended: saves store the enum as an int)
        Earthquake,
        ShiftingFortunes,
        DoubleHarvest,
        LeanTimes,
        RoyalPatronage,
        HarvestFestival,
        Blight,
        Squall,
        Bountiful,
        RestlessRobber,

        // v141 pass-and-play shenanigans (match events only)
        Decree,
        NightMarket,
        Chaos,

        // Permanent / calm match events (appended: saves store the enum as an int)
        ResourceSwap,
        NumberSwap,
        WildSeven,
        BrokenRoads,
        SilentResource,
        FreeDevelopment,
        RobberHangover,
        OpenHarbours,
        RerollNumber,
        CostlyDevelopment,
        CheapDevelopment,
        SettlementFirst,
        HotNumbers,
        GreatReshuffle,
        SharedGift,
        TwoForOne,
        OneForOne,

        // This-round, permanent-rule, and big match events
        BrickBoom,
        DiscardOne,
        RobberHome,
        FreeRoadEach,
        CityGift,
        CityLoss,
        NoPlayerTrades,
        BankClosed,
        ExtraFish,
        RichToPoor,
        FirstHarvest,
        LongRoadEight,
        ArmyFour,
        HarbourFour,
        CostlySettlements,
        CostlyCities,
        RobberOffReds,
        NoSevens,
        HighFish,
        Demolish,
        ClockwiseFields,
        SharedHands,
        PickDevelopment
    }
}
