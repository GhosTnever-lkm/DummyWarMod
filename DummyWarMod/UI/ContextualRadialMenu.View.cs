using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    public sealed partial class ContextualRadialMenu
    {
        private void TickVisualAnimation()
        {
            if (wheelContainer == null || group == null) return;

            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float targetAnim = isOpen ? 1f : 0f;
            float speed = isOpen ? 16f : 18f;
            openAnim = Mathf.MoveTowards(openAnim, targetAnim, dt * speed);

            if (openAnim <= 0.001f && !isOpen)
            {
                if (wheelContainer.gameObject.activeSelf)
                    wheelContainer.gameObject.SetActive(false);
                return;
            }

            float inv = 1f - openAnim;
            float eased = 1f - inv * inv * inv;
            group.alpha = eased;
            float s = 0.96f + 0.04f * eased;
            wheelContainer.localScale = new Vector3(s, s, 1f);

            if (cursorDotImage != null)
            {
                cursorDotImage.rectTransform.anchoredPosition = virtualCursor;
                cursorDotImage.color = hoveredIndex >= 0 && hoveredIndex < activeSectors.Count
                    ? AccentColor(activeSectors[hoveredIndex].Accent)
                    : TacticalTheme.TextSecondary;
            }

            if (pointerImage != null)
            {
                float mag = virtualCursor.magnitude;
                bool showPtr = mag > 14f;
                pointerImage.enabled = showPtr;
                if (showPtr)
                {
                    float angDeg = Mathf.Atan2(virtualCursor.y, virtualCursor.x) * (180f / 3.14159265f) - 90f;
                    pointerImage.rectTransform.localEulerAngles = new Vector3(0f, 0f, angDeg);
                    Vector2 dir = virtualCursor / mag;
                    pointerImage.rectTransform.anchoredPosition = dir * 94f;
                    pointerImage.color = hoveredIndex >= 0 && hoveredIndex < activeSectors.Count
                        ? AccentColor(activeSectors[hoveredIndex].Accent)
                        : TacticalTheme.TextMuted;
                }
            }

            int count = Math.Min(activeSectors.Count, MaxSectorSlots);
            for (int i = 0; i < count; i++)
            {
                SectorSlotView view = slotViews[i];
                bool hot = i == hoveredIndex && activeSectors[i].Enabled;
                float wantScale = hot ? 1.025f : 1.0f;
                view.CurrentScale = Mathf.Lerp(view.CurrentScale, wantScale, Mathf.Clamp01(dt * 18f));
                view.Root.localScale = new Vector3(view.CurrentScale, view.CurrentScale, 1f);

                Color wantBg = hot
                    ? TacticalTheme.BgSelected
                    : (activeSectors[i].Enabled ? TacticalTheme.BgPanel : TacticalTheme.BgPanelSoft);
                view.Bg.color = Color.Lerp(view.Bg.color, wantBg, Mathf.Clamp01(dt * 18f));
                if (view.Border != null)
                {
                    Color wantBorder = hot ? AccentColor(activeSectors[i].Accent) : TacticalTheme.BorderSubtle;
                    view.Border.color = Color.Lerp(view.Border.color, wantBorder, Mathf.Clamp01(dt * 18f));
                }
            }
        }

        // =========================================================================
        //  WORLD OVERHEAD HIGHLIGHTS, STATUS ICONS, SURRENDER FEEDBACK & TIMED BAR
        // =========================================================================
        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLab.TestLabConfig.IsHeadless) return;
            if (GameMenu.Blocking || ModUI.IsAnyWindowOpen || OperatorLoadoutUI.IsOpen) return;

            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || !dir.Possessed.Alive)
                return;

            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            CombatBrain player = dir.Possessed;
            Vector3 camPos = cam.transform.position;

            // 1. Highlight currently focused interaction target while Y wheel is open!
            if (isOpen)
            {
                Vector3 markerWorld = Vector3.zero;
                string markerLabel = null;
                Color markerCol = AccentColor(ContextAccent(activeContext));

                if (targetBrain != null && targetBrain.Alive)
                {
                    markerWorld = TacticalCombatManager.SafePos(targetBrain) + Vector3.up * 1.88f;
                    string mult = candidates.Count >= 2 ? $" [{candidateIndex + 1}/{candidates.Count}]" : "";
                    markerLabel = $"[Y] {Loc("ВЗАИМОДЕЙСТВИЕ", "INTERACT")} · {targetBrain.name}{mult}";
                }
                else if (targetDoor != null)
                {
                    markerWorld = targetDoor.transform.position + Vector3.up * 1.25f;
                    markerLabel = $"[Y] {Loc("ДВЕРЬ", "DOOR")}";
                }
                else if (targetVehicle != null && player.Body != null && player.Body.Vehicle == null)
                {
                    markerWorld = (targetVehicle.Body != null ? targetVehicle.Body.position : targetVehicle.transform.position) + Vector3.up * 2.2f;
                    string tag = activeContext == RadialContextKind.HostileVehicle ? Loc("ВРАЖ. ТЕХНИКА · ", "HOSTILE VEH · ") : "";
                    markerLabel = $"[Y] {tag}{(string.IsNullOrEmpty(targetVehicle.Kind) ? Loc("ТЕХНИКА", "VEHICLE") : targetVehicle.Kind)}";
                }

                if (!string.IsNullOrEmpty(markerLabel))
                {
                    DrawWorldOverheadBadge(cam, markerWorld, markerLabel, markerCol, drawBrackets: true);
                }
            }

            // 2. Overhead status badges on nearby Prisoners (disarmed/bound/wounded/interrogated) & recent Surrender feedback!
            TacticalCombatManager tac = TacticalCombatManager.Instance;
            if (tac != null)
            {
                float now = Time.time;
                var all = CombatBrain.All;
                for (int i = 0; i < all.Count; i++)
                {
                    CombatBrain b = all[i];
                    if (b == null || b == player || !b.Alive) continue;
                    Vector3 bPos = TacticalCombatManager.SafePos(b);
                    float distSq = (bPos - camPos).sqrMagnitude;
                    if (distSq > 22f * 22f) continue;

                    SoldierTacticalState st = tac.GetState(b);
                    if (st == null) continue;

                    // Recent surrender demand visual feedback over enemies!
                    if (st.LastSurrenderFeedback != SurrenderFeedbackKind.None && now < st.SurrenderFeedbackUntil)
                    {
                        string fbTxt;
                        Color fbCol;
                        if (st.LastSurrenderFeedback == SurrenderFeedbackKind.RaisingHands)
                        {
                            fbTxt = Loc("ПОДНИМАЕТ РУКИ!", "RAISING HANDS!");
                            fbCol = TacticalTheme.AccentPositive;
                        }
                        else if (st.LastSurrenderFeedback == SurrenderFeedbackKind.Hesitating)
                        {
                            fbTxt = Loc("КОЛЕБЛЕТСЯ...", "HESITATING...");
                            fbCol = TacticalTheme.AccentBrass;
                        }
                        else
                        {
                            fbTxt = Loc("ОТКАЗЫВАЕТСЯ!", "REFUSES!");
                            fbCol = TacticalTheme.AccentNegative;
                        }
                        DrawWorldOverheadBadge(cam, bPos + Vector3.up * 2.08f, fbTxt, fbCol, drawBrackets: false);
                    }

                    // Prisoner overhead status icons (within 15m, visible)
                    if (b.Captive != CombatBrain.Captivity.None && b.Team != player.Team && distSq <= 15f * 15f)
                    {
                        string icons = (st.CompletelyDisarmed ? Loc("✓ОБЫСК", "✓CLEAN") : Loc("!НЕ ОБЫСКАН", "!UNSEARCHED"))
                            + (st.HandsBound ? Loc(" · СВЯЗАН", " · BOUND") : "")
                            + (b.Severity > 0.12f ? (st.TreatedByCaptor ? Loc(" · ПЕРЕВЯЗАН", " · TREATED") : Loc(" · РАНЕН", " · WOUNDED")) : "")
                            + (st.Interrogated ? Loc(" · ДОПРОШЕН", " · INTEL") : "");
                        Color icCol = st.HandsBound || st.CompletelyDisarmed ? TacticalTheme.AccentPositive : TacticalTheme.AccentBrass;
                        DrawWorldOverheadBadge(cam, bPos + Vector3.up * 1.82f, icons, icCol, drawBrackets: false);
                    }
                }
            }

            // 3. Active timed prisoner progress bar (Binding hands / Interrogation)
            if (timedKind != TimedPowActionKind.None && timedDuration > 0.05f)
            {
                float p01 = Mathf.Clamp01(timedElapsed / timedDuration);
                float bw = 320f;
                float bh = 38f;
                float bx = (Screen.width - bw) * 0.5f;
                float by = Screen.height * 0.68f;
                TacticalTheme.DrawHudPanel(new Rect(bx, by, bw, bh), TacticalTheme.AccentOrange, 0.90f);
                string tLbl = timedKind == TimedPowActionKind.BindHands
                    ? Loc($"СВЯЗЫВАНИЕ РУК... {Mathf.RoundToInt(p01 * 100f)}%", $"BINDING HANDS... {Mathf.RoundToInt(p01 * 100f)}%")
                    : Loc($"ДОПРОС ПЛЕННОГО... {Mathf.RoundToInt(p01 * 100f)}%", $"INTERROGATING... {Mathf.RoundToInt(p01 * 100f)}%");
                TacticalTheme.DrawHudChip(new Rect(bx + 6f, by + 4f, bw - 12f, 18f), tLbl, TacticalTheme.TextPrimary, TacticalTheme.AccentOrange, TextAnchor.MiddleCenter, 11);
                GUI.color = TacticalTheme.BarTrack;
                GUI.DrawTexture(new Rect(bx + 12f, by + 26f, bw - 24f, 6f), TacticalTheme.ImGuiPixel);
                GUI.color = TacticalTheme.AccentOrange;
                GUI.DrawTexture(new Rect(bx + 12f, by + 26f, (bw - 24f) * p01, 6f), TacticalTheme.ImGuiPixel);
                GUI.color = Color.white;
            }

            // 4. Compact passive [Y] target hint below crosshair (hidden while wheel is open or inside live PiP scope!)
            if (!isOpen && !string.IsNullOrEmpty(passiveHintText)
                && (ModConfig.ShowRadialTargetHint == null || ModConfig.ShowRadialTargetHint.Value)
                && (ScopeSight.Current == null || !ScopeSight.Current.Live))
            {
                float hw = Mathf.Clamp(passiveHintText.Length * 7.2f + 26f, 120f, 360f);
                float hx = (Screen.width - hw) * 0.5f;
                float hy = Screen.height * 0.62f;
                TacticalTheme.DrawHudChip(
                    new Rect(hx, hy, hw, 22f),
                    passiveHintText,
                    TacticalTheme.TextPrimary,
                    AccentColor(passiveHintAccent),
                    TextAnchor.MiddleCenter,
                    11);
            }
        }

        private static void DrawWorldOverheadBadge(Camera cam, Vector3 worldPos, string text, Color accent, bool drawBrackets)
        {
            Vector3 sp = cam.WorldToScreenPoint(worldPos);
            if (sp.z <= 0.4f) return;
            float sx = sp.x;
            float sy = Screen.height - sp.y;
            if (sx < 24f || sx > Screen.width - 24f || sy < 20f || sy > Screen.height - 20f) return;

            float w = Mathf.Clamp(text.Length * 7.4f + 24f, 96f, 360f);
            TacticalTheme.DrawHudChip(new Rect(sx - w * 0.5f, sy - 11f, w, 20f), text, TacticalTheme.TextPrimary, accent, TextAnchor.MiddleCenter, 10);

            if (drawBrackets)
            {
                Texture2D px = TacticalTheme.ImGuiPixel;
                GUI.color = accent;
                float r = 18f;
                GUI.DrawTexture(new Rect(sx - r, sy + 14f, 8f, 2f), px);
                GUI.DrawTexture(new Rect(sx + r - 8f, sy + 14f, 8f, 2f), px);
                GUI.DrawTexture(new Rect(sx - r, sy + 14f, 2f, 10f), px);
                GUI.DrawTexture(new Rect(sx + r - 2f, sy + 14f, 2f, 10f), px);
                GUI.color = Color.white;
            }
        }

        // =========================================================================
        //  UI CONSTRUCTION (Native UIKit + Procedural Anti-Aliased Textures)
        // =========================================================================
        private void BuildUi()
        {
            canvas = UIKit.Canvas(transform, "DummyWarMod_RadialCanvas", 98);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            root = (RectTransform)canvas.transform;

            GameObject containerGo = new GameObject("RadialWheelContainer", typeof(RectTransform), typeof(CanvasGroup));
            containerGo.transform.SetParent(root, false);
            wheelContainer = (RectTransform)containerGo.transform;
            wheelContainer.anchorMin = new Vector2(0.5f, 0.5f);
            wheelContainer.anchorMax = new Vector2(0.5f, 0.5f);
            wheelContainer.pivot = new Vector2(0.5f, 0.5f);
            wheelContainer.anchoredPosition = Vector2.zero;
            wheelContainer.sizeDelta = new Vector2(580f, 580f);

            group = containerGo.GetComponent<CanvasGroup>();
            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;

            ringTex = BuildRingTexture(256);
            pointerTex = BuildPointerTexture(64);
            dotTex = BuildDotTexture(32);

            GameObject ringGo = new GameObject("RingBackdrop", typeof(RectTransform), typeof(RawImage));
            ringGo.transform.SetParent(wheelContainer, false);
            ringImage = ringGo.GetComponent<RawImage>();
            ringImage.texture = ringTex;
            ringImage.raycastTarget = false;
            RectTransform ringRt = ringImage.rectTransform;
            ringRt.anchorMin = ringRt.anchorMax = ringRt.pivot = new Vector2(0.5f, 0.5f);
            ringRt.sizeDelta = new Vector2(276f, 276f);

            GameObject ptrGo = new GameObject("PointerChevron", typeof(RectTransform), typeof(RawImage));
            ptrGo.transform.SetParent(wheelContainer, false);
            pointerImage = ptrGo.GetComponent<RawImage>();
            pointerImage.texture = pointerTex;
            pointerImage.raycastTarget = false;
            pointerImage.enabled = false;
            RectTransform ptrRt = pointerImage.rectTransform;
            ptrRt.anchorMin = ptrRt.anchorMax = ptrRt.pivot = new Vector2(0.5f, 0.5f);
            ptrRt.sizeDelta = new Vector2(28f, 28f);

            centerBadgeText = TacticalTheme.CreateText(wheelContainer, "ВЗАИМОДЕЙСТВИЕ", 12, TacticalTheme.AccentOrange, TextAnchor.MiddleCenter, true);
            SetCenterRect(centerBadgeText.rectTransform, new Vector2(0f, 44f), new Vector2(220f, 20f));

            centerTargetText = TacticalTheme.CreateText(wheelContainer, "", 14, TacticalTheme.TextPrimary, TextAnchor.MiddleCenter, true);
            SetCenterRect(centerTargetText.rectTransform, new Vector2(0f, 18f), new Vector2(228f, 24f));

            centerHintText = TacticalTheme.CreateText(wheelContainer, "", 11, TacticalTheme.TextSecondary, TextAnchor.MiddleCenter, false, wrap: true);
            SetCenterRect(centerHintText.rectTransform, new Vector2(0f, -14f), new Vector2(224f, 36f));

            centerFooterText = TacticalTheme.CreateText(wheelContainer, "", 10, TacticalTheme.AccentBrass, TextAnchor.MiddleCenter, true);
            SetCenterRect(centerFooterText.rectTransform, new Vector2(0f, -46f), new Vector2(224f, 18f));

            for (int i = 0; i < MaxSectorSlots; i++)
            {
                Image bg = TacticalTheme.CreatePanel(wheelContainer, $"Sector_{i}", TacticalTheme.BgPanel, null, raycast: false);
                RectTransform rt = bg.rectTransform;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(182f, 64f);

                // Hold-confirm progress fill overlay
                Image holdFill = TacticalTheme.CreateHairline(bg.transform, "HoldFill", TacticalTheme.AccentNegDim);
                holdFill.type = Image.Type.Filled;
                holdFill.fillMethod = Image.FillMethod.Horizontal;
                holdFill.fillAmount = 0f;
                TacticalTheme.Fill(holdFill.rectTransform);

                Image border = TacticalTheme.AddBorder(bg.transform, TacticalTheme.BorderSubtle);

                Image bar = TacticalTheme.CreateHairline(bg.transform, "AccentBar", TacticalTheme.AccentOrange);
                RectTransform barRt = bar.rectTransform;
                barRt.anchorMin = new Vector2(0f, 0f);
                barRt.anchorMax = new Vector2(0f, 1f);
                barRt.pivot = new Vector2(0f, 0.5f);
                barRt.anchoredPosition = Vector2.zero;
                barRt.sizeDelta = new Vector2(2f, -16f);

                Image rule = TacticalTheme.CreateHairline(bg.transform, "IndexRule", TacticalTheme.BorderSubtle);
                RectTransform ruleRt = rule.rectTransform;
                ruleRt.anchorMin = ruleRt.anchorMax = new Vector2(0f, 0.5f);
                ruleRt.pivot = new Vector2(0f, 0.5f);
                ruleRt.anchoredPosition = new Vector2(34f, 0f);
                ruleRt.sizeDelta = new Vector2(1f, 48f);

                Text keyBadge = TacticalTheme.CreateText(bg.transform, (i + 1).ToString(), 11, TacticalTheme.TextSecondary, TextAnchor.MiddleCenter, true);
                RectTransform kbRt = keyBadge.rectTransform;
                kbRt.anchorMin = kbRt.anchorMax = kbRt.pivot = new Vector2(0f, 1f);
                kbRt.anchoredPosition = new Vector2(3f, -6f);
                kbRt.sizeDelta = new Vector2(30f, 16f);

                Text icon = TacticalTheme.CreateText(bg.transform, ">", 15, TacticalTheme.AccentOrange, TextAnchor.MiddleCenter, true);
                RectTransform iconRt = icon.rectTransform;
                iconRt.anchorMin = iconRt.anchorMax = new Vector2(0f, 0.5f);
                iconRt.pivot = new Vector2(0f, 0.5f);
                iconRt.anchoredPosition = new Vector2(3f, -9f);
                iconRt.sizeDelta = new Vector2(30f, 24f);

                Text lbl = TacticalTheme.CreateText(bg.transform, "Действие", 13, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, true);
                lbl.resizeTextForBestFit = true;
                lbl.resizeTextMinSize = 10;
                lbl.resizeTextMaxSize = 13;
                RectTransform lblRt = lbl.rectTransform;
                lblRt.anchorMin = lblRt.anchorMax = new Vector2(0f, 1f);
                lblRt.pivot = new Vector2(0f, 1f);
                lblRt.anchoredPosition = new Vector2(42f, -6f);
                lblRt.sizeDelta = new Vector2(134f, 22f);

                Text hnt = TacticalTheme.CreateText(bg.transform, "", 10, TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
                RectTransform hntRt = hnt.rectTransform;
                hntRt.anchorMin = hntRt.anchorMax = new Vector2(0f, 1f);
                hntRt.pivot = new Vector2(0f, 1f);
                hntRt.anchoredPosition = new Vector2(42f, -28f);
                hntRt.sizeDelta = new Vector2(134f, 32f);

                slotViews[i] = new SectorSlotView
                {
                    Root = rt,
                    Bg = bg,
                    Border = border,
                    AccentBar = bar,
                    HoldFill = holdFill,
                    KeyBadge = keyBadge,
                    IconText = icon,
                    LabelText = lbl,
                    HintText = hnt
                };
            }

            GameObject dotGo = new GameObject("VirtualCursorDot", typeof(RectTransform), typeof(RawImage));
            dotGo.transform.SetParent(wheelContainer, false);
            cursorDotImage = dotGo.GetComponent<RawImage>();
            cursorDotImage.texture = dotTex;
            cursorDotImage.raycastTarget = false;
            RectTransform dotRt = cursorDotImage.rectTransform;
            dotRt.anchorMin = dotRt.anchorMax = dotRt.pivot = new Vector2(0.5f, 0.5f);
            dotRt.sizeDelta = new Vector2(11f, 11f);

            TacticalTheme.ApplyTypography(wheelContainer);
            wheelContainer.gameObject.SetActive(false);
        }

        private static void SetCenterRect(RectTransform rt, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        private static RadialAccentKind ContextAccent(RadialContextKind kind)
        {
            switch (kind)
            {
                case RadialContextKind.Prisoner: return RadialAccentKind.Warn;
                case RadialContextKind.ArmedEnemy: return RadialAccentKind.Danger;
                case RadialContextKind.HostileVehicle: return RadialAccentKind.Danger;
                case RadialContextKind.Ally: return RadialAccentKind.Good;
                case RadialContextKind.Door: return RadialAccentKind.Warn;
                case RadialContextKind.Vehicle: return RadialAccentKind.Info;
                case RadialContextKind.GroundWeapon: return RadialAccentKind.Info;
                default: return RadialAccentKind.Neutral;
            }
        }

        private static Color AccentColor(RadialAccentKind kind)
        {
            switch (kind)
            {
                case RadialAccentKind.Good: return TacticalTheme.AccentPositive;
                case RadialAccentKind.Warn: return TacticalTheme.AccentBrass;
                case RadialAccentKind.Danger: return TacticalTheme.AccentNegative;
                case RadialAccentKind.Info: return TacticalTheme.AccentOrange;
                default: return TacticalTheme.AccentSteel;
            }
        }

        private static Texture2D BuildRingTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] px = new Color32[size * size];
            float half = size * 0.5f;
            float outerR = half - 2f;
            float registerRadius = outerR - 9f;
            Color field = TacticalTheme.BgPanelOpaque;
            Color rail = TacticalTheme.BorderSubtle;
            Color ink = TacticalTheme.AccentGold;

            for (int y = 0; y < size; y++)
            {
                float dy = y + 0.5f - half;
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c = new Color(0f, 0f, 0f, 0f);

                    if (r <= outerR + 1f)
                    {
                        float edgeAlpha = Mathf.Clamp01(outerR + 0.8f - r);
                        // Matte hub: one perimeter rule and four short index marks.
                        bool outerRule = r >= outerR - 1.25f;
                        bool indexMark = r >= registerRadius && (Mathf.Abs(dx) < 1.0f || Mathf.Abs(dy) < 1.0f);
                        c = indexMark ? ink : (outerRule ? rail : field);
                        c.a = edgeAlpha * (indexMark ? 0.85f : 0.93f);
                    }
                    px[y * size + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildPointerTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (float)y / (size - 1);
                for (int x = 0; x < size; x++)
                {
                    float nx = Mathf.Abs(((float)x / (size - 1)) - 0.5f) * 2f;
                    float halfWidth = (1f - ny) * 0.85f;
                    float alpha = 0f;
                    if (ny >= 0.12f && ny <= 0.94f && nx <= halfWidth)
                    {
                        float innerCut = (0.48f - ny) * 1.1f;
                        if (nx > innerCut || ny > 0.48f)
                            alpha = Mathf.Clamp01((halfWidth - nx) * 10f);
                    }
                    px[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static Texture2D BuildDotTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Color32[] px = new Color32[size * size];
            float half = size * 0.5f;
            float outerR = half - 1.5f;
            float innerR = outerR - 3f;
            for (int y = 0; y < size; y++)
            {
                float dy = y + 0.5f - half;
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = 0f;
                    if (r <= outerR + 0.8f && r >= innerR - 0.8f)
                        a = Mathf.Clamp01(outerR + 0.8f - r) * Mathf.Clamp01(r - (innerR - 0.8f));
                    else if (r < 2.6f)
                        a = Mathf.Clamp01(2.6f - r);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }
    }
}
