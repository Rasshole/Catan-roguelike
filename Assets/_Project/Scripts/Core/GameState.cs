using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Buildings;
using CatanRoguelike.Core.Cards;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Leaders;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Shop;
using CatanRoguelike.Core.Turn;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Trade;
using CatanRoguelike.Core.UI;

namespace CatanRoguelike.Core
{
    public sealed class GameState
    {
        public BoardState Board { get; private set; }
        public MapSize MapSize { get; set; } = MapSize.Small;
        public GamePhase Phase { get; set; } = GamePhase.RunSelectMap;
        public bool FishermenOfCatanEnabled { get; set; }
        public int FishermenRunSeed { get; set; }
        public List<int> PlayerFishTokens { get; set; } = new();
        public List<int> AiFishTokens { get; set; } = new();
        public List<int> FishBagRemaining { get; set; } = new();
        public List<int> FishDiscard { get; set; } = new();
        /// <summary>-1 none, 0 human, 1 AI. The old boot is never a token in a hand.</summary>
        public int OldBootPlayer { get; set; } = -1;

        public int PlayerFish
        {
            get => SumFish(PlayerFishTokens);
            set => SetFishTotal(PlayerFishTokens, value);
        }

        public int AiFish
        {
            get => SumFish(AiFishTokens);
            set => SetFishTotal(AiFishTokens, value);
        }

        public List<int> FishTokensFor(PlayerId player) =>
            player == PlayerId.Human ? PlayerFishTokens : AiFishTokens;

        public int FishTokenCount(PlayerId player) => FishTokensFor(player)?.Count ?? 0;

        private static int SumFish(List<int> tokens) => tokens?.Sum() ?? 0;

        /// <summary>
        /// Raising the total appends 1-fish tokens (so <c>+= 1</c> keeps existing 2s and 3s).
        /// Lowering or assigning a new total replaces the hand with that many 1s (test / old-save compat).
        /// </summary>
        private static void SetFishTotal(List<int> tokens, int value)
        {
            if (tokens == null)
                return;
            if (value < 0)
                value = 0;
            int cur = tokens.Sum();
            if (value == cur)
                return;
            if (value > cur)
            {
                for (int i = 0; i < value - cur; i++)
                    tokens.Add(1);
                return;
            }

            tokens.Clear();
            for (int i = 0; i < value; i++)
                tokens.Add(1);
        }

        public ResourceBundle PlayerInventory { get; set; }
        public ResourceBundle AiInventory { get; set; }

        public Dictionary<ResourceType, int> TomorrowRolls { get; set; } = new();
        public Dictionary<ResourceType, int> TodayRolls { get; set; } = new();

        /// <summary>2d6 sums previewed at night; applied to production when day starts.</summary>
        public List<int> TomorrowDiceRolls { get; set; } = new();
        public List<int> TodayDiceRolls { get; set; } = new();

        public List<CardId> PlayerHand { get; } = new();
        public List<CardId> AiHand { get; } = new();
        public List<ShopDeal> ShopDeals { get; set; } = new();
        public List<PortDefinition> Ports { get; set; } = new();

        public int PlayerVictoryPoints { get; set; }
        public int AiVictoryPoints { get; set; }

        /// <summary>
        /// VP not derived from the board (Harbor Charter, FirstCityVp, etc.).
        /// RefreshVictoryPoints adds this on top of buildings + longest road.
        /// </summary>
        public int PlayerBonusVictoryPoints { get; set; }
        public int AiBonusVictoryPoints { get; set; }

        /// <summary>Successful Knight card plays (not day-phase robber moves).</summary>
        public int PlayerKnightsPlayed { get; set; }
        public int AiKnightsPlayed { get; set; }

        /// <summary>Classic Catan: incumbent keeps on ties until strictly surpassed.</summary>
        public PlayerId? LargestArmyOwner { get; set; }

        public PlayerId? Winner { get; set; }
        public string StatusMessage { get; set; } = "Choose your leader.";
        public string ActUnlockMessage { get; set; } = "";

        public CardId? PendingCard { get; set; }
        public bool HarborCharterPending { get; set; }
        public ResourceType? AiShopEmbargo { get; set; }
        public int AiEmbargoDaysLeft { get; set; }
        public ResourceType? PlayerShopEmbargo { get; set; }
        public int PlayerEmbargoDaysLeft { get; set; }

        // Run setup
        public LeaderId Leader { get; set; } = LeaderId.Merchant;
        public List<UniqueBuildingId> DraftedUniques { get; } = new();
        public bool RunSetupComplete { get; set; }

        // Civilization (v131): human only. None = not chosen / pick disabled.
        public CivilizationId Civilization { get; set; } = CivilizationId.None;
        public List<CivilizationId> CivilizationOffer { get; } = new();

        // Level-ups (every 5 days, max 3)
        public List<LevelUpPerkId> AcquiredPerks { get; } = new();
        public List<LevelUpPerkId> PendingLevelUpChoices { get; } = new();
        public int LevelUpsTaken { get; set; }
        public int LastLevelUpDay { get; set; } = -1;

        // Daily leader flags
        public bool PioneerFreeRoadAvailable { get; set; }
        /// <summary>v152: progress of the chosen leader's ability (roads, settlements, nights or raids).</summary>
        public int LeaderProgress { get; set; }
        /// <summary>v155: Sea Folk fish re-rolls so far, for a deterministic roll that survives saving.</summary>
        public int SeaFolkFishDraws { get; set; }
        /// <summary>v155: day + 1 on which the Merchant Republic made its first bank trade (0 = never).</summary>
        public int MerchantBankTradeDay { get; set; }
        /// <summary>v159: day + 1 on which the Shepherd Kingdom made its first Wool bank trade (0 = never).</summary>
        public int ShepherdWoolTradeDay { get; set; }
        public int ForestWoodTradeDay { get; set; }
        public int FreeRoadCharges { get; set; }
        public bool FirstCityBuiltThisRun { get; set; }

        // Unique building flags
        public bool MonasteryUsed { get; set; }

        // Events
        public EventId ActiveEvent { get; set; } = EventId.None;
        public string EventMessage { get; set; } = "";
        public HexCoord? EventStormTile { get; set; }
        public HexMath.Vertex? EventBlockedPortVertex { get; set; }
        public bool EventStoneDouble { get; set; }
        public int EventShopBonus { get; set; }

        // v131 data-driven events (cleared at end of day unless the effect is permanent).
        /// <summary>Production multiplier for today in percent (100 = normal, 200 = double, 50 = half).</summary>
        public int EventProductionPercent { get; set; } = 100;
        public ResourceType? EventBlockedResource { get; set; }
        public ResourceType? EventBonusResource { get; set; }
        public bool EventFishStorm { get; set; }
        /// <summary>What exactly happened (e.g. "8 on Pasture swapped with 3 on Forest").</summary>
        public string EventDetail { get; set; } = "";
        /// <summary>Day the active event was announced (the HUD shows its card once per event).</summary>
        public int EventDay { get; set; } = -1;
        public List<HexCoord> EventHighlightHexes { get; } = new();

        public List<GameLogEntry> Log { get; } = new();
        public BankStock Bank { get; } = new BankStock();
        public int PendingSevenDiscard { get; set; }
        public PlayerTradeOffer? PendingPlayerTrade { get; set; }
        public IReadOnlyList<AiTradeResponse> PendingAiTradeResponses { get; set; } = Array.Empty<AiTradeResponse>();
        public AiIncomingTradeOffer? IncomingAiTrade { get; set; }
        public string ToastMessage { get; set; }

        public bool IsSetupPhase => Phase <= GamePhase.SetupPlayerRoad2 || Phase == GamePhase.RunSelectCivilization;

        public bool IsNightPhase => Phase == GamePhase.NightPlayCard
            || Phase == GamePhase.NightRoll
            || Phase == GamePhase.NightAiPlan;

        public bool HasPerk(LevelUpPerkId perk) => AcquiredPerks.Contains(perk);
        public bool HasUnique(UniqueBuildingId id) => DraftedUniques.Contains(id);

        public GameState(BoardState board)
        {
            Board = board;
            PlayerInventory = ResourceBundle.Zero;
            AiInventory = ResourceBundle.Zero;
        }

        public void ResetForNewMap(BoardState board, MapSize mapSize)
        {
            Board = board;
            MapSize = mapSize;
            Phase = GamePhase.RunSelectLeader;

            PlayerInventory = ResourceBundle.Zero;
            AiInventory = ResourceBundle.Zero;
            TomorrowRolls.Clear();
            TodayRolls.Clear();
            TomorrowDiceRolls.Clear();
            TodayDiceRolls.Clear();
            PlayerHand.Clear();
            AiHand.Clear();
            ShopDeals.Clear();
            Ports.Clear();

            PlayerVictoryPoints = 0;
            AiVictoryPoints = 0;
            PlayerBonusVictoryPoints = 0;
            AiBonusVictoryPoints = 0;
            PlayerKnightsPlayed = 0;
            AiKnightsPlayed = 0;
            LargestArmyOwner = null;
            Winner = null;
            StatusMessage = "Choose your leader.";
            ActUnlockMessage = "";
            PendingCard = null;
            HarborCharterPending = false;
            AiShopEmbargo = null;
            AiEmbargoDaysLeft = 0;
            PlayerShopEmbargo = null;
            PlayerEmbargoDaysLeft = 0;

            Leader = LeaderId.Merchant;
            DraftedUniques.Clear();
            RunSetupComplete = false;
            Civilization = CivilizationId.None;
            CivilizationOffer.Clear();

            AcquiredPerks.Clear();
            PendingLevelUpChoices.Clear();
            LevelUpsTaken = 0;
            LastLevelUpDay = -1;

            PioneerFreeRoadAvailable = false;
            LeaderProgress = 0;
            SeaFolkFishDraws = 0;
            MerchantBankTradeDay = 0;
            ShepherdWoolTradeDay = 0;
            ForestWoodTradeDay = 0;
            FreeRoadCharges = 0;
            FirstCityBuiltThisRun = false;
            MonasteryUsed = false;

            ActiveEvent = EventId.None;
            EventMessage = "";
            EventStormTile = null;
            EventBlockedPortVertex = null;
            EventStoneDouble = false;
            EventShopBonus = 0;
            EventProductionPercent = 100;
            EventBlockedResource = null;
            EventBonusResource = null;
            EventFishStorm = false;
            EventDetail = "";
            EventDay = -1;
            EventHighlightHexes.Clear();

            Log.Clear();
            Bank.Wood = BankStock.DefaultPerResource;
            Bank.Brick = BankStock.DefaultPerResource;
            Bank.Wheat = BankStock.DefaultPerResource;
            Bank.Sheep = BankStock.DefaultPerResource;
            Bank.Stone = BankStock.DefaultPerResource;
            PendingSevenDiscard = 0;
            PendingPlayerTrade = null;
            FishermenOfCatanEnabled = false;
            FishermenRunSeed = 0;
            PlayerFishTokens = new List<int>();
            AiFishTokens = new List<int>();
            FishBagRemaining = new List<int>();
            FishDiscard = new List<int>();
            OldBootPlayer = -1;
            PendingAiTradeResponses = Array.Empty<AiTradeResponse>();
            IncomingAiTrade = null;
            ToastMessage = null;
        }

        public ResourceBundle GetInventory(PlayerId player) =>
            player == PlayerId.Human ? PlayerInventory : AiInventory;

        public void SetInventory(PlayerId player, ResourceBundle bundle)
        {
            if (player == PlayerId.Human) PlayerInventory = bundle;
            else AiInventory = bundle;
        }

        public void AddVictoryPoints(PlayerId player, int points)
        {
            if (player == PlayerId.Human)
            {
                PlayerBonusVictoryPoints += points;
                PlayerVictoryPoints += points;
            }
            else
            {
                AiBonusVictoryPoints += points;
                AiVictoryPoints += points;
            }
        }

        public int GetBonusVictoryPoints(PlayerId player) =>
            player == PlayerId.Human ? PlayerBonusVictoryPoints : AiBonusVictoryPoints;

        public int GetVictoryPoints(PlayerId player) =>
            player == PlayerId.Human ? PlayerVictoryPoints : AiVictoryPoints;
    }
}
