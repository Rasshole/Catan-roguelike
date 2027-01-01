using System.Threading;
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
    public class ColonistInternetV154Tests
    {
        private const string ScenePath = "Assets/_Project/Scenes/ColonistStylePrototype.unity";
        private const string SceneName = "ColonistStylePrototype";

        private IRelayServices _previous;
        private RelayConnection _guest;

        [SetUp]
        public void SetUp()
        {
            _previous = RelayNetSession.Services;
            RunHudController.OnlineForceLanForTests = false;
        }

        [TearDown]
        public void TearDown()
        {
            _guest?.Dispose();
            _guest = null;
            RelayNetSession.Services = _previous;
            RunHudController.OnlineForceLanForTests = false;
        }

        private sealed class OfflineServices : IRelayServices
        {
            private static Exception Down() => new InvalidOperationException("Simulated offline service.");
            public Task InitializeAsync() => Task.FromException(Down());
            public Task<RelayRoom> HostAsync(string name) => Task.FromException<RelayRoom>(Down());
            public Task<RelayLobbyEntry> JoinLobbyAsync(string code) => Task.FromException<RelayLobbyEntry>(Down());
            public Task<IRelayTransport> JoinRelayAsync(string relayCode) => Task.FromException<IRelayTransport>(Down());
        }

        [Timeout(60000)]
        [UnityTest]
        public IEnumerator OfflineServices_CreateFallsBackToLocalGameWithMessage()
        {
            RelayNetSession.Services = new OfflineServices();
            yield return LoadScene();
            RunHudController hud = null;
            yield return ReadyHud(UnityEngine.Object.FindFirstObjectByType<GameManager>(), h => hud = h);
            hud.OpenOnlineMenuForTests();
            yield return Settle(hud, 2);
            Named(hud, "OnlineCreate").onClick.Invoke();
            yield return WaitFor(() => hud.OnlineSessionForTests != null, 10);
            try
            {
                Assert.IsInstanceOf<LanNetHost>(hud.OnlineSessionForTests);
                yield return Settle(hud, 2);
                string texts = Texts(hud);
                StringAssert.Contains("Internet play is unavailable", texts);
                StringAssert.Contains("Local Wi-Fi", texts);
            }
            finally
            {
                if (hud.OnlineSessionForTests != null)
                    Named(hud, "OnlineLobbyBack").onClick.Invoke();
            }
        }

        /// <summary>Opt-in live test: CATAN_REAL_RELAY_TEST=1.</summary>
        [Timeout(180000)]
        [UnityTest]
        public IEnumerator RealRelay_CreateJoinStartReconnectAndLeave()
        {
            if (Environment.GetEnvironmentVariable("CATAN_REAL_RELAY_TEST") != "1")
                Assert.Ignore("Set CATAN_REAL_RELAY_TEST=1 to run against the live Unity services.");

            yield return LoadScene();
            RunHudController hud = null;
            yield return ReadyHud(UnityEngine.Object.FindFirstObjectByType<GameManager>(), h => hud = h);
            hud.OpenOnlineMenuForTests();
            yield return Settle(hud, 2);
            Named(hud, "OnlineCreate").onClick.Invoke();
            yield return WaitFor(() => hud.OnlineSessionForTests != null, 60);
            var host = hud.OnlineSessionForTests as RelayConnection;
            Assert.IsNotNull(host, "Default Create a game should use the internet. UI: " + Texts(hud));
            Debug.Log("V154 live host code=" + host.JoinCode + " project=" + RelayNetSession.FindProjectId()
                      + " linked=" + Application.cloudProjectId);
            Assert.IsTrue(InternetJoinCodes.IsValid(host.JoinCode));
            yield return Settle(hud, 3);
            StringAssert.Contains("Internet", Texts(hud));
            MaybeWrite(hud, "v154-create.png");

            var second = new UnityRelayServices("catan-v154-guest", true);
            var join = RelayConnection.JoinAsync(second, host.JoinCode, "Freja", "v154-freja");
            yield return WaitFor(() => join.IsCompleted, 60);
            Assert.AreEqual(TaskStatus.RanToCompletion, join.Status, join.Exception?.ToString());
            _guest = join.Result;
            yield return WaitFor(() => host.LobbySeats.Count(s => s.Kind == SeatKind.Human) == 2
                                       && _guest.LobbySeats.Count == host.LobbySeats.Count, 15);
            Assert.AreEqual(1, _guest.LocalSeat);
            yield return Settle(hud, 4);
            MaybeWrite(hud, "v154-lobby.png");

            // Keep the lobby alive past its 30-second expiry to verify heartbeats.
            float until = Time.realtimeSinceStartup + 33f;
            while (Time.realtimeSinceStartup < until)
                yield return null;
            Assert.GreaterOrEqual(host.Heartbeats, 2);

            host.FillEmptySeatsWithAi();
            host.SetRules(c => { c.Seed = 154; c.TurnTimer = false; });
            _guest.SetReady(true);
            yield return WaitFor(() => host.LobbySeats[1].Ready, 15);
            host.StartMatch();
            yield return WaitFor(() => _guest.MatchStarted && _guest.LatestView != null, 30);
            Assert.AreEqual(1, _guest.LatestView.ViewerSeat);
            Assert.IsFalse(_guest.LatestView.Seats[0].HandVisible);

            string code = host.JoinCode;
            _guest.Dispose();
            yield return WaitFor(() => !host.LobbySeats[1].Connected, 15);
            yield return WaitFor(() => _guest.Cleanup.IsCompleted, 15);

            // Rejoin directly through the Relay code, with the same stable client id.
            var rejoin = RelayConnection.JoinAsync(second, host.RelayCode, "Freja", "v154-freja");
            yield return WaitFor(() => rejoin.IsCompleted, 60);
            Assert.AreEqual(TaskStatus.RanToCompletion, rejoin.Status, rejoin.Exception?.ToString());
            _guest = rejoin.Result;
            Assert.AreEqual(1, _guest.LocalSeat);
            yield return WaitFor(() => _guest.LatestView != null, 30);

            host.Dispose();
            yield return WaitFor(() => host.Cleanup.IsCompleted, 15);
            var gone = second.JoinLobbyAsync(code);
            yield return WaitFor(() => gone.IsCompleted, 15);
            Assert.IsTrue(gone.IsFaulted, "Host leaving should delete the lobby.");
            Assert.IsInstanceOf<RelayCodeNotFoundException>(gone.Exception.InnerException);
            yield return WaitFor(() => !_guest.IsConnected, 20);
            Debug.Log("V154 live Relay test completed successfully.");
        }

        private static IEnumerator WaitFor(Func<bool> condition, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!condition() && Time.realtimeSinceStartup < end)
                yield return null;
            Assert.IsTrue(condition(), "Timed out after " + seconds + " seconds.");
        }

        private static string Texts(RunHudController hud)
        {
            var root = hud.HudCanvas != null ? hud.HudCanvas.transform : hud.transform;
            return string.Join("\n", root.GetComponentsInChildren<Text>().Select(t => t.text));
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
