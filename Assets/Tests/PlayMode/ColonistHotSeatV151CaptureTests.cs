using System.Collections;
using System.IO;
using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CatanRoguelike.Tests.PlayMode
{
    /// <summary>
    /// v151 official T&amp;B Fishermen: face-down 1/2/3 tiles in the owner's hand, spend with no change,
    /// the robber on the lake, the old boot. Set COLONIST_HOTSEAT_SHOT_DIR for v151-*.png.
    /// </summary>
    public class ColonistHotSeatV151CaptureTests
    {
        private const string ColonistScenePath = "Assets/_Project/Scenes/ColonistStylePrototype.unity";
        private const string ColonistSceneName = "ColonistStylePrototype";

        private static IEnumerator LoadScene()
        {
            if (!File.Exists(ColonistScenePath))
                Assert.Inconclusive("Colonist prototype scene missing.");
            Screen.SetResolution(GameSceneCapture.CaptureWidth, GameSceneCapture.CaptureHeight, false);
            yield return null;
            var loadOp = SceneManager.LoadSceneAsync(ColonistSceneName, LoadSceneMode.Single);
            yield return loadOp;
            for (int i = 0; i < 4; i++)
                yield return null;
        }

        private static IEnumerator ReadyHud(GameManager gameManager, System.Action<RunHudController> done)
        {
            RunHudController hud = null;
            for (int i = 0; i < 120; i++)
            {
                gameManager.EnsureRunHudReady();
                hud = gameManager.GetComponent<RunHudController>();
                if (hud != null && hud.IsHudCaptureReady())
                    break;
                yield return null;
            }

            Assert.IsNotNull(hud);
            hud.Refresh(gameManager.Controller.State);
            yield return Settle(hud);
            done(hud);
        }

        private static IEnumerator Settle(RunHudController hud, int frames = 4)
        {
            Canvas.ForceUpdateCanvases();
            if (hud.HudCanvas != null)
                LayoutRebuilder.ForceRebuildLayoutImmediate(hud.HudCanvas.GetComponent<RectTransform>());
            for (int i = 0; i < frames; i++)
                yield return null;
        }

        private static void MaybeWrite(RunHudController hud, string file)
        {
            string dir = System.Environment.GetEnvironmentVariable("COLONIST_HOTSEAT_SHOT_DIR");
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            var tex = GameSceneCapture.CaptureMainCameraWithHudComposite(hud);
            Assert.IsNotNull(tex);
            File.WriteAllBytes(Path.Combine(dir, file), tex.EncodeToPNG());
            Debug.Log($"v151 capture written: {file}");
        }

        private static bool Drive(HotSeatSession s, System.Func<bool> stop, int guardMax = 20000)
        {
            int guard = 0;
            while (guard++ < guardMax && !s.IsOver)
            {
                s.Tick(0f);
                if (s.PassScreenPending)
                    s.ConfirmPass();
                if (MatchAi.AwaitingHumanAnswer(s.Match))
                {
                    s.Apply(MatchRunner.PendingResponse(s.Match));
                    continue;
                }

                if (s.Acting.IsAi)
                    continue;
                if (stop())
                    return true;
                switch (s.State.Phase)
                {
                    case MatchPhase.Roll:
                        s.Roll();
                        break;
                    case MatchPhase.Main:
                        s.EndTurn();
                        break;
                    default:
                        s.ApplySuggested();
                        break;
                }
            }

            return false;
        }

        private static Button Named(Transform root, string name)
        {
            var b = root.GetComponentsInChildren<Button>(true).FirstOrDefault(x => x.name == name);
            Assert.IsNotNull(b, "button " + name);
            return b;
        }

        private static MatchConfig Config(int seed, params (SeatKind kind, string name)[] seats)
        {
            var config = new MatchConfig { Seed = seed, MapSize = MapSize.Large, PartyRules = false, Fishermen = true };
            foreach (var (kind, name) in seats)
                config.Seats.Add(new SeatConfig(kind, name));
            return config;
        }

        [Timeout(240000)]
        [UnityTest]
        public IEnumerator OfficialFishermen_TilesNoChange_RobberOnLake_Boot()
        {
            yield return LoadScene();
            var gm = Object.FindFirstObjectByType<GameManager>();
            RunHudController hud = null;
            yield return ReadyHud(gm, h => hud = h);

            hud.HotSeatClockFrozenForTests = true;
            hud.StartHotSeat(Config(1511, (SeatKind.Human, "Rasmus"), (SeatKind.Ai, "Astrid"), (SeatKind.Ai, "Bjorn")));
            var s = hud.HotSeatSessionForTests;
            Assert.IsTrue(Drive(s, () => s.State.Phase == MatchPhase.Main && s.State.CurrentSeat == 0), "reach my turn");
            Assert.IsTrue(s.State.Board.LakeHex.HasValue, "the lake");

            var me = s.State.Seats[0];
            me.SetFishTokens(3, 3);
            s.State.OldBootSeat = 0;
            hud.RefreshHotSeatNow();
            yield return Settle(hud, 4);
            var root = hud.HotSeatRootForTests;
            var tile0 = root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => t.name == RunHudController.FishTileNamePrefix + "0");
            var tile1 = root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => t.name == RunHudController.FishTileNamePrefix + "1");
            Assert.IsNotNull(tile0, "first fish tile");
            Assert.IsNotNull(tile1, "second fish tile");
            Assert.AreEqual("3", tile0.GetComponentInChildren<Text>(true).text);
            Assert.AreEqual("3", tile1.GetComponentInChildren<Text>(true).text);
            Assert.IsNotNull(root.Find($"SeatStrip/Seat_0/{RunHudController.FishBootBadgeName}"), "old boot");
            MaybeWrite(hud, "v151-fish-tiles.png");

            // v152 visual states: a full fish hand and a disabled primary End turn button.
            me.SetFishTokens(1, 2, 3, 1, 3, 2, 3);
            hud.RefreshHotSeatNow();
            yield return Settle(hud, 4);
            var endTurn = hud.HotSeatRootForTests.GetComponentsInChildren<Button>(true)
                .FirstOrDefault(b => b.name.StartsWith("Action_") && b.GetComponentInChildren<Text>() != null
                                     && b.GetComponentInChildren<Text>().text == "End turn");
            Assert.IsNotNull(endTurn);
            var greenSprite = endTurn.GetComponent<Image>().sprite;
            endTurn.interactable = false;
            endTurn.GetComponent<ColonistDisabledButton>().Sync();
            StringAssert.EndsWith("/Disabled", endTurn.GetComponent<Image>().sprite.name);
            yield return Settle(hud, 2);
            MaybeWrite(hud, "v152-full-fish-disabled-end.png");
            endTurn.interactable = true;
            endTurn.GetComponent<ColonistDisabledButton>().Sync();
            Assert.AreEqual(greenSprite, endTurn.GetComponent<Image>().sprite, "re-enabled End turn is green again");
            me.SetFishTokens(3, 3);
            hud.RefreshHotSeatNow();
            yield return Settle(hud, 4);

            int wood = me.Hand.Wood;
            Named(hud.HotSeatRootForTests, RunHudController.FishChipName).onClick.Invoke();
            yield return Settle(hud, 3);
            Named(hud.HotSeatRootForTests, "FishSpend_4").onClick.Invoke();
            yield return Settle(hud, 3);
            Named(hud.HotSeatRootForTests, "FishFor_Wood").onClick.Invoke();
            yield return Settle(hud, 3);
            Assert.AreEqual(0, me.FishTokenCount, "no change is given (3+3 for a 4-cost)");
            Assert.AreEqual(0, me.Fish);
            Assert.AreEqual(wood + 1, me.Hand.Wood);
            MaybeWrite(hud, "v151-spend-no-change.png");

            s.State.Phase = MatchPhase.MoveRobber;
            Assert.IsTrue(s.Apply(MatchCommand.Robber(0, s.State.Board.LakeHex.Value, -1)).Ok, "robber on the lake");
            Assert.AreEqual(s.State.Board.LakeHex, s.State.Board.RobberTile);
            hud.RefreshHotSeatNow();
            yield return Settle(hud, 6);
            MaybeWrite(hud, "v151-robber-on-lake.png");

            s.State.Phase = MatchPhase.Main;
            s.State.OldBootSeat = 0;
            me.SetFishTokens(2, 1);
            hud.RefreshHotSeatNow();
            yield return Settle(hud, 3);
            Assert.IsNotNull(hud.HotSeatRootForTests.Find($"SeatStrip/Seat_0/{RunHudController.FishBootBadgeName}"));
            MaybeWrite(hud, "v151-old-boot.png");
            hud.ExitHotSeat();
        }
    }
}
