using System;
using System.Collections.Generic;
using System.Linq;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Events;
using CatanRoguelike.Core.Match;
using UnityEngine;
using UnityEngine.UI;

namespace CatanRoguelike.Game
{
    public sealed partial class RunHudController
    {
        private void BuildBanScreen(RectTransform parent, MatchBans bans, bool editable, Action close)
        {
            var dim = CreateImage(parent, "BanDim", null);
            dim.color = new Color(0.05f, 0.03f, 0.02f, 0.55f);
            Stretch(dim.rectTransform);
            var card = CreateParchment(parent, "BanScreen", Vector2.zero, new Vector2(1180f, 820f));
            var title = RunHudUiFactory.CreateText(card, "BanTitle", editable ? "BAN" : "BANNED BY THE HOST", 32,
                TextAnchor.MiddleCenter, ColonistUiKit.Ink, FontStyle.Bold);
            SetRect(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -48f), new Vector2(900f, 40f));
            string note = string.IsNullOrEmpty(_banError)
                ? "Ban a whole category, or open it and ban single entries. Banned items stay out of this game."
                : _banError;
            var body = RunHudUiFactory.CreateText(card, "BanNote", note, 16, TextAnchor.MiddleCenter,
                string.IsNullOrEmpty(_banError) ? ColonistUiKit.InkMuted : new Color(0.55f, 0.16f, 0.12f, 1f), FontStyle.Italic);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            SetRect(body.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -92f), new Vector2(1040f, 44f));

            if (_banCategory == null)
            {
                var categories = (MatchBanCategory[])Enum.GetValues(typeof(MatchBanCategory));
                for (int i = 0; i < categories.Length; i++)
                {
                    var category = categories[i];
                    float y = -160f - i * 72f;
                    bool banned = bans.CategoryBanned(category);
                    var label = RunHudUiFactory.CreateText(card, "BanCat_" + category, CategoryName(category), 22,
                        TextAnchor.MiddleLeft, ColonistUiKit.Ink, FontStyle.Bold);
                    SetRect(label.rectTransform, new Vector2(0.5f, 1f), new Vector2(-280f, y), new Vector2(360f, 40f));
                    if (editable)
                    {
                        AddMenuButton(card, "BanCatToggle_" + category, banned ? "Banned" : "Ban category",
                            new Vector2(80f, y), new Vector2(220f, 48f), banned, 16, () =>
                            {
                                ToggleCategory(category);
                                RebuildPreGame();
                            });
                    }
                    else if (banned)
                    {
                        var mark = RunHudUiFactory.CreateText(card, "BanCatMark_" + category, "Banned", 18,
                            TextAnchor.MiddleCenter, ColonistUiKit.Ink, FontStyle.Bold);
                        SetRect(mark.rectTransform, new Vector2(0.5f, 1f), new Vector2(80f, y), new Vector2(180f, 40f));
                    }

                    AddMenuButton(card, "BanCatOpen_" + category, "Open", new Vector2(340f, y), new Vector2(140f, 48f),
                        false, 16, () =>
                        {
                            _banCategory = category;
                            _banPage = 0;
                            RebuildPreGame();
                        });
                }
            }
            else
            {
                var category = _banCategory.Value;
                AddMenuButton(card, "BanBackCats", "Categories", new Vector2(-420f, -150f), new Vector2(180f, 44f), false, 16, () =>
                {
                    _banCategory = null;
                    RebuildPreGame();
                });
                var entries = Entries(category);
                const int pageSize = 8;
                int pages = Math.Max(1, (entries.Count + pageSize - 1) / pageSize);
                _banPage = Mathf.Clamp(_banPage, 0, pages - 1);
                var slice = entries.Skip(_banPage * pageSize).Take(pageSize).ToList();
                for (int i = 0; i < slice.Count; i++)
                {
                    var entry = slice[i];
                    float y = -210f - i * 58f;
                    bool banned = bans.CategoryBanned(category) || entry.Banned(bans);
                    var label = RunHudUiFactory.CreateText(card, "BanEntry_" + i, entry.Name, 20,
                        TextAnchor.MiddleLeft, banned ? ColonistUiKit.InkMuted : ColonistUiKit.Ink, FontStyle.Bold);
                    SetRect(label.rectTransform, new Vector2(0.5f, 1f), new Vector2(-180f, y), new Vector2(620f, 36f));
                    if (editable)
                    {
                        AddMenuButton(card, "BanEntryToggle_" + i, banned ? "Banned" : "Ban",
                            new Vector2(340f, y), new Vector2(160f, 44f), banned, 16, () =>
                            {
                                entry.Toggle(CurrentBans());
                                PushBans();
                                RebuildPreGame();
                            });
                    }
                    else
                    {
                        var mark = RunHudUiFactory.CreateText(card, "BanEntryMark_" + i, banned ? "Banned" : "Allowed", 16,
                            TextAnchor.MiddleCenter, ColonistUiKit.InkMuted, FontStyle.Bold);
                        SetRect(mark.rectTransform, new Vector2(0.5f, 1f), new Vector2(340f, y), new Vector2(160f, 36f));
                    }
                }

                AddMenuButton(card, "BanPagePrev", "Previous", new Vector2(-160f, -700f), new Vector2(160f, 44f), false, 16, () =>
                {
                    _banPage = Math.Max(0, _banPage - 1);
                    RebuildPreGame();
                });
                AddMenuButton(card, "BanPageNext", "Next", new Vector2(40f, -700f), new Vector2(160f, 44f), false, 16, () =>
                {
                    _banPage++;
                    RebuildPreGame();
                });
            }

            AddMenuButton(card, "BanClose", "Done", new Vector2(420f, -700f), new Vector2(160f, 48f), true, 18, () =>
            {
                _banError = null;
                close();
            });
        }

        private MatchBans CurrentBans()
        {
            if (_online != null && _online.IsHost)
                return _online.DraftConfig.Bans ??= new MatchBans();
            return _lobbyBans;
        }

        private void PushBans()
        {
            if (_online != null && _online.IsHost)
                _online.SetRules(_ => { });
        }

        private void ToggleCategory(MatchBanCategory category)
        {
            var bans = CurrentBans();
            if (bans.Categories.Contains(category))
                bans.Categories.Remove(category);
            else
                bans.Categories.Add(category);
            PushBans();
        }

        private static string CategoryName(MatchBanCategory category) => category switch
        {
            MatchBanCategory.Leaders => "Leaders",
            MatchBanCategory.Traits => "Traits",
            MatchBanCategory.Quests => "Quests",
            MatchBanCategory.DevelopmentCards => "Development cards",
            MatchBanCategory.SabotageCards => "Sabotage cards",
            MatchBanCategory.Events => "Events",
            MatchBanCategory.Decrees => "Decrees",
            _ => category.ToString()
        };

        private sealed class BanEntry
        {
            public string Name;
            public Func<MatchBans, bool> Banned;
            public Action<MatchBans> Toggle;
        }

        private static List<BanEntry> Entries(MatchBanCategory category)
        {
            var list = new List<BanEntry>();
            switch (category)
            {
                case MatchBanCategory.Leaders:
                    foreach (var civ in CivilizationLibrary.Pool)
                    {
                        var id = civ.Id;
                        list.Add(new BanEntry
                        {
                            Name = civ.Name,
                            Banned = b => b.Leaders.Contains(id),
                            Toggle = b => Flip(b.Leaders, id)
                        });
                    }
                    break;
                case MatchBanCategory.Traits:
                    foreach (var trait in MatchPartyLibrary.Traits)
                    {
                        var id = trait.Id;
                        list.Add(new BanEntry
                        {
                            Name = trait.Name,
                            Banned = b => b.Traits.Contains(id),
                            Toggle = b => Flip(b.Traits, id)
                        });
                    }
                    break;
                case MatchBanCategory.Quests:
                    foreach (var quest in MatchPartyLibrary.Quests)
                    {
                        var id = quest.Id;
                        list.Add(new BanEntry
                        {
                            Name = quest.Name,
                            Banned = b => b.Quests.Contains(id),
                            Toggle = b => Flip(b.Quests, id)
                        });
                    }
                    break;
                case MatchBanCategory.DevelopmentCards:
                    foreach (var card in MatchBanRules.DevPool)
                    {
                        var id = card;
                        list.Add(new BanEntry
                        {
                            Name = id.ToString(),
                            Banned = b => b.DevelopmentCards.Contains(id),
                            Toggle = b => Flip(b.DevelopmentCards, id)
                        });
                    }
                    break;
                case MatchBanCategory.SabotageCards:
                    foreach (var card in MatchBanRules.SabotagePool)
                    {
                        var id = card;
                        list.Add(new BanEntry
                        {
                            Name = MatchController.SabotageName(id),
                            Banned = b => b.SabotageCards.Contains(id),
                            Toggle = b => Flip(b.SabotageCards, id)
                        });
                    }
                    break;
                case MatchBanCategory.Events:
                    foreach (var ev in MatchPartyLibrary.Events)
                    {
                        var id = ev.Id;
                        list.Add(new BanEntry
                        {
                            Name = ev.Name,
                            Banned = b => b.Events.Contains(id),
                            Toggle = b => Flip(b.Events, id)
                        });
                    }
                    break;
                case MatchBanCategory.Decrees:
                    foreach (var decree in MatchBanRules.DecreePool)
                    {
                        var id = decree;
                        list.Add(new BanEntry
                        {
                            Name = MatchController.DecreeName(id),
                            Banned = b => b.Decrees.Contains(id),
                            Toggle = b => Flip(b.Decrees, id)
                        });
                    }
                    break;
            }

            return list;
        }

        private static void Flip<T>(List<T> list, T id)
        {
            if (list.Contains(id))
                list.Remove(id);
            else
                list.Add(id);
        }
    }
}
