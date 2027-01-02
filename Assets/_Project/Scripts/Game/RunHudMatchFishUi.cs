using System.Collections.Generic;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Match;
using UnityEngine;
using UnityEngine.UI;

namespace CatanRoguelike.Game
{
    /// <summary>
    /// v143/v146 Fishermen of Catan (setup-screen toggle) on the pass &amp; play table: a fish counter on the hand
    /// panel that opens the official spend menu, plus the old boot.
    /// </summary>
    public sealed partial class RunHudController
    {
        public const string FishChipName = "FishChip";
        public const string FishPickerName = "FishPicker";
        public const string FishTileNamePrefix = "FishTile_";
        public const string FishOverflowName = "FishOverflowPicker";
        private bool _hsFishPick;

        public const string FishBootBadgeName = "OldBootBadge";
        private int _hsFishMode; // v146: 0 = menu, 3 = pick a victim, 4 = pick a card

        private static string FishSpendLabel(int cost) => cost switch
        {
            MatchController.FishSpendRobberOff => "Robber off",
            MatchController.FishSpendSteal => "Steal a card",
            MatchController.FishSpendCard => "Bank card",
            MatchController.FishSpendRoad => "Road or ship",
            _ => "Dev card",
        };

        /// <summary>
        /// v146 official Fishermen of Catan: the fish chip opens a spend menu (2 robber off, 3 steal, 4 card,
        /// 5 free road, 7 dev card) and, for the old boot's holder, a "pass the boot" row.
        /// </summary>
        private void BuildHotSeatFish(RectTransform panel, int seat)
        {
            var s = _hotSeat;
            if (s == null || !s.State.Config.Fishermen)
                return;
            var me = s.State.Seats[seat];
            var match = s.Match;
            bool mine = s.IsHandVisible(seat) && s.CanIssueTurnActions;
            bool anySpend = false;
            foreach (int cost in MatchController.FishSpendCosts)
                anySpend |= mine && match.CanSpendFish(seat, cost);
            bool holdsBoot = s.State.OldBootSeat == seat;
            bool canPass = false;
            if (mine && holdsBoot && _hsBootPassOpen)
                for (int i = 0; i < s.State.Seats.Count; i++)
                    canPass |= match.CanPassOldBoot(seat, i);
            bool can = anySpend || canPass;
            if (!can)
            {
                _hsFishPick = false;
                _hsFishMode = 0;
            }

            var chip = RunHudUiFactory.CreateButton(panel, "", RunHudUiFactory.ButtonFill);
            chip.name = FishChipName;
            SetRect((RectTransform)chip.transform, new Vector2(1f, 1f), new Vector2(-64f, -28f), new Vector2(104f, 34f));
            ColonistKenneyHudArt.ApplyColonistWarmButton(chip.GetComponent<Image>(), primaryGreen: can);
            var label = chip.GetComponentInChildren<Text>();
            if (label != null)
            {
                label.text = $"   {me.Fish}";
                label.fontSize = 18;
                label.fontStyle = FontStyle.Bold;
                label.color = can ? ColonistUiKit.Cream : ColonistUiKit.Ink;
            }

            var icon = CreateImage(chip.transform, "FishIcon", ColonistHudResourceSprites.GetFish());
            icon.raycastTarget = false;
            SetRect(icon.rectTransform, new Vector2(0f, 0.5f), new Vector2(26f, 0f), new Vector2(28f, 28f));
            chip.interactable = can;
            chip.onClick.AddListener(() =>
            {
                _hsFishPick = !_hsFishPick;
                _hsFishMode = 0;
                HsMark();
            });
            if (holdsBoot)
                BuildBootBadge(panel, new Vector2(0f, 1f), new Vector2(84f, -26f));
            if (s.IsHandVisible(seat))
                BuildHotSeatFishTiles(panel, me);
            if (s.State.FishReplaceSeat == seat && s.IsHandVisible(seat))
            {
                BuildFishOverflowPicker(seat, me);
                return;
            }
            if (!_hsFishPick || !can)
                return;

            var ink = ColonistUiKit.TextOn(UiKitPiece.FrameMedium);
            bool bootRow = canPass && _hsFishMode == 0;
            float h = _hsFishMode == 0 ? (bootRow ? 196f : 128f) : 120f;
            var picker = CreateImage(panel, FishPickerName, null);
            picker.preserveAspect = false;
            ColonistUiKit.Apply(picker, UiKitPiece.FrameMedium);
            SetRect(picker.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, 10f + h / 2f), new Vector2(580f, h));
            PopWindow(picker.rectTransform, FishPickerName);
            string head = _hsFishMode switch
            {
                MatchController.FishSpendSteal => $"Steal a card for {MatchController.FishSpendSteal} fish: whom?",
                MatchController.FishSpendCard => $"Pick a card for {MatchController.FishSpendCard} fish",
                _ => $"SPEND FISH  ·  you have {me.Fish}",
            };
            var title = RunHudUiFactory.CreateText(picker.rectTransform, "Title", head, 15, TextAnchor.MiddleCenter,
                ink, FontStyle.Bold);
            SetRect(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -20f), new Vector2(520f, 20f));
            if (_hsFishMode != 0)
            {
                var back = RunHudUiFactory.CreateButton(picker.rectTransform, "Back", RunHudUiFactory.ButtonFill);
                back.name = "FishBack";
                SetRect((RectTransform)back.transform, new Vector2(0f, 1f), new Vector2(48f, -20f), new Vector2(72f, 26f));
                ColonistKenneyHudArt.ApplyColonistWarmButton(back.GetComponent<Image>(), primaryGreen: false);
                back.onClick.AddListener(() =>
                {
                    _hsFishMode = 0;
                    HsMark();
                });
            }

            if (_hsFishMode == MatchController.FishSpendCard)
            {
                var all = MatchController.AllResources;
                for (int i = 0; i < all.Length; i++)
                {
                    var r = all[i];
                    var b = RunHudUiFactory.CreateButton(picker.rectTransform, "", RunHudUiFactory.ButtonFill);
                    b.name = "FishFor_" + r;
                    SetRect((RectTransform)b.transform, new Vector2(0.5f, 0.5f), new Vector2(-208f + i * 104f, -12f),
                        new Vector2(64f, 56f));
                    ColonistKenneyHudArt.ApplyColonistWarmButton(b.GetComponent<Image>(), primaryGreen: false);
                    var ri = CreateImage(b.transform, "Icon", ColonistHudResourceSprites.Get(r));
                    ri.raycastTarget = false;
                    SetRect(ri.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(44f, 44f));
                    b.onClick.AddListener(() => ApplyFish(MatchCommand.Fish(seat, r)));
                }

                return;
            }

            if (_hsFishMode == MatchController.FishSpendSteal)
            {
                var victims = new System.Collections.Generic.List<int>();
                for (int i = 0; i < s.State.Seats.Count; i++)
                    if (i != seat && s.State.Seats[i].Hand.Total > 0 && !s.Match.IsStealProtected(i))
                        victims.Add(i);
                float w = Mathf.Min(170f, 540f / Mathf.Max(1, victims.Count));
                for (int k = 0; k < victims.Count; k++)
                {
                    int v = victims[k];
                    var vs = s.State.Seats[v];
                    var b = RunHudUiFactory.CreateButton(picker.rectTransform, $"{vs.Name}  ·  {vs.Hand.Total}",
                        RunHudUiFactory.ButtonFill);
                    b.name = "FishSteal_" + v;
                    SetRect((RectTransform)b.transform, new Vector2(0.5f, 0.5f),
                        new Vector2((k - (victims.Count - 1) / 2f) * w, -12f), new Vector2(w - 12f, 52f));
                    ColonistKenneyHudArt.ApplyColonistWarmButton(b.GetComponent<Image>(), primaryGreen: false);
                    b.onClick.AddListener(() => ApplyFish(MatchCommand.SpendFish(seat, MatchController.FishSpendSteal, v)));
                }

                return;
            }

            var costs = MatchController.FishSpendCosts;
            for (int i = 0; i < costs.Length; i++)
            {
                int cost = costs[i];
                bool ok = match.CanSpendFish(seat, cost);
                var b = RunHudUiFactory.CreateButton(picker.rectTransform, "", RunHudUiFactory.ButtonFill);
                b.name = "FishSpend_" + cost;
                SetRect((RectTransform)b.transform, new Vector2(0.5f, 1f), new Vector2(-224f + i * 112f, -80f),
                    new Vector2(104f, 72f));
                ColonistKenneyHudArt.ApplyColonistWarmButton(b.GetComponent<Image>(), primaryGreen: ok);
                b.interactable = ok;
                var txt = b.GetComponentInChildren<Text>();
                if (txt != null)
                    txt.text = "";
                var num = RunHudUiFactory.CreateText(b.transform, "Cost", match.FishPaid(cost).ToString(), 26, TextAnchor.MiddleCenter,
                    ok ? ColonistUiKit.Cream : ColonistUiKit.InkMuted, FontStyle.Bold);
                num.raycastTarget = false;
                SetRect(num.rectTransform, new Vector2(0.5f, 1f), new Vector2(8f, -20f), new Vector2(60f, 30f));
                var fi = CreateImage(b.transform, "Fish", ColonistHudResourceSprites.GetFish());
                fi.raycastTarget = false;
                SetRect(fi.rectTransform, new Vector2(0.5f, 1f), new Vector2(-22f, -20f), new Vector2(22f, 22f));
                var cap = RunHudUiFactory.CreateText(b.transform, "Caption", FishSpendLabel(cost), 13,
                    TextAnchor.MiddleCenter, ok ? ColonistUiKit.Cream : ColonistUiKit.InkMuted, FontStyle.Bold);
                cap.raycastTarget = false;
                SetRect(cap.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(100f, 20f));
                b.onClick.AddListener(() =>
                {
                    if (cost == MatchController.FishSpendSteal || cost == MatchController.FishSpendCard)
                    {
                        _hsFishMode = cost;
                        HsMark();
                        return;
                    }

                    ApplyFish(MatchCommand.SpendFish(seat, cost));
                });
            }

            if (!bootRow)
                return;
            var bootLabel = RunHudUiFactory.CreateText(picker.rectTransform, "BootTitle",
                "Pass the old boot (−1 VP) to:", 14, TextAnchor.MiddleLeft, ink, FontStyle.Bold);
            SetRect(bootLabel.rectTransform, new Vector2(0f, 0f), new Vector2(150f, 34f), new Vector2(260f, 24f));
            float x = 300f;
            for (int i = 0; i < s.State.Seats.Count; i++)
            {
                if (!match.CanPassOldBoot(seat, i))
                    continue;
                int to = i;
                var b = RunHudUiFactory.CreateButton(picker.rectTransform, s.State.Seats[i].Name,
                    RunHudUiFactory.ButtonFill);
                b.name = "BootTo_" + i;
                SetRect((RectTransform)b.transform, new Vector2(0f, 0f), new Vector2(x + 60f, 34f), new Vector2(112f, 36f));
                ColonistKenneyHudArt.ApplyColonistWarmButton(b.GetComponent<Image>(), primaryGreen: true);
                b.onClick.AddListener(() => ApplyFish(MatchCommand.PassBoot(seat, to)));
                x += 120f;
            }
        }

        private void ApplyFish(MatchCommand command)
        {
            if (_hotSeat != null && _hotSeat.Apply(command).Ok)
            {
                _hsFishPick = false;
                _hsFishMode = 0;
            }

            HsMark();
        }

        /// <summary>v146: the old boot marker (its holder needs one more VP to win).</summary>
        /// <summary>The spend menu opens above the hand; lift it over the quest card and dev-card panel.</summary>
        private void LiftFishPickerToTop()
        {
            var picker = _hotSeatRoot != null ? _hotSeatRoot.Find("Hand/" + FishPickerName) : null;
            if (picker == null)
                return;
            picker.SetParent(_hotSeatRoot, true);
            picker.SetAsLastSibling();
        }

        private void BuildBootBadge(Transform parent, Vector2 anchor, Vector2 pos)
        {
            var badge = CreateImage(parent, FishBootBadgeName, null);
            badge.color = new Color(0.36f, 0.24f, 0.14f, 0.95f);
            badge.raycastTarget = false;
            SetRect(badge.rectTransform, anchor, pos, new Vector2(96f, 28f));
            var t = RunHudUiFactory.CreateText(badge.rectTransform, "Text", "OLD BOOT −1", 12, TextAnchor.MiddleCenter,
                ColonistUiKit.Cream, FontStyle.Bold);
            t.raycastTarget = false;
            SetRect(t.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(96f, 28f));
        }

        private static readonly Dictionary<int, Sprite> _fishCoinSprites = new();

        /// <summary>v151/v152: the owner sees their face-down 1/2/3 tiles; other seats never get this row.
        /// v152: round painted-style coins stay inside the hand; the title moves left to make room for up to 7.</summary>
        private void BuildHotSeatFishTiles(RectTransform panel, MatchSeatState me)
        {
            var tokens = me.FishTokens;
            if (tokens == null || tokens.Count == 0)
                return;
            int n = tokens.Count;
            const float right = 120f; // distance from the panel's right edge, clear of the fish-sum chip
            float width = panel.rect.width;
            var boot = panel.Find(FishBootBadgeName) as RectTransform;
            float left = 34f;
            if (boot != null)
            {
                if (n <= 2)
                    left = 140f; // keep the old boot badge at its usual place on the left
                else
                    // Attach the boot as a small tab beside the hand header, over open water above the Trade button.
                    SetRect(boot, new Vector2(1f, 1f), new Vector2(46f, -29f), new Vector2(96f, 28f));
            }

            const float titleWidth = 190f;
            float available = width - right - left - titleWidth - 8f;
            float size = n <= 3 ? 42f : 38f;
            float step = n <= 1 ? size : Mathf.Min(size + 2f, (available - size) / (n - 1));
            float rowWidth = size + (n - 1) * step;

            var title = panel.Find("Title");
            if (title != null)
            {
                var label = title.GetComponent<Text>();
                float tw = width - right - rowWidth - 8f - left;
                SetRect((RectTransform)title, new Vector2(0f, 1f), new Vector2(left + tw / 2f, -28f), new Vector2(tw, 36f));
                if (label != null)
                {
                    label.alignment = TextAnchor.MiddleLeft;
                    label.resizeTextForBestFit = true;
                    label.resizeTextMinSize = 11;
                    label.resizeTextMaxSize = 16;
                }
            }

            for (int i = 0; i < n; i++)
            {
                int value = tokens[i];
                var tile = CreateImage(panel, FishTileNamePrefix + i, FishCoinSprite(value));
                tile.color = Color.white;
                tile.raycastTarget = false;
                float x = -right - size / 2f - (n - 1 - i) * step;
                SetRect(tile.rectTransform, new Vector2(1f, 1f), new Vector2(x, -29f), new Vector2(size, size));
                var t = RunHudUiFactory.CreateText(tile.rectTransform, "Value", value.ToString(), 17,
                    TextAnchor.MiddleCenter, ColonistUiKit.Cream, FontStyle.Bold);
                t.raycastTarget = false;
                t.verticalOverflow = VerticalWrapMode.Overflow;
                SetRect(t.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -size * 0.20f), new Vector2(30f, 22f));
                ColonistUiKit.AddTextShadow(t, 1f);
            }
        }

        /// <summary>Gold-rimmed sea-blue coin with a cream fish; higher values are deeper colours.</summary>
        private static Sprite FishCoinSprite(int value)
        {
            int v = Mathf.Clamp(value, 1, 3);
            if (_fishCoinSprites.TryGetValue(v, out var cached) && cached != null)
                return cached;
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            Color dark = v == 1 ? new Color(0.08f, 0.39f, 0.43f) : v == 2 ? new Color(0.08f, 0.29f, 0.52f)
                : new Color(0.25f, 0.20f, 0.49f);
            Color light = Color.Lerp(dark, new Color(0.55f, 0.82f, 0.88f), 0.35f);
            var px = new Color32[n * n];
            float aa = 2f / n;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f;
                float w = (y + 0.5f) / n * 2f - 1f;
                float d = Mathf.Sqrt(u * u + w * w);
                Color c;
                if (d > 0.90f)
                    c = new Color(0.36f, 0.23f, 0.10f);
                else if (d > 0.76f)
                    c = Color.Lerp(new Color(0.70f, 0.49f, 0.18f), new Color(1f, 0.87f, 0.52f), (w + 1f) * 0.5f);
                else if (d > 0.71f)
                    c = new Color(0.43f, 0.29f, 0.12f);
                else
                    c = Color.Lerp(dark, light, Mathf.Clamp01((w + 1f) * 0.42f));

                // Fish in the upper half: elliptical body and a triangular tail.
                float fx = (u + 0.08f) / 0.40f, fy = (w - 0.27f) / 0.22f;
                bool body = fx * fx + fy * fy <= 1f;
                float tailX = u - 0.25f;
                bool tail = tailX >= 0f && tailX <= 0.30f && Mathf.Abs(w - 0.27f) <= 0.03f + tailX * 0.72f;
                if (body || tail)
                {
                    c = ColonistUiKit.Cream;
                    float ex = u + 0.29f, ey = w - 0.32f;
                    if (ex * ex + ey * ey < 0.0038f)
                        c = dark;
                }
                c.a = Mathf.Clamp01((0.98f - d) / aa + 0.5f);
                px[y * n + x] = c;
            }
            tex.SetPixels32(px);
            tex.Apply();
            var sprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "FishCoin" + v;
            _fishCoinSprites[v] = sprite;
            return sprite;
        }

        /// <summary>At 7 tokens you may discard one and replace it, then you stop drawing.</summary>
        private void BuildFishOverflowPicker(int seat, MatchSeatState me)
        {
            if (_hotSeatRoot == null)
                return;
            var ink = ColonistUiKit.TextOn(UiKitPiece.FrameMedium);
            var frame = CreateImage(_hotSeatRoot, FishOverflowName, null);
            frame.preserveAspect = false;
            ColonistUiKit.Apply(frame, UiKitPiece.FrameMedium);
            SetRect(frame.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(620f, 200f));
            var title = RunHudUiFactory.CreateText(frame.rectTransform, "Title",
                "You already have 7 fish tokens. Discard one to replace it, or keep what you have.",
                16, TextAnchor.MiddleCenter, ink, FontStyle.Bold);
            SetRect(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -28f), new Vector2(580f, 40f));
            var tokens = me.FishTokens;
            int n = tokens.Count;
            for (int i = 0; i < n; i++)
            {
                int value = tokens[i];
                var b = RunHudUiFactory.CreateButton(frame.rectTransform, value.ToString(), RunHudUiFactory.ButtonFill);
                b.name = "FishOverflow_" + i;
                SetRect((RectTransform)b.transform, new Vector2(0.5f, 0.5f),
                    new Vector2((i - (n - 1) / 2f) * 64f, 8f), new Vector2(56f, 64f));
                ColonistKenneyHudArt.ApplyColonistWarmButton(b.GetComponent<Image>(), primaryGreen: true);
                b.onClick.AddListener(() => ApplyFish(MatchCommand.FishOverflow(seat, new[] { value })));
            }

            var keep = RunHudUiFactory.CreateButton(frame.rectTransform, "Keep these 7", RunHudUiFactory.ButtonFill);
            keep.name = "FishOverflowKeep";
            SetRect((RectTransform)keep.transform, new Vector2(0.5f, 0f), new Vector2(0f, 28f), new Vector2(200f, 36f));
            ColonistKenneyHudArt.ApplyColonistWarmButton(keep.GetComponent<Image>(), primaryGreen: false);
            keep.onClick.AddListener(() => ApplyFish(MatchCommand.FishOverflowKeep(seat)));
            frame.rectTransform.SetAsLastSibling();
        }
    }
}
