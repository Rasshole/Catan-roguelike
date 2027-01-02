using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Shop;
using CatanRoguelike.Core.Victory;
using Vertex = CatanRoguelike.Core.Hex.HexMath.Vertex;

namespace CatanRoguelike.Core.Match
{
    /// <summary>v136: secret quests for pass-and-play (one per seat, hidden VP until the game-over reveal).</summary>
    public enum MatchQuestId
    {
        None = 0,
        Harbourmaster = 1,
        RoadBuilder = 2,
        Knighthood = 3,
        Expansion = 4,
        OreBaron = 5,
        Breadbasket = 6,
        Diverse = 7,
        TownPlanner = 8,
        Trader = 9,
        TwinHarbours = 20,
        GrandArmy = 21,
        Metropolis = 22,
        Highway = 23,
        OreEmpire = 24,
        MerchantPrince = 25,
        Sprawl = 26
    }

    /// <summary>v136: small per-seat traits picked with the quest (two offered).</summary>
    public enum MatchTraitId
    {
        None = 0,
        LuckyDice = 1,
        HarbourPilot = 2,
        ToughHide = 3,
        HeadStart = 4,
        Granary = 5,
        RoadCrew = 6,
        Quartermaster = 7,
        Prospector = 8,
        CityShare = 9,
        TwinJokers = 10
    }

    public sealed class MatchQuestDefinition
    {
        public MatchQuestId Id { get; }
        public string Name { get; }
        public string Description { get; }
        public int Points { get; }
        /// <summary>Legacy id band. Quests are offered from one pool.</summary>
        public bool IsHarder => (int)Id >= (int)MatchQuestId.TwinHarbours;
        /// <summary>Target for the progress readout ("2/3").</summary>
        public int Target { get; }
        internal Func<MatchController, int, int> Progress { get; }
        /// <summary>Board-position filter: only offered when the seat's start makes it plausible.</summary>
        internal Func<MatchController, int, bool> Plausible { get; }

        internal MatchQuestDefinition(MatchQuestId id, string name, string description, int points, int target,
            Func<MatchController, int, int> progress, Func<MatchController, int, bool> plausible = null)
        {
            Id = id;
            Name = name;
            Description = description;
            Points = points;
            Target = target;
            Progress = progress;
            Plausible = plausible ?? ((_, _) => true);
        }

        public int CurrentProgress(MatchController match, int seat) => Math.Min(Target, Progress(match, seat));
        public bool IsComplete(MatchController match, int seat) => Progress(match, seat) >= Target;
    }

    public sealed class MatchTraitDefinition
    {
        public MatchTraitId Id { get; }
        public string Name { get; }
        public string Description { get; }

        internal MatchTraitDefinition(MatchTraitId id, string name, string description)
        {
            Id = id;
            Name = name;
            Description = description;
        }
    }

    /// <summary>v136: a match event card (flipped at the start of every round from round 2, lasts that round).</summary>
    public sealed class MatchEventDefinition
    {
        public EventId Id { get; }
        public string Name { get; }
        public string Description { get; }
        /// <summary>Picks the painted emblem (Resources/Art/Events/{Category}).</summary>
        public EventCategory Category { get; }
        /// <summary>True = resolves once when flipped; false = a modifier for the whole round.</summary>
        public bool Instant { get; }

        internal MatchEventDefinition(EventId id, string name, string description, EventCategory category, bool instant)
        {
            Id = id;
            Name = name;
            Description = description;
            Category = category;
            Instant = instant;
        }
    }

    /// <summary>v136: quest, trait and event pools + the board-position helpers they use.</summary>
    public static class MatchPartyLibrary
    {
        public const int CivOfferSize = 3;
        public const int QuestOfferSize = 3;
        public const int TraitOfferSize = 2;

        public static readonly IReadOnlyList<MatchQuestDefinition> Quests = new[]
        {
            new MatchQuestDefinition(MatchQuestId.Harbourmaster, "Sea Master",
                "Have 3 of your settlements or cities touching water: coast, harbour, lake or fish. A city still counts as 1 building.", 1, 3,
                (m, s) => WaterBuildingCount(m, s)),
            new MatchQuestDefinition(MatchQuestId.RoadBuilder, "Long Road",
                "Have one continuous road of 5 or more pieces. Ships count on the sea maps.", 1, 5,
                (m, s) => LongestRoad(m, s)),
            new MatchQuestDefinition(MatchQuestId.Knighthood, "Knighthood",
                "Have 2 Knight cards, counting Knights you already played and Knights still in hand.", 1, 2,
                (m, s) => TotalKnights(m, s)),
            new MatchQuestDefinition(MatchQuestId.Expansion, "Expansion",
                "Own 6 buildings: settlements and cities together.", 1, 6,
                (m, s) => Buildings(m, s)),
            new MatchQuestDefinition(MatchQuestId.OreBaron, "Development Expert",
                "Your cities must touch Ore, Grain and Wool. One city touching all three is enough, and so are several cities that each touch one of them.", 1, 3,
                (m, s) => DevExpertProgress(m, s),
                (m, s) => Bordered(m, s, ResourceType.Stone) + Bordered(m, s, ResourceType.Wheat) + Bordered(m, s, ResourceType.Sheep) >= 1),
            new MatchQuestDefinition(MatchQuestId.Breadbasket, "Breadbasket",
                "Have buildings that touch 2 different Grain hexes and at least 1 Brick hex.", 1, 3,
                (m, s) => Math.Min(2, Bordered(m, s, ResourceType.Wheat)) + Math.Min(1, Bordered(m, s, ResourceType.Brick)), (m, s) => Bordered(m, s, ResourceType.Wheat) >= 1),
            new MatchQuestDefinition(MatchQuestId.Diverse, "Six Harvests",
                "Have buildings that touch all five resources. With Fishermen of Catan, also own a building on a lake or coastal fish ground.", 1, 6,
                (m, s) => DistinctResources(m, s) + (m.State.Config.Fishermen ? OwnsFishBuilding(m, s) : 1)),
            new MatchQuestDefinition(MatchQuestId.Trader, "Trader",
                "Finish 5 trades with other players. Bank and harbour trades do not count.", 1, 5,
                (m, s) => m.State.Seats[s].PlayerTrades),

            new MatchQuestDefinition(MatchQuestId.TwinHarbours, "Harbour Holds",
                "Have 2 victory points of buildings on harbours: a settlement is 1, a city is 2. One harbour city is enough.", 1, 2,
                (m, s) => HarbourBuildingPoints(m, s), (m, s) => HarbourWithin(m, s, 3)),
            new MatchQuestDefinition(MatchQuestId.GrandArmy, "Card Collector",
                "Buy 4 development cards. Cards bought with fish count.", 1, 4,
                (m, s) => m.State.Seats[s].DevCardsBought),
            new MatchQuestDefinition(MatchQuestId.Metropolis, "Metropolis",
                "Own 3 cities. You do not need to keep a settlement.", 1, 3,
                (m, s) => m.CountCities(s)),
            new MatchQuestDefinition(MatchQuestId.Highway, "Road Network",
                "Own 8 roads or ships. They do not need to be connected.", 1, 8,
                (m, s) => m.CountRoads(s) + m.CountShips(s)),
            new MatchQuestDefinition(MatchQuestId.OreEmpire, "Ore Empire",
                "Have 5 victory points of buildings that touch Ore: a settlement is 1, a city is 2.", 1, 5,
                (m, s) => OreBuildingPoints(m, s), (m, s) => Bordered(m, s, ResourceType.Stone) >= 1),
        };

        public static readonly IReadOnlyList<MatchTraitDefinition> Traits = new[]
        {
            new MatchTraitDefinition(MatchTraitId.LuckyDice, "Lucky Dice",
                "When anyone rolls 2 or 12, or you roll 3 or 11 on your turn, take 1 of the resource you currently hold least of. If several are tied, one of those is chosen at random."),
            new MatchTraitDefinition(MatchTraitId.HarbourPilot, "Harbour Pilot",
                "When anyone rolls 2, 3, 11 or 12, or you roll 4 or 10 on your turn, each harbour you occupy pays you. A settlement takes 1 card, a city takes 2. A 2:1 harbour pays its own resource; a 3:1 harbour pays a random resource."),
            new MatchTraitDefinition(MatchTraitId.ToughHide, "Tough Hide",
                "If the robber sits on a hex your city touches, that city still collects 1 resource. Every second 7 also gives you 1 random resource."),
            new MatchTraitDefinition(MatchTraitId.HeadStart, "Head Start",
                "When you pick this trait, take 1 Lumber, 1 Brick, 1 Grain, 1 Wool and 1 Ore."),
            new MatchTraitDefinition(MatchTraitId.Granary, "Granary",
                "You only discard on a 7 if you hold more than 8 cards. Every 7 also gives you 1 Grain."),
            new MatchTraitDefinition(MatchTraitId.RoadCrew, "Road Crew",
                "Every 3rd road you build after setup is free, with no limit. Setup roads do not count. Roads paid with fish or other free roads do count."),
            new MatchTraitDefinition(MatchTraitId.Quartermaster, "Quartermaster",
                "Your development cards cost no Wool. Once per game, when you have played more Knights than every other player, take 1 Grain. Playing the first Knight of the game counts."),
            new MatchTraitDefinition(MatchTraitId.Prospector, "Prospector",
                "When your own roll gives you no resources, take 1 random resource. A 7 counts as giving you nothing. From round 8, anyone's empty roll can trigger this. At most once per round."),
            new MatchTraitDefinition(MatchTraitId.CityShare, "City Share",
                "Whenever any player builds a city, including you, take 1 random resource."),
            new MatchTraitDefinition(MatchTraitId.TwinJokers, "Twin Jokers",
                "Draw a Joker now, and another Joker in 3 turns."),
        };

        public static readonly IReadOnlyList<MatchEventDefinition> Events = new[]
        {
            new MatchEventDefinition(EventId.GoldRush, "Gold Rush", "Ore hexes produce double this round.", EventCategory.Bounty, false),
            new MatchEventDefinition(EventId.GoodHarvest, "Good Harvest", "Grain hexes produce double this round.", EventCategory.Bounty, false),
            new MatchEventDefinition(EventId.Famine, "Famine", "Grain hexes produce nothing this round.", EventCategory.Hardship, false),
            new MatchEventDefinition(EventId.MarketDay, "Market Day", "Bank trades are at most 3:1 for everyone this round.", EventCategory.Trade, false),
            new MatchEventDefinition(EventId.Storm, "Storm", "A storm sits on one hex: it produces nothing this round.", EventCategory.Board, false),
            new MatchEventDefinition(EventId.BanditRaid, "Bandit Raid", "The robber jumps to the busiest hex (no steal).", EventCategory.Robber, true),
            new MatchEventDefinition(EventId.ResourceLevy, "Resource Levy", "Everyone holding 8+ cards pays 1 of their most plentiful resource.", EventCategory.Hardship, true),
            new MatchEventDefinition(EventId.RoyalPatronage, "Royal Patronage", "Whoever shows the fewest points takes 1 of the resource they hold least of.", EventCategory.Gift, true),
            new MatchEventDefinition(EventId.HarvestFestival, "Harvest Festival", "Everyone takes 1 Grain.", EventCategory.Gift, true),
            // v141 shenanigans
            new MatchEventDefinition(EventId.Decree, "Decree", "A decree takes effect at once. There is no vote.", EventCategory.Trade, true),
            new MatchEventDefinition(EventId.NightMarket, "Night Market", "A rare item goes to sealed bids. The winner pays the second-highest bid to the bank.", EventCategory.Bounty, true),
            new MatchEventDefinition(EventId.Chaos, "Chaos", "The robber jumps to a random tile and everyone passes 1 random card to the left.", EventCategory.Robber, true),
            new MatchEventDefinition(EventId.SharedGift, "Shared Gift", "Everyone takes 1 resource of their choice from the bank.", EventCategory.Gift, true),
            new MatchEventDefinition(EventId.TwoForOne, "Open Stall", "Everyone gets one 2:1 bank trade on their turn this round.", EventCategory.Trade, false),
            new MatchEventDefinition(EventId.OneForOne, "Fair Stall", "Everyone gets one 1:1 bank trade on their turn this round.", EventCategory.Trade, false),
            new MatchEventDefinition(EventId.ResourceSwap, "Shifted Fields", "Two resources on the board swap. Tiles numbered 2, 3, 11 or 12, and fish tiles, stay put.", EventCategory.Board, true),
            new MatchEventDefinition(EventId.NumberSwap, "Shifted Numbers", "Two numbers on the board swap. Tiles numbered 2, 3, 11 or 12, and fish tiles, stay put.", EventCategory.Board, true),
            new MatchEventDefinition(EventId.WildSeven, "Wild Seven", "For the rest of the game, a 7 places the robber on a random tile that is not yours and steals a random card.", EventCategory.Robber, true),
            new MatchEventDefinition(EventId.BrokenRoads, "Washed Roads", "Every player has one road broken and must repair it before building a new road.", EventCategory.Hardship, true),
            new MatchEventDefinition(EventId.SilentResource, "Silent Yield", "A random resource produces nothing this round.", EventCategory.Hardship, false),
            new MatchEventDefinition(EventId.FreeDevelopment, "Open Library", "Everyone receives 1 development card.", EventCategory.Gift, true),
            new MatchEventDefinition(EventId.RobberHangover, "Uneasy Ground", "For the rest of the game, the round after the robber stood on a tile, buildings there have a 50/50 chance to receive cards.", EventCategory.Robber, true),
            new MatchEventDefinition(EventId.OpenHarbours, "Open Harbours", "All harbours become 3:1 for the rest of the game.", EventCategory.Trade, true),
            new MatchEventDefinition(EventId.RerollNumber, "New Number", "One number is rerolled to a different number. 6 and 8 may be hit.", EventCategory.Board, true),
            new MatchEventDefinition(EventId.CostlyDevelopment, "Dear Plans", "Development cards cost 1 extra random resource for the rest of the game.", EventCategory.Hardship, true),
            new MatchEventDefinition(EventId.CheapDevelopment, "Cheap Plans", "Development cards cost 1 less of a random resource for the rest of the game.", EventCategory.Bounty, true),
            new MatchEventDefinition(EventId.SettlementFirst, "Foundations First", "You cannot upgrade to a city until you build one more settlement. If you cannot build a settlement, you may still build cities.", EventCategory.Hardship, true),
            new MatchEventDefinition(EventId.HotNumbers, "Hot Numbers", "Every 6 and 8 on the board swaps with another number.", EventCategory.Board, true),
            new MatchEventDefinition(EventId.GreatReshuffle, "Great Reshuffle", "Every tile and number is rerolled. Harbours and fish tokens stay. Fish numbers are rerolled too.", EventCategory.Board, true),
            new MatchEventDefinition(EventId.BrickBoom, "Brick Boom", "All brick tiles give +1 this round.", EventCategory.Bounty, false),
            new MatchEventDefinition(EventId.DiscardOne, "Light Packs", "Everyone discards 1 random card.", EventCategory.Hardship, true),
            new MatchEventDefinition(EventId.RobberHome, "Robber Home", "The robber returns to the desert. No steal.", EventCategory.Robber, true),
            new MatchEventDefinition(EventId.FreeRoadEach, "Free Road", "Everyone gets a free road this round.", EventCategory.Gift, false),
            new MatchEventDefinition(EventId.CityGift, "City Stores", "For each city you have, gain 1 random resource.", EventCategory.Gift, true),
            new MatchEventDefinition(EventId.CityLoss, "City Levy", "For each city you have, lose 1 random resource.", EventCategory.Hardship, true),
            new MatchEventDefinition(EventId.NoPlayerTrades, "Closed Table", "No player trades this round.", EventCategory.Trade, false),
            new MatchEventDefinition(EventId.BankClosed, "Closed Bank", "The bank is closed this round. Nobody can bank trade.", EventCategory.Trade, false),
            new MatchEventDefinition(EventId.ExtraFish, "Rich Waters", "Fish tiles have a 50% chance to draw one extra fish this round.", EventCategory.Bounty, false),
            new MatchEventDefinition(EventId.RichToPoor, "Fair Share", "The player with the most cards gives 1 card to the player with the fewest.", EventCategory.Gift, true),
            new MatchEventDefinition(EventId.FirstHarvest, "First Harvest", "The first resource each player receives this round gives +1 of that resource. If a player receives none, they get 1 resource of their choice.", EventCategory.Bounty, false),
            new MatchEventDefinition(EventId.LongRoadEight, "Longer Road", "Longest Road now needs at least 8 roads.", EventCategory.Hardship, true),
            new MatchEventDefinition(EventId.ArmyFour, "Greater Army", "Largest Army now needs at least 4 knights.", EventCategory.Hardship, true),
            new MatchEventDefinition(EventId.HarbourFour, "Harbour Master", "Harbour Master now needs 4 harbour VP instead of 3. It gives +2 VP for having at least that many harbour VP and the most harbour VP.", EventCategory.Trade, true),
            new MatchEventDefinition(EventId.CostlySettlements, "Dear Settlements", "Settlements now also cost 1 ore.", EventCategory.Hardship, true),
            new MatchEventDefinition(EventId.CostlyCities, "Dear Cities", "Cities now also cost 1 extra random resource among wood, brick, and sheep.", EventCategory.Hardship, true),
            new MatchEventDefinition(EventId.RobberOffReds, "Quiet Numbers", "The robber may no longer stand on 6 or 8.", EventCategory.Robber, true),
            new MatchEventDefinition(EventId.NoSevens, "No Sevens", "7s can no longer be rolled. Each round the robber jumps to a random tile. Northern Raiders still raid if they have charges left.", EventCategory.Robber, true),
            new MatchEventDefinition(EventId.HighFish, "High Tide", "Fish is rolled twice and the higher roll is used, but every fish cost is +1.", EventCategory.Board, true),
            new MatchEventDefinition(EventId.Demolish, "Torn Down", "Each player must destroy one settlement, and may rebuild it. With no settlement, a chosen city becomes a settlement.", EventCategory.Hardship, true),
            new MatchEventDefinition(EventId.ClockwiseFields, "Turning Fields", "Each tile's resource moves one step clockwise. Numbers stay.", EventCategory.Board, true),
            new MatchEventDefinition(EventId.SharedHands, "Shared Hands", "All hands go into a pool and are dealt back as evenly as possible, at random.", EventCategory.Board, true),
            new MatchEventDefinition(EventId.PickDevelopment, "Open Plans", "Everyone chooses any development card except a victory point card.", EventCategory.Gift, true),
        };

        public static MatchQuestDefinition Quest(MatchQuestId id) => Quests.FirstOrDefault(q => q.Id == id);
        public static MatchTraitDefinition Trait(MatchTraitId id) => Traits.FirstOrDefault(t => t.Id == id);
        public static MatchEventDefinition Event(EventId id) => Events.FirstOrDefault(e => e.Id == id);

        // ---------- board helpers ----------

        /// <summary>v160 Knighthood: total Knights played or held in hand (any mix).</summary>
        private static int TotalKnights(MatchController m, int seat)
        {
            var p = m.State.Seats[seat];
            return p.KnightsPlayed
                + p.DevCards.Count(c => c == MatchDevCard.Knight)
                + p.NewDevCards.Count(c => c == MatchDevCard.Knight);
        }

        public static int Buildings(MatchController m, int seat) => m.CountSettlements(seat) + m.CountCities(seat);

        public static int LongestRoad(MatchController m, int seat) =>
            RouteCalculator.LongestRoadLength(m.State.Board, MatchSeats.ToPlayerId(seat));

        public static int OwnedHarbours(MatchController m, int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            return m.State.Ports.Count(p => PortAccess.PlayerControlsPort(m.State.Board, owner, p));
        }

        /// <summary>v163 Sea Master: number of settlements and cities on water (coast, harbour, lake or fish).</summary>
        public static int WaterBuildingCount(MatchController m, int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            var board = m.State.Board;
            int n = 0;
            foreach (var kv in board.VertexBuildings)
            {
                if (kv.Value.owner != owner || kv.Value.type == BuildingType.None)
                    continue;
                if (IsWaterVertex(m, VertexGraph.Canonicalize(kv.Key)))
                    n++;
            }
            return n;
        }

        /// <summary>v162 Sea Master helper kept for callers that still want VP on water.</summary>
        public static int WaterBuildingPoints(MatchController m, int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            var board = m.State.Board;
            int pts = 0;
            foreach (var kv in board.VertexBuildings)
            {
                if (kv.Value.owner != owner || kv.Value.type == BuildingType.None)
                    continue;
                var v = VertexGraph.Canonicalize(kv.Key);
                if (IsWaterVertex(m, v))
                    pts += kv.Value.type == BuildingType.City ? 2 : 1;
            }
            return pts;
        }

        /// <summary>v163 Harbour VP: VP of buildings on harbours (settlement 1, city 2).</summary>
        public static int HarbourBuildingPoints(MatchController m, int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            int pts = 0;
            foreach (var kv in m.State.Board.VertexBuildings)
            {
                if (kv.Value.owner != owner || kv.Value.type == BuildingType.None)
                    continue;
                if (!m.IsPortVertex(VertexGraph.Canonicalize(kv.Key)))
                    continue;
                pts += kv.Value.type == BuildingType.City ? 2 : 1;
            }
            return pts;
        }

        /// <summary>v162 Five Harvests: 1 if the seat owns any building touching a lake or coastal fish ground.</summary>
        public static int OwnsFishBuilding(MatchController m, int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            foreach (var kv in m.State.Board.VertexBuildings)
                if (kv.Value.owner == owner && kv.Value.type != BuildingType.None && m.VertexTouchesFish(VertexGraph.Canonicalize(kv.Key)))
                    return 1;
            return 0;
        }

        /// <summary>v162 Harbour Road: 0 = no harbour building, 1 = harbour building not linked to another own building, 2 = linked by own roads/ships.</summary>
        public static int HarbourConnectedToBuilding(MatchController m, int seat)
        {
            var board = m.State.Board;
            var owner = MatchSeats.ToPlayerId(seat);
            var ownBuildings = new HashSet<Vertex>();
            var harbourBuildings = new List<Vertex>();
            foreach (var kv in board.VertexBuildings)
            {
                if (kv.Value.owner != owner || kv.Value.type == BuildingType.None)
                    continue;
                var v = VertexGraph.Canonicalize(kv.Key);
                ownBuildings.Add(v);
                if (m.IsPortVertex(v))
                    harbourBuildings.Add(v);
            }
            if (harbourBuildings.Count == 0)
                return 0;
            if (ownBuildings.Count < 2)
                return 1;

            var adj = new Dictionary<Vertex, List<Vertex>>();
            void AddEdge(HexMath.Edge e)
            {
                var a = VertexGraph.Canonicalize(e.A);
                var b = VertexGraph.Canonicalize(e.B);
                if (!adj.TryGetValue(a, out var la)) adj[a] = la = new List<Vertex>();
                if (!adj.TryGetValue(b, out var lb)) adj[b] = lb = new List<Vertex>();
                la.Add(b);
                lb.Add(a);
            }
            foreach (var kv in board.Roads)
                if (kv.Value == owner) AddEdge(kv.Key);
            foreach (var kv in board.Ships)
                if (kv.Value == owner) AddEdge(kv.Key);

            foreach (var start in harbourBuildings)
            {
                var seen = new HashSet<Vertex> { start };
                var q = new Queue<Vertex>();
                q.Enqueue(start);
                while (q.Count > 0)
                {
                    var cur = q.Dequeue();
                    if (!adj.TryGetValue(cur, out var nexts)) continue;
                    foreach (var nb in nexts)
                    {
                        if (!seen.Add(nb)) continue;
                        if (ownBuildings.Contains(nb))
                            return 2;
                        if (board.VertexBuildings.TryGetValue(nb, out var b) && b.owner != owner && b.type != BuildingType.None)
                            continue;
                        q.Enqueue(nb);
                    }
                }
            }
            return 1;
        }

        public static bool IsWaterVertex(MatchController m, Vertex v)
        {
            var board = m.State.Board;
            if (m.IsPortVertex(v) || m.VertexTouchesFish(v))
                return true;
            foreach (var hex in VertexGraph.GetHexesForVertex(v))
            {
                if (!board.TryGetTile(hex, out _) || board.SeaHexes.Contains(hex)
                    || (board.LakeHex.HasValue && board.LakeHex.Value.Equals(hex))
                    || board.SeaFishGrounds.ContainsKey(hex))
                    return true;
            }
            return false;
        }

        /// <summary>v166 Development Expert: how many of Ore, Grain and Wool are bordered by at least one city.</summary>
        public static int DevExpertProgress(MatchController m, int seat) =>
            (CitiesBorderResource(m, seat, ResourceType.Stone) ? 1 : 0)
            + (CitiesBorderResource(m, seat, ResourceType.Wheat) ? 1 : 0)
            + (CitiesBorderResource(m, seat, ResourceType.Sheep) ? 1 : 0);

        private static bool CitiesBorderResource(MatchController m, int seat, ResourceType resource)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            foreach (var kv in m.State.Board.VertexBuildings)
            {
                if (kv.Value.owner != owner || kv.Value.type != BuildingType.City)
                    continue;
                foreach (var hex in VertexGraph.GetHexesForVertex(kv.Key))
                    if (m.State.Board.TryGetTile(hex, out var t) && !t.IsDesert && t.Resource == resource)
                        return true;
            }
            return false;
        }

        /// <summary>v165: true when one of the seat's cities touches at least two of Ore, Grain and Wool.</summary>
        public static bool CityTouchesTwoDevResources(MatchController m, int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            foreach (var kv in m.State.Board.VertexBuildings)
            {
                if (kv.Value.owner != owner || kv.Value.type != BuildingType.City)
                    continue;
                bool ore = false, grain = false, wool = false;
                foreach (var hex in VertexGraph.GetHexesForVertex(kv.Key))
                {
                    if (!m.State.Board.TryGetTile(hex, out var t) || t.IsDesert)
                        continue;
                    if (t.Resource == ResourceType.Stone) ore = true;
                    else if (t.Resource == ResourceType.Wheat) grain = true;
                    else if (t.Resource == ResourceType.Sheep) wool = true;
                }
                int n = (ore ? 1 : 0) + (grain ? 1 : 0) + (wool ? 1 : 0);
                if (n >= 2)
                    return true;
            }
            return false;
        }

        /// <summary>v162: compact visual counter badge for counting leader abilities (null if none).</summary>
        public static (string text, bool ready)? LeaderCounterBadge(MatchSeatState s, int roads = -1)
        {
            if (s == null) return null;
            int p = s.LeaderProgress;
            return s.Civilization switch
            {
                CivilizationId.ForestFolk => roads >= 8
                    ? ($"{p % 3}/3 · 2:1", p % 3 == 2 || s.WoodBankTradesThisTurn == 0)
                    : (roads >= 0 ? ($"{p % 3}/3 · {roads}/8", p % 3 == 2) : ($"{p % 3}/3", p % 3 == 2)),
                CivilizationId.Academy => p >= 3 ? ("3/3", false) : ($"{p}/3", p == 1 || p == 2),
                CivilizationId.NorthernRaiders => ($"{Math.Max(0, 5 - p)}/5", p < 5),
                CivilizationId.SteppeNomads => ($"{Math.Min(p, 2)}/2", p < 2),
                CivilizationId.HighlandClans => ($"{Math.Min(p, 2)}/2", p < 2),
                _ => null
            };
        }

        /// <summary>v162: descriptive counter line for the civ info popup.</summary>
        public static string LeaderCounterDetail(MatchSeatState s, int roads = -1)
        {
            if (s == null) return null;
            int p = s.LeaderProgress;
            return s.Civilization switch
            {
                CivilizationId.ForestFolk => (p % 3 == 2 ? "2/3 · NEXT ROAD NO WOOD!" : $"{p % 3}/3 · NO WOOD AT 3/3")
                    + (roads >= 8
                        ? (s.WoodBankTradesThisTurn == 0 ? " · roads 8/8 (2:1 WOOD READY)" : " · roads 8/8 (2:1 WOOD USED)")
                        : (roads >= 0 ? $" · roads {roads}/8" : "")),
                CivilizationId.Academy => p >= 3 ? "3/3 · USED" : (p == 1 || p == 2 ? $"{p}/3 · NEXT -1 GRAIN!" : $"{p}/3 · -1 GRAIN ON 2ND & 3RD"),
                CivilizationId.NorthernRaiders => $"{Math.Max(0, 5 - p)}/5 RAIDS LEFT",
                CivilizationId.SteppeNomads => p < 2 ? $"{p}/2 · NEXT -1 BRICK!" : "2/2 · USED",
                CivilizationId.HighlandClans => p < 2 ? $"{p}/2 · NEXT CITY -1 ORE!" : "2/2 · USED",
                _ => null
            };
        }

        /// <summary>v162: compact counter for counting traits (Road Crew, Quartermaster).</summary>
        public static (string text, bool ready)? TraitCounterBadge(MatchSeatState s)
        {
            if (s == null) return null;
            if (s.Trait == MatchTraitId.RoadCrew)
            {
                int step = s.RoadCrewProgress % MatchController.RoadCrewFreeEvery;
                return ($"{step}/{MatchController.RoadCrewFreeEvery}", step == MatchController.RoadCrewFreeEvery - 1);
            }
            if (s.Trait == MatchTraitId.Quartermaster)
                return s.QuartermasterArmyGrainTaken ? ("1/1", false) : ("0/1", true);
            return null;
        }

        /// <summary>Distinct hexes of <paramref name="resource"/> touching one of the seat's buildings.</summary>
        public static int Bordered(MatchController m, int seat, ResourceType resource) =>
            BorderedTiles(m, seat).Count(t => t.Resource == resource);

        /// <summary>v142: cities with at least one <paramref name="resource"/> hex next to them.</summary>
        /// <summary>v144 Ore Empire: own settlements and cities that border at least one hex of <paramref name="resource"/>.</summary>
        public static int BuildingsBordering(MatchController m, int seat, ResourceType resource)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            return m.State.Board.VertexBuildings.Count(kv => kv.Value.owner == owner
                && VertexGraph.GetHexesForVertex(kv.Key).Any(h => m.State.Board.TryGetTile(h, out var t) && !t.IsDesert
                                                                 && t.Resource == resource));
        }

        public static int CitiesBordering(MatchController m, int seat, ResourceType resource)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            int n = 0;
            foreach (var kv in m.State.Board.VertexBuildings)
            {
                if (kv.Value.owner != owner || kv.Value.type != BuildingType.City)
                    continue;
                if (VertexGraph.GetHexesForVertex(kv.Key).Any(h => m.State.Board.TryGetTile(h, out var t) && !t.IsDesert
                                                                  && t.Resource == resource))
                    n++;
            }

            return n;
        }

        public static int DistinctResources(MatchController m, int seat) =>
            BorderedTiles(m, seat).Select(t => t.Resource).Where(r => MatchController.AllResources.Contains(r)).Distinct().Count();

        /// <summary>v159 Five Harvests: 1 if the seat controls at least one 3:1 harbour, else 0.</summary>
        public static int OwnsGenericHarbour(MatchController m, int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            return m.State.Ports.Any(p => p.IsGeneric && PortAccess.PlayerControlsPort(m.State.Board, owner, p)) ? 1 : 0;
        }

        /// <summary>v159 Ore Empire: VP value of buildings bordering at least one Ore hex (settlement 1, city 2).</summary>
        public static int OreBuildingPoints(MatchController m, int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            int vp = 0;
            foreach (var kv in m.State.Board.VertexBuildings)
            {
                if (kv.Value.owner != owner)
                    continue;
                bool bordersOre = VertexGraph.GetHexesForVertex(kv.Key).Any(h =>
                    m.State.Board.TryGetTile(h, out var t) && !t.IsDesert && t.Resource == ResourceType.Stone);
                if (!bordersOre)
                    continue;
                vp += kv.Value.type == BuildingType.City ? 2 : 1;
            }
            return vp;
        }

        /// <summary>
        /// v144 Five Harvests: the most distinct resources bordered by one group of the seat's settlements/cities that
        /// its own roads join (a rival building on a corner cuts the network there). Ships will join the network too.
        /// </summary>
        public static int ConnectedDistinctResources(MatchController m, int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            var board = m.State.Board;
            // v145: roads and ships both join the network, but a road and a ship only meet at your own
            // settlement or city, so each corner has a road node (0) and a ship node (1).
            var parent = new Dictionary<(Vertex v, int k), (Vertex v, int k)>();
            (Vertex v, int k) Find((Vertex v, int k) n)
            {
                if (!parent.TryGetValue(n, out var p))
                    return n;
                var root = Find(p);
                parent[n] = root;
                return root;
            }

            void Union((Vertex v, int k) x, (Vertex v, int k) y)
            {
                var rx = Find(x);
                var ry = Find(y);
                if (!rx.Equals(ry))
                    parent[rx] = ry;
            }

            bool Blocked(Vertex v) => board.VertexBuildings.TryGetValue(v, out var b) && b.owner != owner;
            void Join(HexMath.Edge e, int kind)
            {
                var a = VertexGraph.Canonicalize(e.A);
                var b = VertexGraph.Canonicalize(e.B);
                if (Blocked(a) || Blocked(b))
                    return;
                Union((a, kind), (b, kind));
            }

            foreach (var kv in board.Roads)
                if (kv.Value == owner)
                    Join(kv.Key, 0);
            foreach (var kv in board.Ships)
                if (kv.Value == owner)
                    Join(kv.Key, 1);

            var groups = new Dictionary<(Vertex v, int k), HashSet<ResourceType>>();
            foreach (var kv in board.VertexBuildings)
            {
                if (kv.Value.owner != owner)
                    continue;
                var c = VertexGraph.Canonicalize(kv.Key);
                Union((c, 1), (c, 0));
            }

            foreach (var kv in board.VertexBuildings)
            {
                if (kv.Value.owner != owner)
                    continue;
                var root = Find((VertexGraph.Canonicalize(kv.Key), 0));
                if (!groups.TryGetValue(root, out var set))
                    groups[root] = set = new HashSet<ResourceType>();
                foreach (var hex in VertexGraph.GetHexesForVertex(kv.Key))
                    if (board.TryGetTile(hex, out var tile) && !tile.IsDesert && MatchController.AllResources.Contains(tile.Resource))
                        set.Add(tile.Resource);
            }

            return groups.Count == 0 ? 0 : groups.Values.Max(g => g.Count);
        }

        private static IEnumerable<HexTileData> BorderedTiles(MatchController m, int seat)
        {
            var owner = MatchSeats.ToPlayerId(seat);
            var seen = new HashSet<HexCoord>();
            foreach (var kv in m.State.Board.VertexBuildings)
            {
                if (kv.Value.owner != owner)
                    continue;
                foreach (var hex in VertexGraph.GetHexesForVertex(kv.Key))
                    if (seen.Add(hex) && m.State.Board.TryGetTile(hex, out var tile) && !tile.IsDesert)
                        yield return tile;
            }
        }

        /// <summary>A free harbour vertex within <paramref name="steps"/> edges of the seat's buildings.</summary>
        public static bool HarbourWithin(MatchController m, int seat, int steps)
        {
            var board = m.State.Board;
            var owner = MatchSeats.ToPlayerId(seat);
            var frontier = board.VertexBuildings.Where(kv => kv.Value.owner == owner).Select(kv => kv.Key).ToList();
            var seen = new HashSet<Vertex>(frontier);
            var ports = new HashSet<Vertex>(m.State.Ports.SelectMany(p => PortAccess.ServedVertices(board, p)));
            for (int d = 0; d <= steps; d++)
            {
                foreach (var v in frontier)
                    if (ports.Contains(v) && (!board.VertexBuildings.TryGetValue(v, out var b) || b.owner == owner))
                        return true;
                var next = new List<Vertex>();
                foreach (var v in frontier)
                foreach (var a in VertexGraph.GetAdjacentVertices(v))
                {
                    var c = VertexGraph.Canonicalize(a);
                    if (seen.Add(c))
                        next.Add(c);
                }

                frontier = next;
            }

            return false;
        }
    }

    /// <summary>v152: the ten civilizations as pass-and-play rules; one small ability each (see <see cref="LeaderAbilities"/>).</summary>
    public static class MatchCivRules
    {
        public static string Passive(CivilizationId civ) => LeaderAbilities.Describe(civ);

        public static string Drawback(CivilizationId civ) => "";

        public static ResourceBundle RoadCost(CivilizationId civ, MatchTraitId trait, int progress = 0) =>
            LeaderAbilities.Road(civ, progress, MatchController.RoadCost);

        public static ResourceBundle SettlementCost(CivilizationId civ, MatchTraitId trait, int progress = 0) =>
            LeaderAbilities.Settlement(civ, progress, MatchController.SettlementCost);

        public static ResourceBundle CityCost(CivilizationId civ, MatchTraitId trait)
        {
            return MatchController.CityCost;
        }

        public static ResourceBundle DevCardCost(CivilizationId civ, MatchTraitId trait, int progress = 0)
        {
            var c = MatchController.DevCardCost;
            if (civ == CivilizationId.Academy && (progress == 1 || progress == 2)) c.Wheat = Math.Max(0, c.Wheat - 1);
            if (trait == MatchTraitId.Quartermaster) c.Set(ResourceType.Sheep, 0);
            return c;
        }

        /// <summary>Cards one building collects from one hit on a <paramref name="resource"/> hex.</summary>
        public static int HitAmount(CivilizationId civ, ResourceType resource, int baseAmount) => Math.Max(0, baseAmount);
    }
}
