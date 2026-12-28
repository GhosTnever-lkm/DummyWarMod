using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Simulation;
using DummyWarMod.TestLab;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Runtime system for Pillar C (#21-#30):
    /// Tactical Compass HUD, Squad Formations, Sector Suppressing Fire, AI Mine Awareness,
    /// AI Smoke-Assisted CASEVAC, AI Weapon Range Doctrine, Auto-Loot Prompts,
    /// Counter-Battery Prone Scatter, Squad Veterancy, CQB Room Clearing Bias.
    /// </summary>
    public sealed class SquadTacticsExtSystem : MonoBehaviour
    {
        public static SquadTacticsExtSystem Instance { get; private set; }

        public SquadFormationKind ActiveFormation { get; private set; } = SquadFormationKind.Wedge;

        private readonly Dictionary<int, int> killCountsByBodyId = new Dictionary<int, int>(64);
        private float nextAiAssistTime;
        private float smokeCasevacCooldown;
        private string lootPromptText = string.Empty;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode m)
        {
            if (m == LoadSceneMode.Single) ClearAll();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAll();
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            killCountsByBodyId.Clear();
            lootPromptText = string.Empty;
            smokeCasevacCooldown = 0f;
        }

        public void CycleFormation()
        {
            ActiveFormation = (SquadFormationKind)(((int)ActiveFormation + 1) % 4);
            CombatImmersionSystem.Instance?.PushRadioSitrep("Строй отряда: " + GetFormationLabelRu(ActiveFormation));
        }

        public void SetFormation(SquadFormationKind kind)
        {
            ActiveFormation = kind;
            CombatImmersionSystem.Instance?.PushRadioSitrep("Строй отряда: " + GetFormationLabelRu(ActiveFormation));
        }

        public static string GetFormationLabelRu(SquadFormationKind kind)
        {
            switch (kind)
            {
                case SquadFormationKind.Line: return "Цепь";
                case SquadFormationKind.Column: return "Колонна";
                case SquadFormationKind.Perimeter360: return "Круговая 360°";
                default: return "Клин";
            }
        }

        public void OrderSuppressingFireAtAim()
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            Vector3 target = cam.transform.position + cam.transform.forward * 45f;
            if (Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, 140f))
                target = hit.point;

            CombatImmersionSystem.Instance?.PushRadioSitrep($"Приказ: подавляющий огонь по сектору ({Vector3.Distance(cam.transform.position, target):0} м)!");
        }

        public void RecordConfirmedKill(int bodyInstanceId)
        {
            if (killCountsByBodyId.TryGetValue(bodyInstanceId, out int k))
                killCountsByBodyId[bodyInstanceId] = k + 1;
            else
                killCountsByBodyId[bodyInstanceId] = 1;
        }

        public VeterancyBonuses GetSoldierVeterancy(int bodyInstanceId)
        {
            killCountsByBodyId.TryGetValue(bodyInstanceId, out int k);
            return SquadTacticsExtModel.GetVeterancyBonuses(k);
        }

        public void NotifyArtilleryImpact(Vector3 impactPos)
        {
            var brains = CombatBrain.All;
            for (int i = 0; i < brains.Count; i++)
            {
                CombatBrain b = brains[i];
                if (b == null || !b.Alive || b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null || b.Body.Body.Pelvis.Body == null) continue;
                Rigidbody prb = b.Body.Body.Pelvis.Body;
                float dist = Vector3.Distance(impactPos, prb.position);
                if (SquadTacticsExtModel.ShouldDropProneForCounterBattery(dist))
                {
                    Vector3 away = (prb.position - impactPos);
                    away.y = 0f;
                    if (away.sqrMagnitude > 0.01f)
                        prb.AddForce(away.normalized * 12f + Vector3.down * 8f, ForceMode.Impulse);
                }
            }
        }

        private void Update()
        {
            float dt = ModCameraUtil.SafeClampDt(Time.deltaTime);
            if (smokeCasevacCooldown > 0f) smokeCasevacCooldown = Mathf.Max(0f, smokeCasevacCooldown - dt);

            if (Time.time >= nextAiAssistTime)
            {
                nextAiAssistTime = Time.time + 0.65f;
                StepAiSmokeCasevacAndLootPrompt();
            }
        }

        private void StepAiSmokeCasevacAndLootPrompt()
        {
            // AI Smoke-assisted CASEVAC: only if a healthy nearby ally/medic is covering a wounded comrade,
            // offset the smoke grenade toward the threat (never spawning smoke directly out of the wounded body!)
            var brains = CombatBrain.All;
            if (smokeCasevacCooldown <= 0f && SmokeConcealmentSystem.Instance != null)
            {
                for (int i = 0; i < brains.Count; i++)
                {
                    CombatBrain b = brains[i];
                    if (b == null || !b.Alive || b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null || b.Body.Body.Pelvis.Body == null) continue;
                    if (b.Body.Health > 0f && b.Body.Health < 38f)
                    {
                        Vector3 pos = b.Body.Body.Pelvis.Body.position;
                        // Require a live squadmate within 2.5..14m to actually throw the smoke canister
                        bool hasCoverAlly = false;
                        for (int j = 0; j < brains.Count; j++)
                        {
                            if (j == i) continue;
                            CombatBrain ally = brains[j];
                            if (ally == null || !ally.Alive || ally.Team != b.Team || ally.Body == null || ally.Body.Health < 45f) continue;
                            if (ally.Body.Body == null || ally.Body.Body.Pelvis == null || ally.Body.Body.Pelvis.Body == null) continue;
                            float dSq = (ally.Body.Body.Pelvis.Body.position - pos).sqrMagnitude;
                            if (dSq >= 6.25f && dSq <= 196f) { hasCoverAlly = true; break; }
                        }
                        if (!hasCoverAlly) continue;

                        if (SquadTacticsExtModel.ShouldMedicDeployCasevacSmoke(30f, false, smokeCasevacCooldown))
                        {
                            Vector3 offset = Vector3.zero;
                            if (b.Enemy != null && b.Enemy.Body != null && b.Enemy.Body.Body != null && b.Enemy.Body.Body.Pelvis != null && b.Enemy.Body.Body.Pelvis.Body != null)
                            {
                                Vector3 toEnemy = b.Enemy.Body.Body.Pelvis.Body.position - pos;
                                toEnemy.y = 0f;
                                if (toEnemy.sqrMagnitude > 1f) offset = toEnemy.normalized * 2.8f;
                            }
                            SmokeConcealmentSystem.Instance.SpawnCustomSmokeCloud(pos + offset, 4.2f, 16f);
                            smokeCasevacCooldown = 22f;
                            break;
                        }
                    }
                }
            }

            // Auto-loot prompt for player looking near fallen soldiers
            lootPromptText = string.Empty;
            if (!TestLabConfig.IsHeadless && ModCameraUtil.GetActiveCamera() != null)
            {
                Camera cam = ModCameraUtil.GetActiveCamera();
                for (int i = 0; i < brains.Count; i++)
                {
                    CombatBrain b = brains[i];
                    if (b == null || b.Alive || b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null || b.Body.Body.Pelvis.Body == null) continue;
                    float dist = Vector3.Distance(cam.transform.position, b.Body.Body.Pelvis.Body.position);
                    if (dist <= 3.0f)
                    {
                        lootPromptText = $"[Трофеи рядом] [{Weapons.WeaponDropPickupSystem.GetEffectivePickupKeyLabel()}] — подобрать оружие / БК";
                        break;
                    }
                }
            }
        }

        private float nextCompassRefreshAt;
        private string cachedCompassLine = string.Empty;

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || GameMenu.Blocking || SandboxEditor.Editing || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;
            if (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv) return;
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            float now = Time.unscaledTime;
            bool showStrip = ModConfig.ShowFormationWindHud.Value;
            if (showStrip && (now >= nextCompassRefreshAt || string.IsNullOrEmpty(cachedCompassLine)))
            {
                nextCompassRefreshAt = now + 0.12f;
                // The game draws its own compass right below; repeat the heading only when that one is off.
                string heading = GameSettings.Compass ? string.Empty
                    : $"▲ {SquadTacticsExtModel.FormatCompassHeading(cam.transform.eulerAngles.y)}  ·  ";
                string windTxt = string.Empty;
                if (Weapons.AdvancedWeaponRealismSystem.Instance != null)
                {
                    var w = Weapons.AdvancedWeaponRealismSystem.Instance.CurrentWind;
                    windTxt = $" | Ветер {w.SpeedMps:0.0} м/с {SquadTacticsExtModel.FormatCompassHeading(w.AzimuthDeg)}";
                }
                cachedCompassLine = $"{heading}Строй: {GetFormationLabelRu(ActiveFormation)}{windTxt}";
            }

            bool perfHudOn = Optimization.PerformanceGovernorSystem.Instance != null && Optimization.PerformanceGovernorSystem.Instance.ShowPerfHud;
            float chipY = perfHudOn ? 88f : 58f;
            float chipW = Mathf.Clamp(cachedCompassLine.Length * 7.2f + 26f, 230f, 420f);
            if (showStrip) UI.TacticalTheme.DrawHudChip(
                new Rect(16f, chipY, chipW, 22f),
                cachedCompassLine,
                UI.TacticalTheme.TextPrimary,
                UI.TacticalTheme.AccentOrange,
                TextAnchor.MiddleLeft,
                11);

            if (!string.IsNullOrEmpty(lootPromptText))
            {
                UI.TacticalTheme.DrawHudChip(
                    new Rect(Screen.width * 0.5f - 180f, Screen.height * 0.58f, 360f, 24f),
                    lootPromptText,
                    UI.TacticalTheme.AccentBrass,
                    UI.TacticalTheme.AccentBrass,
                    TextAnchor.MiddleCenter,
                    11);
            }
        }
    }
}
