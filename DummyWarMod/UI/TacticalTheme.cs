using System;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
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
    /// FIELD OPS: the shared presentation system for DummyWarMod.
    /// Warm charcoal surfaces, crisp rectangular edges, sand-colored action/focus, legible neutral text.
    /// Green, red and amber are reserved for semantic state; common component names remain API-compatible.
    /// Cached sprites, typeface and zero-GC IMGUI primitives keep the interface unobtrusive during play.
    /// </summary>
    public static class TacticalTheme
    {
        // =====================================================================
        // 1. COLOR TOKENS (OPERATOR Matte Charcoal + Sand-Gold Design System)
        // =====================================================================
        public static readonly Color BgVoid             = new Color(0.067f, 0.075f, 0.063f, 1.00f); // #111310
        public static readonly Color BgBenchVoid        = new Color(0.075f, 0.086f, 0.063f, 1.00f); // #131610
        public static readonly Color BgBenchDrawer      = new Color(0.106f, 0.118f, 0.098f, 0.98f); // #1B1E19
        public static readonly Color BgDock             = new Color(0.106f, 0.118f, 0.098f, 1.00f); // #1B1E19
        public static readonly Color BgPanelOpaque      = new Color(0.125f, 0.133f, 0.118f, 1.00f); // #20221E
        public static readonly Color BgPanel            = new Color(0.133f, 0.141f, 0.125f, 0.99f); // #222420
        public static readonly Color BgPanelSoft        = new Color(0.125f, 0.133f, 0.118f, 0.94f); // #20221E
        public static readonly Color BgCard             = new Color(0.161f, 0.169f, 0.149f, 0.99f); // #292B26
        public static readonly Color BgCardTranslucent  = new Color(0.161f, 0.169f, 0.149f, 0.96f); // #292B26
        public static readonly Color BgThumbWell        = new Color(0.114f, 0.122f, 0.106f, 1.00f); // #1D1F1B
        public static readonly Color BgHover            = new Color(0.208f, 0.224f, 0.188f, 1.00f); // #353930
        public static readonly Color BgSelected         = new Color(0.224f, 0.227f, 0.180f, 1.00f); // #393A2E
        public static readonly Color BgInput            = new Color(0.090f, 0.098f, 0.082f, 0.99f); // #171915

        public static readonly Color BorderSubtle       = new Color(0.337f, 0.353f, 0.314f, 0.92f); // #565A50
        public static readonly Color BorderHairline     = new Color(0.231f, 0.247f, 0.212f, 0.92f); // #3B3F36
        public static readonly Color BorderFocus        = new Color(0.725f, 0.675f, 0.510f, 1.00f); // #B9AC82

        public static readonly Color TextPrimary        = new Color(0.925f, 0.922f, 0.882f, 1.00f); // #ECEBE1
        public static readonly Color TextSecondary      = new Color(0.761f, 0.765f, 0.718f, 1.00f); // #C2C3B7
        public static readonly Color TextMuted          = new Color(0.608f, 0.620f, 0.569f, 1.00f); // #9B9E91
        public static readonly Color TextOnGold         = new Color(0.125f, 0.133f, 0.098f, 1.00f); // #202219

        // Legacy semantic token names are retained for existing screens.
        public static readonly Color AccentGold         = new Color(0.725f, 0.675f, 0.510f, 1.00f); // #B9AC82
        public static readonly Color AccentGoldHot      = new Color(0.816f, 0.769f, 0.608f, 1.00f); // #D0C49B
        public static readonly Color AccentGoldDim      = new Color(0.725f, 0.675f, 0.510f, 0.18f); // #B9AC82
        public static readonly Color AccentOrange       = new Color(0.725f, 0.675f, 0.510f, 1.00f); // #B9AC82
        public static readonly Color AccentOrangeHot    = new Color(0.816f, 0.769f, 0.608f, 1.00f); // #D0C49B
        public static readonly Color AccentOrangeDim    = new Color(0.725f, 0.675f, 0.510f, 0.18f); // #B9AC82
        public static readonly Color AccentBrass        = new Color(0.780f, 0.659f, 0.431f, 1.00f); // #C7A86E
        public static readonly Color AccentBrassDim     = new Color(0.780f, 0.659f, 0.431f, 0.17f); // #C7A86E
        public static readonly Color AccentSnapGreen    = new Color(0.616f, 0.710f, 0.553f, 1.00f); // #9DB58D
        public static readonly Color AccentEyeBlue      = new Color(0.569f, 0.663f, 0.718f, 1.00f); // #91A9B7
        public static readonly Color AccentCoral        = new Color(0.835f, 0.604f, 0.533f, 1.00f); // #D59A88
        public static readonly Color AccentWarning      = new Color(0.839f, 0.694f, 0.463f, 1.00f); // #D6B176
        public static readonly Color AccentPositive     = new Color(0.616f, 0.710f, 0.553f, 1.00f); // #9DB58D
        public static readonly Color AccentPosDim       = new Color(0.616f, 0.710f, 0.553f, 0.19f); // #9DB58D
        public static readonly Color AccentNegative     = new Color(0.835f, 0.549f, 0.510f, 1.00f); // #D58C82
        public static readonly Color AccentNegDim       = new Color(0.835f, 0.549f, 0.510f, 0.19f); // #D58C82
        public static readonly Color AccentSteel        = new Color(0.706f, 0.741f, 0.729f, 1.00f); // #B4BDBA
        public static readonly Color AccentSteelDim     = new Color(0.706f, 0.741f, 0.729f, 0.18f); // #B4BDBA
        public static readonly Color BarTrack           = new Color(0.231f, 0.247f, 0.212f, 0.96f); // #3B3F36
        public static readonly Color BarFillNeutral     = new Color(0.796f, 0.812f, 0.757f, 0.98f); // #CBCFC1

        // =====================================================================
        // 2. PROCEDURAL CRISP SPRITES & TEXTURES (Cached once, 0 ongoing GC)
        // =====================================================================
        private static Sprite sWhiteSprite;
        private static Sprite sBorderFrameSprite;
        private static Sprite sBorderOutlineSprite;
        private static Sprite sDashedBorderSprite;
        private static Sprite sCornerCheckSprite;
        private static Sprite sDotSprite;
        private static Texture2D sLeftScrimTex;
        private static Texture2D sRightScrimTex;
        private static Texture2D sImGuiPixel;

        private static GUIStyle sHudLabelLeft;
        private static GUIStyle sHudLabelCenter;
        private static GUIStyle sHudLabelRight;

        private static Sprite sRoundedSprite;
        private static Sprite sRoundedOutlineSprite;

        /// <summary>Compatibility sprite for external callers; FIELD OPS surfaces now use square fills.</summary>
        public static Sprite RoundedSprite
        {
            get
            {
                if (sRoundedSprite == null || sRoundedSprite.texture == null)
                {
                    DestroySpriteAndTexture(ref sRoundedSprite);
                    sRoundedSprite = BuildRounded(outline: false);
                }
                return sRoundedSprite;
            }
        }

        private static Sprite RoundedOutlineSprite
        {
            get
            {
                if (sRoundedOutlineSprite == null || sRoundedOutlineSprite.texture == null)
                {
                    DestroySpriteAndTexture(ref sRoundedOutlineSprite);
                    sRoundedOutlineSprite = BuildRounded(outline: true);
                }
                return sRoundedOutlineSprite;
            }
        }

        private static Sprite BuildRounded(bool outline)
        {
            const int S = 24;
            const float Radius = 1f;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            var px = new Color32[S * S];
            const float Inner = S * 0.5f - Radius;
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float qx = Mathf.Abs(x + 0.5f - S * 0.5f) - Inner;
                    float qy = Mathf.Abs(y + 0.5f - S * 0.5f) - Inner;
                    float ox = Mathf.Max(qx, 0f), oy = Mathf.Max(qy, 0f);
                    float d = Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - Radius;
                    float a = Mathf.Clamp01(0.5f - d);
                    if (outline) a -= Mathf.Clamp01(0.5f - (d + 1.15f));
                    px[y * S + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            Sprite s = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(9, 9, 9, 9));
            s.hideFlags = HideFlags.HideAndDontSave;
            return s;
        }

        // The name is retained for compatibility with the original builder, but the geometry is rectangular.
        private static void Round(Image img)
        {
            img.sprite = WhiteSprite;
            img.type = Image.Type.Simple;
        }

        public struct NavItem
        {
            public string Title;
            public string Hint;
        }

        /// <summary>
        /// Shared window: section list on the left, page title and content on the right.
        /// Returns the window; page content starts at x = NavWidth + 20, y = -84.
        /// </summary>
        public const float NavWidth = 232f;

        public static Image CreateNavWindow(Transform parent, string name, string appTitle, NavItem[] items, int selected,
            Action<int> onSelect, Action onClose, string closeHint, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            Image win = CreatePanel(parent, name, BgPanelOpaque, BorderSubtle, raycast: true);
            Place(win.rectTransform, anchor, pos, size);
            win.gameObject.AddComponent<TacticalCanvasFade>();

            Image nav = CreatePanel(win.transform, "Nav", BgDock, null, raycast: false);
            Place(nav.rectTransform, new Vector2(0f, 1f), new Vector2(8f, -8f), new Vector2(NavWidth - 8f, size.y - 16f));

            Place(CreateText(nav.transform, "DUMMYWAR", 22, TextPrimary, TextAnchor.MiddleLeft, true).rectTransform,
                new Vector2(0f, 1f), new Vector2(14f, -14f), new Vector2(192f, 30f));
            Place(CreateText(nav.transform, appTitle, 12, TextMuted, TextAnchor.MiddleLeft, false).rectTransform,
                new Vector2(0f, 1f), new Vector2(14f, -44f), new Vector2(192f, 20f));
            Image navRule = CreateHairline(nav.transform, "NavHeadingRule", BorderSubtle);
            Place(navRule.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -70f), new Vector2(NavWidth - 32f, 1f));
            Image split = CreateHairline(win.transform, "NavDivider", BorderHairline);
            Place(split.rectTransform, new Vector2(0f, 1f), new Vector2(NavWidth + 2f, -12f), new Vector2(1f, size.y - 24f));

            for (int i = 0; i < items.Length; i++)
            {
                int idx = i;
                bool on = i == selected;
                Button b = CreateButton(nav.transform, "", on ? TacticalButtonStyle.Selected : TacticalButtonStyle.Tab, () => onSelect(idx), objName: "Nav_" + i);
                Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f, -80f - i * 60f), new Vector2(NavWidth - 24f, 54f));
                Place(CreateText(b.transform, (i + 1).ToString("00"), 12, on ? AccentGold : TextMuted, TextAnchor.MiddleLeft, true).rectTransform,
                    new Vector2(0f, 1f), new Vector2(10f, -9f), new Vector2(25f, 20f));
                Place(CreateText(b.transform, items[i].Title, 16, on ? TextPrimary : TextSecondary, TextAnchor.MiddleLeft, on).rectTransform,
                    new Vector2(0f, 1f), new Vector2(36f, -7f), new Vector2(162f, 23f));
                Place(CreateText(b.transform, items[i].Hint, 12, TextMuted, TextAnchor.UpperLeft, false, wrap: true).rectTransform,
                    new Vector2(0f, 1f), new Vector2(36f, -30f), new Vector2(162f, 21f));
            }

            Button close = CreateButton(nav.transform, "Закрыть  [" + closeHint + "]", TacticalButtonStyle.Secondary, onClose, 13, bold: true, objName: "Nav_Close");
            Place((RectTransform)close.transform, new Vector2(0f, 0f), new Vector2(8f, 8f), new Vector2(NavWidth - 24f, 42f));

            if (selected >= 0 && selected < items.Length)
            {
                Place(CreateText(win.transform, items[selected].Title, 26, TextPrimary, TextAnchor.MiddleLeft, true).rectTransform,
                    new Vector2(0f, 1f), new Vector2(NavWidth + 22f, -16f), new Vector2(520f, 34f));
                Place(CreateText(win.transform, items[selected].Hint, 14, TextSecondary, TextAnchor.MiddleLeft).rectTransform,
                    new Vector2(0f, 1f), new Vector2(NavWidth + 22f, -46f), new Vector2(520f, 24f));
                Image headingRule = CreateHairline(win.transform, "PageHeadingRule", BorderHairline);
                Place(headingRule.rectTransform, new Vector2(0f, 1f), new Vector2(NavWidth + 20f, -75f),
                    new Vector2(Mathf.Max(1f, size.x - NavWidth - 36f), 1f));
            }
            return win;
        }

        public static Sprite WhiteSprite
        {
            get
            {
                if (sWhiteSprite == null || sWhiteSprite.texture == null)
                {
                    DestroySpriteAndTexture(ref sWhiteSprite);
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
                if (sBorderOutlineSprite == null || sBorderOutlineSprite.texture == null)
                {
                    DestroySpriteAndTexture(ref sBorderOutlineSprite);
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
                if (sBorderFrameSprite == null || sBorderFrameSprite.texture == null)
                {
                    DestroySpriteAndTexture(ref sBorderFrameSprite);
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

        /// <summary>
        /// Crisp 9-sliced dashed tactical border sprite for 2D-to-3D body-zone highlight boxes (OPERATOR style).
        /// </summary>
        public static Sprite DashedBorderSprite
        {
            get
            {
                if (sDashedBorderSprite == null || sDashedBorderSprite.texture == null)
                {
                    DestroySpriteAndTexture(ref sDashedBorderSprite);
                    const int S = 32;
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
                            bool edgeY = y < 2 || y >= S - 2;
                            bool edgeX = x < 2 || x >= S - 2;
                            bool corner = (x < 6 || x >= S - 6) && (y < 6 || y >= S - 6);
                            bool dashX = ((x / 4) % 2) == 0;
                            bool dashY = ((y / 4) % 2) == 0;
                            bool on = (edgeY && (corner || dashX)) || (edgeX && (corner || dashY));
                            px[y * S + x] = on ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
                        }
                    }
                    tex.SetPixels32(px);
                    tex.Apply(false, false);
                    sDashedBorderSprite = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(6, 6, 6, 6));
                    sDashedBorderSprite.hideFlags = HideFlags.HideAndDontSave;
                }
                return sDashedBorderSprite;
            }
        }

        /// <summary>
        /// Top-right triangular Sand-Gold corner selection badge with dark checkmark (OPERATOR card style).
        /// </summary>
        public static Sprite CornerCheckSprite
        {
            get
            {
                if (sCornerCheckSprite == null || sCornerCheckSprite.texture == null)
                {
                    DestroySpriteAndTexture(ref sCornerCheckSprite);
                    const int S = 24;
                    var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
                    {
                        filterMode = FilterMode.Bilinear,
                        wrapMode = TextureWrapMode.Clamp,
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    var px = new Color32[S * S];
                    Color32 gold = new Color32(185, 172, 130, 255);
                    Color32 ink = new Color32(20, 20, 16, 255);
                    for (int y = 0; y < S; y++)
                    {
                        for (int x = 0; x < S; x++)
                        {
                            // Top-right corner triangle (Unity texture y=0 is bottom, y=S-1 is top)
                            if (x + y >= S - 1)
                            {
                                bool c1 = Math.Abs((x - 13) - (16 - y)) <= 1 && x >= 12 && x <= 16 && y >= 13 && y <= 17;
                                bool c2 = Math.Abs((x - 15) - (y - 14)) <= 1 && x >= 15 && x <= 21 && y >= 13 && y <= 20;
                                px[y * S + x] = (c1 || c2) ? ink : gold;
                            }
                            else
                            {
                                px[y * S + x] = new Color32(0, 0, 0, 0);
                            }
                        }
                    }
                    tex.SetPixels32(px);
                    tex.Apply(false, false);
                    sCornerCheckSprite = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(1f, 1f));
                    sCornerCheckSprite.hideFlags = HideFlags.HideAndDontSave;
                }
                return sCornerCheckSprite;
            }
        }

        public static Sprite CircleDotSprite
        {
            get
            {
                if (sDotSprite == null || sDotSprite.texture == null)
                {
                    DestroySpriteAndTexture(ref sDotSprite);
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
                var c = new Color32(8, 11, 16, (byte)Mathf.RoundToInt(a * 255f));
                px[x] = c;
                px[W + x] = c;
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static void DestroySpriteAndTexture(ref Sprite sprite)
        {
            if (sprite == null) return;
            Texture2D tex = sprite.texture;
            UnityEngine.Object.Destroy(sprite);
            sprite = null;
            if (tex != null) UnityEngine.Object.Destroy(tex);
        }

        private static void DestroyTexture(ref Texture2D tex)
        {
            if (tex == null) return;
            UnityEngine.Object.Destroy(tex);
            tex = null;
        }

        private static bool IsFiniteRect(Rect r)
        {
            return r.width > 0f && r.height > 0f
                && !float.IsNaN(r.x) && !float.IsInfinity(r.x)
                && !float.IsNaN(r.y) && !float.IsInfinity(r.y)
                && !float.IsNaN(r.width) && !float.IsInfinity(r.width)
                && !float.IsNaN(r.height) && !float.IsInfinity(r.height);
        }

        private static float SafeClamp01(float v, float fallback = 0f)
        {
            return (float.IsNaN(v) || float.IsInfinity(v)) ? fallback : Mathf.Clamp01(v);
        }

        public static void ClearCaches()
        {
            DestroySpriteAndTexture(ref sWhiteSprite);
            DestroySpriteAndTexture(ref sRoundedSprite);
            DestroySpriteAndTexture(ref sRoundedOutlineSprite);
            DestroySpriteAndTexture(ref sBorderFrameSprite);
            DestroySpriteAndTexture(ref sBorderOutlineSprite);
            DestroySpriteAndTexture(ref sDashedBorderSprite);
            DestroySpriteAndTexture(ref sCornerCheckSprite);
            DestroySpriteAndTexture(ref sDotSprite);
            DestroyTexture(ref sLeftScrimTex);
            DestroyTexture(ref sRightScrimTex);
            DestroyTexture(ref sImGuiPixel);
            sHudLabelLeft = null;
            sHudLabelCenter = null;
            sHudLabelRight = null;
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
            Round(img);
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

        private static Font sFieldOpsFont;
        private static bool sFontAttempted;

        private static Font FieldOpsFont
        {
            get
            {
                if (!sFontAttempted)
                {
                    sFontAttempted = true;
                    try
                    {
                        // Windows UI font has native Cyrillic; no external font or asset is shipped.
                        sFieldOpsFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial", "Segoe UI Symbol" }, 16);
                        if (sFieldOpsFont != null) sFieldOpsFont.hideFlags = HideFlags.HideAndDontSave;
                    }
                    catch (Exception ex) { ModDiagnostics.LogCaught("TacticalTheme.FieldOpsFont", ex); }
                }
                return sFieldOpsFont;
            }
        }

        /// <summary>Retains UIKit's setup then uses consistent UI typography on this interface only.</summary>
        public static void ApplyTypography(Transform root)
        {
            if (root == null) return;
            UIKit.ApplyFont(root);
            Font font = FieldOpsFont;
            if (font == null) return;
            foreach (Text text in root.GetComponentsInChildren<Text>(true))
                if (text != null) text.font = font;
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
            Font font = FieldOpsFont;
            if (font != null) lbl.font = font;
            lbl.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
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
            Round(bg);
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
                bar.rectTransform.anchoredPosition = new Vector2(0f, 0f);
                bar.rectTransform.sizeDelta = new Vector2(3f, -2f);
            }
            else if (style == TacticalButtonStyle.TabActive)
            {
                Image bar = CreateHairline(go.transform, "TabBar", AccentOrange);
                bar.rectTransform.anchorMin = new Vector2(0f, 0f);
                bar.rectTransform.anchorMax = new Vector2(1f, 0f);
                bar.rectTransform.pivot = new Vector2(0.5f, 0f);
                bar.rectTransform.anchoredPosition = Vector2.zero;
                bar.rectTransform.sizeDelta = new Vector2(-2f, 2f);
            }

            if (!string.IsNullOrEmpty(label))
            {
                Text txt = CreateText(go.transform, label, fontSize, textCol, align, bold || style == TacticalButtonStyle.PrimaryOrange || style == TacticalButtonStyle.TabActive, wrap: true);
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
                    normalBg  = AccentGold;
                    hoverBg   = AccentGoldHot;
                    pressBg   = new Color(0.620f, 0.573f, 0.431f, 1f);
                    borderCol = AccentGoldHot;
                    textCol   = TextOnGold;
                    break;
                case TacticalButtonStyle.Selected:
                    normalBg  = BgSelected;
                    hoverBg   = BgHover;
                    pressBg   = BgCard;
                    borderCol = BorderSubtle;
                    textCol   = TextPrimary;
                    break;
                case TacticalButtonStyle.Tab:
                    normalBg  = new Color(0f, 0f, 0f, 0f);
                    hoverBg   = BgHover;
                    pressBg   = BgSelected;
                    borderCol = new Color(0f, 0f, 0f, 0f);
                    textCol   = TextSecondary;
                    break;
                case TacticalButtonStyle.TabActive:
                    normalBg  = BgSelected;
                    hoverBg   = BgHover;
                    pressBg   = BgSelected;
                    borderCol = BorderSubtle;
                    textCol   = AccentGoldHot;
                    break;
                case TacticalButtonStyle.Danger:
                    normalBg  = new Color(0.22f, 0.14f, 0.13f, 1f);
                    hoverBg   = new Color(0.30f, 0.18f, 0.16f, 1f);
                    pressBg   = new Color(0.16f, 0.11f, 0.10f, 1f);
                    borderCol = AccentNegative;
                    textCol   = TextPrimary;
                    break;
                case TacticalButtonStyle.Ghost:
                    normalBg  = new Color(0.110f, 0.120f, 0.103f, 0.50f);
                    hoverBg   = BgHover;
                    pressBg   = BgSelected;
                    borderCol = BorderHairline;
                    textCol   = TextSecondary;
                    break;
                default: // Secondary
                    normalBg  = BgCard;
                    hoverBg   = BgHover;
                    pressBg   = BgInput;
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
                Round(bg);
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
            Text lbl = CreateText(parent, title, 13, TextPrimary, TextAnchor.MiddleLeft, bold: true);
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
            Round(track);
            track.color = isOn ? BgSelected : BgInput;
            AddBorder(go.transform, isOn ? AccentGold : BorderSubtle);

            Image knob = CreatePanel(go.transform, "Knob", isOn ? AccentGoldHot : TextMuted, null, raycast: false);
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
            input.caretColor = AccentGold;
            input.selectionColor = AccentGoldDim;
            return input;
        }

        public static RectTransform CreateScrollView(Transform parent, string name, Vector2 anchor, Vector2 pos, Vector2 size, Color? bgColor = null)
        {
            Image vp = CreatePanel(parent, name, bgColor ?? BgPanelOpaque, null, raycast: true);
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

            Image track = CreatePanel(host, "ScrollbarV", BarTrack, null, raycast: true);
            RectTransform trt = track.rectTransform;
            trt.anchorMin = new Vector2(1f, 0f);
            trt.anchorMax = new Vector2(1f, 1f);
            trt.pivot = new Vector2(1f, 0.5f);
            trt.offsetMin = new Vector2(-6f, 4f);
            trt.offsetMax = new Vector2(-2f, -4f);

            RectTransform slideArea = UIKit.Node(track.transform, "SlidingArea");
            Fill(slideArea, 0f, 2f, 0f, 2f);

            Image handle = CreatePanel(slideArea, "Handle", TextMuted, null, raycast: true);
            Fill(handle.rectTransform);

            Scrollbar sb = track.gameObject.AddComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.handleRect = handle.rectTransform;
            sb.targetGraphic = handle;
            sb.transition = Selectable.Transition.ColorTint;
            ColorBlock cb = sb.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = AccentOrange;
            cb.pressedColor = AccentOrangeHot;
            cb.selectedColor = AccentOrange;
            sb.colors = cb;

            sr.verticalScrollbar = sb;
            sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            sr.verticalScrollbarSpacing = 2f;
            return sb;
        }

        public static float CaptureScrollY(Transform root, string scrollObjName = null)
        {
            if (root == null) return 0f;
            ScrollRect[] rects = root.GetComponentsInChildren<ScrollRect>(true);
            for (int i = 0; i < rects.Length; i++)
            {
                ScrollRect sr = rects[i];
                if (sr == null || sr.content == null) continue;
                if (string.IsNullOrEmpty(scrollObjName) || string.Equals(sr.gameObject.name, scrollObjName, StringComparison.Ordinal))
                {
                    float y = sr.content.anchoredPosition.y;
                    return (float.IsNaN(y) || float.IsInfinity(y)) ? 0f : Mathf.Max(0f, y);
                }
            }
            return 0f;
        }

        public static void RestoreScrollY(RectTransform content, float savedY)
        {
            if (content == null) return;
            ScrollRect sr = content.GetComponentInParent<ScrollRect>();
            if (sr == null) return;
            Canvas.ForceUpdateCanvases();
            RectTransform vp = sr.viewport != null ? sr.viewport : (RectTransform)sr.transform;
            float vpH = vp != null ? vp.rect.height : 0f;
            float contentH = content.sizeDelta.y > 0.5f ? content.sizeDelta.y : content.rect.height;
            float clamped = ArsenalUiModel.ClampScrollOffsetY(savedY, contentH, vpH);
            content.anchoredPosition = new Vector2(content.anchoredPosition.x, clamped);
            sr.velocity = Vector2.zero;

            ScrollPositionKeeper keeper = sr.gameObject.GetComponent<ScrollPositionKeeper>();
            if (keeper == null) keeper = sr.gameObject.AddComponent<ScrollPositionKeeper>();
            keeper.Arm(sr, content, clamped);
        }

        /// <summary>
        /// Renders a bottom-centered OPERATOR keycap legend strip: [LMB] Вращать   [WHEEL] Зум ...
        /// </summary>
        public static RectTransform CreateKeycapLegend(Transform parent, string[] keyPairs, Vector2 anchorPos)
        {
            float totalW = 0f;
            float[] itemW = new float[keyPairs.Length / 2];
            for (int i = 0; i < itemW.Length; i++)
            {
                string key = keyPairs[i * 2] ?? "";
                string desc = keyPairs[i * 2 + 1] ?? "";
                float kw = Mathf.Max(38f, key.Length * 7.8f + 14f);
                float dw = desc.Length * 7.4f + 16f;
                itemW[i] = kw + dw;
                totalW += itemW[i] + 10f;
            }

            Image pillBg = CreatePanel(parent, "KeycapLegend", BgPanel, BorderHairline, raycast: false);
            RectTransform strip = pillBg.rectTransform;
            strip.anchorMin = new Vector2(0.5f, 0f);
            strip.anchorMax = new Vector2(0.5f, 0f);
            strip.pivot = new Vector2(0.5f, 0f);
            strip.anchoredPosition = anchorPos;
            strip.sizeDelta = new Vector2(totalW + 24f, 32f);

            float x = -totalW * 0.5f + 5f;
            for (int i = 0; i < itemW.Length; i++)
            {
                string key = keyPairs[i * 2] ?? "";
                string desc = keyPairs[i * 2 + 1] ?? "";
                float kw = Mathf.Max(38f, key.Length * 7.8f + 14f);
                float dw = desc.Length * 7.4f + 16f;

                Image cap = CreatePanel(strip, "Key_" + key, BgCard, BorderSubtle, raycast: false);
                Place(cap.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(x + kw * 0.5f, 0f), new Vector2(kw, 22f));
                Text kt = CreateText(cap.transform, key, 12, TextPrimary, TextAnchor.MiddleCenter, bold: true);
                Fill(kt.rectTransform);

                Text dt = CreateText(strip, desc, 12, TextSecondary, TextAnchor.MiddleLeft, bold: false);
                Place(dt.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(x + kw + 6f + dw * 0.5f, 0f), new Vector2(dw, 22f));
                x += itemW[i] + 10f;
            }
            return strip;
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
            if (sHudLabelLeft == null || sHudLabelCenter == null || sHudLabelRight == null)
            {
                GUIStyle baseStyle = GUI.skin != null ? GUI.skin.label : new GUIStyle();
                sHudLabelLeft = new GUIStyle(baseStyle) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
                sHudLabelCenter = new GUIStyle(baseStyle) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                sHudLabelRight = new GUIStyle(baseStyle) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
                Font font = FieldOpsFont;
                if (font != null)
                {
                    sHudLabelLeft.font = font;
                    sHudLabelCenter.font = font;
                    sHudLabelRight.font = font;
                }
            }
            GUIStyle st = align == TextAnchor.MiddleCenter ? sHudLabelCenter
                : (align == TextAnchor.MiddleRight ? sHudLabelRight : sHudLabelLeft);
            st.fontSize = fontSize > 0 ? fontSize : 11;
            st.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            return st;
        }

        /// <summary>
        /// Draws a crisp matte graphite tactical HUD box with 1px hairline border and optional left accent bar (0 GC).
        /// </summary>
        public static void DrawHudPanel(Rect r, Color? leftAccent = null, float bgAlpha = 0.90f)
        {
            if (!IsFiniteRect(r)) return;
            Texture2D px = ImGuiPixel;
            if (px == null) return;
            Color prev = GUI.color;

            GUI.color = new Color(BgPanelOpaque.r, BgPanelOpaque.g, BgPanelOpaque.b, SafeClamp01(bgAlpha, 0.90f));
            GUI.DrawTexture(r, px);
            if (r.width >= 2f && r.height >= 2f)
            {
                GUI.color = BorderHairline;
                GUI.DrawTexture(new Rect(r.x, r.y, r.width, 1f), px);
                GUI.DrawTexture(new Rect(r.x, r.yMax - 1f, r.width, 1f), px);
                GUI.DrawTexture(new Rect(r.x, r.y, 1f, r.height), px);
                GUI.DrawTexture(new Rect(r.xMax - 1f, r.y, 1f, r.height), px);
            }

            if (leftAccent.HasValue && r.width >= 3f && r.height >= 4f)
            {
                GUI.color = leftAccent.Value;
                GUI.DrawTexture(new Rect(r.x, r.y + 1f, 2f, r.height - 2f), px);
            }

            GUI.color = prev;
        }

        public static void DrawHudChip(Rect r, string text, Color textColor, Color? accentBar = null, TextAnchor align = TextAnchor.MiddleCenter, int fontSize = 11)
        {
            if (!IsFiniteRect(r)) return;
            DrawHudPanel(r, accentBar, 0.90f);
            GUIStyle st = GetHudStyle(align, fontSize, true);
            string safeText = text ?? "";
            Rect inner = new Rect(r.x + (accentBar.HasValue ? 7f : 4f), r.y, Mathf.Max(0f, r.width - 10f), r.height);
            st.normal.textColor = new Color(0f, 0f, 0f, 0.78f);
            GUI.Label(new Rect(inner.x + 1f, inner.y + 1f, inner.width, inner.height), safeText, st);
            st.normal.textColor = textColor;
            GUI.Label(inner, safeText, st);
        }

        public static void DrawHudBar(Rect r, float fill01, Color fillColor)
        {
            if (!IsFiniteRect(r)) return;
            Texture2D px = ImGuiPixel;
            if (px == null) return;
            Color prev = GUI.color;
            GUI.color = BarTrack;
            GUI.DrawTexture(r, px);
            float w = SafeClamp01(fill01, 0f) * r.width;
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
        private Button button;
        private bool wasInteractable = true;
        private Text[] disabledLabels;
        private Color[] enabledTextColors;

        private void Awake() => button = GetComponent<Button>();

        // A disabled primary must never look like a usable sand CTA. Only touch labels when state changes.
        private void LateUpdate()
        {
            bool canClick = button == null || button.interactable;
            if (canClick == wasInteractable) return;
            wasInteractable = canClick;
            if (!canClick)
            {
                hovered = pressed = false;
                disabledLabels = GetComponentsInChildren<Text>(true);
                enabledTextColors = new Color[disabledLabels.Length];
                for (int i = 0; i < disabledLabels.Length; i++)
                {
                    enabledTextColors[i] = disabledLabels[i].color;
                    disabledLabels[i].color = TacticalTheme.TextMuted;
                }
            }
            else if (disabledLabels != null && enabledTextColors != null)
            {
                for (int i = 0; i < disabledLabels.Length; i++)
                    if (disabledLabels[i] != null) disabledLabels[i].color = enabledTextColors[i];
                disabledLabels = null;
                enabledTextColors = null;
            }
            ApplyImmediate();
        }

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
            if (button != null && !button.interactable)
            {
                if (TargetBg != null) TargetBg.color = TacticalTheme.BgInput;
                if (TargetBorder != null) TargetBorder.color = TacticalTheme.BorderHairline;
                return;
            }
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
    /// Re-applies restored ScrollRect vertical offset across 2 LateUpdate frames so Unity layout
    /// rebuilds never snap a newly recreated panel back to top. Cancels immediately on user input.
    /// </summary>
    public sealed class ScrollPositionKeeper : MonoBehaviour, IScrollHandler, IBeginDragHandler
    {
        private ScrollRect scrollRect;
        private RectTransform content;
        private float targetY;
        private int framesLeft;

        public void Arm(ScrollRect sr, RectTransform contentRt, float clampedY)
        {
            scrollRect = sr;
            content = contentRt;
            targetY = clampedY;
            framesLeft = 2;
        }

        public void OnScroll(PointerEventData eventData)
        {
            Destroy(this);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            Destroy(this);
        }

        private void LateUpdate()
        {
            if (scrollRect == null || content == null || framesLeft <= 0)
            {
                Destroy(this);
                return;
            }
            RectTransform vp = scrollRect.viewport != null ? scrollRect.viewport : (RectTransform)scrollRect.transform;
            float vpH = vp != null ? vp.rect.height : 0f;
            float contentH = content.sizeDelta.y > 0.5f ? content.sizeDelta.y : content.rect.height;
            float clamped = ArsenalUiModel.ClampScrollOffsetY(targetY, contentH, vpH);
            content.anchoredPosition = new Vector2(content.anchoredPosition.x, clamped);
            scrollRect.velocity = Vector2.zero;
            framesLeft--;
            if (framesLeft <= 0) Destroy(this);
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
            float dt = Time.unscaledDeltaTime;
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) return;
            alpha = Mathf.MoveTowards(alpha, 1f, Mathf.Min(dt, 0.05f) * 8.5f);
            float inv = 1f - alpha;
            cg.alpha = 1f - inv * inv;
        }
    }
}
