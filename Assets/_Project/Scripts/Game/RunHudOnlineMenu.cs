using System;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Data;
using CatanRoguelike.Core.Match;
using CatanRoguelike.Core.Net;
using CatanRoguelike.Core.Turn;
using UnityEngine;
using UnityEngine.UI;

namespace CatanRoguelike.Game
{
    /// <summary>
    /// v149: main-menu "Play online". The host gets a 6-character join code; friends type it. Local / same-Wi-Fi
    /// play works with no Unity account. Internet play (Lobby + Relay) needs a project ID and shows a clear
    /// message when one is not configured.
    /// </summary>
    public sealed partial class RunHudController
    {
        public const string MainMenuOnlineName = "MainMenuOnline";
        public const string OnlineCreateName = "OnlineCreate";
        public const string OnlineJoinName = "OnlineJoin";
        public const string OnlineCopyCodeName = "OnlineCopyCode";
        public const string OnlineJoinConfirmName = "OnlineJoinConfirm";
        public const string OnlineStartName = "OnlineStart";
        public const string OnlineReadyName = "OnlineReady";
        public const string OnlineFillAiName = "OnlineFillAi";

        private enum OnlineScreen { None, Hub, Create, Join, Lobby, Connecting }

        private OnlineScreen _onlineScreen;
        private INetSession _online;
        private string _onlineName = "Player";
        private string _onlineJoinTyped = "";
        private string _onlineError = "";
        private string _onlineStatus = "";
        private bool _onlineLobbyDirty = true;
        private string _onlineClientId;
        private CancellationTokenSource _onlinePending;
        private string _onlineConnectingText = "";
        private OnlineScreen _onlineConnectingReturn = OnlineScreen.Hub;

        public bool IsOnlineMenuOpenForTests => _onlineScreen != OnlineScreen.None && _hotSeat == null;
        public string OnlineJoinCodeForTests => _online?.JoinCode ?? "";
        public INetSession OnlineSessionForTests => _online;

        /// <summary>v149 tests: show this session's seat on the table HUD without tearing the host down.</summary>
        public void BindOnlineTableForTests(INetSession session)
        {
            if (session == null)
                return;
            _hotSeat = HotSeatSession.ForOnline(session);
            _hotSeat.Changed += () => _hotSeatDirty = true;
            if (_hsBoardInput != null)
                _hsBoardInput.Bind(_hotSeat, UnityEngine.Object.FindFirstObjectByType<BoardView>());
            var config = session.HostMatch?.State.Config ?? session.LatestView?.Config;
            if (config != null && _hotSeatDisplay != null)
                _hotSeatDisplay.State.ResetForNewMap(_hotSeat.State.Board, config.MapSize);
            RefreshHotSeatNow();
        }


        private bool OnlineFrontScreen => _onlineScreen != OnlineScreen.None;

        public void OpenOnlineMenuForTests() => OpenOnlineHub();

        public void OpenOnlineJoinForTests() => OpenOnlineJoin();

        private void OpenOnlineHub()
        {
            CancelOnlinePending();
            _mainMenuOpen = false;
            _hotSeatLobbyOpen = false;
            _onlineScreen = OnlineScreen.Hub;
            _onlineError = "";
            WarmUpOnlineServices();
            RebuildPreGame();
        }

        private static async void WarmUpOnlineServices()
        {
            try
            {
                if (RelayNetSession.Services != null && OnlineForceLanForTests == false)
                    await RelayNetSession.Services.InitializeAsync();
            }
            catch (Exception)
            {
                // Creating or joining retries and shows the LAN fallback message.
            }
        }

        /// <summary>Tests of the local-network transport can keep the default button on LAN.</summary>
        public static bool OnlineForceLanForTests;

        private async void OpenOnlineCreate()
        {
            await OpenOnlineCreateAsync(false);
        }

        private async void OpenOnlineCreateFromCommandLine()
        {
            await OpenOnlineCreateAsync(false, true);
        }

        private async void OpenOnlineCreateLan()
        {
            await OpenOnlineCreateAsync(true);
        }

        private async Task OpenOnlineCreateAsync(bool localOnly, bool fillAi = false)
        {
            if (_onlinePending != null)
                return;
            EnsureOnlineClientId();
            _online?.Dispose();
            _online = null;
            string name = string.IsNullOrWhiteSpace(_onlineName) ? "Host" : _onlineName;
            string fallback = null;

            if (!localOnly && !OnlineForceLanForTests)
            {
                var cts = BeginOnlinePending("Creating an internet game…", OnlineScreen.Hub);
                try
                {
                    var session = await RelayNetSession.HostAsync(name, 4, _onlineClientId, cts.Token);
                    if (this == null || !ReferenceEquals(_onlinePending, cts))
                    {
                        session.Dispose();
                        return;
                    }
                    EndOnlinePending(cts);
                    AttachOnline(session, "Internet game. Send this code to your friends — they can join from their own homes.");
                    if (fillAi) session.FillEmptySeatsWithAi();
                    return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    if (this == null || !ReferenceEquals(_onlinePending, cts))
                        return;
                    Debug.LogWarning("Internet game unavailable, using LAN: " + ex.Message);
                    fallback = "Internet play is unavailable right now. This is a local game: friends on the same Wi-Fi can join.";
                }
                finally
                {
                    EndOnlinePending(cts);
                }
            }

            try
            {
                var lan = NetSessionFactory.HostLan(name, 4, _onlineClientId);
                AttachOnline(lan, fallback ?? "Local game. Share this code with friends on the same Wi-Fi.");
                if (fillAi) lan.FillEmptySeatsWithAi();
            }
            catch (Exception ex)
            {
                _onlineError = ex.Message;
                _onlineScreen = OnlineScreen.Hub;
                RebuildPreGame();
            }
        }

        private void OpenOnlineJoin()
        {
            CancelOnlinePending();
            _onlineScreen = OnlineScreen.Join;
            _onlineError = "";
            RebuildPreGame();
        }

        private async void ConfirmOnlineJoin()
        {
            await ConfirmOnlineJoinAsync();
        }

        private async Task ConfirmOnlineJoinAsync()
        {
            if (_onlinePending != null)
                return;
            string code = InternetJoinCodes.Normalize(_onlineJoinTyped);
            if (!InternetJoinCodes.IsValid(code))
            {
                _onlineError = "Type the 6-character code the host can see.";
                RebuildPreGame();
                return;
            }

            EnsureOnlineClientId();
            _online?.Dispose();
            _online = null;
            string name = string.IsNullOrWhiteSpace(_onlineName) ? "Player" : _onlineName;
            var cts = BeginOnlinePending("Joining the game…", OnlineScreen.Join);
            bool internetDown = false;
            try
            {
                if (!OnlineForceLanForTests)
                {
                    try
                    {
                        var session = await RelayNetSession.JoinAsync(code, name, _onlineClientId, cts.Token);
                        if (this == null || !ReferenceEquals(_onlinePending, cts))
                        {
                            session.Dispose();
                            return;
                        }
                        EndOnlinePending(cts);
                        AttachOnline(session, "Joined the internet game. Press Ready when you are set.");
                        return;
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (RelayJoinRejectedException ex)
                    {
                        if (this == null || !ReferenceEquals(_onlinePending, cts)) return;
                        EndOnlinePending(cts);
                        _onlineError = ex.Message;
                        _onlineScreen = OnlineScreen.Join;
                        RebuildPreGame();
                        return;
                    }
                    catch (RelayCodeNotFoundException)
                    {
                        // The code may belong to a local game on this Wi-Fi.
                    }
                    catch (Exception ex)
                    {
                        internetDown = true;
                        Debug.LogWarning("Internet join failed, trying LAN: " + ex.Message);
                    }
                }

                if (this == null || !ReferenceEquals(_onlinePending, cts))
                    return;
                string lanCode = JoinCodes.Normalize(code);
                if (!JoinCodes.IsValid(lanCode))
                    throw new InvalidOperationException($"No game with the code {code} was found.");
                var endpoint = await Task.Run(() => LanDiscovery.Resolve(lanCode, 2000), cts.Token);
                if (this == null || !ReferenceEquals(_onlinePending, cts))
                    return;
                var lan = NetSessionFactoryJoinLan(endpoint, lanCode, name);
                EndOnlinePending(cts);
                AttachOnline(lan, internetDown
                    ? "Internet play is unavailable right now. Joined the local game on this Wi-Fi."
                    : "Joined the local game. Press Ready when you are set.");
            }
            catch (OperationCanceledException)
            {
                // The user cancelled.
            }
            catch (Exception ex)
            {
                if (this == null || !ReferenceEquals(_onlinePending, cts))
                    return;
                EndOnlinePending(cts);
                _onlineError = internetDown
                    ? "Internet play is unavailable right now, and no game with the code " + code
                      + " was found on this Wi-Fi. Check your connection and try again."
                    : ex is TimeoutException ? ex.Message
                    : $"No game with the code {code} was found on the internet or this Wi-Fi. Check the code and try again.";
                _onlineScreen = OnlineScreen.Join;
                RebuildPreGame();
            }
            finally
            {
                EndOnlinePending(cts);
            }
        }

        private INetSession NetSessionFactoryJoinLan(System.Net.IPEndPoint endpoint, string code, string name) =>
            LanNetClient.ConnectTo(endpoint, code, name, _onlineClientId);

        private void AttachOnline(INetSession session, string status)
        {
            _online = session;
            session.Changed += () =>
            {
                if (ReferenceEquals(_online, session))
                    _onlineLobbyDirty = true;
            };
            session.Error += msg =>
            {
                if (!ReferenceEquals(_online, session)) return;
                _onlineError = msg;
                _onlineLobbyDirty = true;
            };
            session.HostLeft += () =>
            {
                if (!ReferenceEquals(_online, session)) return;
                _onlineError = session.IsHost ? "The game was closed." :
                    string.IsNullOrEmpty(session.StatusMessage) ? "The host left. The match is over." : session.StatusMessage;
                if (session.Transport != NetTransportKind.UnityRelay || session.IsHost)
                    _onlineError = "The host left. The match is over.";
                _onlineLobbyDirty = true;
            };
            _onlineScreen = OnlineScreen.Lobby;
            _onlineError = "";
            _onlineStatus = status;
            RebuildPreGame();
        }

        private CancellationTokenSource BeginOnlinePending(string text, OnlineScreen returnTo)
        {
            var cts = new CancellationTokenSource();
            _onlinePending = cts;
            _onlineConnectingText = text;
            _onlineConnectingReturn = returnTo;
            _onlineScreen = OnlineScreen.Connecting;
            _onlineError = "";
            RebuildPreGame();
            return cts;
        }

        private void EndOnlinePending(CancellationTokenSource cts)
        {
            if (_onlinePending == cts)
            {
                _onlinePending = null;
                cts.Dispose();
            }
        }

        private void CancelOnlinePending()
        {
            var cts = _onlinePending;
            if (cts == null)
                return;
            _onlinePending = null;
            cts.Cancel();
            cts.Dispose();
        }

        private void BuildOnlineConnecting(RectTransform root)
        {
            var card = CreateParchment(root, "OnlineConnecting", new Vector2(0f, 8f), new Vector2(900f, 420f));
            var title = RunHudUiFactory.CreateText(card, "Title", _onlineConnectingText, 36,
                TextAnchor.MiddleCenter, ColonistUiKit.Ink, FontStyle.Bold);
            SetRect(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -150f), new Vector2(820f, 70f));
            AddMenuButton(card, "OnlineCancel", "Cancel", new Vector2(0f, -290f), new Vector2(240f, 60f), false, 22, () =>
            {
                CancelOnlinePending();
                _onlineScreen = _onlineConnectingReturn;
                _onlineError = "";
                RebuildPreGame();
            });
        }

        private void CloseOnlineMenu()
        {
            if (_hotSeat != null)
                return;
            CancelOnlinePending();
            var old = _online;
            _online = null;
            old?.Dispose();
            _onlineScreen = OnlineScreen.None;
            _mainMenuOpen = true;
            RebuildPreGame();
        }

        private void TickOnlineLobby()
        {
            if (_online == null || _hotSeat != null)
                return;
            _online.Tick(Time.deltaTime);
            if (_online.MatchStarted)
            {
                StartOnline(_online);
                return;
            }

            if (_online.Phase == NetSessionPhase.Disconnected)
            {
                _onlineError = string.IsNullOrEmpty(_online.StatusMessage)
                    ? "Lost the connection to the host."
                    : _online.StatusMessage;
            }

            if (_onlineLobbyDirty)
            {
                _onlineLobbyDirty = false;
                if (_onlineScreen == OnlineScreen.Lobby)
                    RebuildPreGame();
            }
        }

        public void StartOnline(INetSession session)
        {
            if (session == null)
                throw new ArgumentNullException(nameof(session));
            if (!session.MatchStarted || session.LatestView == null && session.HostMatch == null)
                return;
            EnsureCanvasBuilt();
            _onlineScreen = OnlineScreen.None;
            _hotSeatLobbyOpen = false;
            _mainMenuOpen = false;
            _hotSeat = HotSeatSession.ForOnline(session);
            _hotSeat.Changed += () => _hotSeatDirty = true;
            var config = session.HostMatch?.State.Config ?? session.LatestView.Config;
            _hotSeatDisplay = new GameController(config.Seed, config.MapSize);
            _hotSeatDisplay.State.ResetForNewMap(_hotSeat.State.Board, config.MapSize);
            _hotSeatDisplay.State.Phase = GamePhase.DayPlayerActions;
            _hotSeatDisplay.State.FishermenOfCatanEnabled = config.Fishermen;
            var boardView = UnityEngine.Object.FindFirstObjectByType<BoardView>();
            ColonistPlayAreaLayout.Override = HotSeatPlayArea;
            ColonistBoardVisualScale.RobberScaleCap = HotSeatRobberScaleCap;
            ColonistBoardVisualScale.RobberOffsetScale = HotSeatRobberOffsetScale;
            PlayerPieceVisuals.BuildingScaleMultiplier = HotSeatBuildingScale;
            PlayerPieceVisuals.RoadScaleMultiplier = HotSeatRoadScale;
            BoardView.MatchMotion = true;
            BoardView.MatchLakeNumbers = config.Fishermen;
            if (boardView != null)
                boardView.Rebuild(_hotSeatDisplay);
            if (_boardInput != null)
                _boardInput.enabled = false;
            _hsVictimCommand = null;
            _hsPickSeat = -1;
            _hsTradeOpen = false;
            _hsFishPick = false;
            ResetShenanigansUi();
            _hsPicker = null;
            _hsCounterSeat = -1;
            _hsDiscardSeat = -1;
            _hsGive = _hsGet = _hsDiscard = ResourceBundle.Zero;
            _hsGiveAny = _hsGetAny = 0;
            CloseWildPicker();
            _hsBoardInput = GetComponent<HotSeatBoardInput>();
            if (_hsBoardInput == null)
                _hsBoardInput = gameObject.AddComponent<HotSeatBoardInput>();
            _hsBoardInput.Bind(_hotSeat, boardView);
            _hsBoardInput.Intercept = InterceptHotSeatBoardCommand;
            _hsBoardInput.Blocked = HotSeatBoardBlocked;
            if (_preGameRoot != null)
                _preGameRoot.gameObject.SetActive(false);
            PaintedPreGameMenusVisible = true;
            PlaceholderHudLayout.SetActivePanelWidth(380f);
            _canvas.gameObject.SetActive(true);
            ResetMatchFx();
            ResetV146Ui();
            _hotSeat.Tick(0f);
            RebuildHotSeat();
        }

        private void EnsureOnlineClientId()
        {
            if (!string.IsNullOrEmpty(_onlineClientId))
                return;
            _onlineClientId = PlayerPrefs.GetString("CatanOnlineClientId", "");
            if (string.IsNullOrEmpty(_onlineClientId))
            {
                _onlineClientId = Guid.NewGuid().ToString("N");
                PlayerPrefs.SetString("CatanOnlineClientId", _onlineClientId);
                PlayerPrefs.Save();
            }
        }

        private void TryCopyJoinCode()
        {
            if (_online == null || string.IsNullOrEmpty(_online.JoinCode))
                return;
            GUIUtility.systemCopyBuffer = _online.JoinCode;
            _onlineStatus = "Copied " + _online.JoinCode + " to the clipboard.";
            RebuildPreGame();
        }

        // ---------- screens ----------

        private void BuildOnlineFront(RectTransform root)
        {
            switch (_onlineScreen)
            {
                case OnlineScreen.Join:
                    BuildOnlineJoin(root);
                    break;
                case OnlineScreen.Lobby:
                    BuildOnlineLobby(root);
                    break;
                case OnlineScreen.Connecting:
                    BuildOnlineConnecting(root);
                    break;
                default:
                    BuildOnlineHub(root);
                    break;
            }
        }

        private void BuildOnlineHub(RectTransform root)
        {
            var card = CreateParchment(root, "OnlineHub", new Vector2(0f, 8f), new Vector2(1100f, 780f));
            var kicker = RunHudUiFactory.CreateText(card, "Kicker", "PLAY ONLINE  ·  WITH FRIENDS", 16,
                TextAnchor.MiddleCenter, ColonistUiKit.InkGold, FontStyle.Bold);
            SetRect(kicker.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -48f), new Vector2(900f, 24f));
            var title = RunHudUiFactory.CreateText(card, "Title", "Sit at the same table, from home", 40,
                TextAnchor.MiddleCenter, ColonistUiKit.Ink, FontStyle.Bold);
            SetRect(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -100f), new Vector2(980f, 56f));
            var body = RunHudUiFactory.CreateText(card, "Body",
                "Create a game and share the 6-character code. Friends join from their own homes — no accounts, no router setup.",
                20, TextAnchor.MiddleCenter, ColonistUiKit.InkMuted, FontStyle.Italic);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(body.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -170f), new Vector2(900f, 60f));

            OnlineNameField(card, new Vector2(0f, -270f));

            AddMenuButton(card, OnlineCreateName, "Create a game", new Vector2(0f, -380f), new Vector2(480f, 90f),
                true, 32, OpenOnlineCreate);
            AddMenuButton(card, OnlineJoinName, "Join with a code", new Vector2(0f, -490f), new Vector2(480f, 78f),
                false, 28, OpenOnlineJoin);

            AddMenuButton(card, "OnlineCreateLan", "Create a local game (same Wi-Fi)", new Vector2(0f, -585f),
                new Vector2(400f, 50f), false, 18, OpenOnlineCreateLan);

            if (!string.IsNullOrEmpty(_onlineError))
                OnlineErrorLabel(card, new Vector2(0f, -660f));

            AddMenuButton(card, "OnlineBack", "Back", new Vector2(0f, -720f), new Vector2(200f, 50f), false, 18,
                CloseOnlineMenu);
        }

        private void BuildOnlineJoin(RectTransform root)
        {
            var card = CreateParchment(root, "OnlineJoin", new Vector2(0f, 8f), new Vector2(1000f, 700f));
            var kicker = RunHudUiFactory.CreateText(card, "Kicker", "JOIN A GAME", 16, TextAnchor.MiddleCenter,
                ColonistUiKit.InkGold, FontStyle.Bold);
            SetRect(kicker.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -48f), new Vector2(800f, 24f));
            var title = RunHudUiFactory.CreateText(card, "Title", "Type the host's code", 42, TextAnchor.MiddleCenter,
                ColonistUiKit.Ink, FontStyle.Bold);
            SetRect(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -110f), new Vector2(900f, 56f));

            OnlineNameField(card, new Vector2(0f, -220f));
            OnlineCodeField(card, new Vector2(0f, -330f));

            AddMenuButton(card, OnlineJoinConfirmName, "Join", new Vector2(0f, -450f), new Vector2(360f, 80f), true, 30,
                ConfirmOnlineJoin);
            if (!string.IsNullOrEmpty(_onlineError))
                OnlineErrorLabel(card, new Vector2(0f, -545f));
            AddMenuButton(card, "OnlineJoinBack", "Back", new Vector2(0f, -620f), new Vector2(200f, 50f), false, 18,
                OpenOnlineHub);
        }

        private void BuildOnlineLobby(RectTransform root)
        {
            var card = CreateParchment(root, "OnlineLobby", new Vector2(0f, 0f), new Vector2(1500f, 960f));
            bool host = _online != null && _online.IsHost;
            string code = _online?.JoinCode ?? "------";
            var kicker = RunHudUiFactory.CreateText(card, "Kicker",
                (host ? "YOUR GAME  ·  SHARE THIS CODE" : "YOU HAVE JOINED  ·  WAITING TO START"),
                16, TextAnchor.MiddleCenter, ColonistUiKit.InkGold, FontStyle.Bold);
            SetRect(kicker.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -36f), new Vector2(1200f, 22f));
            if (_online != null)
            {
                bool internet = _online.Transport == NetTransportKind.UnityRelay;
                var transportLabel = RunHudUiFactory.CreateText(card, "OnlineTransport",
                    internet ? "Internet" : "Local Wi-Fi", 20, TextAnchor.MiddleCenter,
                    internet ? new Color(0.12f, 0.42f, 0.25f, 1f) : ColonistUiKit.InkMuted, FontStyle.Bold);
                SetRect(transportLabel.rectTransform, new Vector2(0.5f, 1f), new Vector2(-570f, -120f),
                    new Vector2(220f, 40f));
            }

            var codeText = RunHudUiFactory.CreateText(card, "JoinCode", SpaceCode(code), 72, TextAnchor.MiddleCenter,
                ColonistUiKit.Ink, FontStyle.Bold);
            SetRect(codeText.rectTransform, new Vector2(0.5f, 1f), new Vector2(-160f, -120f), new Vector2(700f, 90f));
            AddMenuButton(card, OnlineCopyCodeName, "Copy code", new Vector2(420f, -120f), new Vector2(240f, 70f),
                true, 22, TryCopyJoinCode);

            string statusText = string.IsNullOrEmpty(_onlineStatus) ? (_online?.StatusMessage ?? "") : _onlineStatus;
            if (_online is RelayConnection relaySession && relaySession.IsReconnecting)
                statusText = relaySession.StatusMessage;
            var status = RunHudUiFactory.CreateText(card, "Status", statusText,
                18, TextAnchor.MiddleCenter, ColonistUiKit.InkMuted, FontStyle.Italic);
            status.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(status.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -190f), new Vector2(1200f, 44f));

            var seats = _online?.LobbySeats;
            int count = seats?.Count ?? 0;
            float seatPitch = count > 5 ? 52f : 70f;
            for (int i = 0; i < count; i++)
            {
                float y = -250f - i * seatPitch;
                var seat = seats[i];
                string kind = seat.Kind == SeatKind.Ai ? "AI"
                    : seat.Kind == SeatKind.Human ? (seat.Connected ? "Human" : "Away") : "Open";
                string ready = seat.Kind == SeatKind.Human && seat.Ready ? "  ·  Ready" :
                    seat.Kind == SeatKind.Human ? "  ·  Not ready" : "";
                string label = $"Seat {i + 1}   {kind}   {(string.IsNullOrEmpty(seat.Name) ? "—" : seat.Name)}{ready}";
                var row = RunHudUiFactory.CreateText(card, "LobbySeat_" + i, label, 22, TextAnchor.MiddleLeft,
                    ColonistUiKit.Ink, FontStyle.Bold);
                SetRect(row.rectTransform, new Vector2(0.5f, 1f), new Vector2(-200f, y), new Vector2(700f, 50f));
                if (host && i > 0)
                {
                    int captured = i;
                    string action = seat.Kind == null ? "Fill with AI"
                        : seat.Kind == SeatKind.Ai ? "Open seat" : "Kick";
                    AddMenuButton(card, "LobbySeatAct_" + i, action, new Vector2(500f, y), new Vector2(220f, 48f),
                        false, 16, () => CycleOnlineSeat(captured));
                }
            }

            if (host)
            {
                AddMenuButton(card, "OnlineSeatsMinus", "− seat", new Vector2(-400f, -620f), new Vector2(160f, 48f),
                    false, 18, () => ResizeOnlineLobby(-1));
                AddMenuButton(card, "OnlineSeatsPlus", "+ seat", new Vector2(-220f, -620f), new Vector2(160f, 48f),
                    false, 18, () => ResizeOnlineLobby(1));
                AddMenuButton(card, OnlineFillAiName, "Fill empty seats with AI", new Vector2(80f, -620f),
                    new Vector2(340f, 48f), false, 18, () => _online.FillEmptySeatsWithAi());
            }

            BuildOnlineLobbyRules(card, host);

            if (!string.IsNullOrEmpty(_onlineError))
                OnlineErrorLabel(card, new Vector2(0f, -830f));

            AddMenuButton(card, "OnlineLobbyBack", "Leave", new Vector2(-400f, -860f), new Vector2(200f, 58f), false, 20,
                CloseOnlineMenu);
            if (_online != null && !_online.IsHost)
            {
                bool ready = _online.LocalSeat >= 0 && _online.LobbySeats[_online.LocalSeat].Ready;
                AddMenuButton(card, OnlineReadyName, ready ? "You're ready" : "Ready", new Vector2(200f, -860f),
                    new Vector2(280f, 64f), !ready, 24, () => _online.SetReady(!ready));
            }
            else
            {
                AddMenuButton(card, OnlineStartName, "Start game", new Vector2(200f, -860f), new Vector2(280f, 64f),
                    true, 24, () =>
                    {
                        _online.StartMatch();
                        if (_online.MatchStarted)
                            StartOnline(_online);
                        else
                        {
                            _onlineError = _online.StatusMessage;
                            RebuildPreGame();
                        }
                    });
            }
        }

        private void CycleOnlineSeat(int seat)
        {
            if (_online == null || !_online.IsHost)
                return;
            var cur = _online.LobbySeats[seat];
            if (cur.Kind == null)
                _online.SetSeatKind(seat, SeatKind.Ai, "AI " + (seat + 1));
            else
                _online.SetSeatKind(seat, null);
        }

        private void ResizeOnlineLobby(int delta)
        {
            if (_online == null || !_online.IsHost)
                return;
            int n = Mathf.Clamp(_online.LobbySeats.Count + delta, MatchConfig.MinSeats, MatchConfig.MaxSeats);
            _online.ResizeLobby(n);
        }

        private static readonly MapSize[] OnlineMaps =
        {
            MapSize.Small, MapSize.Medium, MapSize.Large, MapSize.Extended, MapSize.Huge, MapSize.Islands
        };

        private static string OnlineMapLabel(MapSize size) => size switch
        {
            MapSize.Small => "Small",
            MapSize.Medium => "Medium",
            MapSize.Large => "Base",
            MapSize.Extended => "Extended",
            MapSize.Huge => "Huge",
            MapSize.Islands => "Islands",
            _ => size.ToString()
        };

        private static string OnlineTimerLabel(MatchConfig c)
        {
            if (c == null || !c.TurnTimer)
                return "Off";
            int s = Mathf.RoundToInt(c.TurnSeconds);
            return s % 60 == 0 ? $"{s / 60}:00" : $"{s / 60}:{s % 60:00}";
        }

        private void BuildOnlineLobbyRules(RectTransform card, bool host)
        {
            var draft = _online?.DraftConfig;
            if (draft == null)
                return;
            string summary = $"Map: {OnlineMapLabel(draft.MapSize)}  ·  {draft.VictoryPoints} VP  ·  "
                + (draft.Fishermen ? "Fishermen" : "No fishermen") + "  ·  "
                + (draft.FriendlyRobber ? "Friendly robber" : "Robber anywhere") + "  ·  "
                + (draft.PartyRules ? "Civs & quests" : "Classic rules") + "  ·  "
                + (draft.PartyRules && draft.EventCards ? "Events" : "No events") + "  ·  "
                + (draft.PartyRules && draft.Shenanigans ? "Sabotage" : "No sabotage") + "  ·  "
                + (draft.TurnTimer ? "Timer " + OnlineTimerLabel(draft) : "No timer");
            var label = RunHudUiFactory.CreateText(card, "OnlineRules", host ? "RULES  (only you can change these)" : summary,
                16, TextAnchor.MiddleCenter, ColonistUiKit.InkGold, FontStyle.Bold);
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(label.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -668f), new Vector2(1400f, 40f));
            if (!host)
            {
                AddMenuButton(card, "OnlineBans", "Bans: " + (draft.Bans ?? new MatchBans()).Summary(),
                    new Vector2(0f, -730f), new Vector2(360f, 46f), false, 15, () =>
                    {
                        _banScreenOpen = true;
                        _banCategory = null;
                        RebuildPreGame();
                    });
                if (_banScreenOpen)
                    BuildBanScreen(card, draft.Bans ?? new MatchBans(), false, () =>
                    {
                        _banScreenOpen = false;
                        RebuildPreGame();
                    });
                return;
            }

            AddMenuButton(card, "OnlineMap", "Map: " + OnlineMapLabel(draft.MapSize),
                new Vector2(-560f, -730f), new Vector2(200f, 46f), false, 15, CycleOnlineMap);
            AddMenuButton(card, "OnlineFishermen", draft.Fishermen ? "Fishermen: On" : "Fishermen: Off",
                new Vector2(-340f, -730f), new Vector2(200f, 46f), draft.Fishermen, 15, () =>
                    _online.SetRules(c => c.Fishermen = !c.Fishermen));
            AddMenuButton(card, "OnlineFriendly", draft.FriendlyRobber ? "Friendly robber: On" : "Friendly robber: Off",
                new Vector2(-110f, -730f), new Vector2(230f, 46f), draft.FriendlyRobber, 15, () =>
                    _online.SetRules(c => c.FriendlyRobber = !c.FriendlyRobber));
            AddMenuButton(card, "OnlineVp", "VP: " + draft.VictoryPoints,
                new Vector2(130f, -730f), new Vector2(140f, 46f), false, 15, CycleOnlineVp);
            AddMenuButton(card, "OnlineParty", draft.PartyRules ? "Civs: On" : "Civs: Off",
                new Vector2(300f, -730f), new Vector2(150f, 46f), draft.PartyRules, 15, () =>
                    _online.SetRules(c => c.PartyRules = !c.PartyRules));
            AddMenuButton(card, "OnlineTimer", "Timer: " + OnlineTimerLabel(draft),
                new Vector2(500f, -730f), new Vector2(180f, 46f), draft.TurnTimer, 15, CycleOnlineTimer);
            AddMenuButton(card, "OnlineEvents", draft.PartyRules && draft.EventCards ? "Events: On" : "Events: Off",
                new Vector2(-200f, -786f), new Vector2(200f, 46f), draft.PartyRules && draft.EventCards, 15, () =>
                    _online.SetRules(c => c.EventCards = !c.EventCards));
            AddMenuButton(card, "OnlineSabotage", draft.PartyRules && draft.Shenanigans ? "Sabotage: On" : "Sabotage: Off",
                new Vector2(40f, -786f), new Vector2(220f, 46f), draft.PartyRules && draft.Shenanigans, 15, () =>
                    _online.SetRules(c => c.Shenanigans = !c.Shenanigans));
            AddMenuButton(card, "OnlineGold", draft.GoldenDesert ? "Golden Desert: On" : "Golden Desert: Off",
                new Vector2(280f, -786f), new Vector2(230f, 46f), draft.GoldenDesert, 15, () =>
                    _online.SetRules(c => c.GoldenDesert = !c.GoldenDesert));
            AddMenuButton(card, "OnlineBans", "Ban", new Vector2(520f, -786f), new Vector2(140f, 46f), false, 15, () =>
            {
                _banScreenOpen = true;
                _banCategory = null;
                RebuildPreGame();
            });
            if (_banScreenOpen)
                BuildBanScreen(card, draft.Bans ?? new MatchBans(), true, () =>
                {
                    _banScreenOpen = false;
                    RebuildPreGame();
                });
        }

        private void CycleOnlineMap()
        {
            if (_online == null || !_online.IsHost)
                return;
            var cur = _online.DraftConfig.MapSize;
            int i = System.Array.IndexOf(OnlineMaps, cur);
            var next = OnlineMaps[(i + 1) % OnlineMaps.Length];
            _online.SetRules(c => c.MapSize = next);
        }

        private void CycleOnlineVp()
        {
            if (_online == null || !_online.IsHost)
                return;
            int vp = _online.DraftConfig.VictoryPoints;
            int next = vp >= RunHudController.MaxSetupVictoryPoints ? RunHudController.MinSetupVictoryPoints : vp + 1;
            _online.SetRules(c => c.VictoryPoints = next);
        }

        private void CycleOnlineTimer()
        {
            if (_online == null || !_online.IsHost)
                return;
            int[] steps = RunHudController.TurnLengthSteps;
            var cur = _online.DraftConfig;
            if (!cur.TurnTimer)
            {
                _online.SetRules(c => { c.TurnTimer = true; c.TurnSeconds = 90f; });
                return;
            }

            int seconds = Mathf.RoundToInt(cur.TurnSeconds);
            int i = System.Array.IndexOf(steps, seconds);
            if (i < 0)
                i = System.Array.IndexOf(steps, 90);
            if (i >= steps.Length - 1)
                _online.SetRules(c => c.TurnTimer = false);
            else
                _online.SetRules(c => c.TurnSeconds = steps[i + 1]);
        }

        private void OnlineNameField(RectTransform card, Vector2 pos)
        {
            var label = RunHudUiFactory.CreateText(card, "NameLabel", "Your name", 18, TextAnchor.MiddleCenter,
                ColonistUiKit.InkGold, FontStyle.Bold);
            SetRect(label.rectTransform, new Vector2(0.5f, 1f), pos + new Vector2(0f, 36f), new Vector2(400f, 24f));
            var field = OnlineInput(card, "OnlineName", _onlineName, 22, pos, new Vector2(520f, 56f));
            field.onValueChanged.AddListener(v => _onlineName = v ?? "");
        }

        private void OnlineCodeField(RectTransform card, Vector2 pos)
        {
            var label = RunHudUiFactory.CreateText(card, "CodeLabel", "Join code", 18, TextAnchor.MiddleCenter,
                ColonistUiKit.InkGold, FontStyle.Bold);
            SetRect(label.rectTransform, new Vector2(0.5f, 1f), pos + new Vector2(0f, 36f), new Vector2(400f, 24f));
            var field = OnlineInput(card, "OnlineCode", _onlineJoinTyped, 36, pos, new Vector2(420f, 70f));
            field.characterLimit = 16;
            field.contentType = InputField.ContentType.Standard;
            field.onValueChanged.AddListener(v => _onlineJoinTyped = (v ?? "").ToUpperInvariant());
        }

        private InputField OnlineInput(RectTransform parent, string name, string value, int font, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = new Color(1f, 0.97f, 0.88f, 0.95f);
            var rect = (RectTransform)go.transform;
            SetRect(rect, new Vector2(0.5f, 1f), pos, size);
            var textGo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            textGo.transform.SetParent(go.transform, false);
            var text = textGo.GetComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = font;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = ColonistUiKit.Ink;
            text.supportRichText = false;
            SetRect((RectTransform)textGo.transform, new Vector2(0.5f, 0.5f), Vector2.zero, size - new Vector2(16f, 8f));
            var field = go.GetComponent<InputField>();
            field.textComponent = text;
            field.text = value ?? "";
            return field;
        }

        private void OnlineErrorLabel(RectTransform card, Vector2 pos)
        {
            var err = RunHudUiFactory.CreateText(card, "OnlineError", _onlineError, 18, TextAnchor.MiddleCenter,
                new Color(0.62f, 0.16f, 0.1f, 1f), FontStyle.Italic);
            err.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(err.rectTransform, new Vector2(0.5f, 1f), pos, new Vector2(1000f, 56f));
        }

        private void BuildOnlineWaitingBanner()
        {
            var s = _hotSeat;
            if (s == null || !s.IsOnline || s.IsOver || s.LocalSeat < 0)
                return;
            int acting = s.State.ActingSeat;
            if (acting == s.LocalSeat)
                return;
            // You can still act in these shared moments, so don't cover the table with a wait message.
            if (s.State.ActiveTrade != null && s.State.ActiveTrade.From != s.LocalSeat)
                return;
            if (s.State.Phase == MatchPhase.Discard && s.State.PendingDiscards.ContainsKey(s.LocalSeat))
                return;
            string who = s.State.Seats[acting].Name;
            string what = s.State.Phase switch
            {
                MatchPhase.CivPick => "is picking a leader",
                MatchPhase.QuestPick => "is picking a quest",
                MatchPhase.TraitPick => "is picking a trait",
                MatchPhase.Vote => "is voting",
                MatchPhase.Auction => "is bidding",
                MatchPhase.BlackMarket => "is at the Black Market",
                MatchPhase.Discard => "is discarding",
                _ => "is playing"
            };
            var banner = RunHudUiFactory.CreateText(_hotSeatRoot, "OnlineWaiting",
                $"Waiting for {who} — {what}. Your quest stays in view.",
                20, TextAnchor.MiddleCenter, ColonistUiKit.Cream, FontStyle.Italic);
            SetRect(banner.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -118f), new Vector2(900f, 28f));
        }

        /// <summary>v149: headless / two-process demos. -catan-online-host=Name or -catan-online-join=CODE,Name</summary>
        public void ApplyOnlineCommandLine()
        {
            string host = GetArg("catan-online-host") ?? Environment.GetEnvironmentVariable("CATAN_ONLINE_HOST");
            string join = GetArg("catan-online-join") ?? Environment.GetEnvironmentVariable("CATAN_ONLINE_JOIN");
            if (string.IsNullOrEmpty(host) && string.IsNullOrEmpty(join))
                return;
            if (!string.IsNullOrEmpty(host))
            {
                _onlineName = host;
                OpenOnlineCreateFromCommandLine();
                return;
            }

            var parts = join.Split(',');
            _onlineJoinTyped = parts[0];
            if (parts.Length > 1)
                _onlineName = parts[1];
            OpenOnlineJoin();
            ConfirmOnlineJoin();
        }

        private static string GetArg(string name)
        {
            string flag = "-" + name;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == flag && i + 1 < args.Length)
                    return args[i + 1];
                if (args[i].StartsWith(flag + "=", StringComparison.Ordinal))
                    return args[i].Substring(flag.Length + 1);
            }

            return null;
        }

        private static string SpaceCode(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length != 6)
                return code;
            return code.Substring(0, 3) + "  " + code.Substring(3);
        }
    }
}
