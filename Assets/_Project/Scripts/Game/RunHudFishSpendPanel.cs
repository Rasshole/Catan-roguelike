using System.Collections.Generic;
using CatanRoguelike.Core;
using CatanRoguelike.Core.Civilizations;
using CatanRoguelike.Core.Map;
using CatanRoguelike.Core.Yield;
using UnityEngine;
using UnityEngine.UI;

namespace CatanRoguelike.Game
{
    public sealed partial class RunHudController
    {
        private RectTransform _fishSpendRoot;
        private Text _fishBalanceText;
        private readonly Dictionary<FishermenSpendAction, Text> _fishCostTexts = new();
        private bool _fishPickResource;
        private RectTransform _fishResourceRow;

        private void EnsureFishSpendPanel()
        {
            if (_fishSpendRoot != null || _canvas == null || !ColonistPresentation.IsActive)
                return;

            var go = new GameObject("FishSpendPanel");
            go.transform.SetParent(_canvas.transform, false);
            _fishSpendRoot = go.AddComponent<RectTransform>();
            _fishSpendRoot.anchorMin = new Vector2(0f, 0.42f);
            _fishSpendRoot.anchorMax = new Vector2(0f, 0.42f);
            _fishSpendRoot.pivot = new Vector2(0f, 0.5f);
            _fishSpendRoot.anchoredPosition = new Vector2(12f, 0f);
            _fishSpendRoot.sizeDelta = new Vector2(196f, 286f);

            var bg = go.AddComponent<Image>();
            ColonistKenneyHudArt.ApplyWoodBarImage(bg);

            BuildFishSpendHeader(go.transform);

            float y = -60f;
            // Costs come from the rules (Sea Folk pay 1 less) and refresh with the state.
            AddFishSpendButton("Robber off", FishermenSpendAction.MoveRobberOffBoard, ref y);
            AddFishSpendButton("Steal", FishermenSpendAction.StealFromOpponent, ref y);
            AddFishSpendButton("Resource", FishermenSpendAction.DrawResource, ref y);
            AddFishSpendButton("Free road", FishermenSpendAction.FreeRoad, ref y);
            AddFishSpendButton("Dev card", FishermenSpendAction.DrawDevelopmentCard, ref y);
        }

        private void BuildFishSpendHeader(Transform parent)
        {
            var headerGo = new GameObject("Header");
            headerGo.transform.SetParent(parent, false);
            var headerRect = headerGo.AddComponent<RectTransform>();
            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = new Vector2(1f, 1f);
            headerRect.pivot = new Vector2(0.5f, 1f);
            headerRect.anchoredPosition = new Vector2(0f, -16f);
            headerRect.sizeDelta = new Vector2(-32f, 36f);

            var row = headerGo.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 8f;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childForceExpandWidth = false;
            row.childControlWidth = true;
            row.childForceExpandHeight = false;
            row.childControlHeight = true;
            row.padding = new RectOffset(4, 4, 0, 0);

            var iconGo = new GameObject("FishIcon");
            iconGo.transform.SetParent(headerGo.transform, false);
            RunHudUiFactory.AddLayoutElement(iconGo, 28f).preferredWidth = 28f;
            var iconImg = iconGo.AddComponent<Image>();
            ColonistHudIconGraphic.ApplyCardIcon(iconImg, ColonistHudResourceSprites.GetFish(), fill: 0.9f);
            iconImg.raycastTarget = false;

            _fishBalanceText = RunHudUiFactory.CreateText(
                headerGo.transform,
                "Balance",
                "Fish: 0",
                17,
                TextAnchor.MiddleLeft,
                RunHudUiFactory.ColonistTextOnPanel,
                FontStyle.Bold);
            _fishBalanceText.raycastTarget = false;
            var balanceLayout = _fishBalanceText.gameObject.AddComponent<LayoutElement>();
            balanceLayout.flexibleWidth = 1f;
        }

        private void RefreshFishSpendPanel(GameState state)
        {
            EnsureFishSpendPanel();
            if (_fishSpendRoot == null)
                return;

            bool show = state.FishermenOfCatanEnabled;
            _fishSpendRoot.gameObject.SetActive(show);
            if (!show)
                return;

            if (_fishBalanceText != null)
            {
                var tiles = state.PlayerFishTokens;
                string list = tiles != null && tiles.Count > 0
                    ? "  " + string.Join("+", tiles)
                    : "";
                _fishBalanceText.text = $"Fish: {state.PlayerFish}{list}";
            }
            foreach (var kvp in _fishCostTexts)
            {
                if (kvp.Value != null)
                    kvp.Value.text = CivilizationRules.FishCost(state, PlayerId.Human, kvp.Key).ToString();
            }

            EnsureFishResourceRow();
            if (_fishResourceRow != null)
                _fishResourceRow.gameObject.SetActive(_fishPickResource);
        }

        private void EnsureFishResourceRow()
        {
            if (_fishResourceRow != null || _fishSpendRoot == null)
                return;
            var go = new GameObject("FishResourceRow");
            go.transform.SetParent(_fishSpendRoot, false);
            _fishResourceRow = go.AddComponent<RectTransform>();
            _fishResourceRow.anchorMin = new Vector2(0f, 0f);
            _fishResourceRow.anchorMax = new Vector2(1f, 0f);
            _fishResourceRow.pivot = new Vector2(0.5f, 0f);
            _fishResourceRow.anchoredPosition = new Vector2(0f, 8f);
            _fishResourceRow.sizeDelta = new Vector2(-16f, 36f);
            var row = go.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 4f;
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childForceExpandWidth = false;
            row.childControlWidth = true;
            row.childForceExpandHeight = true;
            row.childControlHeight = true;
            row.padding = new RectOffset(4, 4, 0, 0);
            foreach (var r in new[]
                     { ResourceType.Wood, ResourceType.Brick, ResourceType.Wheat, ResourceType.Sheep, ResourceType.Stone })
            {
                var type = r;
                var bGo = new GameObject("FishFor_" + type);
                bGo.transform.SetParent(go.transform, false);
                RunHudUiFactory.AddLayoutElement(bGo, 32f).preferredWidth = 32f;
                var img = bGo.AddComponent<Image>();
                ColonistKenneyHudArt.ApplyColonistWarmButton(img, primaryGreen: true);
                var b = bGo.AddComponent<Button>();
                b.targetGraphic = img;
                var icon = new GameObject("Icon");
                icon.transform.SetParent(bGo.transform, false);
                var ir = icon.AddComponent<RectTransform>();
                ir.anchorMin = Vector2.zero;
                ir.anchorMax = Vector2.one;
                ir.offsetMin = new Vector2(4f, 4f);
                ir.offsetMax = new Vector2(-4f, -4f);
                var ii = icon.AddComponent<Image>();
                ColonistHudIconGraphic.ApplyCardIcon(ii, ColonistHudResourceSprites.Get(type), fill: 0.92f);
                ii.raycastTarget = false;
                b.onClick.AddListener(() =>
                {
                    if (_controller != null && _controller.TrySpendFish(FishermenSpendAction.DrawResource, type))
                    {
                        _fishPickResource = false;
                        Refresh(_controller.State);
                    }
                });
            }
        }

        private void AddFishSpendButton(string title, FishermenSpendAction action, ref float y)
        {
            int fishCost = FishermenRules.GetFishCost(action);
            var buttonGo = new GameObject($"Fish_{title}");
            buttonGo.transform.SetParent(_fishSpendRoot, false);
            var rect = buttonGo.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, y);
            rect.sizeDelta = new Vector2(-32f, 36f);
            y -= 40f;

            var image = buttonGo.AddComponent<Image>();
            ColonistKenneyHudArt.ApplyColonistWarmButton(image, primaryGreen: false);
            var button = buttonGo.AddComponent<Button>();
            button.targetGraphic = image;
            var fishColors = button.colors;
            fishColors.highlightedColor = new Color(1f, 0.97f, 0.88f, 1f);
            fishColors.pressedColor = new Color(0.86f, 0.80f, 0.70f, 1f);
            button.colors = fishColors;
            button.onClick.AddListener(() =>
            {
                if (action == FishermenSpendAction.DrawResource)
                {
                    _fishPickResource = !_fishPickResource;
                    if (_controller != null)
                        Refresh(_controller.State);
                    return;
                }

                if (_controller != null && _controller.TrySpendFish(action))
                    Refresh(_controller.State);
            });

            var rowGo = new GameObject("Row");
            rowGo.transform.SetParent(buttonGo.transform, false);
            var rowRect = rowGo.AddComponent<RectTransform>();
            rowRect.anchorMin = Vector2.zero;
            rowRect.anchorMax = Vector2.one;
            rowRect.offsetMin = new Vector2(8f, 4f);
            rowRect.offsetMax = new Vector2(-8f, -4f);
            var row = rowGo.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 6f;
            row.childAlignment = TextAnchor.MiddleCenter;
            row.childForceExpandWidth = false;
            row.childControlWidth = true;
            row.childForceExpandHeight = true;
            row.childControlHeight = true;

            var titleText = RunHudUiFactory.CreateText(
                rowGo.transform,
                "Title",
                title,
                13,
                TextAnchor.MiddleLeft,
                RunHudUiFactory.ColonistTextOnPanel,
                FontStyle.Bold);
            titleText.raycastTarget = false;
            var titleLayout = titleText.gameObject.AddComponent<LayoutElement>();
            titleLayout.flexibleWidth = 1f;

            var costGo = new GameObject("Cost");
            costGo.transform.SetParent(rowGo.transform, false);
            var costRow = costGo.AddComponent<HorizontalLayoutGroup>();
            costRow.spacing = 3f;
            costRow.childAlignment = TextAnchor.MiddleRight;
            costRow.childForceExpandWidth = false;
            costRow.childControlWidth = true;
            RunHudUiFactory.AddLayoutElement(costGo, 24f).preferredWidth = 44f;

            var fishIconGo = new GameObject("Fish");
            fishIconGo.transform.SetParent(costGo.transform, false);
            RunHudUiFactory.AddLayoutElement(fishIconGo, 22f).preferredWidth = 22f;
            var fishImg = fishIconGo.AddComponent<Image>();
            ColonistHudIconGraphic.ApplyCardIcon(fishImg, ColonistHudResourceSprites.GetFish(), fill: 0.92f);
            fishImg.raycastTarget = false;

            var costText = RunHudUiFactory.CreateText(
                costGo.transform,
                "Amount",
                fishCost.ToString(),
                14,
                TextAnchor.MiddleLeft,
                RunHudUiFactory.ColonistTextOnPanel,
                FontStyle.Bold);
            costText.raycastTarget = false;
            _fishCostTexts[action] = costText;
            RunHudUiFactory.AddLayoutElement(costText.gameObject, 22f).preferredWidth = 18f;
        }
    }
}
