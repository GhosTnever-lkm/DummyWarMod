using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Optimization;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// Runtime Radio Support system: Illumination Flares (parachute light for night/dusk),
    /// Mortar Barrage (delayed whistling salvo), Tactical Smoke Screen, and Recon Scan.
    /// Triggered via Hold Y radial menu or hotkeys.
    /// </summary>
    public sealed class TacticalSupportSystem : MonoBehaviour
    {
        public static TacticalSupportSystem Instance { get; private set; }

        private struct PendingShell
        {
            public bool Active;
            public RadioSupportKind Kind;
            public Vector3 TargetPos;
            public float ImpactAt;
        }

        private struct ActiveFlare
        {
            public GameObject Obj;
            public Light LightComp;
            public float ExpireAt;
            public float BornAt;
        }

        private const int MaxPendingShells = 12;
        private const int MaxActiveFlares = 3;

        private readonly PendingShell[] shells = new PendingShell[MaxPendingShells];
        private readonly List<ActiveFlare> flares = new List<ActiveFlare>(MaxActiveFlares + 1);
        private readonly float[] nextReadyAt = new float[4];
        private static Material cachedSmokeMat;
        private static Material cachedFlareMat;
        private static Mesh cachedFlareMesh;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAll();
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene s, LoadSceneMode mode)
        {
            ClearAll();
        }

        public void ClearAll()
        {
            for (int i = 0; i < shells.Length; i++) shells[i].Active = false;
            for (int i = 0; i < flares.Count; i++)
            {
                if (flares[i].Obj != null) Destroy(flares[i].Obj);
            }
            flares.Clear();
            for (int i = 0; i < nextReadyAt.Length; i++) nextReadyAt[i] = 0f;
        }

        public bool RequestSupportAtAim(RadioSupportKind kind)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return false;

            Vector3 targetPos = cam.transform.position + cam.transform.forward * 28f;
            if (Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, 140f, ~((1 << 2) | (1 << 8))))
            {
                targetPos = hit.point;
            }

            return RequestSupportAtWorldPos(kind, targetPos);
        }

        public bool RequestSupportAtWorldPos(RadioSupportKind kind, Vector3 targetPos)
        {
            float now = Time.time;
            int idx = (int)kind;
            if (idx < 0 || idx >= nextReadyAt.Length) return false;

            if (now < nextReadyAt[idx])
            {
                float rem = nextReadyAt[idx] - now;
                BattleDirector.Instance?.Notice?.Invoke($"[Рация] Перезарядка поддержки: {rem:F0} с");
                return false;
            }

            if (float.IsNaN(targetPos.x) || float.IsNaN(targetPos.y) || float.IsNaN(targetPos.z)
                || float.IsInfinity(targetPos.x) || float.IsInfinity(targetPos.y) || float.IsInfinity(targetPos.z))
            {
                return false;
            }

            RadioSupportSpec spec = TacticalSupportModel.GetSpec(kind);
            if (kind == RadioSupportKind.ReconScan)
            {
                nextReadyAt[idx] = now + spec.CooldownSec;
                ExecuteReconScan(targetPos, spec.BlastRadiusMeters);
                return true;
            }

            int seed = (int)(now * 100f) ^ targetPos.GetHashCode();
            bool dangerCloseWarning = false;
            if (kind == RadioSupportKind.MortarStrike)
            {
                FrameTransformCache.RefreshIfNeeded();
                int fn = FrameTransformCache.Count;
                int pTeam = BattleDirector.Instance != null && BattleDirector.Instance.Possessed != null ? (int)BattleDirector.Instance.Possessed.Team : 0;
                float safeRadius = TacticalSupportModel.ComputeSafeRadius(kind);
                if (float.IsNaN(safeRadius) || float.IsInfinity(safeRadius) || safeRadius < 0f) safeRadius = 0f;
                float nearestFriendlyDistSq = 999f * 999f;
                float nearFx = targetPos.x + 999f;
                float nearFz = targetPos.z + 999f;
                for (int fi = 0; fi < fn; fi++)
                {
                    ref readonly var fs = ref FrameTransformCache.GetAt(fi);
                    if (!fs.Alive || fs.Team != pTeam) continue;
                    float fdSq = (fs.Position - targetPos).sqrMagnitude;
                    if (fdSq < nearestFriendlyDistSq) { nearestFriendlyDistSq = fdSq; nearFx = fs.Position.x; nearFz = fs.Position.z; }
                }
                float nearestFriendlyDist = (float.IsNaN(nearestFriendlyDistSq) || float.IsInfinity(nearestFriendlyDistSq) || nearestFriendlyDistSq < 0f)
                    ? 0f
                    : Mathf.Sqrt(nearestFriendlyDistSq);
                var dc = TacticalSupportModel.EvaluateSupportDangerClose(kind, nearestFriendlyDist);
                if (dc.ShouldAbortStrike)
                {
                    float minAbortDist = safeRadius > 0f ? safeRadius * 0.65f : dc.SafeRadiusMeters * 0.65f;
                    BattleDirector.Instance?.Notice?.Invoke($"[Рация] ОТМЕНА миномёта: свои в {nearestFriendlyDist:F0} м (нужно >= {minAbortDist:F0} м)!");
                    return false;
                }
                dangerCloseWarning = dc.IsDangerClose || !TacticalSupportModel.IsSalvoClearOfFriendly(kind, seed, targetPos.x, targetPos.z, nearFx, nearFz);
            }

            nextReadyAt[idx] = now + spec.CooldownSec;
            for (int s = 0; s < spec.SalvoCount; s++)
            {
                TacticalSupportModel.ComputeSalvoOffset(s, seed, spec.DispersionMeters, out float dx, out float dz);
                QueueShell(kind, targetPos + new Vector3(dx, 0f, dz), now + spec.DelaySec + s * 0.65f);
            }

            string label = kind == RadioSupportKind.MortarStrike
                ? (dangerCloseWarning
                    ? "ОПАСНО БЛИЗКО! Миномётный залп запрошен — прилёт через 4 сек, в укрытие!"
                    : "Миномётный залп запрошен! Прилёт через 4 сек — в укрытие!")
                : kind == RadioSupportKind.IlluminationFlare
                    ? "Запущена осветительная ракета!"
                    : "Дымовая завеса запрошена — прилёт через 3 сек";
            if (kind == RadioSupportKind.MortarStrike)
            {
                // Warn nearest soldier near target zone who hears incoming mortar whistle
                var all = CombatBrain.All;
                const float warnRangeSq = 24f * 24f;
                for (int i = 0; i < all.Count; i++)
                {
                    CombatBrain b = all[i];
                    if (b == null || !b.Alive || b.PlayerControlled || b.Captive != CombatBrain.Captivity.None) continue;
                    if ((TacticalCombatManager.SafePos(b) - targetPos).sqrMagnitude <= warnRangeSq)
                    {
                        Audio.VoiceSoundManager.Instance?.TryPlaySoldierVoice(b, VoiceCategory.ThreatMortar, 1.4f);
                        break;
                    }
                }
            }
            BattleDirector.Instance?.Notice?.Invoke("[Рация] " + label);
            return true;
        }

        private void QueueShell(RadioSupportKind kind, Vector3 pos, float impactAt)
        {
            for (int i = 0; i < shells.Length; i++)
            {
                if (!shells[i].Active)
                {
                    shells[i] = new PendingShell { Active = true, Kind = kind, TargetPos = pos, ImpactAt = impactAt };
                    return;
                }
            }
        }

        private void Update()
        {
            if (!TestLab.TestLabConfig.IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing)
            {
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (alt)
                {
                    if (Input.GetKeyDown(KeyCode.F)) RequestSupportAtAim(RadioSupportKind.IlluminationFlare);
                    else if (Input.GetKeyDown(KeyCode.M)) RequestSupportAtAim(RadioSupportKind.MortarStrike);
                    else if (Input.GetKeyDown(KeyCode.N)) RequestSupportAtAim(RadioSupportKind.SmokeBarrage);
                    else if (Input.GetKeyDown(KeyCode.Q)) RequestSupportAtAim(RadioSupportKind.ReconScan);
                }
            }

            float now = Time.time;
            float dt = ModCameraUtil.SafeClampDt(Time.deltaTime);

            for (int i = 0; i < shells.Length; i++)
            {
                if (!shells[i].Active || now < shells[i].ImpactAt) continue;
                shells[i].Active = false;

                switch (shells[i].Kind)
                {
                    case RadioSupportKind.MortarStrike:
                        TriggerMortarDetonation(shells[i].TargetPos);
                        break;
                    case RadioSupportKind.IlluminationFlare:
                        SpawnParachuteFlare(shells[i].TargetPos);
                        break;
                    case RadioSupportKind.SmokeBarrage:
                        SpawnTacticalSmoke(shells[i].TargetPos);
                        break;
                }
            }

            for (int i = flares.Count - 1; i >= 0; i--)
            {
                ActiveFlare f = flares[i];
                if (f.Obj == null || now >= f.ExpireAt)
                {
                    if (f.Obj != null) Destroy(f.Obj);
                    flares.RemoveAt(i);
                    continue;
                }

                // Gentle parachute descent + warm flickering illumination
                f.Obj.transform.position += new Vector3(Mathf.Sin(now * 1.4f + i) * 0.35f * dt, -1.15f * dt, 0f);
                if (f.LightComp != null)
                {
                    float life01 = Mathf.Clamp01((f.ExpireAt - now) / 4.0f);
                    float flicker = 0.92f + 0.08f * Mathf.Sin(now * 23f + i * 3.1f);
                    f.LightComp.intensity = 3.8f * life01 * flicker;
                }
            }
        }

        private static void TriggerMortarDetonation(Vector3 pos)
        {
            try
            {
                if (ReconstructionDemo.Instance != null)
                {
                    ReconstructionDemo.Instance.Detonate(pos + Vector3.up * 0.25f, null, 2.8f, 1.0f);
                }
            }
            catch (System.Exception ex)
            {
                ModDiagnostics.LogCaught("TacticalSupport.MortarDetonate", ex);
            }
        }

        private void SpawnParachuteFlare(Vector3 targetPos)
        {
            while (flares.Count >= MaxActiveFlares)
            {
                if (flares[0].Obj != null) Destroy(flares[0].Obj);
                flares.RemoveAt(0);
            }

            GameObject go = new GameObject("ModIlluminationFlare");
            go.transform.position = targetPos + new Vector3(0f, 32f, 0f);

            if (!TestLab.TestLabConfig.IsHeadless)
            {
                if (cachedFlareMesh == null)
                {
                    GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    cachedFlareMesh = Instantiate(tmp.GetComponent<MeshFilter>().sharedMesh);
                    cachedFlareMesh.hideFlags = HideFlags.HideAndDontSave;
                    Destroy(tmp);
                }
                if (cachedFlareMat == null)
                {
                    Shader fSh = Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
                    if (fSh != null)
                    {
                        cachedFlareMat = new Material(fSh)
                        {
                            name = "ModFlareGlow",
                            color = new Color(1.0f, 0.90f, 0.62f, 1f),
                            hideFlags = HideFlags.HideAndDontSave
                        };
                    }
                }
                if (cachedFlareMesh != null && cachedFlareMat != null)
                {
                    go.transform.localScale = new Vector3(0.32f, 0.32f, 0.32f);
                    go.AddComponent<MeshFilter>().sharedMesh = cachedFlareMesh;
                    go.AddComponent<MeshRenderer>().sharedMaterial = cachedFlareMat;
                }
            }

            Light l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1.0f, 0.86f, 0.58f);
            l.range = 65f;
            l.intensity = 3.8f;
            l.shadows = LightShadows.None; // Intel UHD friendly!

            flares.Add(new ActiveFlare
            {
                Obj = go,
                LightComp = l,
                BornAt = Time.time,
                ExpireAt = Time.time + 26f
            });
        }

        private static void SpawnTacticalSmoke(Vector3 pos)
        {
            if (TestLab.TestLabConfig.IsHeadless) return;
            try
            {
                // Lightweight smoke cloud marker (uses unity particle system with low count for Intel UHD)
                GameObject go = new GameObject("ModTacticalSmokeCloud");
                go.transform.position = pos + Vector3.up * 0.4f;
                ParticleSystem ps = go.AddComponent<ParticleSystem>();
                var psr = go.GetComponent<ParticleSystemRenderer>();
                if (psr != null)
                {
                    if (cachedSmokeMat == null)
                    {
                        Shader sSh = Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default") ?? Shader.Find("Standard");
                        if (sSh != null)
                        {
                            cachedSmokeMat = new Material(sSh)
                            {
                                name = "ModTacticalSmokeMat",
                                color = new Color(0.76f, 0.78f, 0.80f, 0.52f),
                                hideFlags = HideFlags.HideAndDontSave
                            };
                        }
                    }
                    if (cachedSmokeMat != null) psr.sharedMaterial = cachedSmokeMat;
                }
                var main = ps.main;
                main.duration = 16f;
                main.loop = false;
                main.startLifetime = 6.5f;
                main.startSpeed = 1.2f;
                main.startSize = 3.6f;
                main.startColor = new Color(0.76f, 0.78f, 0.80f, 0.52f);
                main.maxParticles = 42;
                var emission = ps.emission;
                emission.rateOverTime = 7f;
                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 2.6f;
                ps.Play(true);
                Destroy(go, 23f);
            }
            catch (System.Exception ex)
            {
                ModDiagnostics.LogCaught("TacticalSupport.Smoke", ex);
            }
        }

        private static void ExecuteReconScan(Vector3 center, float radius)
        {
            FrameTransformCache.RefreshIfNeeded();
            int n = FrameTransformCache.Count;
            BattleDirector dir = BattleDirector.Instance;
            int playerTeam = dir != null && dir.Possessed != null
                ? (int)dir.Possessed.Team
                : 0;

            int spotted = 0;
            float rSq = radius * radius;
            for (int i = 0; i < n; i++)
            {
                ref readonly var s = ref FrameTransformCache.GetAt(i);
                if (!s.Alive || s.Team == playerTeam) continue;
                Vector3 d = s.Position - center;
                if (d.x * d.x + d.z * d.z <= rSq) spotted++;
            }

            BattleDirector.Instance?.Notice?.Invoke(
                spotted > 0
                    ? $"[Разведдрон] В секторе обнаружено врагов: {spotted} (радиус {radius:F0} м)"
                    : $"[Разведдрон] Сектор чист (радиус {radius:F0} м)");
        }
    }
}
