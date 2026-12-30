using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Save;
using CatanRoguelike.Core.Shop;
using CatanRoguelike.Core.Trade;
using CatanRoguelike.Core.Victory;
using CatanRoguelike.Core.Yield;
using NUnit.Framework;

namespace CatanRoguelike.Tests
{
    public partial class SinglePlayerLeadersV152Tests
    {
        private static GameController ReloadV155(GameController g) => GameController.FromSave(SaveGame.Serialize(g));

        [Test]
        public void V155_SinglePlayer_WinsAtTwelve_ThirteenWithTheBoot()
        {
            Assert.AreEqual(12, BalanceConfig.VictoryPointGoal);
            foreach (var player in new[] { PlayerId.Human, PlayerId.Ai })
            {
                var g = Game(CivilizationId.None);
                var s = g.State;
                s.Board.VertexBuildings.Clear();
                void Set(int n)
                {
                    s.PlayerBonusVictoryPoints = player == PlayerId.Human ? n : 0;
                    s.AiBonusVictoryPoints = player == PlayerId.Ai ? n : 0;
                }
                Set(11);
                Assert.IsNull(VictoryCalculator.CheckWinner(s));
                Set(12);
                Assert.AreEqual(player, VictoryCalculator.CheckWinner(s));
                s.OldBootPlayer = (int)player;
                Assert.IsNull(VictoryCalculator.CheckWinner(s));
                Set(13);
                Assert.AreEqual(player, VictoryCalculator.CheckWinner(s));
            }
        }

        [Test]
        public void V155_SinglePlayer_SeaFolkRerollsFish_PreservesBoot_AndSavesSequence()
        {
            var g = Game(CivilizationId.SeaFolk);
            var s = g.State;
            s.FishermenOfCatanEnabled = true;
            s.FishermenRunSeed = 155;
            s.PlayerFishTokens.Clear();
            s.AiFishTokens.Clear();
            s.FishDiscard.Clear();
            s.OldBootPlayer = -1;

            var counts = new int[4];
            const int n = 2000;
            for (int i = 0; i < n; i++)
            {
                s.PlayerFishTokens.Clear();
                s.FishBagRemaining = new List<int> { 1 };
                counts[FishTokenBag.TryGiveToken(s, PlayerId.Human, s.FishermenRunSeed)]++;
            }
            Assert.AreEqual(.20, counts[1] / (double)n, .04);
            Assert.AreEqual(.40, counts[2] / (double)n, .04);
            Assert.AreEqual(.40, counts[3] / (double)n, .04);
            Assert.AreEqual(n, s.SeaFolkFishDraws);

            s.FishBagRemaining = new List<int> { 1, 3, 1, 2, 3 };
            Assert.AreEqual(1, FishTokenBag.TryGiveToken(s, PlayerId.Ai, s.FishermenRunSeed), "the AI uses the natural bag");

            var loaded = ReloadV155(g);
            Assert.AreEqual(s.SeaFolkFishDraws, loaded.State.SeaFolkFishDraws);
            s.PlayerFishTokens.Clear();
            loaded.State.PlayerFishTokens.Clear();
            for (int i = 0; i < 4; i++)
                Assert.AreEqual(FishTokenBag.TryGiveToken(s, PlayerId.Human, s.FishermenRunSeed),
                    FishTokenBag.TryGiveToken(loaded.State, PlayerId.Human, loaded.State.FishermenRunSeed));

            int draws = s.SeaFolkFishDraws;
            s.FishBagRemaining = new List<int> { FishermenTokens.Boot, 1 };
            Assert.AreEqual(FishermenTokens.Boot, FishTokenBag.TryGiveToken(s, PlayerId.Human, s.FishermenRunSeed));
            Assert.AreEqual((int)PlayerId.Human, s.OldBootPlayer);
            Assert.AreEqual(draws, s.SeaFolkFishDraws);

            s.PlayerFishTokens.Clear();
            s.PlayerFishTokens.AddRange(new[] { 1, 2, 2, 2, 3, 3, 3 });
            int replacement = FishTokenBag.TryGiveToken(s, PlayerId.Human, s.FishermenRunSeed, allowReplace: true);
            Assert.That(replacement, Is.InRange(1, 3));
            Assert.AreEqual(draws + 1, s.SeaFolkFishDraws, "replacement at 7 is re-rolled too");
            Assert.AreEqual(7, s.PlayerFishTokens.Count);

            // Production uses the same central draw.
            s.PlayerFishTokens.Clear();
            var lake = s.Board.Tiles.Keys.First();
            s.Board.LakeHex = lake;
            s.Board.ClearRobber();
            s.Board.VertexBuildings.Clear();
            s.Board.VertexBuildings[FishProductionCalculator.LakeCorners(s.Board)[0]] = (BuildingType.Settlement, PlayerId.Human);
            s.FishBagRemaining = new List<int> { 1 };
            draws = s.SeaFolkFishDraws;
            Assert.AreEqual(1, FishProductionCalculator.CalculateForPlayer(s, PlayerId.Human, new[] { 2 }));
            Assert.AreEqual(draws + 1, s.SeaFolkFishDraws);

            s.FishBagRemaining = new List<int>();
            s.FishDiscard = new List<int>();
            draws = s.SeaFolkFishDraws;
            // EnsureInitialized is not called by TryGiveToken; an empty supply stays empty.
            s.PlayerFishTokens.Clear();
            Assert.AreEqual(-1, FishTokenBag.TryGiveToken(s, PlayerId.Human, s.FishermenRunSeed));
            Assert.AreEqual(draws, s.SeaFolkFishDraws);
        }

        [Test]
        public void V155_SinglePlayer_MerchantFirstBankTradeEachDay_IsThreeToOne()
        {
            foreach (var give in ResourceTypes.Productive.ToList())
            {
                var g = Game(CivilizationId.MerchantRepublic);
                var s = g.State;
                var receive = give == ResourceType.Stone ? ResourceType.Wood : ResourceType.Stone;
                s.PlayerInventory = new ResourceBundle();
                Assert.IsFalse(g.TryBankTrade(give, receive), "not enough cards");
                Assert.AreEqual(3, BankTradeCalculator.GetGiveRateForResource(s, PlayerId.Human, give));

                s.PlayerInventory = Rich;
                s.Bank.Set(receive, 0);
                Assert.IsFalse(g.TryBankTrade(give, receive), "bank is empty");
                s.Bank.Set(receive, 10);
                Assert.AreEqual(3, BankTradeCalculator.GetGiveRateForResource(s, PlayerId.Human, give),
                    "failed trades keep the daily bonus");

                int bankBefore = s.Bank.Get(give);
                Assert.IsTrue(g.TryBankTrade(give, receive));
                Assert.AreEqual(17, s.PlayerInventory[give]);
                Assert.AreEqual(bankBefore + 3, s.Bank.Get(give));
                AssertRates(g, null);

                var loaded = ReloadV155(g);
                Assert.AreEqual(4, BankTradeCalculator.GetGiveRateForResource(loaded.State, PlayerId.Human, give),
                    "saving does not restore a used bonus");

                bankBefore = s.Bank.Get(give);
                Assert.IsTrue(g.TryBankTrade(give, receive));
                Assert.AreEqual(13, s.PlayerInventory[give]);
                Assert.AreEqual(bankBefore + 4, s.Bank.Get(give));

                s.Board.DayNumber++;
                Assert.AreEqual(3, BankTradeCalculator.GetGiveRateForResource(s, PlayerId.Human, give), "next day");
                s.PlayerInventory = Rich;
                bankBefore = s.Bank.Get(give);
                Assert.IsTrue(g.TryBankTrade(give, receive, 3));
                Assert.AreEqual(20 - 11, s.PlayerInventory[give], "3 + 4 + 4");
                Assert.AreEqual(bankBefore + 11, s.Bank.Get(give));
            }
        }

        [Test]
        public void V155_SinglePlayer_MerchantKeepsBetterHarbours()
        {
            var g = Game(CivilizationId.MerchantRepublic);
            var s = g.State;
            var v = s.Board.VertexBuildings.Keys.First();
            s.Ports.Add(new PortDefinition(v, ResourceType.Wood));
            Assert.AreEqual(2, BankTradeCalculator.GetGiveRateForResource(s, PlayerId.Human, ResourceType.Wood));
            Assert.AreEqual(3, BankTradeCalculator.GetGiveRateForResource(s, PlayerId.Human, ResourceType.Brick));
            Assert.IsTrue(g.TryBankTrade(ResourceType.Wood, ResourceType.Stone));
            Assert.AreEqual(18, s.PlayerInventory.Wood);
            Assert.AreEqual(2, BankTradeCalculator.GetGiveRateForResource(s, PlayerId.Human, ResourceType.Wood));
            Assert.AreEqual(4, BankTradeCalculator.GetGiveRateForResource(s, PlayerId.Human, ResourceType.Brick));
        }
    }
}
