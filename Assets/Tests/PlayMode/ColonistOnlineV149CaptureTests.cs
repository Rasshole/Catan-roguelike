using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using CatanRoguelike.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CatanRoguelike.Tests.PlayMode
{
    /// <summary>
    /// v149/v150: Play online menu, join-by-code over the local transport, and both seats' views (own hand and
    /// quest always visible, the other hand hidden, actions greyed while waiting). Set COLONIST_HOTSEAT_SHOT_DIR
    /// to write v149-*.png and v150-host-turn.png / v150-waiting.png.
    /// </summary>
    public class ColonistOnlineV149CaptureTests
    {
        private const string ScenePath = "Assets/_Project/Scenes/ColonistStylePrototype.unity";
        private const string SceneName = "ColonistStylePrototype";

        [Timeout(240000)]
        [UnityTest]
        public IEnumerator PlayOnline_JoinByCode_ShowsPrivateViewsAndQuestWhileWaiting()
        {
            yield return LoadScene();
            var gm = Object.FindFirstObjectByType<GameManager>();
            RunHudController hud = null;
            yield return ReadyHud(gm, h => hud = h);

            hud.OpenOnlineMenuForTests();
            yield return Settle(hud, 3);
            Assert.IsNotNull(Named(hud, "OnlineCreate"));
            MaybeWrite(hud, "v149-create.png");

            Named(hud, "OnlineJoin").onClick.Invoke();
            yield return Settle(hud, 3);
            Assert.IsNotNull(Named(hud, "OnlineJoinConfirm"));
            MaybeWrite(hud, "v149-join.png");

            Named(hud, "OnlineJoinBack").onClick.Invoke();
            yield return Settle(hud);
            Named(hud, "OnlineCreateLan").onClick.Invoke();
            yield return Settle(hud, 4);
            var host = hud.OnlineSessionForTests;
            Assert.IsNotNull(host);
            Assert.IsTrue(JoinCodes.IsValid(host.JoinCode));
            host.SetRules(c =>
            {
                c.Seed = 1491;
                c.MapSize = MapSize.Large;
                c.PartyRules = true;
                c.Fishermen = true;
                c.TurnTimer = false;
            });
            MaybeWrite(hud, "v149-code.png");

            LanNetClient guest = null;
            try
            {
                guest = LanNetClient.ConnectTo(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, ((LanNetHost)host).TcpPort), host.JoinCode, "Freja", "freja-playmode", 4000, () => host.Tick(0f));
                yield return Pump(host, guest, 20);
                Assert.AreEqual(1, guest.LocalSeat);
                yield return Settle(hud, 3);
                MaybeWrite(hud, "v149-lobby.png");

                host.FillEmptySeatsWithAi();
                guest.SetReady(true);
                yield return Pump(host, guest, 10);
                host.StartMatch();
                yield return Pump(host, guest, 20);
                Assert.IsTrue(host.MatchStarted);
                if (hud.HotSeatSessionForTests == null)
                    hud.StartOnline(host);
                yield return Settle(hud, 3);

                var runtime = host is LanNetHost lan ? lan.Runtime : null;
                Assert.IsNotNull(runtime);
                // Play through civ picks and setup until Rasmus (seat 0) is in Main or Roll after placement.
                int guard = 0;
                while (guard++ < 400 && !runtime.IsOver
                       && !(runtime.Match.State.Phase == MatchPhase.Main && runtime.Match.State.CurrentSeat == 0
                            && runtime.Match.State.Round >= 0 && !runtime.Match.IsPregame))
                {
                    var state = runtime.Match.State;
                    int seat = state.ActingSeat;
                    if (seat == 0 || seat == 1)
                    {
                        var cmd = MatchAi.ChooseCommand(runtime.Match);
                        if (seat == 0)
                            host.SendCommand(cmd);
                        else
                            guest.SendCommand(cmd);
                    }

                    yield return Pump(host, guest, 2);
                    if (state.Phase == MatchPhase.Main && state.CurrentSeat == 0 && !runtime.Match.IsPregame)
                        break;
                }

                hud.RefreshHotSeatNow();
                yield return Settle(hud, 8);
                var view0 = runtime.ViewFor(0);
                var view1 = runtime.ViewFor(1);
                Assert.IsTrue(view0.Viewer.HandVisible);
                Assert.IsFalse(view1.Seats[0].HandVisible);
                Assert.AreEqual(0, view1.Seats[0].Hand.Total);
                if (view0.Config.PartyRules && view0.Viewer.Quest != MatchQuestId.None)
                    Assert.IsNotNull(hud.OwnQuestCardForTests, "Rasmus sees his quest on his turn");
                Assert.AreEqual("YOUR HAND  ·  " + view0.Viewer.Name, hud.HotSeatHandTitleForTests);
                Assert.IsFalse((hud.HotSeatHandTitleForTests ?? "").Contains("HIDDEN"));
                foreach (var r in MatchController.AllResources)
                    Assert.AreEqual(view0.Viewer.Hand[r], hud.HotSeatDisplayedHandCountForTests(r), "host hand " + r);
                Assert.IsTrue(hud.HotSeatDevCardsPanelVisibleForTests, "host sees his development-card panel");
                Assert.IsTrue(hud.HotSeatActionInteractableForTests("End turn"));
                MaybeWrite(hud, "v149-host-turn.png");
                MaybeWrite(hud, "v150-host-turn.png");

                hud.BindOnlineTableForTests(guest);
                yield return Pump(host, guest, 4);
                yield return Settle(hud, 3);
                Assert.AreEqual(1, hud.HotSeatSessionForTests.LocalSeat);
                Assert.IsTrue(hud.HotSeatSessionForTests.IsHandVisible(1));
                Assert.IsFalse(hud.HotSeatSessionForTests.IsHandVisible(0));
                if (guest.LatestView != null && guest.LatestView.Viewer.Quest != MatchQuestId.None)
                    Assert.IsNotNull(hud.OwnQuestCardForTests, "Freja still sees her quest while waiting");
                var waitingView = guest.LatestView ?? view1;
                Assert.AreEqual("YOUR HAND  ·  " + waitingView.Viewer.Name, hud.HotSeatHandTitleForTests);
                Assert.IsFalse((hud.HotSeatHandTitleForTests ?? "").Contains("HIDDEN"));
                foreach (var r in MatchController.AllResources)
                    Assert.AreEqual(waitingView.Viewer.Hand[r], hud.HotSeatDisplayedHandCountForTests(r),
                        "Freja's waiting hand " + r);
                Assert.IsTrue(hud.HotSeatDevCardsPanelVisibleForTests,
                    "Freja's development-card panel stays up while she waits (empty or with her cards)");
                Assert.IsFalse(hud.HotSeatActionInteractableForTests("End turn"),
                    "waiting player cannot end the host's turn");
                Assert.IsFalse(hud.HotSeatActionInteractableForTests("Trade"),
                    "waiting player cannot open a trade");
                MaybeWrite(hud, "v149-waiting.png");
                MaybeWrite(hud, "v150-waiting.png");
            }
            finally
            {
                guest?.Dispose();
            }
        }

        [Timeout(60000)]
        [UnityTest]
        public IEnumerator LocalTransport_HostAndGuest_ConnectByCode()
        {
            LanNetHost host = null;
            LanNetClient guest = null;
            try
            {
                host = (LanNetHost)NetSessionFactory.HostLan("Rasmus", 2, "host-pm");
                for (int i = 0; i < 10; i++)
                {
                    host.Tick(0f);
                    yield return null;
                }

                guest = LanNetClient.ConnectTo(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, host.TcpPort), host.JoinCode, "Freja", "guest-pm", 4000, () => host.Tick(0f));
                for (int i = 0; i < 90; i++)
                {
                    host.Tick(0f);
                    guest.Tick(0f);
                    if (guest.LocalSeat == 1)
                        break;
                    yield return null;
                }

                Assert.AreEqual(1, guest.LocalSeat);
                Assert.AreEqual(2, host.LobbySeats.Count(s => s.Kind == SeatKind.Human));
            }
            finally
            {
                guest?.Dispose();
                host?.Dispose();
            }
        }

        private static IEnumerator LoadScene()
        {
            if (!File.Exists(ScenePath))
                Assert.Inconclusive("Colonist prototype scene missing.");
            Screen.SetResolution(GameSceneCapture.CaptureWidth, GameSceneCapture.CaptureHeight, false);
            yield return SceneManager.LoadSceneAsync(SceneName, LoadSceneMode.Single);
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

        private static IEnumerator Pump(INetSession host, INetSession guest, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                host.Tick(0f);
                guest.Tick(0f);
                Thread.Sleep(15);
                yield return null;
            }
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
        }

        private static Button Named(RunHudController hud, string name)
        {
            var root = hud.HudCanvas != null ? hud.HudCanvas.transform : hud.transform;
            var b = root.GetComponentsInChildren<Button>(true).FirstOrDefault(x => x.name == name);
            Assert.IsNotNull(b, "button " + name);
            return b;
        }
    }
}
