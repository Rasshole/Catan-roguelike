using System.Linq;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Hex;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Match;
using UnityEngine;
using UnityEngine.UI;

namespace CatanRoguelike.Game
{
    /// <summary>
    /// v136 pass-and-play party rules on the table HUD: the secret civilization pick (3 leaders) before
    /// placement, the secret quest + trait pick after snake placement (last placer first), the round's event
    /// card (v138: civ info moved to the strip popup), the robber victim picker and the game-over quest reveal.
    /// </summary>
    public sealed partial class RunHudController
    {
        /// <summary>
        /// v136 table framing (reference pixels): left of the hand/dev-card column, right of the seat strip, under
        /// the banner and above the action bar. The turn timer moved bottom-right so the board no longer reaches it.
        /// </summary>
        public static readonly ColonistPlayAreaLayout.Insets HotSeatPlayArea = new()
        {
            Left = 640f, Right = 392f, Top = 86f, Bottom = 108f
        };

        /// <summary>The robber pawn keeps base-board size on the 19/30-hex tables (it covered number tokens).</summary>
        public const float HotSeatRobberScaleCap = 1.35f;

        /// <summary>v140: settlements and cities on the pass-and-play table (they nearly vanished on 30 hexes).</summary>
        public const float HotSeatBuildingScale = 1.7f;
        /// <summary>v140: roads on the pass-and-play table.</summary>
        public const float HotSeatRoadScale = 1.3f;

        /// <summary>Moves the pawn off the token far enough for the larger cap to stay clear of it.</summary>
        public const float HotSeatRobberOffsetScale = 1.2f;

        private bool _lobbyPartyRules = true;
        private int _hsPickSeat = -1;
        private MatchQuestId _hsQuestChoice;
        private MatchTraitId _hsTraitChoice;
        private MatchCommand _hsVictimCommand;

        /// <summary>Lobby toggle: civilizations, secret quests and the event deck (on by default).</summary>
        public bool LobbyPartyRules
        {
            get => _lobbyPartyRules;
            set
            {
                _lobbyPartyRules = value;
                if (_hotSeatLobbyOpen)
                    RebuildPreGame();
            }
        }

        public bool HotSeatVictimPickerOpenForTests => _hsVictimCommand != null;

        public void SetHotSeatQuestChoiceForTests(MatchQuestId quest, MatchTraitId trait)
        {
            _hsPickSeat = _hotSeat?.State.ActingSeat ?? -1;
            _hsQuestChoice = quest;
            _hsTraitChoice = trait;
            HsMark();
        }

        /// <summary>Same path as a board click on a hex while the robber moves (opens the picker for 2+ victims).</summary>
        public void ClickHotSeatRobberHexForTests(HexCoord hex)
        {
            if (_hotSeat == null)
                return;
            int seat = _hotSeat.State.ActingSeat;
            var victims = _hotSeat.Match.RobberVictims(seat, hex).ToList();
            int victim = victims.Count == 0 ? -1 : victims.Count == 1 ? victims[0] : MatchBoardPick.VictimPending;
            var command = MatchCommand.Robber(seat, hex, victim);
            if (!InterceptHotSeatBoardCommand(command))
                _hotSeat.Apply(command);
            HsMark();
        }

        /// <summary>Board clicks: a robber move that touches 2+ opponents waits for the victim picker.</summary>
        private bool InterceptHotSeatBoardCommand(MatchCommand command)
        {
            if (command.Type != MatchCommandType.MoveRobber && command.Type != MatchCommandType.MovePirate
                || command.Victim != MatchBoardPick.VictimPending)
                return false;
            _hsVictimCommand = command;
            HsMark();
            return true;
        }

        private bool HotSeatBoardBlocked() =>
            _hotSeat != null && (_hsVictimCommand != null || _hotSeat.State.IsPicking || _hotSeat.State.IsBallot
                                  || _hotSeat.State.Phase == MatchPhase.BlackMarket || _hsRevealShowing);

        // ---------- civilization pick ----------

        private void BuildPartyPickers()
        {
            var s = _hotSeat;
            var state = s.State;
            if (_hsVictimCommand != null && state.Phase != MatchPhase.MoveRobber)
                _hsVictimCommand = null;
            if (!state.IsPicking || state.HarbourPickSeat >= 0) // v144: a Harbour Pilot pick goes first
            {
                _hsPickSeat = -1;
                SetMatchFxDiceHidden(false);
                return;
            }

            int seat = state.ActingSeat;
            if (!s.IsHandVisible(seat))
            {
                SetMatchFxDiceHidden(false);
                return;
            }
            if (_hsPickSeat != seat)
            {
                _hsPickSeat = seat;
                _hsQuestChoice = MatchQuestId.None;
                _hsTraitChoice = MatchTraitId.None;
                _hsPickHidden = false;
            }

            if (_hsPickHidden)
            {
                SetMatchFxDiceHidden(false);
                BuildHotSeatPickPeekBar(state); // v143: the board is on view; one button brings the cards back
                return;
            }

            SetMatchFxDiceHidden(true);
            if (state.Phase == MatchPhase.CivPick)
                BuildCivPick(state.Seats[seat]);
            else if (state.Phase == MatchPhase.TraitPick)
                BuildTraitPick(state.Seats[seat]);
            else
                BuildQuestPick(state.Seats[seat]);
            AddHotSeatPickHideButton();
        }

        private RectTransform PartyModal(string name, Vector2 size)
        {
            var dim = CreateImage(_hotSeatRoot, name + "Dim", null);
            dim.preserveAspect = false;
            dim.color = new Color(0.04f, 0.03f, 0.02f, 0.55f);
            dim.raycastTarget = true;
            Stretch(dim.rectTransform);
            if (!_windowPopSeen.Contains(name + "Dim"))
                StartCoroutine(SimpleTweens.FadeGraphic(dim, 0f, 0.55f, 0.22f));
            _windowPopNow.Add(name + "Dim");
            return HsModal(name, size, new Vector2(-190f, 6f));
        }

        private void BuildCivPick(MatchSeatState seat)
        {
            var card = PartyModal("CivPick", new Vector2(1280f, 800f));
            HsText(card, "Kicker", $"SECRET PICK  ·  ONLY {seat.Name.ToUpperInvariant()} LOOKS", 16, new Vector2(0.5f, 1f),
                new Vector2(0f, -60f), new Vector2(900f, 22f), ColonistUiKit.InkGold, FontStyle.Bold);
            HsText(card, "Title", $"{seat.Name}: choose your civilization", 32, new Vector2(0.5f, 1f),
                new Vector2(0f, -98f), new Vector2(1000f, 42f), ColonistUiKit.Ink, FontStyle.Bold);
            HsText(card, "Sub", "3 minutes to choose · picked before placement · revealed once everyone has chosen", 17, new Vector2(0.5f, 1f),
                new Vector2(0f, -132f), new Vector2(1000f, 24f), ColonistUiKit.InkMuted, FontStyle.Italic);
            if (_hotSeat.State.OrderRolls.Count > 0)
                HsText(card, "OpeningRolls", _hotSeat.Match.OpeningRollText(), 16, new Vector2(0.5f, 1f),
                    new Vector2(0f, -158f), new Vector2(1100f, 40f), ColonistUiKit.InkGold, FontStyle.Bold);

            var offer = seat.CivOffer
                .Where(c => CivilizationLibrary.IsAvailable(c, _hotSeat.State.Config.Fishermen)).ToList();
            for (int i = 0; i < offer.Count; i++)
            {
                var civ = offer[i];
                if (!CivilizationLibrary.TryGet(civ, out var def))
                    continue;
                float x = (i - (offer.Count - 1) / 2f) * 392f;
                var panel = CreateImage(card, "Civ_" + i, null);
                panel.preserveAspect = false;
                ColonistUiKit.Apply(panel, UiKitPiece.FrameMedium);
                SetRect(panel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(x, -40f), new Vector2(372f, 560f));
                var rt = panel.rectTransform;
                var ink = ColonistUiKit.TextOn(UiKitPiece.FrameMedium);

                // v152: framed portrait, crest and one clearly separated ability panel.
                var halo = CreateDisc(rt, "PortraitRing", new Color(0.62f, 0.45f, 0.20f, 0.85f), 184f);
                halo.raycastTarget = false;
                SetRect(halo.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -108f), new Vector2(184f, 184f));
                var portrait = CreateImage(rt, "Portrait", ColonistRoguelikeArt.GetCivilizationPortrait(civ));
                SetRect(portrait.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -108f), new Vector2(176f, 176f));
                var emblem = ColonistRoguelikeArt.GetCivilizationEmblem(civ);
                if (emblem != null)
                {
                    var crest = CreateImage(rt, "Crest", emblem);
                    crest.raycastTarget = false;
                    SetRect(crest.rectTransform, new Vector2(0.5f, 1f), new Vector2(78f, -164f), new Vector2(60f, 60f));
                }
                HsText(rt, "Name", def.Name, 27, new Vector2(0.5f, 1f), new Vector2(0f, -222f), new Vector2(340f, 34f),
                    ink, FontStyle.Bold);
                HsText(rt, "Leader", $"led by {def.LeaderName}", 17, new Vector2(0.5f, 1f), new Vector2(0f, -251f),
                    new Vector2(340f, 24f), ColonistUiKit.InkMuted, FontStyle.Italic);

                LeaderAbilityPanel(rt, new Vector2(0f, -357f), new Vector2(320f, 170f),
                    LeaderAbilities.Kind(civ));
                var passive = HsText(rt, "Passive", MatchCivRules.Passive(civ), 21, new Vector2(0.5f, 1f),
                    new Vector2(0f, -370f), new Vector2(290f, 120f), ColonistUiKit.InkGood, FontStyle.Bold);
                passive.horizontalOverflow = HorizontalWrapMode.Wrap;
                passive.resizeTextForBestFit = true;
                passive.resizeTextMinSize = 16;
                passive.resizeTextMaxSize = 21;
                string drawback = MatchCivRules.Drawback(civ);
                HsText(rt, "Drawback", string.IsNullOrEmpty(drawback) ? def.Tagline : "▲ " + drawback, 16,
                    new Vector2(0.5f, 1f), new Vector2(0f, -457f), new Vector2(320f, 24f),
                    string.IsNullOrEmpty(drawback) ? ColonistUiKit.InkMuted : new Color(0.62f, 0.16f, 0.1f, 1f),
                    FontStyle.Italic);
                panel.gameObject.AddComponent<ButtonJuice>();
                PopWindow(rt, "CivPickCard_" + i);
                int seatIndex = seat.Index;
                var c = civ;
                HsButton(rt, "PickCiv_" + i, "Lead the " + (def.Name.StartsWith("The ") ? def.Name.Substring(4) : def.Name), new Vector2(0.5f, 0f), new Vector2(0f, 52f),
                    new Vector2(310f, 56f), true, true, () => _hotSeat.Apply(MatchCommand.PickCiv(seatIndex, c)), 19);
            }
        }

        /// <summary>v152: inset parchment panel with a dark wooden header for a leader's single ability.</summary>
        private RectTransform LeaderAbilityPanel(RectTransform parent, Vector2 pos, Vector2 size, string kind)
        {
            var box = CreateImage(parent, "AbilityPanel", null);
            box.preserveAspect = false;
            box.raycastTarget = false;
            if (!ColonistUiKit.Apply(box, UiKitPiece.Chip, 1f, new Color(1f, 0.97f, 0.86f, 1f)))
                box.color = new Color(1f, 0.95f, 0.80f, 0.8f);
            SetRect(box.rectTransform, new Vector2(0.5f, 1f), pos, size);
            var head = CreateImage(box.rectTransform, "AbilityHeader", null);
            head.preserveAspect = false;
            head.raycastTarget = false;
            if (!ColonistUiKit.Apply(head, UiKitPiece.ButtonWood, 0.8f))
                head.color = new Color(0.36f, 0.24f, 0.14f, 1f);
            SetRect(head.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -22f), new Vector2(size.x - 16f, 32f));
            var label = HsText(head.rectTransform, "Label", "LEADER ABILITY  ·  " + kind, 14, new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(size.x - 28f, 28f), ColonistUiKit.Cream, FontStyle.Bold);
            label.raycastTarget = false;
            return box.rectTransform;
        }

        // ---------- seat strip leader ----------

        /// <summary>Civs are public on the strip once every seat has picked (never during the civ pick).</summary>
        private static bool SeatCivRevealed(MatchState state, MatchSeatState seat) =>
            state.Phase != MatchPhase.CivPick && seat.Civilization != CivilizationId.None;

        /// <summary>Test hook: the sprite shown in a seat's strip ring.</summary>
        public Sprite HotSeatStripPortraitForTests(int seat) =>
            _hotSeatRoot == null ? null : _hotSeatRoot.Find($"SeatStrip/Seat_{seat}/Civ")?.GetComponent<Image>()?.sprite;

        public static Sprite NeutralLeaderSpriteForTests => NeutralLeaderSprite();

        private static Sprite _neutralLeader;

        /// <summary>Head-and-shoulders silhouette on parchment grey, for seats whose civ is not revealed yet.</summary>
        private static Sprite NeutralLeaderSprite()
        {
            if (_neutralLeader != null)
                return _neutralLeader;
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "NeutralLeader" };
            var px = new Color32[n * n];
            float c = (n - 1) / 2f, r = n / 2f - 1f;
            var bg = new Color(0.78f, 0.72f, 0.6f, 1f);
            var fig = new Color(0.36f, 0.31f, 0.26f, 1f);
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                float a = Mathf.Clamp01(r - d + 0.5f);
                float head = Mathf.Sqrt((x - c) * (x - c) + (y - 80f) * (y - 80f));
                float sx = (x - c) / 46f, sy = (y - 14f) / 40f;
                bool body = head < 22f || (sx * sx + sy * sy < 1f && y < 56f);
                var col = body ? fig : bg;
                // Soft gold rim so it reads like the painted portraits' frame.
                if (d > r - 5f)
                    col = new Color(0.74f, 0.58f, 0.26f, 1f);
                col.a = a;
                px[y * n + x] = col;
            }

            tex.SetPixels32(px);
            tex.Apply();
            _neutralLeader = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            _neutralLeader.name = "NeutralLeader";
            return _neutralLeader;
        }

        // ---------- secret quest (after setup) + trait (start of round 3) ----------

        private void BuildQuestPick(MatchSeatState seat)
        {
            var card = PartyModal("QuestPick", new Vector2(1280f, 580f));
            HsText(card, "Kicker", "SECRET QUEST  ·  HIDDEN FROM THE TABLE UNTIL THE GAME ENDS", 16, new Vector2(0.5f, 1f),
                new Vector2(0f, -54f), new Vector2(1000f, 22f), ColonistUiKit.InkGold, FontStyle.Bold);
            string civ = CivilizationLibrary.TryGet(seat.Civilization, out var def) ? def.Name : "";
            HsText(card, "Title", $"{seat.Name}: pick a secret quest", 32, new Vector2(0.5f, 1f),
                new Vector2(0f, -92f), new Vector2(1000f, 42f), ColonistUiKit.Ink, FontStyle.Bold);
            HsText(card, "Sub", $"{civ} · offers follow your starting spots · traits are chosen at round 3", 17,
                new Vector2(0.5f, 1f), new Vector2(0f, -126f), new Vector2(1100f, 24f), ColonistUiKit.InkMuted,
                FontStyle.Italic);

            HsText(card, "QuestHead", "QUEST  ·  pick one (each is worth 1 VP, kept secret)", 18, new Vector2(0.5f, 1f),
                new Vector2(0f, -168f), new Vector2(900f, 24f), ColonistUiKit.Ink, FontStyle.Bold);
            var quests = seat.QuestOffer;
            for (int i = 0; i < quests.Count; i++)
            {
                var q = MatchPartyLibrary.Quest(quests[i]);
                if (q == null)
                    continue;
                bool chosen = _hsQuestChoice == q.Id;
                float x = (i - (quests.Count - 1) / 2f) * 392f;
                var id = q.Id;
                var b = HsButton(card, "Quest_" + i, "", new Vector2(0.5f, 1f), new Vector2(x, -308f),
                    new Vector2(372f, 232f), true, chosen, () => _hsQuestChoice = id);
                var rt = (RectTransform)b.transform;
                var ink = chosen ? ColonistUiKit.Cream : ColonistUiKit.Ink;
                var badge = CreateDisc(rt, "Badge", new Color(0.3f, 0.5f, 0.25f, 1f), 58f);
                SetRect(badge.rectTransform, new Vector2(0f, 1f), new Vector2(46f, -44f), new Vector2(58f, 58f));
                var pts = RunHudUiFactory.CreateText(badge.rectTransform, "Pts", $"{q.Points}\nVP", 16, TextAnchor.MiddleCenter,
                    ColonistUiKit.Cream, FontStyle.Bold);
                pts.lineSpacing = 0.8f;
                Stretch(pts.rectTransform);
                HsText(rt, "Name", q.Name, 23, new Vector2(0f, 1f), new Vector2(214f, -44f), new Vector2(270f, 30f), ink,
                    FontStyle.Bold, TextAnchor.MiddleLeft);
                var qDesc = HsText(rt, "Desc", q.Description, 18, new Vector2(0.5f, 0.5f), new Vector2(0f, -8f), new Vector2(330f, 90f),
                    ink);
                qDesc.resizeTextForBestFit = true;
                qDesc.resizeTextMinSize = 14;
                qDesc.resizeTextMaxSize = 18;
                int now = q.CurrentProgress(_hotSeat.Match, seat.Index);
                HsText(rt, "Progress", $"now {now} / {q.Target}", 15, new Vector2(0.5f, 0f), new Vector2(0f, 26f),
                    new Vector2(330f, 20f), chosen ? ColonistUiKit.Cream : ColonistUiKit.InkMuted, FontStyle.Bold);
                PopWindow(rt, "QuestPickCard_" + i);
            }

            bool ready = _hsQuestChoice != MatchQuestId.None;
            int seatIndex = seat.Index;
            HsButton(card, "QuestConfirm", ready ? "Keep it secret · confirm" : "Pick a quest",
                new Vector2(0.5f, 0f), new Vector2(0f, 64f), new Vector2(360f, 58f), ready, true, () =>
                {
                    var q = _hsQuestChoice;
                    _hsQuestChoice = MatchQuestId.None;
                    _hotSeat.Apply(MatchCommand.PickQuest(seatIndex, q));
                }, 20);
        }

        private void BuildTraitPick(MatchSeatState seat)
        {
            var card = PartyModal("TraitPick", new Vector2(1160f, 520f));
            HsText(card, "Kicker", "ROUND 3 TRAIT  ·  EACH PLAYER PICKS ONE", 16, new Vector2(0.5f, 1f),
                new Vector2(0f, -54f), new Vector2(1000f, 22f), ColonistUiKit.InkGold, FontStyle.Bold);
            string civ = CivilizationLibrary.TryGet(seat.Civilization, out var def) ? def.Name : "";
            HsText(card, "Title", $"{seat.Name}: pick a trait", 32, new Vector2(0.5f, 1f),
                new Vector2(0f, -92f), new Vector2(1000f, 42f), ColonistUiKit.Ink, FontStyle.Bold);
            HsText(card, "Sub", $"{civ} · pick 1 of 2 offered traits · traits are public once everyone has chosen", 17,
                new Vector2(0.5f, 1f), new Vector2(0f, -126f), new Vector2(1040f, 24f), ColonistUiKit.InkMuted,
                FontStyle.Italic);

            var traits = seat.TraitOffer;
            for (int i = 0; i < traits.Count; i++)
            {
                var t = MatchPartyLibrary.Trait(traits[i]);
                if (t == null)
                    continue;
                bool chosen = _hsTraitChoice == t.Id;
                float x = (i - (traits.Count - 1) / 2f) * 520f;
                var id = t.Id;
                var b = HsButton(card, "Trait_" + i, "", new Vector2(0.5f, 1f), new Vector2(x, -276f),
                    new Vector2(496f, 210f), true, chosen, () => _hsTraitChoice = id);
                var rt = (RectTransform)b.transform;
                var ink = chosen ? ColonistUiKit.Cream : ColonistUiKit.Ink;
                HsText(rt, "Name", t.Name, 24, new Vector2(0.5f, 1f), new Vector2(0f, -34f), new Vector2(456f, 32f), ink,
                    FontStyle.Bold);
                var desc = HsText(rt, "Desc", t.Description, 18, new Vector2(0.5f, 0.5f), new Vector2(0f, -20f),
                    new Vector2(456f, 128f), ink);
                desc.resizeTextForBestFit = true;
                desc.resizeTextMinSize = 14;
                desc.resizeTextMaxSize = 18;
                PopWindow(rt, "TraitPickCard_" + i);
            }

            bool ready = _hsTraitChoice != MatchTraitId.None;
            int seatIndex = seat.Index;
            HsButton(card, "TraitConfirm", ready ? "Confirm trait" : "Pick a trait",
                new Vector2(0.5f, 0f), new Vector2(0f, 64f), new Vector2(360f, 58f), ready, true, () =>
                {
                    var t = _hsTraitChoice;
                    _hsTraitChoice = MatchTraitId.None;
                    _hotSeat.Apply(MatchCommand.PickTrait(seatIndex, t));
                }, 20);
        }

        // ---------- event card + private panel ----------

        private void BuildEventCard(MatchState state)
        {
            if (!state.Config.PartyRules || state.ActiveEvent == Core.Events.EventId.None)
                return;
            var ev = MatchPartyLibrary.Event(state.ActiveEvent);
            if (ev == null)
                return;
            var panel = CreateImage(_hotSeatRoot, "EventCard", null);
            panel.preserveAspect = false;
            ColonistUiKit.Apply(panel, UiKitPiece.FrameMedium);
            SetRect(panel.rectTransform, new Vector2(0f, 1f), new Vector2(210f, -236f), new Vector2(380f, 236f));
            var rt = panel.rectTransform;
            if (_fxEventAnimKey != state.Round + ":" + state.ActiveEvent)
            {
                _fxEventAnimKey = state.Round + ":" + state.ActiveEvent;
                StartCoroutine(SimpleTweens.ScalePop(rt, 0.35f, 1.08f));
                GameAudio.Play(Sfx.Auction, 0.7f);
            }
            var ink = ColonistUiKit.TextOn(UiKitPiece.FrameMedium);
            var emblem = CreateImage(rt, "Emblem", ColonistRoguelikeArt.GetEventCategoryEmblem(ev.Category));
            SetRect(emblem.rectTransform, new Vector2(0f, 1f), new Vector2(70f, -76f), new Vector2(84f, 84f));
            HsText(rt, "Kicker", $"ROUND {state.Round + 1} EVENT", 14, new Vector2(0f, 1f), new Vector2(248f, -50f),
                new Vector2(230f, 20f), ColonistUiKit.InkGold, FontStyle.Bold, TextAnchor.MiddleLeft);
            HsText(rt, "Name", ev.Name, 25, new Vector2(0f, 1f), new Vector2(248f, -80f), new Vector2(230f, 34f), ink,
                FontStyle.Bold, TextAnchor.MiddleLeft);
            string desc = ev.Description;
            if (state.ActiveEvent == Core.Events.EventId.Storm && state.EventTile.HasValue
                && state.Board.TryGetTile(state.EventTile.Value, out var tile))
                desc = $"The storm sits on the {ResourceLabel(tile.Resource)} {tile.NumberToken}: it produces nothing this round.";
            if (state.ActiveEvent == Core.Events.EventId.SilentResource && state.SilentResource.HasValue)
                desc = $"{state.SilentResource} produces nothing this round.";
            var ballot = state.LastBallot;
            if (state.ActiveEvent == Core.Events.EventId.Decree && state.ActiveDecree != MatchDecreeId.None)
                desc = $"{MatchController.DecreeName(state.ActiveDecree)}. {MatchController.DecreeText(state.ActiveDecree)}";
            else if (state.ActiveEvent == Core.Events.EventId.Decree)
                desc = "A decree took effect this round.";
            var market = state.LastAuction;
            if (state.ActiveEvent == Core.Events.EventId.NightMarket && market != null && market.Round == state.Round)
                desc = market.Winner < 0 ? "No bids: the item went back."
                    : $"{state.Seats[market.Winner].Name} won {MatchController.AuctionItemName(market.Item)} for {market.Price}.";
            HsText(rt, "Desc", desc, 17, new Vector2(0.5f, 0f), new Vector2(0f, 64f), new Vector2(330f, 92f), ink);
        }

        // ---------- robber victim picker ----------

        private void BuildVictimPicker()
        {
            var command = _hsVictimCommand;
            if (command == null)
                return;
            var state = _hotSeat.State;
            if (state.Phase != MatchPhase.MoveRobber || !_hotSeat.IsHandVisible(command.Seat))
            {
                _hsVictimCommand = null;
                return;
            }

            bool pirate = command.Type == MatchCommandType.MovePirate;
            var victims = (pirate ? _hotSeat.Match.PirateVictims(command.Seat, command.Hex)
                : _hotSeat.Match.RobberVictims(command.Seat, command.Hex)).ToList();
            // Docked over the left column so the board (and the chosen tile) stays in view.
            var card = HsModal("VictimPicker", new Vector2(600f, 250f + victims.Count * 86f), new Vector2(330f - 960f, HsTradeOffsetY(250f + victims.Count * 86f)));
            string where = pirate ? "THE PIRATE SAILS IN"
                : state.Board.TryGetTile(command.Hex, out var tile)
                ? $"THE ROBBER MOVES TO THE {ResourceLabel(tile.Resource).ToUpperInvariant()} {tile.NumberToken}"
                : "THE ROBBER MOVES";
            HsText(card, "Kicker", where, 16, new Vector2(0.5f, 1f), new Vector2(0f, -50f), new Vector2(520f, 22f),
                ColonistUiKit.InkGold, FontStyle.Bold);
            HsText(card, "Title", "Steal 1 random card from…", 28, new Vector2(0.5f, 1f), new Vector2(0f, -88f),
                new Vector2(520f, 40f), ColonistUiKit.Ink, FontStyle.Bold);
            for (int i = 0; i < victims.Count; i++)
            {
                int v = victims[i];
                var seat = state.Seats[v];
                float y = -154f - i * 86f;
                // v140: the leader portrait in the seat ring, as on the trade screens.
                HsTradePortrait(card, "VictimDisc_" + v, v, new Vector2(0.5f, 1f), new Vector2(-196f, y), 70f);
                HsButton(card, "Rob_" + v, $"{seat.Name}  ·  {seat.CardCount} card{(seat.CardCount == 1 ? "" : "s")}",
                    new Vector2(0.5f, 1f), new Vector2(50f, y), new Vector2(380f, 58f), true, true, () =>
                    {
                        var steal = pirate ? MatchCommand.Pirate(command.Seat, command.Hex, v)
                            : MatchCommand.Robber(command.Seat, command.Hex, v);
                        if (_hotSeat.Apply(steal).Ok)
                            _hsVictimCommand = null;
                    }, 20);
            }

            HsButton(card, "VictimCancel", pirate ? "Pick another spot" : "Pick another tile", new Vector2(0.5f, 0f), new Vector2(0f, 58f),
                new Vector2(260f, 50f), true, false, () => _hsVictimCommand = null);
        }

        // ---------- game over reveal ----------

        private void BuildPartyGameOverRows(RectTransform card, MatchState state)
        {
            var ranked = state.Seats.OrderByDescending(x => x.VictoryPoints).ToList();
            for (int i = 0; i < ranked.Count; i++)
            {
                var seat = ranked[i];
                float y = -206f - i * 104f;
                var portrait = CreateImage(card, "Portrait_" + seat.Index,
                    ColonistRoguelikeArt.GetCivilizationPortrait(seat.Civilization));
                SetRect(portrait.rectTransform, new Vector2(0.5f, 1f), new Vector2(-380f, y), new Vector2(70f, 70f));
                var disc = CreateDisc(card, "Disc_" + seat.Index, PlayerPieceVisuals.ColorForSeat(seat.Index), 22f);
                SetRect(disc.rectTransform, new Vector2(0.5f, 1f), new Vector2(-354f, y - 24f), new Vector2(22f, 22f));
                string civ = CivilizationLibrary.TryGet(seat.Civilization, out var def) ? def.Name : "";
                HsText(card, "Rank_" + i, $"{i + 1}.  {seat.Name}  ·  {civ}  —  {seat.VictoryPoints} VP", 22,
                    new Vector2(0.5f, 1f), new Vector2(40f, y + 14f), new Vector2(760f, 30f), ColonistUiKit.Ink,
                    i == 0 ? FontStyle.Bold : FontStyle.Normal, TextAnchor.MiddleLeft);
                var quest = MatchPartyLibrary.Quest(seat.Quest);
                var trait = MatchPartyLibrary.Trait(seat.Trait);
                string reveal = (quest == null ? "No quest" :
                                    $"Quest: {quest.Name} ({quest.Points} VP) " + (seat.QuestDone ? "✓ done" : "✗ missed"))
                                + (trait != null ? $"   ·   Trait: {trait.Name}" : "");
                HsText(card, "Quest_" + i, reveal, 18, new Vector2(0.5f, 1f), new Vector2(40f, y - 16f),
                    new Vector2(760f, 26f), seat.QuestDone ? new Color(0.2f, 0.45f, 0.16f, 1f) : ColonistUiKit.InkMuted,
                    FontStyle.Italic, TextAnchor.MiddleLeft);
                int settlements = state.Board.CountBuildings(seat.Owner, BuildingType.Settlement);
                int cities = state.Board.CountBuildings(seat.Owner, BuildingType.City);
                int road = _hotSeat.Match.HoldsLongestRoad(seat.Index) ? MatchController.LongestRoadPoints : 0;
                int army = _hotSeat.Match.HoldsLargestArmy(seat.Index) ? MatchController.LargestArmyPoints : 0;
                int harbour = _hotSeat.Match.HoldsHarbourMaster(seat.Index) ? MatchController.HarbourMasterPoints : 0;
                int questVp = seat.QuestDone && quest != null ? quest.Points : 0;
                int cards = System.Math.Max(0, seat.HiddenVictoryPoints - questVp);
                HsText(card, "Vp_" + i,
                    $"{settlements} settlements · {cities} cities · road {road} · army {army} · harbour {harbour} · quest {questVp} · cards {cards}",
                    14, new Vector2(0.5f, 1f), new Vector2(40f, y - 40f), new Vector2(760f, 20f),
                    ColonistUiKit.InkMuted, FontStyle.Normal, TextAnchor.MiddleLeft);
            }
        }
    }
}
