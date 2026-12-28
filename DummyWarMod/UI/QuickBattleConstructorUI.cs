using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CombatSandbox.Demo;
using DummyWarMod.Civilians;
using DummyWarMod.Diagnostics;
using DummyWarMod.Maps;
using DummyWarMod.Missions;
using DummyWarMod.Optimization;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.TestLab;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    /// <summary>
    /// Unified TacticalTheme Quick Battle Constructor panel accessible directly from Main Menu and Pause Menu:
    /// - 9 maps (6 custom procedural arenas + 3 vanilla maps)
    /// - Time of Day (Day / Dusk / Night) &amp; Weather (Clear / Overcast / Rain / HeavyFog)
    /// - Force composition (Alpha &amp; Bravo counts 2..50 + quick battle-size chips)
    /// - Combat systems (Civilians + count, Armored Vehicles, FPV Drones, Surrender/Perfidy, Deep Anatomy, Join vs Spectate)
    /// - 4 built-in curated presets + up to 8 user-saved scenarios in BepInEx\config\DummyWarMod_QuickBattlePresets.json
    /// - Full staggered multi-frame battle spawner with pool prewarming (Intel UHD / 8 GB RAM friendly)
    /// </summary>
    public sealed class QuickBattleConstructorUI : MonoBehaviour
    {
        public static QuickBattleConstructorUI Instance { get; private set; }
        public static bool IsOpen => Instance != null && Instance.panelRoot != null && Instance.panelRoot.activeSelf;

        private const float ModalW = 1200f;
        private const float ModalH = 770f;

        private Canvas canvas;
        private GameObject panelRoot;
        private RectTransform bodyRoot;
        private RectTransform modalFrame;
        private Vector2 lastFitBounds;
        private Text statusToastText;

        private QuickBattleConfig current = QuickBattleCatalog.CreateDefault();
        private readonly List<QuickBattleConfig> userPresets = new List<QuickBattleConfig>(QuickBattleCatalog.MaxUserPresets);
        private string presetsFilePath;
        private string statusMessage = "Выберите параметры и нажмите «Запустить бой»";
        private int launchGeneration;
        private CursorLockMode savedLockMode;
        private bool savedCursorState;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
        }

        private void OnDisable()
        {
            if (savedCursorState)
            {
                savedCursorState = false;
                if (!GameMenu.Blocking && !ModUI.IsAnyWindowOpen && !OperatorLoadoutUI.IsOpen)
                {
                    Cursor.lockState = savedLockMode;
                    Cursor.visible = savedLockMode != CursorLockMode.Locked;
                }
            }
        }

        private void OnDestroy()
        {
            launchGeneration++;
            if (canvas != null) Destroy(canvas.gameObject);
            if (Instance == this) Instance = null;
        }

        public void InitializePresets(string configDir)
        {
            if (string.IsNullOrEmpty(configDir)) return;
            presetsFilePath = Path.Combine(configDir, "DummyWarMod_QuickBattlePresets.json");
            LoadUserPresets();
        }

        public static void Open()
        {
            if (Instance == null) return;
            Instance.ShowInternal();
        }

        public static void Close()
        {
            if (Instance == null) return;
            Instance.HideInternal();
        }

        public static void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        private void LoadUserPresets()
        {
            userPresets.Clear();
            if (string.IsNullOrEmpty(presetsFilePath) || !File.Exists(presetsFilePath)) return;
            try
            {
                string json = File.ReadAllText(presetsFilePath, Encoding.UTF8);
                var loaded = QuickBattleCatalog.DeserializePresetsJson(json);
                if (loaded == null) return;
                for (int i = 0; i < loaded.Count && userPresets.Count < QuickBattleCatalog.MaxUserPresets; i++)
                {
                    userPresets.Add(loaded[i]);
                }
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("QuickBattle.LoadPresets", ex);
            }
        }

        private void SaveUserPresets()
        {
            if (string.IsNullOrEmpty(presetsFilePath)) return;
            try
            {
                string dir = Path.GetDirectoryName(presetsFilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                string json = QuickBattleCatalog.SerializePresetsJson(userPresets);
                File.WriteAllText(presetsFilePath, json, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("QuickBattle.SavePresets", ex);
            }
        }

        private void EnsureCanvasBuilt()
        {
            if (canvas != null && panelRoot != null) return;

            canvas = UIKit.Canvas(transform, "DummyWarMod_QuickBattleCanvas", 108);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            RectTransform root = (RectTransform)canvas.transform;

            // Full-screen dark scrim backdrop
            Image scrim = TacticalTheme.CreatePanel(root, "QuickBattleScrim", new Color(0.034f, 0.041f, 0.048f, 0.86f), null, raycast: true);
            TacticalTheme.Fill(scrim.rectTransform);
            panelRoot = scrim.gameObject;

            // Centered tactical modal window
            Image modal = TacticalTheme.CreatePanel(scrim.transform, "QuickBattleModal", TacticalTheme.BgPanelOpaque, TacticalTheme.BorderSubtle, raycast: true);
            RectTransform mRt = modal.rectTransform;
            mRt.anchorMin = new Vector2(0.5f, 0.5f);
            mRt.anchorMax = new Vector2(0.5f, 0.5f);
            mRt.pivot = new Vector2(0.5f, 0.5f);
            mRt.anchoredPosition = Vector2.zero;
            mRt.sizeDelta = new Vector2(ModalW, ModalH);
            modalFrame = mRt;

            // Top Header (56 px)
            Image header = TacticalTheme.CreatePanel(mRt, "Header", TacticalTheme.BgDock, null, raycast: false);
            header.rectTransform.anchorMin = new Vector2(0f, 1f);
            header.rectTransform.anchorMax = new Vector2(1f, 1f);
            header.rectTransform.pivot = new Vector2(0.5f, 1f);
            header.rectTransform.anchoredPosition = Vector2.zero;
            header.rectTransform.sizeDelta = new Vector2(0f, 56f);

            Image hAccent = TacticalTheme.CreateHairline(header.transform, "HeaderAccent", TacticalTheme.AccentOrange);
            hAccent.rectTransform.anchorMin = new Vector2(0f, 0f);
            hAccent.rectTransform.anchorMax = new Vector2(0f, 1f);
            hAccent.rectTransform.pivot = new Vector2(0f, 0.5f);
            hAccent.rectTransform.anchoredPosition = Vector2.zero;
            hAccent.rectTransform.sizeDelta = new Vector2(3.5f, 0f);

            Text title = TacticalTheme.CreateText(header.transform, "Быстрый бой", 20, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, bold: true);
            TacticalTheme.Place(title.rectTransform, new Vector2(0f, 0.5f), new Vector2(20f, 8f), new Vector2(460f, 26f));

            Text sub = TacticalTheme.CreateText(header.transform, "Подготовка сценария", 12, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft);
            TacticalTheme.Place(sub.rectTransform, new Vector2(0f, 0.5f), new Vector2(20f, -13f), new Vector2(640f, 18f));

            Button closeBtn = TacticalTheme.CreateButton(header.transform, "Закрыть  [Esc]", TacticalButtonStyle.Secondary, HideInternal, 13, bold: true, objName: "DW_QB_Close");
            TacticalTheme.Place((RectTransform)closeBtn.transform, new Vector2(1f, 0.5f), new Vector2(-16f, 0f), new Vector2(168f, 34f));

            Image hSep = TacticalTheme.CreateHairline(mRt, "HeaderSep", TacticalTheme.BorderSubtle);
            hSep.rectTransform.anchorMin = new Vector2(0f, 1f);
            hSep.rectTransform.anchorMax = new Vector2(1f, 1f);
            hSep.rectTransform.pivot = new Vector2(0.5f, 1f);
            hSep.rectTransform.anchoredPosition = new Vector2(0f, -56f);
            hSep.rectTransform.sizeDelta = new Vector2(0f, 1f);

            // Dynamic Body container (between Header 56px and Footer 64px)
            var bodyGo = new GameObject("Body", typeof(RectTransform));
            bodyGo.transform.SetParent(mRt, false);
            bodyRoot = (RectTransform)bodyGo.transform;
            TacticalTheme.Fill(bodyRoot, 18f, 68f, 18f, 64f);

            // Bottom Footer (62 px)
            Image footer = TacticalTheme.CreatePanel(mRt, "Footer", TacticalTheme.BgDock, null, raycast: false);
            footer.rectTransform.anchorMin = new Vector2(0f, 0f);
            footer.rectTransform.anchorMax = new Vector2(1f, 0f);
            footer.rectTransform.pivot = new Vector2(0.5f, 0f);
            footer.rectTransform.anchoredPosition = Vector2.zero;
            footer.rectTransform.sizeDelta = new Vector2(0f, 62f);

            Image fSep = TacticalTheme.CreateHairline(mRt, "FooterSep", TacticalTheme.BorderSubtle);
            fSep.rectTransform.anchorMin = new Vector2(0f, 0f);
            fSep.rectTransform.anchorMax = new Vector2(1f, 0f);
            fSep.rectTransform.pivot = new Vector2(0.5f, 0f);
            fSep.rectTransform.anchoredPosition = new Vector2(0f, 62f);
            fSep.rectTransform.sizeDelta = new Vector2(0f, 1f);

            statusToastText = TacticalTheme.CreateText(footer.transform, statusMessage, 13, TacticalTheme.AccentBrass, TextAnchor.MiddleLeft);
            TacticalTheme.Place(statusToastText.rectTransform, new Vector2(0f, 0.5f), new Vector2(18f, 0f), new Vector2(640f, 28f));

            Button resetBtn = TacticalTheme.CreateButton(footer.transform, "Сбросить", TacticalButtonStyle.Secondary, () =>
            {
                current = QuickBattleCatalog.CreateDefault();
                SetStatus("Параметры сброшены к стандарту (CQB Штурм 8v8)");
                RebuildBody();
            }, 13, bold: true, objName: "DW_QB_Reset");
            TacticalTheme.Place((RectTransform)resetBtn.transform, new Vector2(1f, 0.5f), new Vector2(-288f, 0f), new Vector2(118f, 40f));

            Button launchBtn = TacticalTheme.CreateButton(footer.transform, "Начать бой", TacticalButtonStyle.PrimaryOrange, OnClickLaunchBattle, 15, bold: true, objName: "DW_QB_Launch");
            TacticalTheme.Place((RectTransform)launchBtn.transform, new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(256f, 42f));

            TacticalTheme.ApplyTypography(root);
            panelRoot.SetActive(false);
        }

        private void ShowInternal()
        {
            if (OperatorLoadoutUI.IsOpen) OperatorLoadoutUI.Close();
            EnsureCanvasBuilt();
            if (!panelRoot.activeSelf)
            {
                savedLockMode = Cursor.lockState;
                savedCursorState = true;
            }
            current.Sanitize();
            panelRoot.SetActive(true);
            FitQuickBattleFrame();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            RebuildBody();
        }

        private void HideInternal()
        {
            if (panelRoot == null || !panelRoot.activeSelf) return;
            panelRoot.SetActive(false);
            if (savedCursorState)
            {
                savedCursorState = false;
                if (!GameMenu.Blocking && !ModUI.IsAnyWindowOpen && !OperatorLoadoutUI.IsOpen)
                {
                    Cursor.lockState = savedLockMode;
                    Cursor.visible = savedLockMode != CursorLockMode.Locked;
                }
            }
        }

        private void SetStatus(string msg)
        {
            statusMessage = msg ?? "";
            if (statusToastText != null) statusToastText.text = statusMessage;
        }

        private void FitQuickBattleFrame()
        {
            if (canvas == null || modalFrame == null) return;
            Vector2 bounds = ((RectTransform)canvas.transform).rect.size;
            if (bounds.x <= 32f || bounds.y <= 32f || (lastFitBounds - bounds).sqrMagnitude < 0.25f) return;
            lastFitBounds = bounds;
            float scale = Mathf.Min(1f, Mathf.Min((bounds.x - 24f) / ModalW, (bounds.y - 24f) / ModalH));
            modalFrame.localScale = Vector3.one * scale;
        }

        private void Update()
        {
            if (!IsOpen) return;
            FitQuickBattleFrame();
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                ModUI.ConsumeEscapeThisFrame();
                HideInternal();
            }
        }

        private void RebuildBody()
        {
            if (bodyRoot == null) return;
            for (int i = bodyRoot.childCount - 1; i >= 0; i--)
            {
                Destroy(bodyRoot.GetChild(i).gameObject);
            }

            // Two crisp columns (Left = Map, Environment & Presets; Right = Force Composition, Systems & Summary)
            float colW = 572f;
            Image leftCol = TacticalTheme.CreatePanel(bodyRoot, "LeftCol", TacticalTheme.BgPanelSoft, TacticalTheme.BorderHairline, raycast: false);
            TacticalTheme.Place(leftCol.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(colW, 636f));

            Image rightCol = TacticalTheme.CreatePanel(bodyRoot, "RightCol", TacticalTheme.BgPanelSoft, TacticalTheme.BorderHairline, raycast: false);
            TacticalTheme.Place(rightCol.rectTransform, new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(colW, 636f));

            BuildLeftColumn(leftCol.rectTransform, colW);
            BuildRightColumn(rightCol.rectTransform, colW);

            if (statusToastText != null) statusToastText.text = statusMessage;
            TacticalTheme.ApplyTypography(bodyRoot);
        }

        private static void AddSectionHeader(RectTransform parent, string title, float topY, float width)
        {
            Text lbl = TacticalTheme.CreateText(parent, title, 15, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, bold: true);
            TacticalTheme.Place(lbl.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -topY), new Vector2(width - 28f, 20f));
            Image line = TacticalTheme.CreateHairline(parent, "Sep_" + title, TacticalTheme.BorderHairline);
            TacticalTheme.Place(line.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -(topY + 20f)), new Vector2(width - 28f, 1f));
        }

        private void BuildLeftColumn(RectTransform col, float colW)
        {
            // 1. MAP SELECTOR (3x3 grid of 9 arenas)
            AddSectionHeader(col, "Карта", 12f, colW);

            float startX = 14f;
            float startY = 40f;
            float gapX = 8f;
            float gapY = 8f;
            float cardW = (colW - 28f - gapX * 3f) / 4f;
            float cardH = 58f;

            for (int i = 0; i < QuickBattleCatalog.AllMaps.Length; i++)
            {
                QuickBattleMapId mapId = QuickBattleCatalog.AllMaps[i];
                int row = i / 4;
                int c = i % 4;
                float x = startX + c * (cardW + gapX);
                float y = startY + row * (cardH + gapY);
                bool sel = current.Map == mapId;

                Button b = TacticalTheme.CreateButton(
                    col,
                    "",
                    sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary,
                    () => { current.Map = mapId; RebuildBody(); },
                    13,
                    objName: "DW_QB_Map_" + mapId);
                TacticalTheme.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(cardW, cardH));

                Text nameTxt = TacticalTheme.CreateText(b.transform, QuickBattleCatalog.MapNameRu(mapId), 13, sel ? TacticalTheme.TextPrimary : TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, bold: sel);
                nameTxt.resizeTextForBestFit = true;
                nameTxt.resizeTextMinSize = 11;
                nameTxt.resizeTextMaxSize = 13;
                TacticalTheme.Place(nameTxt.rectTransform, new Vector2(0f, 1f), new Vector2(10f, -10f), new Vector2(cardW - 18f, 20f));

                Text tagTxt = TacticalTheme.CreateText(b.transform, QuickBattleCatalog.MapTagRu(mapId), 10, sel ? TacticalTheme.AccentOrange : TacticalTheme.TextMuted, TextAnchor.MiddleLeft, bold: true);
                TacticalTheme.Place(tagTxt.rectTransform, new Vector2(0f, 0f), new Vector2(10f, 8f), new Vector2(cardW - 18f, 16f));
            }

            // 2. TIME OF DAY & WEATHER
            float envTop = 246f;
            AddSectionHeader(col, "Условия", envTop, colW);

            float lightY = envTop + 28f;
            float lightW = (colW - 28f - 16f) / 3f;
            for (int m = 0; m < 3; m++)
            {
                int mode = m;
                bool sel = current.LightingMode == mode;
                string label = mode == 0 ? "День" : (mode == 1 ? "Сумерки" : "Ночь");
                Button b = TacticalTheme.CreateButton(col, label, sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    current.LightingMode = mode;
                    RebuildBody();
                }, 13, bold: sel);
                TacticalTheme.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(14f + m * (lightW + 8f), -lightY), new Vector2(lightW, 36f));
            }

            float weatherY = lightY + 44f;
            float weatherW = (colW - 28f - 24f) / 4f;
            for (int w = 0; w < 4; w++)
            {
                int wm = w;
                bool sel = current.WeatherMode == wm;
                Button b = TacticalTheme.CreateButton(col, QuickBattleCatalog.WeatherNameRu(wm), sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    current.WeatherMode = wm;
                    RebuildBody();
                }, 12, bold: sel);
                TacticalTheme.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(14f + w * (weatherW + 8f), -weatherY), new Vector2(weatherW, 34f));
            }

            // 3. PRESETS (4 built-in + user saved)
            float preTop = 374f;
            AddSectionHeader(col, "Сценарии", preTop, colW);

            float py = preTop + 28f;
            float pw = (colW - 28f - 8f) / 2f;
            for (int i = 0; i < QuickBattleCatalog.BuiltInPresets.Length; i++)
            {
                int idx = i;
                QuickBattleConfig p = QuickBattleCatalog.BuiltInPresets[i];
                int r = i / 2;
                int c = i % 2;
                Button b = TacticalTheme.CreateButton(col, p.PresetName, TacticalButtonStyle.Secondary, () =>
                {
                    current = p;
                    current.Sanitize();
                    SetStatus($"Загружен пресет: «{p.PresetName}»");
                    RebuildBody();
                }, 12, align: TextAnchor.MiddleLeft);
                TacticalTheme.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(14f + c * (pw + 8f), -(py + r * 36f)), new Vector2(pw, 30f));
            }

            // Save current preset button
            float userHeaderY = py + 78f;
            Text uLbl = TacticalTheme.CreateText(col, $"Мои сценарии ({userPresets.Count}/{QuickBattleCatalog.MaxUserPresets})", 11, TacticalTheme.TextSecondary, TextAnchor.MiddleLeft, bold: true);
            TacticalTheme.Place(uLbl.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -userHeaderY), new Vector2(320f, 22f));

            Button saveBtn = TacticalTheme.CreateButton(col, "Сохранить сценарий", TacticalButtonStyle.Secondary, () =>
            {
                QuickBattleConfig copy = current;
                copy.PresetName = $"{QuickBattleCatalog.MapNameRu(copy.Map)} {copy.AlphaCount}v{copy.BravoCount}";
                copy.Sanitize();
                if (userPresets.Count >= QuickBattleCatalog.MaxUserPresets)
                    userPresets.RemoveAt(0);
                userPresets.Add(copy);
                SaveUserPresets();
                SetStatus($"Сценарий «{copy.PresetName}» сохранён");
                RebuildBody();
            }, 11, bold: true);
            TacticalTheme.Place((RectTransform)saveBtn.transform, new Vector2(1f, 1f), new Vector2(-14f, -userHeaderY), new Vector2(182f, 24f));

            float uListY = userHeaderY + 30f;
            if (userPresets.Count == 0)
            {
                Text emptyTxt = TacticalTheme.CreateText(col, "Сохраните настройки, чтобы вернуться к ним в следующем бою.", 12, TacticalTheme.TextMuted, TextAnchor.MiddleLeft);
                TacticalTheme.Place(emptyTxt.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -uListY), new Vector2(colW - 28f, 26f));
            }
            else
            {
                int showMax = Math.Min(userPresets.Count, QuickBattleCatalog.MaxUserPresets);
                for (int i = 0; i < showMax; i++)
                {
                    int idx = i;
                    QuickBattleConfig up = userPresets[i];
                    int r = i / 2;
                    int c = i % 2;
                    float x = 14f + c * (pw + 8f);
                    float y = uListY + r * 34f;

                    Button loadBtn = TacticalTheme.CreateButton(col, up.PresetName, TacticalButtonStyle.Secondary, () =>
                    {
                        current = up;
                        current.Sanitize();
                        SetStatus($"Загружен ваш пресет: «{up.PresetName}»");
                        RebuildBody();
                    }, 11, align: TextAnchor.MiddleLeft);
                    TacticalTheme.Place((RectTransform)loadBtn.transform, new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(pw - 32f, 28f));

                    Button delBtn = TacticalTheme.CreateButton(col, "✕", TacticalButtonStyle.Danger, () =>
                    {
                        string removed = userPresets[idx].PresetName;
                        userPresets.RemoveAt(idx);
                        SaveUserPresets();
                        SetStatus($"Удалён пресет «{removed}»");
                        RebuildBody();
                    }, 11, bold: true);
                    TacticalTheme.Place((RectTransform)delBtn.transform, new Vector2(0f, 1f), new Vector2(x + pw - 28f, -y), new Vector2(28f, 28f));
                }
            }
        }

        private void BuildRightColumn(RectTransform col, float colW)
        {
            // 4. FORCE COMPOSITION
            AddSectionHeader(col, "Состав сторон", 12f, colW);

            // Quick scale chips
            int[] quickSizes = { 6, 10, 16, 25, 40 };
            float chipW = (colW - 28f - 32f) / 5f;
            for (int i = 0; i < quickSizes.Length; i++)
            {
                int n = quickSizes[i];
                bool sel = current.AlphaCount == n && current.BravoCount == n;
                Button b = TacticalTheme.CreateButton(col, $"{n} v {n}", sel ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
                {
                    current.AlphaCount = n;
                    current.BravoCount = n;
                    RebuildBody();
                }, 12, bold: sel);
                TacticalTheme.Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(14f + i * (chipW + 8f), -42f), new Vector2(chipW, 30f));
            }

            // Alpha & Bravo individual steppers
            BuildStepperRow(col, "ОТРЯД «АЛЬФА» (СОЮЗНИКИ)", current.AlphaCount, 84f, colW, TacticalTheme.AccentSteel, delta =>
            {
                current.AlphaCount = SimMath.Clamp(current.AlphaCount + delta, 2, 50);
                RebuildBody();
            });
            BuildStepperRow(col, "ОТРЯД «БРАВО» (ПРОТИВНИК)", current.BravoCount, 128f, colW, TacticalTheme.AccentNegative, delta =>
            {
                current.BravoCount = SimMath.Clamp(current.BravoCount + delta, 2, 50);
                RebuildBody();
            });

            // 5. COMBAT SYSTEMS & ENVIRONMENT TOGGLES
            float sysTop = 180f;
            AddSectionHeader(col, "Параметры боя", sysTop, colW);

            float ty = sysTop + 30f;
            BuildToggleRow(col, "Гражданские на карте", current.EnableCivilians ? $"ВКЛ · {current.CivilianCount} чел." : "ВЫКЛ", current.EnableCivilians, ty, colW, () =>
            {
                current.EnableCivilians = !current.EnableCivilians;
                if (current.EnableCivilians && current.CivilianCount <= 0) current.CivilianCount = 6;
                RebuildBody();
            }, current.EnableCivilians ? (Action)(() =>
            {
                int[] steps = { 4, 8, 12, 18 };
                int next = steps[0];
                for (int k = 0; k < steps.Length; k++)
                {
                    if (current.CivilianCount < steps[k]) { next = steps[k]; break; }
                }
                current.CivilianCount = next;
                RebuildBody();
            }) : null, "ЧИСЛО");

            BuildToggleRow(col, "Военная техника (БТР / Бронеавто)", current.EnableVehicles ? "ВКЛ (ИИ обеих сторон)" : "ВЫКЛ", current.EnableVehicles, ty + 42f, colW, () =>
            {
                current.EnableVehicles = !current.EnableVehicles;
                RebuildBody();
            });

            BuildToggleRow(col, "FPV-дроны и тактическая поддержка", current.EnableFpvDrones ? "ВКЛ [Shift+F]" : "ВЫКЛ", current.EnableFpvDrones, ty + 84f, colW, () =>
            {
                current.EnableFpvDrones = !current.EnableFpvDrones;
                RebuildBody();
            });

            BuildToggleRow(col, "Сдача в плен и ложная сдача (Perfidy)", current.EnableSurrenderPerfidy ? "ВКЛ (реализм)" : "ВЫКЛ", current.EnableSurrenderPerfidy, ty + 126f, colW, () =>
            {
                current.EnableSurrenderPerfidy = !current.EnableSurrenderPerfidy;
                RebuildBody();
            });

            BuildToggleRow(col, "Глубокая анатомия (20 органов и шок)", current.EnableDeepAnatomy ? "ВКЛ" : "ВЫКЛ", current.EnableDeepAnatomy, ty + 168f, colW, () =>
            {
                current.EnableDeepAnatomy = !current.EnableDeepAnatomy;
                RebuildBody();
            });

            // Player role toggle
            float roleY = ty + 216f;
            float halfW = (colW - 28f - 8f) / 2f;
            Button joinBtn = TacticalTheme.CreateButton(col, "Играть за «Альфу»", current.JoinAsPlayer ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
            {
                current.JoinAsPlayer = true;
                RebuildBody();
            }, 12, bold: current.JoinAsPlayer);
            TacticalTheme.Place((RectTransform)joinBtn.transform, new Vector2(0f, 1f), new Vector2(14f, -roleY), new Vector2(halfW, 38f));

            Button specBtn = TacticalTheme.CreateButton(col, "Наблюдать", !current.JoinAsPlayer ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary, () =>
            {
                current.JoinAsPlayer = false;
                RebuildBody();
            }, 12, bold: !current.JoinAsPlayer);
            TacticalTheme.Place((RectTransform)specBtn.transform, new Vector2(1f, 1f), new Vector2(-14f, -roleY), new Vector2(halfW, 38f));

            // 6. LIVE SUMMARY CARD
            float sumY = 486f;
            Image card = TacticalTheme.CreatePanel(col, "SummaryCard", TacticalTheme.BgCard, TacticalTheme.BorderSubtle, raycast: false);
            TacticalTheme.Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -sumY), new Vector2(colW - 28f, 134f));

            Image stripe = TacticalTheme.CreateHairline(card.transform, "SumStripe", TacticalTheme.AccentOrange);
            stripe.rectTransform.anchorMin = new Vector2(0f, 0f);
            stripe.rectTransform.anchorMax = new Vector2(0f, 1f);
            stripe.rectTransform.pivot = new Vector2(0f, 0.5f);
            stripe.rectTransform.anchoredPosition = Vector2.zero;
            stripe.rectTransform.sizeDelta = new Vector2(3f, 0f);

            Text sHead = TacticalTheme.CreateText(card.transform, "Итоговая конфигурация", 11, TacticalTheme.AccentOrange, TextAnchor.MiddleLeft, bold: true);
            TacticalTheme.Place(sHead.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -10f), new Vector2(300f, 18f));

            Text sBody = TacticalTheme.CreateText(card.transform, QuickBattleCatalog.BuildSummaryRu(in current), 13, TacticalTheme.TextPrimary, TextAnchor.UpperLeft, wrap: true);
            TacticalTheme.Place(sBody.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -34f), new Vector2(colW - 56f, 52f));

            int totalBots = current.AlphaCount + current.BravoCount;
            string perfHint = totalBots <= 24
                ? "Расчётная нагрузка: низкая"
                : (totalBots <= 50
                    ? "Расчётная нагрузка: средняя"
                    : "Расчётная нагрузка: высокая");
            Color perfCol = totalBots <= 24 ? TacticalTheme.AccentPositive : (totalBots <= 50 ? TacticalTheme.AccentBrass : TacticalTheme.AccentNegative);
            Text sPerf = TacticalTheme.CreateText(card.transform, perfHint, 11, perfCol, TextAnchor.MiddleLeft);
            TacticalTheme.Place(sPerf.rectTransform, new Vector2(0f, 0f), new Vector2(14f, 12f), new Vector2(colW - 56f, 20f));
        }

        private void BuildStepperRow(RectTransform col, string label, int value, float topY, float colW, Color accent, Action<int> onDelta)
        {
            Image row = TacticalTheme.CreatePanel(col, "Row_" + label, TacticalTheme.BgCard, TacticalTheme.BorderHairline, raycast: false);
            TacticalTheme.Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -topY), new Vector2(colW - 28f, 36f));

            Image bar = TacticalTheme.CreateHairline(row.transform, "Bar", accent);
            bar.rectTransform.anchorMin = new Vector2(0f, 0f);
            bar.rectTransform.anchorMax = new Vector2(0f, 1f);
            bar.rectTransform.pivot = new Vector2(0f, 0.5f);
            bar.rectTransform.anchoredPosition = Vector2.zero;
            bar.rectTransform.sizeDelta = new Vector2(3f, 0f);

            Text lbl = TacticalTheme.CreateText(row.transform, label, 12, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, bold: true);
            TacticalTheme.Place(lbl.rectTransform, new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(260f, 24f));

            Button m5 = TacticalTheme.CreateButton(row.transform, "-5", TacticalButtonStyle.Secondary, () => onDelta(-5), 12, bold: true);
            TacticalTheme.Place((RectTransform)m5.transform, new Vector2(1f, 0.5f), new Vector2(-192f, 0f), new Vector2(38f, 26f));

            Button m1 = TacticalTheme.CreateButton(row.transform, "-1", TacticalButtonStyle.Secondary, () => onDelta(-1), 12, bold: true);
            TacticalTheme.Place((RectTransform)m1.transform, new Vector2(1f, 0.5f), new Vector2(-148f, 0f), new Vector2(36f, 26f));

            Text val = TacticalTheme.CreateText(row.transform, value.ToString(), 15, accent, TextAnchor.MiddleCenter, bold: true);
            TacticalTheme.Place(val.rectTransform, new Vector2(1f, 0.5f), new Vector2(-94f, 0f), new Vector2(46f, 26f));

            Button p1 = TacticalTheme.CreateButton(row.transform, "+1", TacticalButtonStyle.Secondary, () => onDelta(1), 12, bold: true);
            TacticalTheme.Place((RectTransform)p1.transform, new Vector2(1f, 0.5f), new Vector2(-50f, 0f), new Vector2(36f, 26f));

            Button p5 = TacticalTheme.CreateButton(row.transform, "+5", TacticalButtonStyle.Secondary, () => onDelta(5), 12, bold: true);
            TacticalTheme.Place((RectTransform)p5.transform, new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(38f, 26f));
        }

        private void BuildToggleRow(
            RectTransform col,
            string label,
            string stateLabel,
            bool isOn,
            float topY,
            float colW,
            Action onToggle,
            Action onAuxClick = null,
            string auxLabel = null)
        {
            Image row = TacticalTheme.CreatePanel(col, "Tog_" + label, TacticalTheme.BgCard, TacticalTheme.BorderHairline, raycast: false);
            TacticalTheme.Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(14f, -topY), new Vector2(colW - 28f, 36f));

            Text lbl = TacticalTheme.CreateText(row.transform, label, 12, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft);
            TacticalTheme.Place(lbl.rectTransform, new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(colW - (onAuxClick != null ? 302f : 234f), 24f));

            if (onAuxClick != null && !string.IsNullOrEmpty(auxLabel))
            {
                Button aux = TacticalTheme.CreateButton(row.transform, auxLabel, TacticalButtonStyle.Secondary, onAuxClick, 11, bold: true);
                TacticalTheme.Place((RectTransform)aux.transform, new Vector2(1f, 0.5f), new Vector2(-176f, 0f), new Vector2(64f, 26f));
            }

            Button btn = TacticalTheme.CreateButton(
                row.transform,
                stateLabel,
                isOn ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary,
                onToggle,
                11,
                bold: isOn,
                customTextColor: isOn ? TacticalTheme.TextPrimary : TacticalTheme.TextSecondary);
            TacticalTheme.Place((RectTransform)btn.transform, new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(162f, 26f));
        }

        private void OnClickLaunchBattle()
        {
            QuickBattleConfig launchCfg = current;
            launchCfg.Sanitize();
            HideInternal();
            int gen = ++launchGeneration;
            StartCoroutine(ExecuteQuickBattleRoutine(gen, launchCfg));
        }

        private static PendingArenaKind ToPendingArenaKind(QuickBattleMapId map)
        {
            switch (map)
            {
                case QuickBattleMapId.TrenchRedoubt: return PendingArenaKind.TrenchRedoubt;
                case QuickBattleMapId.AssaultHouse: return PendingArenaKind.AssaultHouse;
                case QuickBattleMapId.HighwayCheckpoint: return PendingArenaKind.HighwayCheckpoint;
                case QuickBattleMapId.UrbanCrossroads: return PendingArenaKind.UrbanCrossroads;
                case QuickBattleMapId.WarehouseDepot: return PendingArenaKind.WarehouseDepot;
                case QuickBattleMapId.Labyrinth: return PendingArenaKind.Labyrinth;
                default: return PendingArenaKind.CqbRoom;
            }
        }

        private IEnumerator ExecuteQuickBattleRoutine(int gen, QuickBattleConfig cfg)
        {
            // 1. Apply gameplay & lighting configuration before map transition
            MissionDirector.StopActiveMission();
            if (ModConfig.LightingMode != null) ModConfig.LightingMode.Value = cfg.LightingMode;
            if (ModConfig.EnablePrisonerOverhaul != null) ModConfig.EnablePrisonerOverhaul.Value = cfg.EnableSurrenderPerfidy;
            if (ModConfig.EnableFakeSurrenderPerfidy != null) ModConfig.EnableFakeSurrenderPerfidy.Value = cfg.EnableSurrenderPerfidy;
            if (ModConfig.EnableDeepAnatomy != null) ModConfig.EnableDeepAnatomy.Value = cfg.EnableDeepAnatomy;
            ModConfig.NotifyOptimizationChanged();

            DynamicWeatherAndAcousticsSystem.Instance?.ApplyWeather((WeatherMode)cfg.WeatherMode);
            Time.timeScale = 1f;

            bool isCustom = QuickBattleCatalog.IsCustomArena(cfg.Map);
            PendingArenaKind arenaKind = isCustom ? ToPendingArenaKind(cfg.Map) : PendingArenaKind.None;
            string targetScene = isCustom ? "CombatZone" : QuickBattleCatalog.GetVanillaSceneName(cfg.Map);

            // 2. Launch arena or vanilla map
            if (isCustom)
            {
                TestRoomBuilder.LaunchArena(arenaKind, suppressDefaultSquads: true);
            }
            else
            {
                TestRoomBuilder.PendingArena = PendingArenaKind.None;
                TestRoomBuilder.SuppressNextDefaultSquads = false;
                SceneFlow.ToBattle(targetScene);
            }

            // 3. Wait cleanly until map, BattleDirector, and custom NavMesh (if custom) are ready
            bool loadReady = false;
            float deadline = Time.realtimeSinceStartup + 18f;
            while (Time.realtimeSinceStartup < deadline)
            {
                if (gen != launchGeneration) yield break;
                bool sceneOk = string.Equals(SceneManager.GetActiveScene().name, targetScene, StringComparison.OrdinalIgnoreCase);
                bool dirOk = BattleDirector.Instance != null;
                bool arenaOk = !isCustom || (TestRoomBuilder.ActiveArenaKind == arenaKind && TestRoomBuilder.NavMeshReady);
                if (sceneOk && dirOk && arenaOk && !LoadingScreen.Busy)
                {
                    loadReady = true;
                    break;
                }
                yield return null;
            }

            if (gen != launchGeneration) yield break;
            if (!loadReady)
            {
                Plugin.Log?.LogWarning($"[QuickBattle] Timed out waiting for '{targetScene}' / NavMesh readiness.");
                yield break;
            }
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null)
            {
                Plugin.Log?.LogWarning($"[QuickBattle] BattleDirector unavailable after loading '{targetScene}'.");
                yield break;
            }

            yield return null;
            yield return null;
            if (gen != launchGeneration) yield break;

            // 4. Clean arena & prewarm object pools
            TestRoomBuilder.ClearAllSoldiers();
            CivilianManager.Instance?.ClearAllCivilians();
            TacticalVehicleSystem.Instance?.ClearAll();
            FpvDroneSystem.Instance?.ClearAll();
            TacticalCombatManager.Instance?.ResetAll();
            if (SandboxEditor.Instance != null && TacticalReflectionCache.SandboxEditorHold != null)
            {
                try { TacticalReflectionCache.SandboxEditorHold(SandboxEditor.Instance, false); }
                catch (Exception ex) { ModDiagnostics.LogCaught("QuickBattle.ReleaseHold", ex); }
            }
            Time.timeScale = 1f;
            yield return null;
            if (gen != launchGeneration) yield break;

            FrameWarmupSystem.Instance?.TriggerWarmup(cfg.AlphaCount + cfg.BravoCount);

            // 5. Compute balanced bases for vanilla maps or custom arenas
            Vector3 alphaBase, bravoBase, centerPoint;
            if (isCustom)
            {
                float sx = TestRoomBuilder.GetArenaSpawnX(arenaKind);
                alphaBase = TestRoomBuilder.RoomOrigin + new Vector3(-sx, 0.05f, 0f);
                bravoBase = TestRoomBuilder.RoomOrigin + new Vector3(sx, 0.05f, 0f);
                centerPoint = TestRoomBuilder.RoomOrigin + new Vector3(0f, 0.05f, 0f);
            }
            else
            {
                ResolveVanillaBases(out alphaBase, out bravoBase, out centerPoint);
            }

            // 6. Staggered alternating spawn for Alpha & Bravo (zero single-frame spike + zero turn-order skew!)
            int batch = FrameWarmupModel.ComputeSpawnBatchSize(
                cfg.AlphaCount + cfg.BravoCount,
                ModConfig.RagdollSolverPreset != null ? ModConfig.RagdollSolverPreset.Value : 1,
                TestLabConfig.IsHeadless);
            int maxCount = Math.Max(cfg.AlphaCount, cfg.BravoCount);
            int inFrame = 0;
            CombatBrain leadAlpha = null;

            for (int i = 0; i < maxCount; i++)
            {
                bool alphaFirst = (i & 1) == 0;
                for (int pass = 0; pass < 2; pass++)
                {
                    int team = ((pass == 0) == alphaFirst) ? 0 : 1;
                    int limit = team == 0 ? cfg.AlphaCount : cfg.BravoCount;
                    if (i >= limit) continue;

                    Vector3 spawnPos, laneObj;
                    float yaw;
                    CombatBrain.Role role;

                    if (isCustom)
                    {
                        TestRoomBuilder.GetArenaSpawnSlot(arenaKind, team, i, out spawnPos, out yaw, out role, out laneObj);
                        // Slight deterministic jitter when count exceeds base slot count so bots never stack!
                        if (i >= 8)
                        {
                            float ring = (i / 8) * 1.65f;
                            float ang = (i * 1.9f) + (team * 3.14159265f);
                            spawnPos += new Vector3(Mathf.Cos(ang) * ring, 0f, Mathf.Sin(ang) * ring);
                        }
                    }
                    else
                    {
                        Vector3 basePt = team == 0 ? alphaBase : bravoBase;
                        Vector3 oppPt = team == 0 ? bravoBase : alphaBase;
                        Vector3 fwd = (oppPt - basePt);
                        fwd.y = 0f;
                        if (fwd.sqrMagnitude < 1f) fwd = team == 0 ? Vector3.right : Vector3.left;
                        fwd.Normalize();
                        Vector3 side = new Vector3(-fwd.z, 0f, fwd.x);

                        int row = i / 6;
                        int col = (i % 6) - 2;
                        spawnPos = basePt - fwd * (row * 2.8f) + side * (col * 3.4f);
                        laneObj = Vector3.Lerp(centerPoint, oppPt, 0.35f) + side * (col * 2.6f);
                        yaw = Mathf.Atan2(fwd.x, fwd.z) * 57.29578f;
                        role = i == 0 ? CombatBrain.Role.Commander
                            : (i % 7 == 3 ? CombatBrain.Role.Medic
                            : (i % 5 == 2 ? CombatBrain.Role.Gunner
                            : (i % 8 == 5 ? CombatBrain.Role.Sniper : CombatBrain.Role.Rifleman)));
                    }

                    if (NavMesh.SamplePosition(spawnPos, out NavMeshHit hit, isCustom ? 6f : 22f, -1))
                        spawnPos = hit.position;
                    if (NavMesh.SamplePosition(laneObj, out NavMeshHit objHit, isCustom ? 8f : 22f, -1))
                        laneObj = objHit.position;

                    CombatBrain b = dir.Spawn(team, spawnPos, role, yaw);
                    if (b != null)
                    {
                        b.Objective = laneObj;
                        b.HasObjective = true;
                        b.HomeBase = team == 0 ? alphaBase : bravoBase;
                        b.HasHome = true;
                        b.Attack = true;
                        if (team == 0 && leadAlpha == null) leadAlpha = b;
                    }

                    if (++inFrame >= batch)
                    {
                        inFrame = 0;
                        yield return null;
                        if (gen != launchGeneration) yield break;
                    }
                }
            }

            // 7. Optional Civilians
            if (cfg.EnableCivilians && cfg.CivilianCount > 0 && CivilianManager.Instance != null)
            {
                Vector3 civPos = centerPoint;
                if (NavMesh.SamplePosition(civPos, out NavMeshHit cHit, 14f, -1)) civPos = cHit.position;
                CivilianManager.Instance.SpawnMixedCrowd(civPos, cfg.CivilianCount);
                yield return null;
                if (gen != launchGeneration) yield break;
            }

            // 8. Optional AI Military Vehicles
            if (cfg.EnableVehicles && TacticalVehicleSystem.Instance != null)
            {
                VehicleTypeId vType = (isCustom && (arenaKind == PendingArenaKind.CqbRoom || arenaKind == PendingArenaKind.AssaultHouse))
                    ? VehicleTypeId.ArmoredCar_TigrM
                    : VehicleTypeId.APC_BTR82A;

                Vector3 va = alphaBase + new Vector3(0f, 0.2f, 4.5f);
                Vector3 vb = bravoBase + new Vector3(0f, 0.2f, -4.5f);
                if (NavMesh.SamplePosition(va, out NavMeshHit hA, 14f, -1)) va = hA.position;
                if (NavMesh.SamplePosition(vb, out NavMeshHit hB, 14f, -1)) vb = hB.position;

                Vector3 dirA = (bravoBase - alphaBase); dirA.y = 0f;
                Quaternion rotA = dirA.sqrMagnitude > 0.1f ? ModCameraUtil.SafeLookRotation(dirA.normalized, Vector3.up) : Quaternion.identity;
                Quaternion rotB = dirA.sqrMagnitude > 0.1f ? ModCameraUtil.SafeLookRotation(-dirA.normalized, Vector3.up) : Quaternion.Euler(0f, 180f, 0f);

                TacticalVehicleSystem.Instance.SpawnVehicle(vType, va, rotA, VehicleFaction.Alpha, aiControlled: true);
                TacticalVehicleSystem.Instance.SpawnVehicle(vType, vb, rotB, VehicleFaction.Bravo, aiControlled: true);
            }

            // 9. Finalize environment, grid, clock & camera/possession
            DynamicWeatherAndAcousticsSystem.Instance?.ApplyWeather((WeatherMode)cfg.WeatherMode);
            ModConfig.NotifyOptimizationChanged();
            TacticalCombatManager.Instance?.RebuildSpatialGrids();
            try { dir.ResetBattleClock(); }
            catch (Exception ex) { ModDiagnostics.LogCaught("QuickBattle.ResetClock", ex); }

            if (cfg.JoinAsPlayer && leadAlpha != null && TacticalReflectionCache.DirectorPossess != null)
            {
                try { TacticalReflectionCache.DirectorPossess(dir, leadAlpha); }
                catch (Exception ex) { ModDiagnostics.LogCaught("QuickBattle.Possess", ex); }
            }
            else
            {
                dir.LookFrom(centerPoint + new Vector3(0f, 28f, -34f), centerPoint + new Vector3(0f, 1.2f, 0f));
            }

            string fpvNote = cfg.EnableFpvDrones ? " · FPV: [Shift+F]" : "";
            dir.Notice?.Invoke($"Быстрый бой: {QuickBattleCatalog.MapNameRu(cfg.Map)} ({cfg.AlphaCount}v{cfg.BravoCount}, {QuickBattleCatalog.LightingNameRu(cfg.LightingMode)}/{QuickBattleCatalog.WeatherNameRu(cfg.WeatherMode)}){fpvNote}");
            Plugin.Log?.LogInfo($"[QuickBattle] Started '{cfg.Map}' {cfg.AlphaCount}v{cfg.BravoCount} Light={cfg.LightingMode} Weather={cfg.WeatherMode} Civ={cfg.EnableCivilians}({cfg.CivilianCount}) Veh={cfg.EnableVehicles} FPV={cfg.EnableFpvDrones} Join={cfg.JoinAsPlayer}");
        }

        private static void ResolveVanillaBases(out Vector3 alphaBase, out Vector3 bravoBase, out Vector3 center)
        {
            center = Vector3.zero;
            var covers = CoverPoint.All;
            if (covers != null && covers.Count >= 4)
            {
                Vector3 sum = Vector3.zero;
                int cnt = 0;
                for (int i = 0; i < covers.Count; i++)
                {
                    if (covers[i] == null) continue;
                    sum += covers[i].Position;
                    cnt++;
                }
                if (cnt > 0) center = sum / cnt;
            }

            // Balanced West vs East bases (36m each side from map cover centroid)
            alphaBase = center + new Vector3(-36f, 0.5f, 0f);
            bravoBase = center + new Vector3(36f, 0.5f, 0f);
            if (NavMesh.SamplePosition(alphaBase, out NavMeshHit ha, 30f, -1)) alphaBase = ha.position;
            if (NavMesh.SamplePosition(bravoBase, out NavMeshHit hb, 30f, -1)) bravoBase = hb.position;
            center = (alphaBase + bravoBase) * 0.5f;
        }
    }
}
