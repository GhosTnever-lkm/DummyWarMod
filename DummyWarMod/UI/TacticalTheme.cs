using System;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    public enum TacticalButtonStyle
    {
        Secondary = 0,     // Matte dark graphite with 1px hairline border
        PrimaryOrange = 1, // Signature EFT / ABI burnt orange CTA (#E86320)
        Selected = 2,      // Active elevated graphite + subtle top/left orange accent
        Tab = 3,           // Bottom dock / top segmented tab
        TabActive = 4,     // Active dock/segmented tab
        Danger = 5,        // Restrained crimson-graphite destructive action
        Ghost = 6          // Subtle low-contrast inline button
    }

    /// <summary>
    /// Single authoritative visual Design System for the entire DummyWarMod UI:
    /// - Matte tactical graphite / charcoal surfaces inspired by Escape from Tarkov &amp; Arena Breakout: Infinite
    /// - Sharp 1px hairline borders (procedurally 9-sliced, crisp at every screen resolution)
    /// - Signature restrained burnt-orange CTA (#E86320), tactical brass (#C9A45C), muted emerald (#46B87A), crimson (#D94E48)
    /// - Smooth hover/press visual feedback + fade-in transitions
    /// - Shared zero-GC IMGUI HUD helpers so every in-battle overlay shares the exact same visual language
    /// </summary>
    public static class TacticalTheme
    {
        // =====================================================================
        // 1. COLOR TOKENS (Tarkov / Arena Breakout Matte Tactical Graphite)
        // =====================================================================
        public static readonly Color BgVoid          = new Color(0.043f, 0.051f, 0.063f, 1.00f); // #0B0D10 (100% opaque, zero bleed-through)
        public static readonly Color BgDock          = new Color(0.047f, 0.055f, 0.067f, 1.00f); // #0C0E11
        public static readonly Color BgPanelOpaque   = new Color(0.075f, 0.086f, 0.102f, 1.00f); // #13161A (100% opaque sidebars)
        public static readonly Color BgPanel         = new Color(0.075f, 0.086f, 0.102f, 0.96f); // #13161A
        public static readonly Color BgPanelSoft     = new Color(0.067f, 0.078f, 0.094f, 0.88f); // #111418
        public static readonly Color BgCard          = new Color(0.102f, 0.116f, 0.137f, 0.94f); // #1A1E23
        public static readonly Color BgCardTranslucent = new Color(0.092f, 0.106f, 0.125f, 0.88f); // #171B20
        public static readonly Color BgThumbWell     = new Color(0.114f, 0.133f, 0.161f, 0.98f); // #1D2229 (clear dark-metal thumbnail contrast)
        public static readonly Color BgHover         = new Color(0.141f, 0.161f, 0.188f, 0.96f); // #242930
        public static readonly Color BgSelected      = new Color(0.165f, 0.188f, 0.220f, 0.96f); // #2A3038
        public static readonly Color BgInput         = new Color(0.055f, 0.063f, 0.075f, 0.96f); // #0E1013

        public static readonly Color BorderSubtle    = new Color(0.180f, 0.204f, 0.239f, 0.88f); // #2E343D
        public static readonly Color BorderHairline  = new Color(0.145f, 0.165f, 0.196f, 0.80f); // #252A32
        public static readonly Color BorderFocus     = new Color(0.365f, 0.408f, 0.467f, 0.95f); // #5D6877

        public static readonly Color TextPrimary     = new Color(0.922f, 0.937f, 0.953f, 1.00f); // #EBEFF3
        public static readonly Color TextSecondary   = new Color(0.620f, 0.655f, 0.702f, 1.00f); // #9EA7B3
        public static readonly Color TextMuted       = new Color(0.427f, 0.463f, 0.510f, 1.00f); // #6D7682

        public static readonly Color AccentOrange    = new Color(0.910f, 0.388f, 0.125f, 1.00f); // #E86320
        public static readonly Color AccentOrangeHot = new Color(0.965f, 0.471f, 0.204f, 1.00f); // #F67834
        public static readonly Color AccentOrangeDim = new Color(0.910f, 0.388f, 0.125f, 0.24f);
        public static readonly Color AccentBrass     = new Color(0.796f, 0.651f, 0.369f, 1.00f); // #CBA65E
        public static readonly Color AccentBrassDim  = new Color(0.796f, 0.651f, 0.369f, 0.22f);
        public static readonly Color AccentPositive  = new Color(0.282f, 0.729f, 0.486f, 1.00f); // #48BA7C
        public static readonly Color AccentPosDim    = new Color(0.282f, 0.729f, 0.486f, 0.20f);
        public static readonly Color AccentNegative  = new Color(0.855f, 0.314f, 0.290f, 1.00f); // #DA504A
        public static readonly Color AccentNegDim    = new Color(0.855f, 0.314f, 0.290f, 0.22f);
        public static readonly Color AccentSteel     = new Color(0.455f, 0.600f, 0.722f, 1.00f); // #7499B8
        public static readonly Color AccentSteelDim  = new Color(0.455f, 0.600f, 0.722f, 0.22f);

        public static readonly Color BarTrack        = new Color(0.180f, 0.204f, 0.235f, 0.85f);
        public static readonly Color BarFillNeutral  = new Color(0.820f, 0.847f, 0.878f, 0.95f);

        // =====================================================================
        // 2. PROCEDURAL CRISP SPRITES & TEXTURES (Cached once, 0 ongoing GC)
        // =====================================================================
        private static Sprite sWhiteSprite;
        private static Sprite sBorderFrameSprite;
        private static Sprite sBorderOutlineSprite;
        private static Sprite sDotSprite;
        private static Texture2D sLeftScrimTex;
        private static Texture2D sRightScrimTex;
        private static Texture2D sImGuiPixel;

        private static GUIStyle sHudLabelLeft;
        private static GUIStyle sHudLabelCenter;
        private static GUIStyle sHudLabelRight;

        public static Sprite WhiteSprite
        {
            get
            {
                if (sWhiteSprite == null)
                {
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                    var px = new Color32[4];
                    for (int i = 0; i < 4; i++) px[i] = new Color32(255, 255, 255, 255);
                    tex.SetPixels32(px);
                    tex.Apply(false, false);
                    sWhiteSprite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f));
                    sWhiteSprite.hideFlags = HideFlags.HideAndDontSave;
                }
                return sWhiteSprite;
            }
        }

        /// <summary>
        /// Crisp 9-sliced hollow 1px outline sprite (rendered on top of any panel/button to give clean tactical hairlines).
        /// </summary>
        public static Sprite BorderOutlineSprite
        {
            get
            {
                if (sBorderOutlineSprite == null)
                {
                    const int S = 16;
                    var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
                    {
                        filterMode = FilterMode.Point,
                        wrapMode = TextureWrapMode.Clamp,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    var px = new Color32[S * S];
                    for (int y = 0; y < S; y++)
                    {
                        for (int x = 0; x < S; x++)
                        {
                            bool edge = x == 0 || y == 0 || x == S - 1 || y == S - 1;
                            px[y * S + x] = edge ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
                        }
                    }
                    tex.SetPixels32(px);
                    tex.Apply(false, false);
                    sBorderOutlineSprite = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(2, 2, 2, 2));
                    sBorderOutlineSprite.hideFlags = HideFlags.HideAndDontSave;
                }
                return sBorderOutlineSprite;
            }
        }

        public static Sprite BorderFrameSprite
        {
            get
            {
                if (sBorderFrameSprite == null)
                {
                    const int S = 16;
                    var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
                    {
                        filterMode = FilterMode.Point,
                        wrapMode = TextureWrapMode.Clamp,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    var px = new Color32[S * S];
                    for (int y = 0; y < S; y++)
                    {
                        for (int x = 0; x < S; x++)
                        {
                            bool edge = x == 0 || y == 0 || x == S - 1 || y == S - 1;
                            byte v = edge ? (byte)255 : (byte)222;
                            px[y * S + x] = new Color32(v, v, v, 255);
                        }
                    }
                    tex.SetPixels32(px);
                    tex.Apply(false, false);
                    sBorderFrameSprite = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(2, 2, 2, 2));
                    sBorderFrameSprite.hideFlags = HideFlags.HideAndDontSave;
                }
                return sBorderFrameSprite;
            }
        }

        public static Sprite CircleDotSprite
        {
            get
            {
                if (sDotSprite == null)
                {
                    const int S = 24;
                    var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
                    {
                        filterMode = FilterMode.Bilinear,
                        wrapMode = TextureWrapMode.Clamp,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    var px = new Color32[S * S];
                    float half = (S - 1) * 0.5f;
                    for (int y = 0; y < S; y++)
                    {
                        for (int x = 0; x < S; x++)
                        {
                            float dx = x - half;
                            float dy = y - half;
                            float r = Mathf.Sqrt(dx * dx + dy * dy);
                            float a = Mathf.Clamp01((half - 1.2f - r) * 1.4f);
                            px[y * S + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                        }
                    }
                    tex.SetPixels32(px);
                    tex.Apply(false, false);
                    sDotSprite = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f));
                    sDotSprite.hideFlags = HideFlags.HideAndDontSave;
                }
                return sDotSprite;
            }
        }

        public static Texture2D LeftScrimTexture
        {
            get
            {
                if (sLeftScrimTex == null)
                {
                    sLeftScrimTex = BuildHorizontalScrim(leftToRight: true);
                }
                return sLeftScrimTex;
            }
        }

        public static Texture2D RightScrimTexture
        {
            get
            {
                if (sRightScrimTex == null)
                {
                    sRightScrimTex = BuildHorizontalScrim(leftToRight: false);
                }
                return sRightScrimTex;
            }
        }

        private static Texture2D BuildHorizontalScrim(bool leftToRight)
        {
            const int W = 64;
            var tex = new Texture2D(W, 2, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var px = new Color32[W * 2];
            for (int x = 0; x < W; x++)
            {
                float t = x / (float)(W - 1);
                if (!leftToRight) t = 1f - t;
                float a = Mathf.Pow(1f - t, 1.55f) * 0.78f;
                var c = new Color32(11, 13, 16, (byte)Mathf.RoundToInt(a * 255f));
                px[x] = c;
                px[W + x] = c;
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        // =====================================================================
        // 3. uGUI COMPONENT BUILDERS (Sharp 1px borders, matte graphite, hover FX)
        // =====================================================================
        public static void Place(RectTransform r, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            r.anchorMin = anchor;
            r.anchorMax = anchor;
            r.pivot = anchor;
            r.anchoredPosition = pos;
            r.sizeDelta = size;
        }

        public static void Fill(RectTransform r, float padLeft = 0f, float padBottom = 0f, float padRight = 0f, float padTop = 0f)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.pivot = new Vector2(0.5f, 0.5f);
            r.offsetMin = new Vector2(padLeft, padBottom);
            r.offsetMax = new Vector2(-padRight, -padTop);
        }

        public static Image CreatePanel(Transform parent, string name, Color bg, Color? border = null, bool raycast = true)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = WhiteSprite;
            img.color = bg;
            img.raycastTarget = raycast;

            if (border.HasValue && border.Value.a > 0.005f)
            {
                AddBorder(img.rectTransform, border.Value);
            }
            return img;
        }

        public static Image AddBorder(Transform parent, Color borderColor)
        {
            var go = new GameObject("Border", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = BorderOutlineSprite;
            img.type = Image.Type.Sliced;
            img.color = borderColor;
            img.raycastTarget = false;
            Fill(img.rectTransform);
            return img;
        }

        public static Image CreateHairline(Transform parent, string name, Color? col = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            Image img = go.GetComponent<Image>();
            img.sprite = WhiteSprite;
            img.color = col ?? BorderHairline;
            img.raycastTarget = false;
            return img;
        }

        public static Text CreateText(
            Transform parent,
            string text,
            int fontSize,
            Color color,
            TextAnchor align = TextAnchor.MiddleLeft,
            bool bold = false,
            bool wrap = false)
        {
            Text lbl = UIKit.Label(parent, text ?? "", fontSize, color, align, bold);
            lbl.raycastTarget = false;
            lbl.resizeTextForBestFit = false;
            lbl.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            lbl.verticalOverflow = wrap ? VerticalWrapMode.Truncate : VerticalWrapMode.Overflow;
            return lbl;
        }

        public static Button CreateButton(
            Transform parent,
            string label,
            TacticalButtonStyle style,
            Action onClick,
            int fontSize = 13,
            bool bold = false,
            TextAnchor align = TextAnchor.MiddleCenter,
            Color? customTextColor = null,
            string objName = null)
        {
            Color normalBg, hoverBg, pressBg, borderCol, textCol;
            ResolveButtonPalette(style, out normalBg, out hoverBg, out pressBg, out borderCol, out textCol);
            if (customTextColor.HasValue) textCol = customTextColor.Value;

            var go = new GameObject(string.IsNullOrEmpty(objName) ? ("Btn_" + (label ?? "Act")) : objName,
                typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            Image bg = go.GetComponent<Image>();
            bg.sprite = WhiteSprite;
            bg.color = normalBg;
            bg.raycastTarget = true;

            Image border = borderCol.a > 0.01f ? AddBorder(go.transform, borderCol) : null;

            // Subtle left or bottom indicator bar for active tabs/selected buttons
            if (style == TacticalButtonStyle.Selected)
            {
                Image bar = CreateHairline(go.transform, "ActiveBar", AccentOrange);
                bar.rectTransform.anchorMin = new Vector2(0f, 0f);
                bar.rectTransform.anchorMax = new Vector2(0f, 1f);
                bar.rectTransform.pivot = new Vector2(0f, 0.5f);
                bar.rectTransform.anchoredPosition = Vector2.zero;
                bar.rectTransform.sizeDelta = new Vector2(2.5f, 0f);
            }
            else if (style == TacticalButtonStyle.TabActive)
            {
                Image bar = CreateHairline(go.transform, "TabBar", AccentOrange);
                bar.rectTransform.anchorMin = new Vector2(0f, 1f);
                bar.rectTransform.anchorMax = new Vector2(1f, 1f);
                bar.rectTransform.pivot = new Vector2(0.5f, 1f);
                bar.rectTransform.anchoredPosition = Vector2.zero;
                bar.rectTransform.sizeDelta = new Vector2(0f, 2f);
            }

            if (!string.IsNullOrEmpty(label))
            {
                Text txt = CreateText(go.transform, label, fontSize, textCol, align, bold || style == TacticalButtonStyle.PrimaryOrange || style == TacticalButtonStyle.TabActive);
                Fill(txt.rectTransform, align == TextAnchor.MiddleLeft ? 10f : 6f, 0f, align == TextAnchor.MiddleRight ? 10f : 6f, 0f);
            }

            Button btn = go.GetComponent<Button>();
            btn.transition = Selectable.Transition.None;
            if (onClick != null)
            {
                btn.onClick.AddListener(() =>
                {
                    try { UISound.Click(); } catch (Exception ex) { ModDiagnostics.LogCaught("TacticalTheme.Click", ex); }
                    onClick();
                });
            }

            TacticalHoverFX fx = go.AddComponent<TacticalHoverFX>();
            fx.TargetBg = bg;
            fx.TargetBorder = border;
            fx.NormalBg = normalBg;
            fx.HoverBg = hoverBg;
            fx.PressBg = pressBg;
            fx.NormalBorder = borderCol;
            fx.HoverBorder = style == TacticalButtonStyle.PrimaryOrange ? AccentOrangeHot : BorderFocus;

            return btn;
        }

        private static void ResolveButtonPalette(
            TacticalButtonStyle style,
            out Color normalBg,
            out Color hoverBg,
            out Color pressBg,
            out Color borderCol,
            out Color textCol)
        {
            switch (style)
            {
                case TacticalButtonStyle.PrimaryOrange:
                    normalBg  = AccentOrange;
                    hoverBg   = AccentOrangeHot;
                    pressBg   = new Color(0.76f, 0.30f, 0.08f, 1f);
                    borderCol = new Color(1f, 0.56f, 0.32f, 0.55f);
                    textCol   = new Color(0.06f, 0.06f, 0.07f, 1f);
                    break;
                case TacticalButtonStyle.Selected:
                    normalBg  = BgSelected;
                    hoverBg   = new Color(0.20f, 0.23f, 0.27f, 0.98f);
                    pressBg   = BgCard;
                    borderCol = BorderFocus;
                    textCol   = TextPrimary;
                    break;
                case TacticalButtonStyle.Tab:
                    normalBg  = new Color(0f, 0f, 0f, 0f);
                    hoverBg   = new Color(0.13f, 0.15f, 0.18f, 0.72f);
                    pressBg   = BgSelected;
                    borderCol = new Color(0f, 0f, 0f, 0f);
                    textCol   = TextSecondary;
                    break;
                case TacticalButtonStyle.TabActive:
                    normalBg  = new Color(0.165f, 0.188f, 0.220f, 0.96f);
                    hoverBg   = new Color(0.190f, 0.215f, 0.250f, 0.98f);
                    pressBg   = BgSelected;
                    borderCol = BorderSubtle;
                    textCol   = TextPrimary;
                    break;
                case TacticalButtonStyle.Danger:
                    normalBg  = new Color(0.20f, 0.085f, 0.085f, 0.94f);
                    hoverBg   = new Color(0.32f, 0.12f, 0.12f, 0.98f);
                    pressBg   = new Color(0.16f, 0.07f, 0.07f, 0.98f);
                    borderCol = new Color(0.78f, 0.28f, 0.26f, 0.65f);
                    textCol   = new Color(0.96f, 0.68f, 0.66f, 1f);
                    break;
                case TacticalButtonStyle.Ghost:
                    normalBg  = new Color(0.08f, 0.095f, 0.115f, 0.55f);
                    hoverBg   = new Color(0.14f, 0.16f, 0.19f, 0.85f);
                    pressBg   = BgSelected;
                    borderCol = BorderHairline;
                    textCol   = TextSecondary;
                    break;
                default: // Secondary
                    normalBg  = BgCard;
                    hoverBg   = BgHover;
                    pressBg   = new Color(0.08f, 0.09f, 0.11f, 0.98f);
                    borderCol = BorderSubtle;
                    textCol   = TextPrimary;
                    break;
            }
        }

        /// <summary>
        /// Restyles an existing UIKit button into the unified matte tactical aesthetic.
        /// </summary>
        public static void RestyleUIKitButton(Button btn, TacticalButtonStyle style, Color? customTextColor = null)
        {
            if (btn == null) return;
            Color normalBg, hoverBg, pressBg, borderCol, textCol;
            ResolveButtonPalette(style, out normalBg, out hoverBg, out pressBg, out borderCol, out textCol);
            if (customTextColor.HasValue) textCol = customTextColor.Value;

            Image bg = btn.GetComponent<Image>();
            if (bg != null)
            {
                bg.sprite = WhiteSprite;
                bg.color = normalBg;
            }

            Transform existingBorder = btn.transform.Find("Border");
            Image borderImg = existingBorder != null ? existingBorder.GetComponent<Image>() : null;
            if (borderImg == null && borderCol.a > 0.01f)
            {
                borderImg = AddBorder(btn.transform, borderCol);
            }
            else if (borderImg != null)
            {
                borderImg.color = borderCol;
            }

            Text[] texts = btn.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null) texts[i].color = textCol;
            }

            // Harmonize vanilla UIKit button child graphics:
            // - Hide narrow vertical vanilla accent stripes (e.g., green bar on Pause Resume / yellow bar on Main Menu Play)
            //   so they never clash with PrimaryOrange or TacticalTheme hairlines.
            // - Tint small vector icons (play arrow, gear, exit) to match textCol for consistent contrast.
            Image[] childImgs = btn.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < childImgs.Length; i++)
            {
                Image ci = childImgs[i];
                if (ci == null || ci == bg || ci == borderImg) continue;
                string cn = ci.gameObject.name ?? "";
                RectTransform crt = ci.rectTransform;
                bool isNarrowStripe = (crt != null && crt.sizeDelta.x > 0f && crt.sizeDelta.x <= 8f)
                    || cn.Equals("Accent", StringComparison.OrdinalIgnoreCase)
                    || cn.Equals("Bar", StringComparison.OrdinalIgnoreCase)
                    || cn.Equals("Stripe", StringComparison.OrdinalIgnoreCase);
                if (isNarrowStripe)
                {
                    if (style == TacticalButtonStyle.PrimaryOrange)
                        ci.gameObject.SetActive(false);
                    else if (style == TacticalButtonStyle.Danger)
                        ci.color = AccentNegative;
                    else
                        ci.color = BorderFocus;
                }
                else if (crt != null && crt.sizeDelta.x <= 44f && crt.sizeDelta.y <= 44f)
                {
                    ci.color = textCol;
                }
            }

            btn.transition = Selectable.Transition.None;
            TacticalHoverFX fx = btn.GetComponent<TacticalHoverFX>();
            if (fx == null) fx = btn.gameObject.AddComponent<TacticalHoverFX>();
            fx.TargetBg = bg;
            fx.TargetBorder = borderImg;
            fx.NormalBg = normalBg;
            fx.HoverBg = hoverBg;
            fx.PressBg = pressBg;
            fx.NormalBorder = borderCol;
            fx.HoverBorder = style == TacticalButtonStyle.PrimaryOrange ? AccentOrangeHot : BorderFocus;
        }

        public static float CreateSectionHeader(Transform parent, float y, float width, string title, float leftPad = 10f)
        {
            Text lbl = CreateText(parent, title, 11, TextSecondary, TextAnchor.MiddleLeft, bold: true);
            Place(lbl.rectTransform, new Vector2(0f, 1f), new Vector2(leftPad, y), new Vector2(width, 18f));

            Image line = CreateHairline(parent, "SecLine", BorderHairline);
            Place(line.rectTransform, new Vector2(0f, 1f), new Vector2(leftPad, y - 19f), new Vector2(width, 1f));
            return y - 26f;
        }

        /// <summary>
        /// Compact sleek horizontal switch matching reference "Simple Mode [On]" toggle.
        /// </summary>
        public static Button CreateCompactSwitch(Transform parent, bool isOn, Action<bool> onToggle)
        {
            var go = new GameObject("TacticalSwitch", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            Image track = go.GetComponent<Image>();
            track.sprite = WhiteSprite;
            track.color = isOn ? new Color(0.22f, 0.44f, 0.32f, 0.92f) : new Color(0.14f, 0.16f, 0.19f, 0.95f);
            AddBorder(go.transform, isOn ? AccentPositive : BorderSubtle);

            Image knob = CreatePanel(go.transform, "Knob", isOn ? TextPrimary : TextSecondary, null, raycast: false);
            knob.rectTransform.anchorMin = new Vector2(isOn ? 1f : 0f, 0.5f);
            knob.rectTransform.anchorMax = new Vector2(isOn ? 1f : 0f, 0.5f);
            knob.rectTransform.pivot = new Vector2(isOn ? 1f : 0f, 0.5f);
            knob.rectTransform.anchoredPosition = new Vector2(isOn ? -2f : 2f, 0f);
            knob.rectTransform.sizeDelta = new Vector2(18f, 14f);

            Button btn = go.GetComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() =>
            {
                try { UISound.Click(); } catch (Exception ex) { ModDiagnostics.LogCaught("TacticalTheme.Click", ex); }
                onToggle?.Invoke(!isOn);
            });
            return btn;
        }

        public static InputField CreateInputField(Transform parent, string initialText, string placeholderText, float width, float height, int fontSize = 12)
        {
            Image bg = CreatePanel(parent, "InputField", BgInput, BorderSubtle, raycast: true);
            bg.rectTransform.sizeDelta = new Vector2(width, height);

            Text ph = CreateText(bg.transform, placeholderText, fontSize, TextMuted, TextAnchor.MiddleLeft, false);
            Fill(ph.rectTransform, 8f, 0f, 8f, 0f);

            Text txt = CreateText(bg.transform, initialText ?? "", fontSize, TextPrimary, TextAnchor.MiddleLeft, false);
            txt.supportRichText = false;
            Fill(txt.rectTransform, 8f, 0f, 8f, 0f);

            InputField input = bg.gameObject.AddComponent<InputField>();
            input.targetGraphic = bg;
            input.textComponent = txt;
            input.placeholder = ph;
            input.text = initialText ?? "";
            input.caretColor = AccentOrange;
            input.selectionColor = new Color(0.91f, 0.39f, 0.13f, 0.35f);
            return input;
        }

        public static RectTransform CreateScrollView(Transform parent, string name, Vector2 anchor, Vector2 pos, Vector2 size, Color? bgColor = null)
        {
            Image vp = CreatePanel(parent, name, bgColor ?? new Color(0.055f, 0.064f, 0.078f, 0.70f), BorderHairline, raycast: true);
            Place(vp.rectTransform, anchor, pos, size);

            RectTransform maskHost = UIKit.Node(vp.transform, name + "_Viewport");
            Fill(maskHost, 0f, 0f, 8f, 0f);
            maskHost.gameObject.AddComponent<RectMask2D>();
            Image maskImg = maskHost.gameObject.AddComponent<Image>();
            maskImg.color = new Color(0f, 0f, 0f, 0f);
            maskImg.raycastTarget = true;

            RectTransform content = UIKit.Node(maskHost, name + "_Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;

            ScrollRect sr = vp.gameObject.AddComponent<ScrollRect>();
            sr.content = content;
            sr.viewport = maskHost;
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 48f;
            sr.inertia = true;

            Image bg = content.gameObject.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0f);
            bg.raycastTarget = true;

            AttachVerticalScrollbar(sr, vp.rectTransform);
            return content;
        }

        /// <summary>
        /// Attaches a sleek 4px matte-graphite vertical scrollbar with a subtle steel/orange thumb.
        /// Automatically hides itself if the list fits without scrolling.
        /// </summary>
        public static Scrollbar AttachVerticalScrollbar(ScrollRect sr, RectTransform host)
        {
            if (sr == null || host == null) return null;

            Image track = CreatePanel(host, "ScrollbarV", new Color(0.08f, 0.095f, 0.115f, 0.78f), null, raycast: true);
            RectTransform trt = track.rectTransform;
            trt.anchorMin = new Vector2(1f, 0f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.pivot = new Vector2(1f, 0.5f);
            trt.offsetMin = new Vector2(-6f, 4f);
            trt.offsetMax = new Vector2(-2f, -4f);

            RectTransform slideArea = UIKit.Node(track.transform, "SlidingArea");
            Fill(slideArea, 0f, 2f, 0f, 2f);

            Image handle = CreatePanel(slideArea, "Handle", new Color(0.52f, 0.58f, 0.66f, 0.96f), null, raycast: true);
            Fill(handle.rectTransform);

            Scrollbar sb = track.gameObject.AddComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.handleRect = handle.rectTransform;
            sb.targetGraphic = handle;
            sb.transition = Selectable.Transition.ColorTint;
            ColorBlock cb = sb.colors;
            cb.normalColor = new Color(0.52f, 0.58f, 0.66f, 0.96f);
            cb.highlightedColor = AccentOrange;
            cb.pressedColor = AccentOrangeHot;
            cb.selectedColor = AccentOrange;
            sb.colors = cb;

            sr.verticalScrollbar = sb;
            sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            sr.verticalScrollbarSpacing = 2f;
            return sb;
        }

        // =====================================================================
        // 4. SHARED ZERO-GC IMGUI HUD HELPERS (Unified across ALL 13+ HUDs!)
        // =====================================================================
        public static Texture2D ImGuiPixel
        {
            get
            {
                if (sImGuiPixel == null)
                {
                    sImGuiPixel = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                    sImGuiPixel.SetPixel(0, 0, Color.white);
                    sImGuiPixel.Apply();
                }
                return sImGuiPixel;
            }
        }

        public static GUIStyle GetHudStyle(TextAnchor align, int fontSize = 11, bool bold = true)
        {
            if (sHudLabelLeft == null)
            {
                sHudLabelLeft = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
                sHudLabelCenter = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                sHudLabelRight = new GUIStyle(GUI.skin.label) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
            }
            GUIStyle st = align == TextAnchor.MiddleCenter ? sHudLabelCenter
                : (align == TextAnchor.MiddleRight ? sHudLabelRight : sHudLabelLeft);
            st.fontSize = fontSize;
            st.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            return st;
        }

        /// <summary>
        /// Draws a crisp matte graphite tactical HUD box with 1px hairline border and optional left accent bar (0 GC).
        /// </summary>
        public static void DrawHudPanel(Rect r, Color? leftAccent = null, float bgAlpha = 0.84f)
        {
            Texture2D px = ImGuiPixel;
            Color prev = GUI.color;

            GUI.color = new Color(0.067f, 0.078f, 0.094f, bgAlpha);
            GUI.DrawTexture(r, px);

            GUI.color = new Color(0.20f, 0.23f, 0.27f, 0.85f);
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, 1f), px);
            GUI.DrawTexture(new Rect(r.x, r.y + r.height - 1f, r.width, 1f), px);
            GUI.DrawTexture(new Rect(r.x, r.y, 1f, r.height), px);
            GUI.DrawTexture(new Rect(r.x + r.width - 1f, r.y, 1f, r.height), px);

            if (leftAccent.HasValue)
            {
                GUI.color = leftAccent.Value;
                GUI.DrawTexture(new Rect(r.x, r.y, 2.5f, r.height), px);
            }

            GUI.color = prev;
        }

        public static void DrawHudChip(Rect r, string text, Color textColor, Color? accentBar = null, TextAnchor align = TextAnchor.MiddleCenter, int fontSize = 11)
        {
            DrawHudPanel(r, accentBar, 0.84f);
            GUIStyle st = GetHudStyle(align, fontSize, true);
            st.normal.textColor = textColor;
            Rect inner = new Rect(r.x + (accentBar.HasValue ? 7f : 4f), r.y, r.width - 10f, r.height);
            GUI.Label(inner, text, st);
        }

        public static void DrawHudBar(Rect r, float fill01, Color fillColor)
        {
            Texture2D px = ImGuiPixel;
            Color prev = GUI.color;
            GUI.color = new Color(0.14f, 0.16f, 0.19f, 0.90f);
            GUI.DrawTexture(r, px);
            float w = Mathf.Clamp01(fill01) * r.width;
            if (w > 0.5f)
            {
                GUI.color = fillColor;
                GUI.DrawTexture(new Rect(r.x, r.y, w, r.height), px);
            }
            GUI.color = prev;
        }
    }

    /// <summary>
    /// Smooth tactile hover &amp; press transition on any tactical UI button/tile (0 allocations).
    /// </summary>
    public sealed class TacticalHoverFX : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        public Image TargetBg;
        public Image TargetBorder;
        public Color NormalBg;
        public Color HoverBg;
        public Color PressBg;
        public Color NormalBorder;
        public Color HoverBorder;

        private bool hovered;
        private bool pressed;

        public void OnPointerEnter(PointerEventData eventData)
        {
            hovered = true;
            ApplyImmediate();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            hovered = false;
            pressed = false;
            ApplyImmediate();
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            pressed = true;
            ApplyImmediate();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            pressed = false;
            ApplyImmediate();
        }

        private void ApplyImmediate()
        {
            if (TargetBg != null)
            {
                TargetBg.color = pressed ? PressBg : (hovered ? HoverBg : NormalBg);
            }
            if (TargetBorder != null)
            {
                TargetBorder.color = hovered ? HoverBorder : NormalBorder;
            }
        }
    }

    /// <summary>
    /// Lightweight smooth fade-in on window/drawer reveal.
    /// </summary>
    public sealed class TacticalCanvasFade : MonoBehaviour
    {
        private CanvasGroup cg;
        private float alpha;

        private void OnEnable()
        {
            cg = GetComponent<CanvasGroup>();
            if (cg == null) cg = gameObject.AddComponent<CanvasGroup>();
            alpha = 0f;
            cg.alpha = 0f;
        }

        private void Update()
        {
            if (cg == null || alpha >= 1f) return;
            alpha = Mathf.MoveTowards(alpha, 1f, Mathf.Min(Time.unscaledDeltaTime, 0.05f) * 8.5f);
            float inv = 1f - alpha;
            cg.alpha = 1f - inv * inv;
        }
    }
}
