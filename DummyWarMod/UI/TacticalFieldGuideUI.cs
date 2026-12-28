using System;
using System.Collections;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Maps;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    /// <summary>
    /// Player onboarding &amp; reference system for the v2 Contextual Radial Wheel [Y]:
    /// 1. Pause Menu Field Guide modal ("? Памятка: Колесо [Y] и Тактика") styled in TacticalTheme.
    /// 2. One-time non-blocking 11s onboarding banner on first soldier possession (ModConfig.RadialOnboardingShown).
    /// 3. Interactive 4-step CQB Training Drill in TestRoom ("Комната CQB (Тест)") teaching Ping/Pages,
    ///    Surrender Dialogue, Search + Bind Hands, and Interrogation -> ATAK minimap intel.
    /// </summary>
    public sealed class TacticalFieldGuideUI : MonoBehaviour
    {
        public static TacticalFieldGuideUI Instance { get; private set; }
        public static bool IsGuideOpen => Instance != null && Instance.guideOpen;

        private Canvas hudCanvas;
        private RectTransform guideBackdrop;
        private RectTransform bannerRoot;
        private Text bannerTitleText;
        private Text bannerBodyText;

        private bool guideOpen;
        private bool onboardingBannerActive;
        private float onboardingExpiresAt;

        // Interactive 4-step CQB drill state
        private RadialDrillStep drillStep = RadialDrillStep.Inactive;
        private float drillCompletedHideAt;
        private bool drillPendingMapLoad;
        private bool drillSawWheelOrPing;
        private CombatBrain drillTarget;
        private float nextDrillRespawnAt;
        private int drillRespawnFailures;
        private const int MaxDrillRespawnFailures = 5;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            drillPendingMapLoad = false;
            if (hudCanvas != null) Destroy(hudCanvas.gameObject);
            hudCanvas = null;
            guideBackdrop = null;
            bannerRoot = null;
            bannerTitleText = null;
            bannerBodyText = null;
            drillTarget = null;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            CloseGuideInternal();
            onboardingBannerActive = false;
            RefreshBannerVisibility();

            if (drillPendingMapLoad)
            {
                bool isCombatZone = string.Equals(scene.name, "CombatZone", StringComparison.OrdinalIgnoreCase);
                drillPendingMapLoad = false;
                if (isCombatZone)
                {
                    StartCoroutine(SetupCqbDrillAfterLoadRoutine());
                }
            }
            else if (drillStep != RadialDrillStep.Inactive)
            {
                drillStep = RadialDrillStep.Inactive;
                drillTarget = null;
                RefreshBannerVisibility();
            }
        }

        private static RadialLanguage ActiveLang =>
            RadialInteractionModel.ParseLanguage(ModConfig.UiLanguage != null ? ModConfig.UiLanguage.Value : "ru");

        private static string Loc(string ru, string en) => ActiveLang == RadialLanguage.En ? en : ru;

        public static void OpenGuide()
        {
            if (Instance == null) return;
            Instance.OpenGuideInternal();
        }

        public static void CloseGuide()
        {
            if (Instance == null) return;
            Instance.CloseGuideInternal();
        }

        private void Update()
        {
            if (DummyWarMod.TestLab.TestLabConfig.AutoRunEnabled) return;

            if (guideOpen)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    ModUI.ConsumeEscapeThisFrame();
                    CloseGuideInternal();
                    return;
                }
            }

            BattleDirector dir = BattleDirector.Instance;
            bool possessedAlive = dir != null && dir.Mode == BattleDirector.ViewMode.Possessed
                && dir.Possessed != null && dir.Possessed.Alive;

            // 1. One-time first-possession onboarding tip (never blocks mouse or movement!)
            if (possessedAlive && drillStep == RadialDrillStep.Inactive && !GameMenu.Blocking && !OperatorLoadoutUI.IsOpen)
            {
                if (ModConfig.RadialOnboardingShown != null && !ModConfig.RadialOnboardingShown.Value && !onboardingBannerActive)
                {
                    ModConfig.RadialOnboardingShown.Value = true;
                    onboardingBannerActive = true;
                    onboardingExpiresAt = Time.unscaledTime + 11.5f;
                    EnsureCanvasAndBanner();
                    bannerTitleText.text = Loc("КОЛЕСО ВЗАИМОДЕЙСТВИЯ [Y] · БЫСТРЫЙ СТАРТ", "RADIAL WHEEL [Y] · QUICK START");
                    bannerBodyText.text = Loc(
                        "• Зажмите [Y] на враге/пленном/союзнике/двери  • Быстрый флик мышью или [1..6]\n" +
                        "• [Tab] — Стр. 2 · Колесо мыши — смена цели в прицеле · Пауза [Esc] -> «? Памятка»",
                        "• Hold [Y] on enemy/POW/ally/door  • Fast mouse flick or [1..6]\n" +
                        "• [Tab] — Page 2 · ScrollWheel — cycle target · Pause [Esc] -> '? Field Guide'");
                    RefreshBannerVisibility();
                }
            }

            if (onboardingBannerActive)
            {
                KeyCode yKey = ModConfig.PrisonerCommandKey != null ? ModConfig.PrisonerCommandKey.Value : KeyCode.Y;
                if (Time.unscaledTime >= onboardingExpiresAt || Input.GetKeyDown(yKey) || ContextualRadialMenu.IsOpen)
                {
                    onboardingBannerActive = false;
                    RefreshBannerVisibility();
                }
            }

            // 2. Interactive 4-step CQB Training Drill progression
            if (drillStep != RadialDrillStep.Inactive)
            {
                TickTrainingDrill(dir);
            }
        }

        private void TickTrainingDrill(BattleDirector dir)
        {
            if (ContextualRadialMenu.IsOpen || (TacticalPingSystem.Instance != null && TacticalPingSystem.Instance.ActivePingCount > 0))
            {
                drillSawWheelOrPing = true;
            }

            // Respawn target if killed accidentally during practice (with cooldown & retry cap)
            if (drillTarget != null && drillTarget.Alive)
            {
                drillRespawnFailures = 0;
            }
            else if (drillStep != RadialDrillStep.Completed && dir != null && dir.Possessed != null && Time.unscaledTime >= nextDrillRespawnAt && drillRespawnFailures < MaxDrillRespawnFailures)
            {
                nextDrillRespawnAt = Time.unscaledTime + 0.75f;
                SpawnDrillTargetInFrontOfPlayer(dir);
                if (drillTarget == null || !drillTarget.Alive) drillRespawnFailures++;
                else drillRespawnFailures = 0;
            }

            bool surrendered = drillTarget != null && drillTarget.Alive && drillTarget.Captive != CombatBrain.Captivity.None;
            SoldierTacticalState st = (drillTarget != null && TacticalCombatManager.Instance != null)
                ? TacticalCombatManager.Instance.GetState(drillTarget)
                : null;
            bool disarmed = st != null && st.CompletelyDisarmed;
            bool bound = st != null && st.HandsBound;
            bool interrogated = st != null && st.Interrogated;

            RadialDrillStep next = RadialTrainingDrillModel.AdvanceStep(
                drillStep, drillSawWheelOrPing, surrendered, disarmed, bound, interrogated);
            if (next != drillStep)
            {
                drillStep = next;
                UpdateDrillBannerText();
                try { UISound.Click(); } catch (Exception ex) { ModDiagnostics.LogCaught("FieldGuide.DrillStepClick", ex); }
                if (drillStep == RadialDrillStep.Completed)
                {
                    drillCompletedHideAt = Time.unscaledTime + 7.5f;
                    dir?.Notice?.Invoke(Loc("ТРЕНИРОВКА ЗАВЕРШЕНА: Вы освоили колесо [Y], плен и допрос!", "DRILL COMPLETE: Radial [Y], capture & interrogation mastered!"));
                }
            }

            if (drillStep == RadialDrillStep.Completed && Time.unscaledTime >= drillCompletedHideAt)
            {
                drillStep = RadialDrillStep.Inactive;
                RefreshBannerVisibility();
            }
        }

        private void UpdateDrillBannerText()
        {
            EnsureCanvasAndBanner();
            RadialLanguage lang = ActiveLang;
            bannerTitleText.text = RadialTrainingDrillModel.GetStepTitle(drillStep, lang);
            bannerBodyText.text = RadialTrainingDrillModel.GetStepInstruction(drillStep, lang);
            RefreshBannerVisibility();
        }

        private void LateUpdate()
        {
            if (!DummyWarMod.TestLab.TestLabConfig.AutoRunEnabled)
                RefreshBannerVisibility();
        }

        private void RefreshBannerVisibility()
        {
            if (bannerRoot == null) return;
            bool show = (onboardingBannerActive || drillStep != RadialDrillStep.Inactive)
                && !guideOpen && !OperatorLoadoutUI.IsOpen && !GameMenu.Blocking;
            if (bannerRoot.gameObject.activeSelf != show)
                bannerRoot.gameObject.SetActive(show);
        }

        public void StartCqbTrainingDrill()
        {
            CloseGuideInternal();
            GameMenu gm = FindFirstObjectByType<GameMenu>();
            if (gm != null && GameMenu.Blocking)
            {
                try { gm.Resume(); }
                catch (Exception ex) { ModDiagnostics.LogCaught("FieldGuide.ResumePause", ex); }
            }

            BattleDirector dir = BattleDirector.Instance;
            if (dir != null && string.Equals(SceneManager.GetActiveScene().name, "CombatZone", StringComparison.OrdinalIgnoreCase) && TestRoomBuilder.IsTestRoomActive)
            {
                StartCoroutine(SetupDrillInActiveSceneRoutine(dir));
                return;
            }

            // Launch CQB TestRoom arena cleanly (without default 7v7 firefight) and attach drill once loaded!
            drillPendingMapLoad = true;
            TestRoomBuilder.PendingArena = PendingArenaKind.CqbRoom;
            TestRoomBuilder.SuppressNextDefaultSquads = true;
            BattleSetup.Mode = GameMode.Sandbox;
            SceneFlow.ToBattle("CombatZone");
        }

        private IEnumerator SetupCqbDrillAfterLoadRoutine()
        {
            float waitStart = Time.realtimeSinceStartup;
            while ((BattleDirector.Instance == null || LoadingScreen.Busy || !TestRoomBuilder.NavMeshReady)
                && Time.realtimeSinceStartup - waitStart < 15f)
            {
                yield return null;
            }
            yield return null;
            if (BattleDirector.Instance != null && !LoadingScreen.Busy && TestRoomBuilder.NavMeshReady)
            {
                yield return SetupDrillInActiveSceneRoutine(BattleDirector.Instance);
            }
            else
            {
                Plugin.Log?.LogWarning("[FieldGuide] CQB drill aborted: CombatZone or NavMesh not ready after 15s.");
            }
        }

        private IEnumerator SetupDrillInActiveSceneRoutine(BattleDirector dir)
        {
            if (SandboxEditor.Instance != null)
            {
                try { TacticalReflectionCache.SandboxEditorHold?.Invoke(SandboxEditor.Instance, false); }
                catch (Exception ex) { ModDiagnostics.LogCaught("FieldGuide.SandboxHoldFalse", ex); }
            }
            Time.timeScale = 1f;
            yield return null;

            // Ensure player possesses an Alpha soldier
            if (dir.Possessed == null || !dir.Possessed.Alive)
            {
                CombatBrain alpha = null;
                for (int i = 0; i < CombatBrain.All.Count; i++)
                {
                    CombatBrain b = CombatBrain.All[i];
                    if (b != null && b.Alive && b.Team == 0) { alpha = b; break; }
                }
                if (alpha == null)
                {
                    Vector3 spawnPos = TestRoomBuilder.IsTestRoomActive
                        ? TestRoomBuilder.RoomOrigin + new Vector3(-8f, 0.05f, 0f)
                        : Vector3.zero;
                    if (NavMesh.SamplePosition(spawnPos, out NavMeshHit nh, 6f, -1)) spawnPos = nh.position;
                    alpha = dir.Spawn(0, spawnPos, CombatBrain.Role.Rifleman, 90f);
                }
                if (alpha != null)
                {
                    try { TacticalReflectionCache.DirectorPossess?.Invoke(dir, alpha); }
                    catch (Exception ex) { ModDiagnostics.LogCaught("FieldGuide.PossessDrill", ex); }
                }
            }

            yield return null;
            SpawnDrillTargetInFrontOfPlayer(dir);

            drillSawWheelOrPing = false;
            drillRespawnFailures = 0;
            nextDrillRespawnAt = 0f;
            onboardingBannerActive = false;
            drillStep = RadialDrillStep.OpenWheelOrPing;
            UpdateDrillBannerText();
        }

        private void SpawnDrillTargetInFrontOfPlayer(BattleDirector dir)
        {
            if (dir == null || dir.Possessed == null) return;
            CombatBrain player = dir.Possessed;
            Vector3 pPos = TacticalCombatManager.SafePos(player);
            Vector3 fwd = player.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
            fwd.Normalize();

            Vector3 tgtPos = pPos + fwd * 6.0f;
            if (NavMesh.SamplePosition(tgtPos, out NavMeshHit hit, 5f, -1)) tgtPos = hit.position;
            float yaw = Mathf.Atan2(-fwd.x, -fwd.z) * 57.29578f;

            drillTarget = dir.Spawn(1, tgtPos, CombatBrain.Role.Rifleman, yaw);
            if (drillTarget != null)
            {
                drillTarget.Attack = false;
                if (drillTarget.Body != null && drillTarget.Body.Rifle != null)
                {
                    // Empty mag so the practice target does not shoot the player during tutorial
                    drillTarget.Body.Rifle.Rounds = 0;
                }
                SoldierTacticalState st = TacticalCombatManager.Instance?.GetState(drillTarget);
                if (st != null)
                {
                    st.Traits.Archetype = BotArchetype.Rookie;
                    st.Morale.OnWounded(0.80f);
                    st.Suppression.AddCombatShock(0.65f);
                }
            }

            // Ensure at least 2 distant passive Bravo contacts exist so Interrogation step lights up ATAK minimap!
            int enemyCount = 0;
            for (int i = 0; i < CombatBrain.All.Count; i++)
            {
                CombatBrain b = CombatBrain.All[i];
                if (b != null && b.Alive && b.Team != player.Team && b != drillTarget) enemyCount++;
            }
            for (int e = enemyCount; e < 2; e++)
            {
                Vector3 farPos = pPos + fwd * (22f + e * 6f) + Vector3.Cross(Vector3.up, fwd) * (e == 0 ? -6f : 6f);
                if (NavMesh.SamplePosition(farPos, out NavMeshHit fh, 8f, -1)) farPos = fh.position;
                CombatBrain scout = dir.Spawn(1, farPos, CombatBrain.Role.Rifleman, yaw);
                if (scout != null) scout.Attack = false;
            }
            TacticalCombatManager.Instance?.RebuildSpatialGrids();
        }

        private void EnsureCanvasAndBanner()
        {
            if (hudCanvas != null) return;

            GameObject canvasGo = new GameObject("DW_TacticalFieldGuideCanvas");
            DontDestroyOnLoad(canvasGo);
            hudCanvas = canvasGo.AddComponent<Canvas>();
            hudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            hudCanvas.sortingOrder = 610;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            // Keep available UI space at least 1920x1080, including ultrawide viewports.
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            canvasGo.AddComponent<GraphicRaycaster>();

            // Compact non-blocking top-right onboarding / training drill banner
            Image bannerImg = TacticalTheme.CreatePanel(
                (RectTransform)hudCanvas.transform,
                "DW_OnboardingBanner",
                TacticalTheme.BgPanelOpaque,
                TacticalTheme.BorderSubtle,
                raycast: false);
            bannerRoot = bannerImg.rectTransform;
            bannerRoot.anchorMin = new Vector2(0.5f, 1f);
            bannerRoot.anchorMax = new Vector2(0.5f, 1f);
            bannerRoot.pivot = new Vector2(0.5f, 1f);
            bannerRoot.anchoredPosition = new Vector2(0f, -76f);
            bannerRoot.sizeDelta = new Vector2(680f, 148f);

            Image indicator = TacticalTheme.CreateHairline(bannerRoot, "GuideBannerIndicator", TacticalTheme.AccentGold);
            indicator.rectTransform.anchorMin = new Vector2(0f, 0f);
            indicator.rectTransform.anchorMax = new Vector2(0f, 1f);
            indicator.rectTransform.offsetMin = Vector2.zero;
            indicator.rectTransform.offsetMax = new Vector2(3f, 0f);

            bannerTitleText = TacticalTheme.CreateText(bannerRoot, "", 18, TacticalTheme.AccentGold, TextAnchor.UpperLeft, bold: true, wrap: true);
            bannerTitleText.rectTransform.anchorMin = new Vector2(0f, 1f);
            bannerTitleText.rectTransform.anchorMax = new Vector2(1f, 1f);
            bannerTitleText.rectTransform.pivot = new Vector2(0f, 1f);
            bannerTitleText.rectTransform.anchoredPosition = new Vector2(18f, -14f);
            bannerTitleText.rectTransform.sizeDelta = new Vector2(-36f, 28f);

            bannerBodyText = TacticalTheme.CreateText(bannerRoot, "", 18, TacticalTheme.TextPrimary, TextAnchor.UpperLeft, bold: false, wrap: true);
            bannerBodyText.lineSpacing = 1.12f;
            bannerBodyText.rectTransform.anchorMin = new Vector2(0f, 0f);
            bannerBodyText.rectTransform.anchorMax = new Vector2(1f, 1f);
            bannerBodyText.rectTransform.offsetMin = new Vector2(18f, 14f);
            bannerBodyText.rectTransform.offsetMax = new Vector2(-18f, -46f);

            TacticalTheme.ApplyTypography(bannerRoot);
            bannerRoot.gameObject.SetActive(false);
        }

        private void OpenGuideInternal()
        {
            EnsureCanvasAndBanner();
            if (guideBackdrop != null) Destroy(guideBackdrop.gameObject);

            guideOpen = true;
            RefreshBannerVisibility();

            Image scrim = TacticalTheme.CreatePanel(
                (RectTransform)hudCanvas.transform,
                "DW_FieldGuideModal",
                new Color(TacticalTheme.BgVoid.r, TacticalTheme.BgVoid.g, TacticalTheme.BgVoid.b, 0.88f),
                null,
                raycast: true);
            TacticalTheme.Fill(scrim.rectTransform);
            scrim.gameObject.AddComponent<TacticalCanvasFade>();
            guideBackdrop = scrim.rectTransform;

            Image card = TacticalTheme.CreatePanel(
                guideBackdrop,
                "Card",
                TacticalTheme.BgPanelOpaque,
                TacticalTheme.BorderSubtle,
                raycast: true);
            RectTransform cardRt = card.rectTransform;
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.anchoredPosition = Vector2.zero;
            cardRt.sizeDelta = new Vector2(1400f, 850f);

            // Restrained document header: small section label, readable title, single divider.
            Text eyebrow = TacticalTheme.CreateText(cardRt, Loc("СПРАВОЧНИК ИГРОКА", "PLAYER FIELD GUIDE"),
                16, TacticalTheme.AccentGold, TextAnchor.MiddleLeft, bold: true);
            TacticalTheme.Place(eyebrow.rectTransform, new Vector2(0f, 1f), new Vector2(24f, -12f), new Vector2(480f, 24f));

            Text header = TacticalTheme.CreateText(
                cardRt,
                Loc("Колесо взаимодействия [Y] и тактика", "Radial wheel [Y] & tactics"),
                30, TacticalTheme.TextPrimary, TextAnchor.MiddleLeft, bold: true, wrap: true);
            header.rectTransform.anchorMin = new Vector2(0f, 1f);
            header.rectTransform.anchorMax = new Vector2(1f, 1f);
            header.rectTransform.pivot = new Vector2(0f, 1f);
            header.rectTransform.anchoredPosition = new Vector2(24f, -38f);
            header.rectTransform.sizeDelta = new Vector2(-120f, 38f);

            TacticalTheme.Place(TacticalTheme.CreateHairline(cardRt, "GuideHeaderRule", TacticalTheme.BorderSubtle).rectTransform,
                new Vector2(0f, 1f), new Vector2(24f, -88f), new Vector2(1352f, 1f));

            Button closeTop = TacticalTheme.CreateButton(
                cardRt, "✕", TacticalButtonStyle.Secondary, CloseGuideInternal, 20, bold: true, objName: "DW_GuideCloseTop");
            closeTop.transform.SetParent(cardRt, false);
            RectTransform closeTopRt = (RectTransform)closeTop.transform;
            closeTopRt.anchorMin = new Vector2(1f, 1f);
            closeTopRt.anchorMax = new Vector2(1f, 1f);
            closeTopRt.pivot = new Vector2(1f, 1f);
            closeTopRt.anchoredPosition = new Vector2(-24f, -24f);
            closeTopRt.sizeDelta = new Vector2(48f, 44f);

            // Left column panel
            Image colLeft = TacticalTheme.CreatePanel(cardRt, "ColLeft", TacticalTheme.BgPanelSoft, null, raycast: false);
            colLeft.rectTransform.anchorMin = new Vector2(0f, 0f);
            colLeft.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            colLeft.rectTransform.offsetMin = new Vector2(24f, 84f);
            colLeft.rectTransform.offsetMax = new Vector2(-8f, -100f);

            string leftContent = Loc(
                "1. БЫСТРОЕ УПРАВЛЕНИЕ КОЛЕСОМ [Y]\n" +
                "• Быстрый тап [Y]: мгновенное контекстное действие (сдача / за мной / дверь / подобрать).\n" +
                "• Флик-жест (<= 0.24 с): резкий рывок мыши в сторону сектора и отпускание [Y] — без ожидания анимации.\n" +
                "• Цифры [1..6]: мгновенный выбор сектора внутри открытого колеса.\n" +
                "• [Tab]: переключение Стр. 1 / Стр. 2 (редкие и групповые команды).\n" +
                "• Колесо мыши: переключение между несколькими целями в прицеле (1/N).\n\n" +
                "2. ЧЕСТНАЯ ЛИНИЯ ВИДИМОСТИ (LOS) И ДВЕРИ\n" +
                "• Сквозь стены враги НЕ выделяются. Если враг за стеной — зажмите [Y] и выберите «Крик: Сдавайтесь!» (14 м).\n" +
                "• Подойдите к двери (<= 3.2 м) и зажмите [Y]: Открыть, Выбить ногой, Проверить (слушать врагов за дверью), Штурм отрядом или Флешка в проём (всегда слева [6]).\n" +
                "• «Отметить» ставит тактическую 3D-метку для отряда.",
                "1. FAST RADIAL CONTROLS [Y]\n" +
                "• Quick Tap [Y]: instant default action (surrender / follow / door / pickup).\n" +
                "• Flick Gesture (<= 0.24s): swipe mouse toward sector & release [Y] immediately.\n" +
                "• Keys [1..6]: trigger numbered sector directly while wheel is open.\n" +
                "• [Tab]: flip Page 1 / Page 2 (group & utility actions).\n" +
                "• Mouse Wheel: cycle visible targets inside your aim cone (1/N).\n\n" +
                "2. STRICT LINE OF SIGHT (LOS) & DOORS\n" +
                "• Hostiles behind walls are never highlighted. Behind cover, hold [Y] -> 'Shout: Surrender!' (14m acoustic cone).\n" +
                "• Aim at any door (<= 3.2m) + [Y]: Open/Close, Kick Breach, Check/Listen behind door, Squad Breach, or Flash Room (pinned left [6]).\n" +
                "• 'Ping' places a 3D tactical world marker.");

            CreateGuideReader(colLeft.rectTransform, leftContent);

            // Right column panel
            Image colRight = TacticalTheme.CreatePanel(cardRt, "ColRight", TacticalTheme.BgPanelSoft, null, raycast: false);
            colRight.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            colRight.rectTransform.anchorMax = new Vector2(1f, 1f);
            colRight.rectTransform.offsetMin = new Vector2(8f, 84f);
            colRight.rectTransform.offsetMax = new Vector2(-24f, -100f);

            string rightContent = Loc(
                "3. ДИАЛОГ СДАЧИ В ПЛЕН ([Y] НА ВРАГЕ -> [1])\n" +
                "• «Сдавайся!» — 3 ступени напора при повторных нажатиях.\n" +
                "• «Брось оружие!» — быстрее ломает вооружённого, но есть риск выстрела.\n" +
                "• «Выстрел в воздух» — тратит патрон, мощный шок, но шум на 54 м.\n" +
                "• «Не буду стрелять» — повышает доверие и на 45% снижает ложную сдачу.\n" +
                "• Следите за руками: притворщик (Deceiver) держит руки ниже и косится на ствол!\n\n" +
                "4. ЦЕННОСТЬ ПЛЕННОГО И ТОЧЕЧНЫЕ ПРИКАЗЫ\n" +
                "• Обыскать [3] -> Связать руки [5] (2.4 с, блок побега/засады) -> Перевязать [6] (+разведка) -> Допрос [4] (1.6 с: вскрывает 2–8 врагов на миникарте ATAK [F6] и отряду!).\n" +
                "• Стр. 2 пленного [Tab]: «Всем за мной», «Всем на колени», «Отпустить» (удержание 0.85 с).\n" +
                "• На союзнике Стр. 1 — приказ ЭТОМУ бойцу («Ты: Прикрой / За мной» с подтверждением по рации); Стр. 2 [Tab] — всему отряду.",
                "3. SURRENDER DIALOGUE ([Y] ON HOSTILE -> [1])\n" +
                "• 'Surrender!' — 3 escalating tiers on repeated demands.\n" +
                "• 'Drop weapon!' — faster vs armed hostile, carries snap-fire risk.\n" +
                "• 'Warning shot' — fires 1 live round; heavy pressure, 54m noise alert.\n" +
                "• 'Hold fire / Mercy' — builds trust & cuts fake-surrender risk by 45%.\n" +
                "• Watch hands closely: Deceivers raise hands partway & glance at guns!\n\n" +
                "4. PRISONER VALUE & PRECISION ALLY ORDERS\n" +
                "• Search [3] -> Bind Hands [5] (2.4s, blocks escape/ambush) -> Bandage [6] (+intel) -> Interrogate [4] (1.6s: reveals 2-8 enemies on ATAK [F6] & SquadIntel!).\n" +
                "• Prisoner Page 2 [Tab]: 'All: Follow', 'All: Kneel', 'Release' (hold 0.85s).\n" +
                "• On Ally Page 1: direct order to THIS soldier ('You: Hold / Follow' + radio ack); Page 2 [Tab]: whole squad.");

            CreateGuideReader(colRight.rectTransform, rightContent);

            TacticalTheme.Place(TacticalTheme.CreateHairline(cardRt, "GuideFooterRule", TacticalTheme.BorderSubtle).rectTransform,
                new Vector2(0f, 0f), new Vector2(24f, 76f), new Vector2(1352f, 1f));

            // Footer buttons: Launch Interactive CQB Drill + Close
            Button drillBtn = TacticalTheme.CreateButton(
                cardRt,
                Loc("Пройти интерактивную тренировку [Y] в «Комнате CQB» (4 шага)", "Start Interactive [Y] Drill in 'CQB Room' (4 steps)"),
                TacticalButtonStyle.PrimaryOrange,
                StartCqbTrainingDrill,
                18, bold: true, objName: "DW_StartRadialDrillBtn");
            RectTransform drillRt = (RectTransform)drillBtn.transform;
            drillRt.anchorMin = new Vector2(0f, 0f);
            drillRt.anchorMax = new Vector2(0f, 0f);
            drillRt.pivot = new Vector2(0f, 0f);
            drillRt.anchoredPosition = new Vector2(24f, 16f);
            drillRt.sizeDelta = new Vector2(820f, 48f);

            Button closeBtn = TacticalTheme.CreateButton(
                cardRt,
                Loc("Понятно · Закрыть [Esc]", "Got it · Close [Esc]"),
                TacticalButtonStyle.Secondary,
                CloseGuideInternal,
                18, bold: true, objName: "DW_CloseFieldGuideBtn");
            RectTransform closeRt = (RectTransform)closeBtn.transform;
            closeRt.anchorMin = new Vector2(1f, 0f);
            closeRt.anchorMax = new Vector2(1f, 0f);
            closeRt.pivot = new Vector2(1f, 0f);
            closeRt.anchoredPosition = new Vector2(-24f, 16f);
            closeRt.sizeDelta = new Vector2(260f, 48f);

            TacticalTheme.ApplyTypography(cardRt);
        }

        // Keep the localized reference copy intact while giving each section a clear heading
        // and a scrollable body; even unusually long translations cannot escape the columns.
        private static void CreateGuideReader(RectTransform column, string copy)
        {
            RectTransform viewport = UIKit.Node(column, "GuideViewport");
            TacticalTheme.Fill(viewport, 20f, 18f, 28f, 18f);
            viewport.gameObject.AddComponent<RectMask2D>();
            Image inputSurface = viewport.gameObject.AddComponent<Image>();
            inputSurface.color = Color.clear;
            inputSurface.raycastTarget = true;

            RectTransform content = UIKit.Node(viewport, "GuideContent");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = Vector2.zero;
            VerticalLayoutGroup layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 12f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            foreach (string section in copy.Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                int lineEnd = section.IndexOf('\n');
                string title = lineEnd < 0 ? section : section.Substring(0, lineEnd);
                Text heading = TacticalTheme.CreateText(content, title, 20, TacticalTheme.AccentGold, TextAnchor.UpperLeft, bold: true, wrap: true);
                heading.supportRichText = false;
                heading.verticalOverflow = VerticalWrapMode.Overflow;
                if (lineEnd < 0) continue;
                Text body = TacticalTheme.CreateText(content, section.Substring(lineEnd + 1), 20, TacticalTheme.TextPrimary, TextAnchor.UpperLeft, wrap: true);
                body.supportRichText = false;
                body.verticalOverflow = VerticalWrapMode.Overflow;
                body.lineSpacing = 1.12f;
            }

            ContentSizeFitter fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            ScrollRect scroll = column.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 46f;
            TacticalTheme.AttachVerticalScrollbar(scroll, column);
        }

        private void CloseGuideInternal()
        {
            guideOpen = false;
            if (guideBackdrop != null)
            {
                Destroy(guideBackdrop.gameObject);
                guideBackdrop = null;
            }
            RefreshBannerVisibility();
        }
    }
}
