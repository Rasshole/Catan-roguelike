using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CatanRoguelike.Game
{
    /// <summary>v152: a disabled primary button uses a neutral grey copy of its painted sprite.</summary>
    public sealed class ColonistDisabledButton : MonoBehaviour
    {
        private static readonly Dictionary<int, Sprite> GreySprites = new();
        private Button _button;
        private Image _image;
        private Text _label;
        private Sprite _original;
        private Sprite _grey;
        private Color _originalColor, _originalText;
        private ColorBlock _originalColors;
        private bool _applied;

        public static void Attach(Button button)
        {
            if (button == null)
                return;
            var c = button.GetComponent<ColonistDisabledButton>();
            if (c == null)
                c = button.gameObject.AddComponent<ColonistDisabledButton>();
            c._button = button;
            c._image = button.GetComponent<Image>();
            c._label = button.GetComponentInChildren<Text>();
            c.Sync();
        }

        private void LateUpdate() => Sync();

        public void Sync()
        {
            if (_button == null || _image == null)
                return;
            bool disabled = !_button.interactable;
            if (disabled && !_applied)
            {
                _original = _image.sprite;
                _originalColor = _image.color;
                if (_label != null)
                    _originalText = _label.color;
                _originalColors = _button.colors;
                _grey = _original != null ? Grey(_original) : null;
                if (_grey != null)
                    _image.sprite = _grey;
                _image.color = _grey != null ? Color.white : new Color(0.48f, 0.48f, 0.48f, 1f);
                var colors = _originalColors;
                colors.disabledColor = Color.white;
                _button.colors = colors;
                if (_label != null)
                    _label.color = new Color(0.93f, 0.93f, 0.91f, 1f);
                _applied = true;
            }
            else if (!disabled && _applied)
            {
                _image.sprite = _original;
                _image.color = _originalColor;
                _button.colors = _originalColors;
                if (_label != null)
                    _label.color = _originalText;
                _applied = false;
            }
        }

        private static Sprite Grey(Sprite source)
        {
            int id = source.GetInstanceID();
            if (GreySprites.TryGetValue(id, out var cached) && cached != null)
                return cached;
            var tex = source.texture;
            var r = source.rect;
            int w = Mathf.RoundToInt(r.width), h = Mathf.RoundToInt(r.height);
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            var previous = RenderTexture.active;
            Texture2D copy;
            try
            {
                Graphics.Blit(tex, rt, new Vector2(r.width / tex.width, r.height / tex.height),
                    new Vector2(r.x / tex.width, r.y / tex.height));
                RenderTexture.active = rt;
                copy = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
            var px = copy.GetPixels();
            for (int i = 0; i < px.Length; i++)
            {
                float l = px[i].r * 0.299f + px[i].g * 0.587f + px[i].b * 0.114f;
                float g = Mathf.Lerp(0.20f, 0.58f, l);
                px[i] = new Color(g, g, g * 0.99f, px[i].a);
            }
            copy.SetPixels(px);
            copy.Apply();
            var sprite = Sprite.Create(copy, new Rect(0, 0, w, h),
                new Vector2(source.pivot.x / w, source.pivot.y / h), source.pixelsPerUnit, 0,
                SpriteMeshType.FullRect, source.border);
            sprite.name = source.name + "/Disabled";
            GreySprites[id] = sprite;
            return sprite;
        }
    }
}
