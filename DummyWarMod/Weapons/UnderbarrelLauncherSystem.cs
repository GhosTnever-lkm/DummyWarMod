using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Audio;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.TestLab;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Runtime 40mm Underbarrel Grenade Launcher (GP-25 / M203, [Alt+C] / [O]):
    /// - 3 selectable 40mm rounds ([Tab]): VOG-25 HE Frag, GDM-40 Instant Smoke, VG-40 Incendiary
    /// - Parabolic 76 m/s trajectory with 12m safety arming fuse, procedural thump audio &amp; quadrant sight HUD
    /// </summary>
    public sealed class UnderbarrelLauncherSystem : MonoBehaviour
    {
        public static UnderbarrelLauncherSystem Instance { get; private set; }

        public bool IsUglModeActive { get; private set; }
        public UglAmmoKind SelectedAmmo { get; private set; } = UglAmmoKind.Vog25Frag;
        public int RoundsRemaining { get; private set; } = UnderbarrelLauncherModel.DefaultAmmoCount;

        private sealed class Active40mmRound
        {
            public GameObject Go;
            public Vector3 Pos;
            public Vector3 Vel;
            public float TraveledM;
            public UglAmmoKind Kind;
            public float ExpireAt;
            public float NextTrailAt;
        }

        private const int MaxRoundsInFlight = 6;
        private readonly List<Active40mmRound> rounds = new List<Active40mmRound>(MaxRoundsInFlight);
        private float nextFireAt;

        private Mesh meshSphere;
        private Material matRound;
        private AudioSource thumpAudio;
        private AudioClip thumpClip;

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
            if (meshSphere != null) Destroy(meshSphere);
            if (matRound != null) Destroy(matRound);
            if (thumpClip != null) Destroy(thumpClip);
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            IsUglModeActive = false;
            RoundsRemaining = UnderbarrelLauncherModel.DefaultAmmoCount;
            nextFireAt = 0f;
            for (int i = rounds.Count - 1; i >= 0; i--)
            {
                if (rounds[i].Go != null) Destroy(rounds[i].Go);
            }
            rounds.Clear();
        }

        public void RestockRounds()
        {
            RoundsRemaining = UnderbarrelLauncherModel.DefaultAmmoCount;
        }

        public void ToggleUglMode()
        {
            if (TestLabConfig.IsHeadless) return;
            IsUglModeActive = !IsUglModeActive;
            CombatImmersionSystem.Instance?.PushRadioSitrep(
                IsUglModeActive
                    ? $"Подствольник ГП-25 ВКЛ: {UnderbarrelLauncherModel.GetAmmoLabel(SelectedAmmo)} ({RoundsRemaining} шт) | [Tab] тип, [ЛКМ] выстрел"
                    : "Подствольник ГП-25 ВЫКЛ");
        }

        private void EnsureAssets()
        {
            if (meshSphere == null)
            {
                GameObject s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                meshSphere = Instantiate(s.GetComponent<MeshFilter>().sharedMesh);
                meshSphere.hideFlags = HideFlags.HideAndDontSave;
                Destroy(s);
                Shader sh = Shader.Find("Standard") ?? Shader.Find("Diffuse");
                if (sh != null)
                    matRound = new Material(sh) { color = new Color(0.22f, 0.25f, 0.18f), hideFlags = HideFlags.HideAndDontSave };
            }

            if (thumpAudio == null && !TestLabConfig.IsHeadless)
            {
                thumpAudio = gameObject.AddComponent<AudioSource>();
                thumpAudio.playOnAwake = false;
                thumpAudio.spatialBlend = 0f;
                int rate = 16000;
                int samples = rate / 5; // 200ms hollow 40mm thump
                var data = new float[samples];
                for (int i = 0; i < samples; i++)
                {
                    float t = (float)i / rate;
                    float env = Mathf.Exp(-t * 18f);
                    data[i] = Mathf.Sin(2f * 3.14159265f * (135f - 65f * t * 4f) * t) * 0.42f * env;
                }
                thumpClip = AudioClip.Create("DW_UGL_Thump", samples, 1, rate, false);
                thumpClip.SetData(data, 0);
            }
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            float now = Time.time;

            if (!TestLabConfig.IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing)
            {
                bool blocked = (FpvDroneSystem.Instance != null && FpvDroneSystem.Instance.IsPilotingFpv)
                    || (AtgmSystem.Instance != null && AtgmSystem.Instance.IsAtgmEquipped)
                    || (TacticalVehicleSystem.Instance != null && TacticalVehicleSystem.Instance.IsPlayerInVehicle);

                if (!blocked)
                {
                    bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                    if (alt && Input.GetKeyDown(KeyCode.C))
                    {
                        ToggleUglMode();
                    }

                    if (IsUglModeActive)
                    {
                        if (Input.GetKeyDown(KeyCode.Escape))
                        {
                            UI.ModUI.ConsumeEscapeThisFrame();
                            IsUglModeActive = false;
                        }
                        else if (Input.GetKeyDown(KeyCode.Tab))
                        {
                            SelectedAmmo = UnderbarrelLauncherModel.CycleAmmo(SelectedAmmo);
                            CombatImmersionSystem.Instance?.PushRadioSitrep($"ГП-25: выбран заряд {UnderbarrelLauncherModel.GetAmmoLabel(SelectedAmmo)}");
                        }
                        else if (Input.GetMouseButtonDown(0) && now >= nextFireAt)
                        {
                            Fire40mmRound(now);
                        }
                    }
                }
            }

            StepRounds(dt, now);
        }

        private void Fire40mmRound(float now)
        {
            if (RoundsRemaining <= 0)
            {
                CombatImmersionSystem.Instance?.PushRadioSitrep("ГП-25: выстрелы 40мм закончились (пополните у ящика снабжения)");
                return;
            }
            if (rounds.Count >= MaxRoundsInFlight) return;

            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            EnsureAssets();
            RoundsRemaining--;
            nextFireAt = now + UnderbarrelLauncherModel.ReloadCooldownSec;

            Vector3 spawnPos = cam.transform.position + cam.transform.forward * 1.15f - cam.transform.up * 0.14f;
            Vector3 dir = (cam.transform.forward + Vector3.up * 0.08f).normalized;

            var go = new GameObject("DW_40mm_Round");
            go.transform.position = spawnPos;
            // Long axis (local Z) of the 40mm grenade ellipsoid must follow the flight direction from the first frame
            go.transform.rotation = ModCameraUtil.SafeLookRotation(dir);
            go.transform.localScale = new Vector3(0.06f, 0.06f, 0.12f);
            go.AddComponent<MeshFilter>().sharedMesh = meshSphere;
            MeshRenderer roundRenderer = go.AddComponent<MeshRenderer>();
            roundRenderer.sharedMaterial = matRound;
            roundRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            roundRenderer.receiveShadows = false;
            // Per-ammo tint through a property block (no material instance leak): frag olive, smoke grey, incendiary orange-red
            Color roundTint = SelectedAmmo == UglAmmoKind.Gdm40Smoke
                ? new Color(0.62f, 0.64f, 0.66f)
                : (SelectedAmmo == UglAmmoKind.Vg40Incendiary ? new Color(0.78f, 0.30f, 0.12f) : new Color(0.22f, 0.25f, 0.18f));
            var roundBlock = new MaterialPropertyBlock();
            roundBlock.SetColor("_Color", roundTint);
            roundRenderer.SetPropertyBlock(roundBlock);

            rounds.Add(new Active40mmRound
            {
                Go = go,
                Pos = spawnPos,
                Vel = dir * UnderbarrelLauncherModel.MuzzleVelocityMps,
                TraveledM = 0f,
                Kind = SelectedAmmo,
                ExpireAt = now + 8f
            });

            if (!TestLabConfig.IsHeadless && ShotEffects.Instance != null)
            {
                ShotEffects.Instance.PortPuff(spawnPos, cam.transform.right, 0.72f);
                ShotEffects.Instance.MuzzleDust(spawnPos, dir, 0.35f);
            }

            if (thumpAudio != null && thumpClip != null)
                thumpAudio.PlayOneShot(thumpClip, 0.72f);
        }

        private void StepRounds(float dt, float now)
        {
            float windX = AdvancedWeaponRealismSystem.Instance != null ? AdvancedWeaponRealismSystem.Instance.CurrentWind.WindX : 0f;
            float windZ = AdvancedWeaponRealismSystem.Instance != null ? AdvancedWeaponRealismSystem.Instance.CurrentWind.WindZ : 0f;

            for (int i = rounds.Count - 1; i >= 0; i--)
            {
                Active40mmRound r = rounds[i];
                if (r.Go == null || now >= r.ExpireAt)
                {
                    if (r.Go != null) Destroy(r.Go);
                    rounds.RemoveAt(i);
                    continue;
                }

                var step = UnderbarrelLauncherModel.StepProjectile(
                    new SimVec3(r.Pos.x, r.Pos.y, r.Pos.z),
                    new SimVec3(r.Vel.x, r.Vel.y, r.Vel.z),
                    r.TraveledM,
                    windX,
                    windZ,
                    dt);

                Vector3 nextPos = new Vector3(step.Position.X, step.Position.Y, step.Position.Z);
                Vector3 delta = nextPos - r.Pos;
                float dist = delta.magnitude;

                if (dist > 0.001f && Physics.Raycast(r.Pos, delta / dist, out RaycastHit hit, dist + 0.15f))
                {
                    if (step.IsArmed)
                    {
                        Trigger40mmPayload(r.Kind, hit.point);
                    }
                    else
                    {
                        CombatImmersionSystem.Instance?.PushRadioSitrep("ГП-25: снаряд не взвёлся (<12 м, предохранитель)");
                    }
                    Destroy(r.Go);
                    rounds.RemoveAt(i);
                    continue;
                }

                r.Pos = nextPos;
                r.Vel = new Vector3(step.Velocity.X, step.Velocity.Y, step.Velocity.Z);
                r.TraveledM = step.TraveledMeters;
                r.Go.transform.position = r.Pos;
                if (!TestLabConfig.IsHeadless && now >= r.NextTrailAt && ShotEffects.Instance != null)
                {
                    r.NextTrailAt = now + 0.045f;
                    ShotEffects.Instance.Wisp(r.Pos, r.Kind == UglAmmoKind.Gdm40Smoke ? 0.85f : 0.48f);
                }
                if (r.Vel.sqrMagnitude > 0.01f)
                {
                    r.Go.transform.rotation = ModCameraUtil.SafeLookRotation(r.Vel);
                }
            }
        }

        private static void Trigger40mmPayload(UglAmmoKind kind, Vector3 pos)
        {
            if (kind == UglAmmoKind.Gdm40Smoke)
            {
                SmokeConcealmentSystem.Instance?.SpawnCustomSmokeCloud(pos, 5.4f, 20f);
            }
            else if (kind == UglAmmoKind.Vg40Incendiary)
            {
                ReconstructionDemo.Instance?.Detonate(pos, null, 2.2f, 8f);
                FireSpreadSystem.Instance?.SpawnFireZone(pos, 15f, 3.0f);
            }
            else
            {
                if (!TestLabConfig.IsHeadless && RocketEffects.Instance != null)
                {
                    RocketEffects.Instance.Burst(pos, Vector3.up, Vector3.up, false);
                }
                ReconstructionDemo.Instance?.Detonate(pos, null, UnderbarrelLauncherModel.Vog25BlastPower, 22f);
                TacticalVehicleSystem.Instance?.ApplyExplosionDamage(pos, UnderbarrelLauncherModel.Vog25SplashRadius, UnderbarrelLauncherModel.Vog25BlastPower);
            }
        }

        private UglAmmoKind cachedUglAmmo = (UglAmmoKind)(-1);
        private int cachedUglRounds = -1;
        private string cachedUglHud = string.Empty;

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || !IsUglModeActive || CombatSandbox.Demo.GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;

            Texture2D p = UI.TacticalTheme.ImGuiPixel;
            float cx = Screen.width * 0.5f;
            float cy = Screen.height * 0.5f;
            Color col = SelectedAmmo == UglAmmoKind.Gdm40Smoke
                ? UI.TacticalTheme.AccentSteel
                : (SelectedAmmo == UglAmmoKind.Vg40Incendiary ? UI.TacticalTheme.AccentOrange : UI.TacticalTheme.AccentBrass);

            // Quadrant elevation ladder reticle
            GUI.color = col;
            GUI.DrawTexture(new Rect(cx - 26f, cy, 52f, 2f), p);
            GUI.DrawTexture(new Rect(cx - 18f, cy + 20f, 36f, 2f), p);
            GUI.DrawTexture(new Rect(cx - 12f, cy + 40f, 24f, 2f), p);
            GUI.DrawTexture(new Rect(cx - 1f, cy - 12f, 2f, 64f), p);
            GUI.color = Color.white;

            if (cachedUglAmmo != SelectedAmmo || cachedUglRounds != RoundsRemaining)
            {
                cachedUglAmmo = SelectedAmmo;
                cachedUglRounds = RoundsRemaining;
                cachedUglHud = $"ГП-25: {UnderbarrelLauncherModel.GetAmmoLabel(SelectedAmmo)} · БК {RoundsRemaining} · [Tab] тип  [Alt+C] выход";
            }
            UI.TacticalTheme.DrawHudChip(new Rect(cx - 210f, cy + 72f, 420f, 24f), cachedUglHud, UI.TacticalTheme.TextPrimary, col, TextAnchor.MiddleCenter, 11);
        }
    }
}
