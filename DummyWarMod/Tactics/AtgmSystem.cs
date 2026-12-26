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
    /// Runtime system for Shoulder-Fired ATGM "Корнет-М / Javelin" ([Alt+L] / [O]):
    /// - CLU thermal-style aiming sight (32 deg FOV), 1.6s lock-on onto vehicles or fortified ground points
    /// - Toggleable TOP-ATTACK (climbs +18.5m then dives steeply onto roof armor for 1.85x damage) vs DIRECT mode ([Tab]/[ПКМ])
    /// - Backblast hazard behind launcher, rocket plume light, Rust v280 fragmentation &amp; fire ignition on hit
    /// </summary>
    public sealed class AtgmSystem : MonoBehaviour
    {
        public static AtgmSystem Instance { get; private set; }

        public bool IsAtgmEquipped { get; private set; }
        public AtgmAttackMode AttackMode { get; private set; } = AtgmAttackMode.TopAttack;
        public AtgmLockState LockState { get; private set; }
        public int MissilesRemaining { get; private set; } = 3;

        private sealed class ActiveAtgmMissile
        {
            public GameObject Go;
            public Vector3 Pos;
            public Vector3 Vel;
            public TacticalVehicle TargetVehicle;
            public Vector3 FallbackTargetPos;
            public AtgmAttackMode Mode;
            public bool ClimbedApex;
            public float ExpireAt;
            public float SecondsWithoutLos;
            public int Seed;
            public float TrailGap;
        }

        private const int MaxActiveMissiles = 4;
        private readonly List<ActiveAtgmMissile> missiles = new List<ActiveAtgmMissile>(MaxActiveMissiles);

        private TacticalVehicle lockedVehicle;
        private Vector3 lockedPointPos;
        private bool hasLockedPoint;
        private float savedFov = 60f;
        private bool fovModified;

        private Mesh meshCyl;
        private Mesh meshCube;
        private Mesh meshSphere;
        private Material matMissile;
        private Material matFins;
        private AudioSource seekerAudio;
        private AudioClip seekerToneClip;
        private float nextToneAt;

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
            if (meshCyl != null) { Destroy(meshCyl); meshCyl = null; }
            if (meshCube != null) { Destroy(meshCube); meshCube = null; }
            if (meshSphere != null) { Destroy(meshSphere); meshSphere = null; }
            if (matMissile != null) { Destroy(matMissile); matMissile = null; }
            if (matFins != null) { Destroy(matFins); matFins = null; }
            if (seekerToneClip != null) { Destroy(seekerToneClip); seekerToneClip = null; }
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            UnequipAtgm(false);
            for (int i = missiles.Count - 1; i >= 0; i--)
            {
                if (missiles[i].Go != null) Destroy(missiles[i].Go);
            }
            missiles.Clear();
            MissilesRemaining = 3;
            LockState = default;
            lockedVehicle = null;
            hasLockedPoint = false;
        }

        private void EnsureAssets()
        {
            if (meshCyl == null)
            {
                GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                meshCyl = Instantiate(c.GetComponent<MeshFilter>().sharedMesh);
                meshCyl.hideFlags = HideFlags.HideAndDontSave;
                Destroy(c);
                GameObject cb = GameObject.CreatePrimitive(PrimitiveType.Cube);
                meshCube = Instantiate(cb.GetComponent<MeshFilter>().sharedMesh);
                meshCube.hideFlags = HideFlags.HideAndDontSave;
                Destroy(cb);
                GameObject sp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                meshSphere = Instantiate(sp.GetComponent<MeshFilter>().sharedMesh);
                meshSphere.hideFlags = HideFlags.HideAndDontSave;
                Destroy(sp);
                Shader sh = Shader.Find("Standard") ?? Shader.Find("Diffuse");
                if (sh != null)
                {
                    matMissile = new Material(sh) { color = new Color(0.32f, 0.39f, 0.27f), hideFlags = HideFlags.HideAndDontSave };
                    if (matMissile.HasProperty("_Metallic")) matMissile.SetFloat("_Metallic", 0.18f);
                    if (matMissile.HasProperty("_Glossiness")) matMissile.SetFloat("_Glossiness", 0.26f);
                    matFins = new Material(sh) { color = new Color(0.20f, 0.22f, 0.24f), hideFlags = HideFlags.HideAndDontSave };
                    if (matFins.HasProperty("_Metallic")) matFins.SetFloat("_Metallic", 0.42f);
                    if (matFins.HasProperty("_Glossiness")) matFins.SetFloat("_Glossiness", 0.34f);
                }
            }

            if (seekerAudio == null && !TestLabConfig.IsHeadless)
            {
                seekerAudio = gameObject.AddComponent<AudioSource>();
                seekerAudio.playOnAwake = false;
                seekerAudio.spatialBlend = 0f;
                int rate = 22050;
                int samples = rate / 12;
                var data = new float[samples];
                for (int i = 0; i < samples; i++)
                {
                    float t = (float)i / rate;
                    float env = Mathf.Sin(3.14159265f * i / samples);
                    data[i] = Mathf.Sin(2f * 3.14159265f * 680f * t) * 0.28f * env;
                }
                seekerToneClip = AudioClip.Create("DW_ATGM_Tone", samples, 1, rate, false);
                seekerToneClip.SetData(data, 0);
            }
        }

        public void ToggleAtgm()
        {
            if (TestLabConfig.IsHeadless) return;
            if (IsAtgmEquipped)
            {
                UnequipAtgm(true);
                return;
            }
            if (MissilesRemaining <= 0)
            {
                CombatImmersionSystem.Instance?.PushRadioSitrep("ПТРК: боекомплект ракет исчерпан (пополните у ящика БК)");
                return;
            }

            EnsureAssets();
            TacticalEquipmentSystem.Instance?.SetBinoculars(false);
            IsAtgmEquipped = true;
            LockState = new AtgmLockState { Mode = AttackMode };
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam != null && !fovModified)
            {
                savedFov = Mathf.Clamp(cam.fieldOfView, 50f, 90f);
                cam.fieldOfView = 32f;
                fovModified = true;
            }
            CombatImmersionSystem.Instance?.PushRadioSitrep($"ПТРК готов ({(AttackMode == AtgmAttackMode.TopAttack ? "СВЕРХУ" : "ПРЯМОЙ")}) | [Tab/ПКМ] режим, [ЛКМ] пуск, [Alt+L] убрать");
        }

        public void UnequipAtgm(bool notify)
        {
            if (!IsAtgmEquipped) return;
            IsAtgmEquipped = false;
            LockState = default;
            lockedVehicle = null;
            hasLockedPoint = false;
            if (fovModified)
            {
                Camera cam = ModCameraUtil.GetActiveCamera();
                if (cam != null) cam.fieldOfView = savedFov;
                fovModified = false;
            }
            if (notify)
                CombatImmersionSystem.Instance?.PushRadioSitrep("ПТРК убран");
        }

        public void RestockMissiles()
        {
            MissilesRemaining = 3;
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            float now = Time.time;

            if (!TestLabConfig.IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing)
            {
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (alt && Input.GetKeyDown(KeyCode.L))
                {
                    ToggleAtgm();
                }

                if (IsAtgmEquipped)
                {
                    if (Input.GetKeyDown(KeyCode.Escape))
                    {
                        UI.ModUI.ConsumeEscapeThisFrame();
                        UnequipAtgm(true);
                    }
                    else
                    {
                        if (Input.GetKeyDown(KeyCode.Tab) || Input.GetMouseButtonDown(1))
                        {
                            AttackMode = AttackMode == AtgmAttackMode.TopAttack ? AtgmAttackMode.Direct : AtgmAttackMode.TopAttack;
                            CombatImmersionSystem.Instance?.PushRadioSitrep(
                                AttackMode == AtgmAttackMode.TopAttack ? "ПТРК: режим TOP-ATTACK (удар в крышу)" : "ПТРК: режим DIRECT (прямая наводка)");
                        }
                        UpdateCluSeeker(dt, now);
                    }
                }
            }

            StepMissiles(dt, now);
        }

        private void UpdateCluSeeker(float dt, float now)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            lockedVehicle = null;
            hasLockedPoint = false;
            float bestRange = 0f;

            // 1. Priority lock onto TacticalVehicle in reticle
            var vehicleSys = TacticalVehicleSystem.Instance;
            if (vehicleSys != null)
            {
                var list = vehicleSys.Vehicles;
                float bestAngle = 9.5f;
                for (int i = 0; i < list.Count; i++)
                {
                    TacticalVehicle v = list[i];
                    if (v == null || v.IsDestroyed) continue;
                    Vector3 vPos = v.transform.position + Vector3.up * 1.4f;
                    Vector3 toV = vPos - cam.transform.position;
                    float dist = toV.magnitude;
                    if (dist < AtgmModel.MinRangeM || dist > AtgmModel.MaxRangeM) continue;
                    float ang = Vector3.Angle(cam.transform.forward, toV / dist);
                    if (ang < bestAngle)
                    {
                        bestAngle = ang;
                        bestRange = dist;
                        lockedVehicle = v;
                    }
                }
            }

            // 2. Fallback: point lock on ground / structure / enemy cluster under crosshair
            if (lockedVehicle == null)
            {
                if (Physics.Raycast(cam.transform.position + cam.transform.forward * 1.5f, cam.transform.forward, out RaycastHit hit, AtgmModel.MaxRangeM))
                {
                    if (hit.distance >= AtgmModel.MinRangeM)
                    {
                        lockedPointPos = hit.point;
                        bestRange = hit.distance;
                        hasLockedPoint = true;
                    }
                }
            }

            bool hasTarget = lockedVehicle != null || hasLockedPoint;
            LockState = AtgmModel.StepLockOn(LockState.LockProgress01, hasTarget, bestRange, AttackMode, dt);

            if (LockState.LockProgress01 > 0.1f && seekerAudio != null && seekerToneClip != null && now >= nextToneAt)
            {
                nextToneAt = now + (LockState.IsLocked ? 0.10f : 0.26f);
                seekerAudio.pitch = LockState.IsLocked ? 1.55f : (0.8f + LockState.LockProgress01 * 0.5f);
                seekerAudio.PlayOneShot(seekerToneClip, 0.28f);
            }

            if (LockState.IsLocked && hasTarget && Input.GetMouseButtonDown(0))
            {
                LaunchMissile(cam);
            }
        }

        private void LaunchMissile(Camera cam)
        {
            if (MissilesRemaining <= 0 || missiles.Count >= MaxActiveMissiles) return;
            EnsureAssets();
            MissilesRemaining--;

            Vector3 spawnPos = cam.transform.position + cam.transform.forward * 1.8f + cam.transform.right * 0.25f;
            Vector3 launchDir = (cam.transform.forward + (AttackMode == AtgmAttackMode.TopAttack ? Vector3.up * 0.55f : Vector3.up * 0.06f)).normalized;

            var go = new GameObject("DW_ATGM_Missile");
            go.transform.position = spawnPos;
            go.transform.rotation = ModCameraUtil.SafeLookRotation(launchDir);

            var body = new GameObject("Body");
            body.transform.SetParent(go.transform, false);
            body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            body.transform.localScale = new Vector3(0.14f, 0.55f, 0.14f);
            body.AddComponent<MeshFilter>().sharedMesh = meshCyl;
            body.AddComponent<MeshRenderer>().sharedMaterial = matMissile;
            if (meshSphere != null)
            {
                var nose = new GameObject("NoseCone");
                nose.transform.SetParent(go.transform, false);
                nose.transform.localPosition = new Vector3(0f, 0f, 0.56f);
                nose.transform.localScale = new Vector3(0.145f, 0.145f, 0.26f);
                nose.AddComponent<MeshFilter>().sharedMesh = meshSphere;
                nose.AddComponent<MeshRenderer>().sharedMaterial = matFins != null ? matFins : matMissile;
            }
            if (meshCube != null)
            {
                var finsH = new GameObject("FinsH");
                finsH.transform.SetParent(go.transform, false);
                finsH.transform.localPosition = new Vector3(0f, 0f, -0.44f);
                finsH.transform.localScale = new Vector3(0.44f, 0.03f, 0.20f);
                finsH.AddComponent<MeshFilter>().sharedMesh = meshCube;
                finsH.AddComponent<MeshRenderer>().sharedMaterial = matFins != null ? matFins : matMissile;

                var finsV = new GameObject("FinsV");
                finsV.transform.SetParent(go.transform, false);
                finsV.transform.localPosition = new Vector3(0f, 0f, -0.44f);
                finsV.transform.localScale = new Vector3(0.03f, 0.44f, 0.20f);
                finsV.AddComponent<MeshFilter>().sharedMesh = meshCube;
                finsV.AddComponent<MeshRenderer>().sharedMaterial = matFins != null ? matFins : matMissile;
            }

            var plume = go.AddComponent<Light>();
            plume.type = LightType.Point;
            plume.color = new Color(1f, 0.72f, 0.25f);
            plume.range = 10f;
            plume.intensity = 3.2f;

            missiles.Add(new ActiveAtgmMissile
            {
                Go = go,
                Pos = spawnPos,
                Vel = launchDir * AtgmModel.MissileSpeedMps,
                TargetVehicle = lockedVehicle,
                FallbackTargetPos = lockedVehicle != null ? lockedVehicle.transform.position : lockedPointPos,
                Mode = AttackMode,
                ClimbedApex = false,
                ExpireAt = Time.time + 12f,
                SecondsWithoutLos = 0f,
                Seed = (int)(Time.time * 100f) ^ missiles.Count
            });

            ApplyBackblastBehindLauncher(cam.transform.position, cam.transform.forward);
            if (!TestLabConfig.IsHeadless)
            {
                RocketEffects.Instance?.Ignite(spawnPos, -launchDir);
                ShotEffects.Instance?.MuzzleDust(spawnPos, -launchDir, 1.15f);
                BattlefieldVfxSystem.Instance?.TriggerFlashLight(spawnPos, new Color(1f, 0.72f, 0.25f), 4.2f, 12f, 0.08f);
            }
            CombatImmersionSystem.Instance?.PushRadioSitrep($"Пуск ПТРК ({(AttackMode == AtgmAttackMode.TopAttack ? "TOP-ATTACK" : "DIRECT")})! Осталось ракет: {MissilesRemaining}");
            UnequipAtgm(false);
        }

        private static void ApplyBackblastBehindLauncher(Vector3 pos, Vector3 forward)
        {
            var brains = CombatBrain.All;
            SimVec3 lp = new SimVec3(pos.x, pos.y, pos.z);
            SimVec3 lf = new SimVec3(forward.x, forward.y, forward.z);
            for (int i = 0; i < brains.Count; i++)
            {
                CombatBrain b = brains[i];
                if (b == null || !b.Alive || b.Body == null || b.Body.Body == null || b.Body.Body.Pelvis == null || b.Body.Body.Pelvis.Body == null) continue;
                Vector3 bp = b.Body.Body.Pelvis.Body.position;
                float hazard = AtgmModel.EvaluateBackblastHazard(lp, lf, new SimVec3(bp.x, bp.y, bp.z));
                if (hazard > 0.25f)
                {
                    b.Body.Body.Pelvis.Body.AddForce((-forward + Vector3.up * 0.35f).normalized * (320f * hazard), ForceMode.Impulse);
                }
            }
        }

        private void StepMissiles(float dt, float now)
        {
            for (int i = missiles.Count - 1; i >= 0; i--)
            {
                ActiveAtgmMissile m = missiles[i];
                if (m.Go == null || now >= m.ExpireAt)
                {
                    if (m.Go != null) Destroy(m.Go);
                    missiles.RemoveAt(i);
                    continue;
                }

                Vector3 targetPos = m.TargetVehicle != null && !m.TargetVehicle.IsDestroyed
                    ? m.TargetVehicle.transform.position
                    : m.FallbackTargetPos;

                bool smokeBlocked = SmokeConcealmentSystem.Instance != null && SmokeConcealmentSystem.Instance.IsSightBlockedBySmoke(m.Pos, targetPos, false);
                bool hasClearLos = !smokeBlocked;
                float safeNoLos = hasClearLos ? 0f : (m.SecondsWithoutLos + dt);
                if (float.IsNaN(safeNoLos) || float.IsInfinity(safeNoLos) || safeNoLos < 0f) safeNoLos = 0f;
                m.SecondsWithoutLos = safeNoLos;
                float targetDist = Vector3.Distance(m.Pos, targetPos);
                if (float.IsNaN(targetDist) || float.IsInfinity(targetDist) || targetDist < 0f) targetDist = 0f;
                var guidance = AtgmModel.EvaluateGuidanceDisruption(0f, smokeBlocked, hasClearLos, m.SecondsWithoutLos, targetDist, 0f);
                if (!guidance.AbortToBallistic)
                {
                    SimVec3 aimSim = AtgmModel.ComputeGuidancePoint(
                        new SimVec3(m.Pos.x, m.Pos.y, m.Pos.z),
                        new SimVec3(targetPos.x, targetPos.y, targetPos.z),
                        m.Mode,
                        m.ClimbedApex,
                        out bool climbedNow);
                    m.ClimbedApex = climbedNow;
                    if (guidance.DriftOffsetMeters > 0.01f)
                        aimSim = AtgmModel.ApplyGuidanceDrift(aimSim, guidance.DriftOffsetMeters, m.Seed, now);
                    if (!float.IsNaN(aimSim.X) && !float.IsInfinity(aimSim.X) &&
                        !float.IsNaN(aimSim.Y) && !float.IsInfinity(aimSim.Y) &&
                        !float.IsNaN(aimSim.Z) && !float.IsInfinity(aimSim.Z))
                    {
                        Vector3 aimPoint = new Vector3(aimSim.X, aimSim.Y, aimSim.Z);
                        Vector3 deltaAim = aimPoint - m.Pos;
                        if (deltaAim.sqrMagnitude > 1e-6f && m.Vel.sqrMagnitude > 1e-6f)
                        {
                            Vector3 desiredDir = deltaAim.normalized;
                            m.Vel = Vector3.RotateTowards(m.Vel.normalized, desiredDir, 4.2f * dt, 0f) * AtgmModel.MissileSpeedMps;
                        }
                    }
                }

                Vector3 nextPos = m.Pos + m.Vel * dt;
                float stepDist = (nextPos - m.Pos).magnitude;
                bool hit = false;

                if (Vector3.Distance(nextPos, targetPos + Vector3.up * 1.1f) <= 2.4f)
                {
                    hit = true;
                }
                else if (Physics.Raycast(m.Pos, m.Vel.normalized, out RaycastHit rh, stepDist + 0.4f))
                {
                    nextPos = rh.point;
                    hit = true;
                }

                if (hit)
                {
                    DetonateMissile(m, nextPos);
                    Destroy(m.Go);
                    missiles.RemoveAt(i);
                    continue;
                }

                if (!TestLabConfig.IsHeadless && RocketEffects.Instance != null)
                {
                    Vector3 mDir = m.Vel.sqrMagnitude > 0.1f ? m.Vel.normalized : Vector3.forward;
                    RocketEffects.Instance.Trail(m.Pos, nextPos, 1, ref m.TrailGap);
                    RocketEffects.Instance.Flame(nextPos - mDir * 0.45f, -mDir);
                }

                m.Pos = nextPos;
                m.Go.transform.position = m.Pos;
                if (m.Vel.sqrMagnitude > 0.1f)
                    m.Go.transform.rotation = ModCameraUtil.SafeLookRotation(m.Vel.normalized);
            }
        }

        private static void DetonateMissile(ActiveAtgmMissile m, Vector3 impactPos)
        {
            bool topStrike = m.Mode == AtgmAttackMode.TopAttack && m.ClimbedApex;
            float dmgPower = AtgmModel.ComputeArmorDamagePower(AtgmModel.BaseWarheadPower, m.Mode, topStrike);
            if (!TestLabConfig.IsHeadless && RocketEffects.Instance != null)
            {
                Vector3 dir = m.Vel.sqrMagnitude > 0.1f ? m.Vel.normalized : Vector3.down;
                RocketEffects.Instance.Burst(impactPos, -dir, dir, false);
                RocketEffects.Instance.Spall(impactPos, dir);
            }
            ReconstructionDemo.Instance?.Detonate(impactPos, null, dmgPower * 0.72f, 34f);
            TacticalVehicleSystem.Instance?.ApplyExplosionDamage(impactPos, AtgmModel.WarheadSplashRadiusM, dmgPower);
            FireSpreadSystem.Instance?.SpawnFireZone(impactPos, 16f, 3.0f);
            CombatImmersionSystem.Instance?.PushRadioSitrep(
                topStrike ? "ПТРК: прямое попадание TOP-ATTACK в крышу цели!" : "ПТРК: попадание в цель!");
        }

        private AtgmAttackMode cachedHudMode = (AtgmAttackMode)(-1);
        private int cachedHudMissiles = -1;
        private string cachedHeaderStr = string.Empty;
        private int cachedStatusKey = int.MinValue;
        private string cachedStatusStr = string.Empty;

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || !IsAtgmEquipped || CombatSandbox.Demo.GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;

            Texture2D p = UI.TacticalTheme.ImGuiPixel;
            float cx = Screen.width * 0.5f;
            float cy = Screen.height * 0.5f;
            Color reticleCol = LockState.IsLocked ? UI.TacticalTheme.AccentOrange : UI.TacticalTheme.AccentPositive;

            // Subtle CLU thermal tint
            GUI.color = new Color(0.05f, 0.14f, 0.08f, 0.14f);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), p);

            // Crosshair brackets
            GUI.color = reticleCol;
            GUI.DrawTexture(new Rect(cx - 56f, cy - 1f, 36f, 2f), p);
            GUI.DrawTexture(new Rect(cx + 20f, cy - 1f, 36f, 2f), p);
            GUI.DrawTexture(new Rect(cx - 1f, cy - 56f, 2f, 36f), p);
            GUI.DrawTexture(new Rect(cx - 1f, cy + 20f, 2f, 36f), p);
            GUI.color = Color.white;

            if (cachedHudMode != AttackMode || cachedHudMissiles != MissilesRemaining)
            {
                cachedHudMode = AttackMode;
                cachedHudMissiles = MissilesRemaining;
                string modeStr = AttackMode == AtgmAttackMode.TopAttack ? "TOP-ATTACK (СВЕРХУ)" : "DIRECT (ПРЯМОЙ)";
                cachedHeaderStr = $"ПТРК «КОРНЕТ-М / JAVELIN» · {modeStr} · РАКЕТ: {MissilesRemaining}";
            }
            int rangeInt = Mathf.RoundToInt(LockState.TargetRangeM);
            int lockPct = Mathf.RoundToInt(LockState.LockProgress01 * 100f);
            int statusKey = (LockState.IsLocked ? 1 : 0) | ((LockState.LockProgress01 > 0.05f ? 1 : 0) << 1) | (lockPct << 2) | (rangeInt << 10);
            if (statusKey != cachedStatusKey)
            {
                cachedStatusKey = statusKey;
                cachedStatusStr = LockState.IsLocked
                    ? $"ЗАХВАТ ЦЕЛИ [{rangeInt} м] — ЛКМ ПУСК"
                    : (LockState.LockProgress01 > 0.05f ? $"НАВЕДЕНИЕ... {lockPct}% [{rangeInt} м]" : "НАВЕДИТЕ НА ТЕХНИКУ ИЛИ ТОЧКУ");
            }

            UI.TacticalTheme.DrawHudChip(new Rect(cx - 240f, cy - 106f, 480f, 24f), cachedHeaderStr, UI.TacticalTheme.TextPrimary, reticleCol, TextAnchor.MiddleCenter, 11);
            UI.TacticalTheme.DrawHudPanel(new Rect(cx - 220f, cy + 64f, 440f, 58f), reticleCol, 0.86f);
            UI.TacticalTheme.DrawHudBar(new Rect(cx - 206f, cy + 72f, 412f, 6f), LockState.LockProgress01, reticleCol);

            GUIStyle st = UI.TacticalTheme.GetHudStyle(TextAnchor.MiddleCenter, 12, true);
            st.normal.textColor = reticleCol;
            GUI.Label(new Rect(cx - 210f, cy + 81f, 420f, 20f), cachedStatusStr, st);
            st.fontSize = 10;
            st.normal.textColor = UI.TacticalTheme.TextSecondary;
            GUI.Label(new Rect(cx - 210f, cy + 100f, 420f, 18f), "[Tab / ПКМ] Режим атаки   ·   [Alt+L / Esc] Убрать", st);
        }
    }
}
