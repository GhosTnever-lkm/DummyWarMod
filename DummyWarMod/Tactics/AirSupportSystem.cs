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
    /// Runtime system for Mi-24P Attack Gunship CAS with IR Flares (LTC)
    /// and player shoulder-fired MANPADS "Igla-S" ([Alt+J] / [O]).
    /// </summary>
    public sealed class AirSupportSystem : MonoBehaviour
    {
        public static AirSupportSystem Instance { get; private set; }

        private sealed class GunshipInstance
        {
            public GameObject Root;
            public Transform MainRotor;
            public Transform TailRotor;
            public int Team; // 0=Alpha(Ally), 1=Bravo(Enemy)
            public GunshipState State;
            public float Hp;
            public float OrbitAngle;
            public float AngularSpeed;
            public Vector3 OrbitCenter;
            public float NextFireTime;
            public int FlaresRemaining;
            public float FlareCooldown;
            public float CrashTimer;
            public Vector3 CrashVel;
        }

        private sealed class FlareInstance
        {
            public GameObject Go;
            public Vector3 Vel;
            public float ExpireAt;
            public float NextWispAt;
        }

        private sealed class ManpadsMissile
        {
            public GameObject Go;
            public Vector3 Pos;
            public Vector3 Vel;
            public GunshipInstance Target;
            public bool Decoyed;
            public float ExpireAt;
            public float TrailGap;
        }

        private readonly List<GunshipInstance> gunships = new List<GunshipInstance>(4);
        private readonly List<FlareInstance> flares = new List<FlareInstance>(24);
        private readonly List<ManpadsMissile> missiles = new List<ManpadsMissile>(6);

        public bool ManpadsEquipped { get; private set; }
        public ManpadsLockState LockState { get; private set; }
        public int ActiveGunshipCount => gunships.Count;

        private Mesh meshCube;
        private Mesh meshCyl;
        private Mesh meshSphere;
        private Material matCamoAlly;
        private Material matCamoEnemy;
        private Material matRotor;
        private Material matFlare;
        private Material matMissile;
        private Material matCanopy;
        private AudioSource seekerSource;
        private AudioClip seekerBeepClip;
        private float nextBeepTime;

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

        private void Start()
        {
            if (!TestLabConfig.IsHeadless)
            {
                BuildSeekerBeep();
            }
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearAll();
            if (meshCube != null) { Destroy(meshCube); meshCube = null; }
            if (meshCyl != null) { Destroy(meshCyl); meshCyl = null; }
            if (meshSphere != null) { Destroy(meshSphere); meshSphere = null; }
            if (matCamoAlly != null) { Destroy(matCamoAlly); matCamoAlly = null; }
            if (matCamoEnemy != null) { Destroy(matCamoEnemy); matCamoEnemy = null; }
            if (matRotor != null) { Destroy(matRotor); matRotor = null; }
            if (matFlare != null) { Destroy(matFlare); matFlare = null; }
            if (matMissile != null) { Destroy(matMissile); matMissile = null; }
            if (matCanopy != null) { Destroy(matCanopy); matCanopy = null; }
            if (seekerBeepClip != null) { Destroy(seekerBeepClip); seekerBeepClip = null; }
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            for (int i = 0; i < gunships.Count; i++) if (gunships[i].Root != null) Destroy(gunships[i].Root);
            for (int i = 0; i < flares.Count; i++) if (flares[i].Go != null) Destroy(flares[i].Go);
            for (int i = 0; i < missiles.Count; i++) if (missiles[i].Go != null) Destroy(missiles[i].Go);
            gunships.Clear();
            flares.Clear();
            missiles.Clear();
            ManpadsEquipped = false;
            LockState = default;
        }

        private void BuildSeekerBeep()
        {
            int sr = 22050;
            int len = 1800;
            float[] data = new float[len];
            for (int i = 0; i < len; i++)
            {
                float t = i / (float)sr;
                data[i] = Mathf.Sin(t * 2f * 3.14159265f * 1100f) * 0.35f;
            }
            seekerBeepClip = AudioClip.Create("DW_IglaSeeker", len, 1, sr, false);
            seekerBeepClip.SetData(data, 0);
            seekerSource = gameObject.AddComponent<AudioSource>();
            seekerSource.spatialBlend = 0f;
            seekerSource.playOnAwake = false;
        }

        private void EnsureAssets()
        {
            if (meshCube != null) return;
            GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cube);
            meshCube = Instantiate(c.GetComponent<MeshFilter>().sharedMesh);
            meshCube.hideFlags = HideFlags.HideAndDontSave;
            Destroy(c);

            GameObject cy = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            meshCyl = Instantiate(cy.GetComponent<MeshFilter>().sharedMesh);
            meshCyl.hideFlags = HideFlags.HideAndDontSave;
            Destroy(cy);

            GameObject sp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            meshSphere = Instantiate(sp.GetComponent<MeshFilter>().sharedMesh);
            meshSphere.hideFlags = HideFlags.HideAndDontSave;
            Destroy(sp);

            Shader sh = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (sh != null)
            {
                matCamoAlly = MakePbrMat(sh, "DW_Mi24_Ally", new Color(0.26f, 0.34f, 0.24f), 0.18f, 0.22f);
                matCamoEnemy = MakePbrMat(sh, "DW_Mi24_Enemy", new Color(0.36f, 0.26f, 0.24f), 0.18f, 0.22f);
                matRotor = MakePbrMat(sh, "DW_Mi24_Rotor", new Color(0.19f, 0.19f, 0.21f), 0.35f, 0.32f);
                matFlare = MakePbrMat(sh, "DW_IRFlare", new Color(1.0f, 0.82f, 0.28f), 0.0f, 0.15f);
                if (matFlare.HasProperty("_EmissionColor"))
                {
                    matFlare.EnableKeyword("_EMISSION");
                    matFlare.SetColor("_EmissionColor", new Color(1.0f, 0.72f, 0.22f) * 1.6f);
                }
                matMissile = MakePbrMat(sh, "DW_IglaMissile", new Color(0.75f, 0.78f, 0.72f), 0.40f, 0.38f);
                matCanopy = MakePbrMat(sh, "DW_Mi24_Canopy", new Color(0.14f, 0.22f, 0.28f), 0.25f, 0.78f);
            }
        }

        private static Material MakePbrMat(Shader sh, string name, Color col, float metallic, float gloss)
        {
            var m = new Material(sh) { name = name, color = col, hideFlags = HideFlags.HideAndDontSave };
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", gloss);
            return m;
        }

        public void ToggleManpads()
        {
            ManpadsEquipped = !ManpadsEquipped;
            LockState = default;
            CombatImmersionSystem.Instance?.PushRadioSitrep(ManpadsEquipped
                ? "ПЗРК «Игла-С» готов: наведите на вертолёт (2 с захват, ЛКМ — пуск)"
                : "ПЗРК «Игла-С» убран");
        }

        public bool SpawnGunship(int team, Vector3? focusPoint = null)
        {
            EnsureAssets();
            if (gunships.Count >= AirSupportModel.MaxGunships)
            {
                if (gunships[0].Root != null) Destroy(gunships[0].Root);
                gunships.RemoveAt(0);
            }

            Vector3 center = focusPoint ?? (ModCameraUtil.GetActiveCamera() != null ? ModCameraUtil.GetActiveCamera().transform.position : Vector3.zero);
            center.y = 0f;
            float startAngle = team == 0 ? 0f : 3.14159265f;
            var pose = AirSupportModel.ComputeOrbitPose(center.x, center.z, startAngle, AirSupportModel.GunshipOrbitRadius, AirSupportModel.GunshipOrbitAlt, 0.24f);

            GameObject root = new GameObject(team == 0 ? "DW_Mi24_Ally" : "DW_Mi24_Enemy");
            root.transform.position = new Vector3(pose.X, pose.Y, pose.Z);
            root.transform.rotation = Quaternion.Euler(0f, pose.YawDeg, pose.RollBankDeg);

            Material hull = team == 0 ? matCamoAlly : matCamoEnemy;
            Material glass = matCanopy != null ? matCanopy : matRotor;
            AddPart(root.transform, meshCube, hull, Vector3.zero, new Vector3(1.9f, 1.8f, 7.6f)); // Fuselage
            AddPart(root.transform, meshCube, hull, new Vector3(0f, 0.2f, -5.8f), new Vector3(0.55f, 0.65f, 5.4f)); // Tail boom
            AddPart(root.transform, meshCube, hull, new Vector3(0f, 0.95f, -8.35f), new Vector3(0.28f, 1.45f, 1.05f)); // Vertical fin
            AddPart(root.transform, meshCube, hull, new Vector3(0f, 0.15f, -7.8f), new Vector3(2.8f, 0.16f, 0.65f)); // Horizontal stabilizer
            AddPart(root.transform, meshCube, glass, new Vector3(0f, 0.55f, 3.05f), new Vector3(1.18f, 0.92f, 2.35f)); // Tandem cockpit canopy
            AddPart(root.transform, meshCyl, matRotor, new Vector3(0f, -0.58f, 3.95f), new Vector3(0.32f, 0.22f, 0.32f)).transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // Chin turret housing
            AddPart(root.transform, meshCyl, matRotor, new Vector3(0f, -0.58f, 4.75f), new Vector3(0.09f, 0.85f, 0.09f)).transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // YakB/GSh-30K barrel
            AddPart(root.transform, meshCube, hull, new Vector3(0f, -0.25f, 0.4f), new Vector3(6.2f, 0.25f, 1.3f)); // Stub wings
            // Wing pylons & UB-32 rocket pods
            AddPart(root.transform, meshCube, matRotor, new Vector3(-2.15f, -0.55f, 0.45f), new Vector3(0.18f, 0.42f, 0.95f));
            AddPart(root.transform, meshCube, matRotor, new Vector3(2.15f, -0.55f, 0.45f), new Vector3(0.18f, 0.42f, 0.95f));
            AddPart(root.transform, meshCyl, matMissile, new Vector3(-2.15f, -0.82f, 0.48f), new Vector3(0.46f, 0.72f, 0.46f)).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            AddPart(root.transform, meshCyl, matMissile, new Vector3(2.15f, -0.82f, 0.48f), new Vector3(0.46f, 0.72f, 0.46f)).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            // Main rotor mast shaft connecting fuselage top (y=0.90) to rotor hub (y=1.35)
            AddPart(root.transform, meshCyl, matRotor, new Vector3(0f, 1.08f, 0.4f), new Vector3(0.28f, 0.34f, 0.28f));

            GameObject mRotor = new GameObject("MainRotor");
            mRotor.transform.SetParent(root.transform, false);
            mRotor.transform.localPosition = new Vector3(0f, 1.35f, 0.4f);
            AddPart(mRotor.transform, meshCyl, matRotor, Vector3.zero, new Vector3(0.55f, 0.16f, 0.55f)); // Rotor hub
            AddPart(mRotor.transform, meshCube, matRotor, Vector3.zero, new Vector3(11.5f, 0.08f, 0.35f));
            AddPart(mRotor.transform, meshCube, matRotor, Vector3.zero, new Vector3(0.35f, 0.08f, 11.5f));

            // Tail rotor gearbox shaft connecting tail boom (x=0.275) to rotor hub (x=0.42)
            AddPart(root.transform, meshCyl, matRotor, new Vector3(0.34f, 0.45f, -8.2f), new Vector3(0.22f, 0.18f, 0.22f)).transform.localRotation = Quaternion.Euler(0f, 0f, 90f);

            GameObject tRotor = new GameObject("TailRotor");
            tRotor.transform.SetParent(root.transform, false);
            tRotor.transform.localPosition = new Vector3(0.42f, 0.45f, -8.2f);
            AddPart(tRotor.transform, meshCube, matRotor, Vector3.zero, new Vector3(0.08f, 2.2f, 0.22f));
            AddPart(tRotor.transform, meshCube, matRotor, Vector3.zero, new Vector3(0.08f, 0.22f, 2.2f));

            gunships.Add(new GunshipInstance
            {
                Root = root,
                MainRotor = mRotor.transform,
                TailRotor = tRotor.transform,
                Team = team,
                State = GunshipState.Orbiting,
                Hp = AirSupportModel.GunshipMaxHp,
                OrbitAngle = startAngle,
                AngularSpeed = team == 0 ? 0.24f : -0.24f,
                OrbitCenter = center,
                FlaresRemaining = 12
            });

            CombatImmersionSystem.Instance?.PushRadioSitrep(team == 0
                ? "В воздухе союзный Ми-24П (поддержка 30мм)!"
                : "ВНИМАНИЕ: в небе вражеский Ми-24П! Используйте ПЗРК [Alt+J]!");
            return true;
        }

        private GameObject AddPart(Transform parent, Mesh mesh, Material mat, Vector3 localPos, Vector3 scale)
        {
            var go = new GameObject("Part");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        private void DeployFlareSalvo(GunshipInstance g)
        {
            if (g == null || g.Root == null || g.FlaresRemaining <= 0) return;
            EnsureAssets();
            int count = Mathf.Min(3, g.FlaresRemaining);
            g.FlaresRemaining -= count;
            g.FlareCooldown = 4.5f;

            for (int i = 0; i < count; i++)
            {
                GameObject fg = new GameObject("DW_IRFlare");
                fg.transform.position = g.Root.transform.position - g.Root.transform.forward * 2.5f + Vector3.down * 0.8f;
                fg.transform.localScale = new Vector3(0.45f, 0.45f, 0.45f);
                fg.AddComponent<MeshFilter>().sharedMesh = meshSphere;
                fg.AddComponent<MeshRenderer>().sharedMaterial = matFlare;
                Light fl = fg.AddComponent<Light>();
                fl.type = LightType.Point;
                fl.range = 16f;
                fl.intensity = 3.2f;
                fl.color = new Color(1.0f, 0.78f, 0.30f);

                Vector3 side = g.Root.transform.right * ((i - 1) * 7.5f);
                flares.Add(new FlareInstance
                {
                    Go = fg,
                    Vel = side + Vector3.down * 6.5f - g.Root.transform.forward * 4f,
                    ExpireAt = Time.time + 3.6f
                });
            }
            CombatImmersionSystem.Instance?.PushRadioSitrep("Ми-24П отстрелил тепловые ловушки (ЛТЦ)!");
        }

        private void LaunchManpadsMissile(GunshipInstance target)
        {
            if (target == null || target.Root == null || ModCameraUtil.GetActiveCamera() == null) return;
            EnsureAssets();
            if (missiles.Count >= AirSupportModel.MaxMissiles)
            {
                if (missiles[0].Go != null) Destroy(missiles[0].Go);
                missiles.RemoveAt(0);
            }

            Camera cam = ModCameraUtil.GetActiveCamera();
            GameObject mg = new GameObject("DW_IglaMissile");
            Vector3 startPos = cam.transform.position + cam.transform.forward * 1.6f;
            mg.transform.position = startPos;
            mg.transform.rotation = cam.transform.rotation;
            AddPart(mg.transform, meshCyl, matMissile, Vector3.zero, new Vector3(0.14f, 0.85f, 0.14f)).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            AddPart(mg.transform, meshSphere, matRotor, new Vector3(0f, 0f, 0.86f), new Vector3(0.15f, 0.15f, 0.28f)); // IR seeker nose
            // 4 rear stabilizer fins
            AddPart(mg.transform, meshCube, matRotor, new Vector3(0f, 0f, -0.72f), new Vector3(0.46f, 0.03f, 0.22f));
            AddPart(mg.transform, meshCube, matRotor, new Vector3(0f, 0f, -0.72f), new Vector3(0.03f, 0.46f, 0.22f));
            Light mPlume = mg.AddComponent<Light>();
            mPlume.type = LightType.Point;
            mPlume.color = new Color(1.0f, 0.72f, 0.26f);
            mPlume.range = 8.5f;
            mPlume.intensity = 2.6f;

            missiles.Add(new ManpadsMissile
            {
                Go = mg,
                Pos = startPos,
                Vel = cam.transform.forward * AirSupportModel.ManpadsMissileSpeed,
                Target = target,
                ExpireAt = Time.time + 7.0f
            });

            if (!TestLabConfig.IsHeadless)
            {
                RocketEffects.Instance?.Ignite(startPos, -cam.transform.forward);
                ShotEffects.Instance?.MuzzleDust(startPos, -cam.transform.forward, 0.85f);
            }

            LockState = default;
            CombatImmersionSystem.Instance?.PushRadioSitrep("ПУСК ПЗРК «Игла-С»! Ракета пошла на цель!");

            if (AirSupportModel.ShouldGunshipPopFlares(target.Hp / AirSupportModel.GunshipMaxHp, true, target.FlareCooldown, target.FlaresRemaining))
            {
                DeployFlareSalvo(target);
            }
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            float now = Time.time;

            if (!TestLabConfig.IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing)
            {
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (alt && Input.GetKeyDown(KeyCode.H)) SpawnGunship(0);
                else if (alt && Input.GetKeyDown(KeyCode.J)) ToggleManpads();

                if (ManpadsEquipped)
                {
                    if (Input.GetKeyDown(KeyCode.Escape))
                    {
                        UI.ModUI.ConsumeEscapeThisFrame();
                        ToggleManpads();
                    }
                    else
                    {
                        UpdateManpadsSeeker(dt, now);
                    }
                }
            }

            StepGunships(dt, now);
            StepFlares(dt, now);
            StepMissiles(dt, now);
        }

        private void UpdateManpadsSeeker(float dt, float now)
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;

            GunshipInstance best = null;
            float bestAngle = 14f;
            float bestDist = AirSupportModel.ManpadsMaxRange;

            for (int i = 0; i < gunships.Count; i++)
            {
                GunshipInstance g = gunships[i];
                if (g.Root == null || g.State == GunshipState.Crashing) continue;
                Vector3 toTarget = g.Root.transform.position - cam.transform.position;
                float dist = toTarget.magnitude;
                if (dist > AirSupportModel.ManpadsMaxRange || dist < 8f) continue;
                float ang = Vector3.Angle(cam.transform.forward, toTarget / dist);
                if (ang < bestAngle)
                {
                    bestAngle = ang;
                    bestDist = dist;
                    best = g;
                }
            }

            LockState = AirSupportModel.StepManpadsLock(LockState.LockProgress01, best != null, bestDist, dt);

            if (LockState.LockProgress01 > 0.08f && seekerSource != null && seekerBeepClip != null && now >= nextBeepTime)
            {
                nextBeepTime = now + (LockState.IsLocked ? 0.11f : 0.28f);
                seekerSource.pitch = LockState.IsLocked ? 1.45f : (0.75f + LockState.LockProgress01 * 0.55f);
                seekerSource.PlayOneShot(seekerBeepClip, 0.32f);
            }

            if (LockState.IsLocked && best != null && Input.GetMouseButtonDown(0))
            {
                LaunchManpadsMissile(best);
            }
        }

        private void StepGunships(float dt, float now)
        {
            var brains = CombatBrain.All;
            for (int i = gunships.Count - 1; i >= 0; i--)
            {
                GunshipInstance g = gunships[i];
                if (g.Root == null) { gunships.RemoveAt(i); continue; }

                if (g.MainRotor != null) g.MainRotor.localRotation = Quaternion.Euler(0f, (now * 720f) % 360f, 0f);
                if (g.TailRotor != null) g.TailRotor.localRotation = Quaternion.Euler((now * 1080f) % 360f, 0f, 0f);
                if (g.FlareCooldown > 0f) g.FlareCooldown = Mathf.Max(0f, g.FlareCooldown - dt);

                if (g.State == GunshipState.Crashing)
                {
                    g.CrashTimer += dt;
                    g.CrashVel += Vector3.down * 14f * dt;
                    g.Root.transform.position += g.CrashVel * dt;
                    g.Root.transform.rotation *= Quaternion.Euler(45f * dt, 220f * dt, 30f * dt);
                    if (g.Root.transform.position.y <= 1.2f || g.CrashTimer > 4.5f)
                    {
                        Vector3 crashPos = g.Root.transform.position;
                        Destroy(g.Root);
                        gunships.RemoveAt(i);
                        ReconstructionDemo.Instance?.Detonate(crashPos, null, 11f, 9.5f);
                        CombatImmersionSystem.Instance?.PushRadioSitrep("Ми-24П сбит и рухнул на землю!");
                    }
                    continue;
                }

                g.OrbitAngle += g.AngularSpeed * dt;
                var pose = AirSupportModel.ComputeOrbitPose(
                    g.OrbitCenter.x, g.OrbitCenter.z, g.OrbitAngle,
                    AirSupportModel.GunshipOrbitRadius, AirSupportModel.GunshipOrbitAlt, g.AngularSpeed);
                g.Root.transform.position = new Vector3(pose.X, pose.Y, pose.Z);
                g.Root.transform.rotation = Quaternion.Euler(0f, pose.YawDeg, pose.RollBankDeg);

                // 30mm autocannon fire on ground enemies (respects 3D smoke!)
                if (now >= g.NextFireTime && !PlayerSandboxController.DisableBotAI && !PlayerSandboxController.FreezeAllExceptPlayer)
                {
                    g.NextFireTime = now + 2.4f;
                    Vector3 gunPos = g.Root.transform.position + Vector3.down * 1.2f;
                    for (int b = 0; b < brains.Count; b++)
                    {
                        CombatBrain br = brains[b];
                        if (br == null || !br.Alive || br.Team == g.Team || br.Body == null || br.Body.Body == null || br.Body.Body.Pelvis == null || br.Body.Body.Pelvis.Body == null) continue;
                        Vector3 tp = br.Body.Body.Pelvis.Body.position;
                        if ((gunPos - tp).sqrMagnitude > 95f * 95f) continue;
                        if (SmokeConcealmentSystem.Instance != null && SmokeConcealmentSystem.Instance.IsSightBlockedBySmoke(gunPos, tp, false))
                            continue;

                        float nearestFriendlyDistSq = 999f * 999f;
                        for (int f = 0; f < brains.Count; f++)
                        {
                            CombatBrain fb = brains[f];
                            if (fb == null || !fb.Alive || fb.Team != g.Team || fb.Body == null || fb.Body.Body == null || fb.Body.Body.Pelvis == null || fb.Body.Body.Pelvis.Body == null) continue;
                            float fdSq = (fb.Body.Body.Pelvis.Body.position - tp).sqrMagnitude;
                            if (fdSq < nearestFriendlyDistSq) nearestFriendlyDistSq = fdSq;
                        }
                        float nearestFriendlyDist = (nearestFriendlyDistSq >= 0f && nearestFriendlyDistSq < 999f * 999f && !float.IsNaN(nearestFriendlyDistSq) && !float.IsInfinity(nearestFriendlyDistSq))
                            ? Mathf.Sqrt(nearestFriendlyDistSq)
                            : 999f;
                        if (AirSupportModel.EvaluateCasDangerClose(CasMunitionKind.Autocannon30mm, 4.0f, nearestFriendlyDist).Status == DangerCloseStatus.Abort)
                            continue;

                        ReconstructionDemo.Instance?.Detonate(tp + Vector3.up * 0.3f, null, 3.8f, 3.6f);
                        break;
                    }
                }
            }
        }

        private void StepFlares(float dt, float now)
        {
            for (int i = flares.Count - 1; i >= 0; i--)
            {
                FlareInstance f = flares[i];
                if (f.Go == null || now >= f.ExpireAt)
                {
                    if (f.Go != null) Destroy(f.Go);
                    flares.RemoveAt(i);
                    continue;
                }
                f.Vel += Vector3.down * 4.5f * dt;
                f.Go.transform.position += f.Vel * dt;
                if (!TestLabConfig.IsHeadless && now >= f.NextWispAt && ShotEffects.Instance != null)
                {
                    f.NextWispAt = now + 0.08f;
                    ShotEffects.Instance.Wisp(f.Go.transform.position, 0.92f);
                    ShotEffects.Instance.Flare(f.Go.transform.position, 0.34f);
                }
            }
        }

        private void StepMissiles(float dt, float now)
        {
            for (int i = missiles.Count - 1; i >= 0; i--)
            {
                ManpadsMissile m = missiles[i];
                if (m.Go == null || now >= m.ExpireAt)
                {
                    if (m.Go != null) Destroy(m.Go);
                    missiles.RemoveAt(i);
                    continue;
                }

                if (!m.Decoyed && m.Target != null && m.Target.Root != null && m.Target.State != GunshipState.Crashing)
                {
                    Vector3 toT = m.Target.Root.transform.position - m.Pos;
                    float dist = toT.magnitude;

                    // Count nearby flares for IR decoy test
                    int nearFlares = 0;
                    for (int f = 0; f < flares.Count; f++)
                    {
                        if (flares[f].Go != null && (flares[f].Go.transform.position - m.Target.Root.transform.position).sqrMagnitude < 400f)
                            nearFlares++;
                    }
                    if (nearFlares > 0 && dist < 35f && UnityEngine.Random.value < AirSupportModel.ComputeFlareDecoyChance(nearFlares, dist) * dt * 4f)
                    {
                        m.Decoyed = true;
                        m.Vel = (m.Vel.normalized + UnityEngine.Random.insideUnitSphere * 0.55f).normalized * AirSupportModel.ManpadsMissileSpeed;
                        CombatImmersionSystem.Instance?.PushRadioSitrep("Ракета ПЗРК ушла на тепловые ловушки!");
                    }
                    else
                    {
                        Vector3 desiredDir = toT / Mathf.Max(0.1f, dist);
                        m.Vel = Vector3.Lerp(m.Vel.normalized, desiredDir, Mathf.Clamp01(dt * 8f)).normalized * AirSupportModel.ManpadsMissileSpeed;
                    }

                    if (dist <= 4.8f)
                    {
                        m.Target.Hp -= 420f;
                        if (m.Target.Hp <= 0f)
                        {
                            m.Target.State = GunshipState.Crashing;
                            m.Target.CrashVel = Vector3.down * 4f + m.Target.Root.transform.forward * 8f;
                        }
                        else
                        {
                            CombatImmersionSystem.Instance?.PushRadioSitrep($"Попадание в Ми-24П! Осталось HP: {m.Target.Hp:0}");
                        }
                        ReconstructionDemo.Instance?.Detonate(m.Pos, null, 6f, 5.5f);
                        Destroy(m.Go);
                        missiles.RemoveAt(i);
                        continue;
                    }
                }

                Vector3 prevPos = m.Pos;
                m.Pos += m.Vel * dt;
                if (!TestLabConfig.IsHeadless && RocketEffects.Instance != null)
                {
                    Vector3 mDir = m.Vel.sqrMagnitude > 0.1f ? m.Vel.normalized : Vector3.forward;
                    RocketEffects.Instance.Trail(prevPos, m.Pos, 1, ref m.TrailGap);
                    RocketEffects.Instance.Flame(m.Pos - mDir * 0.45f, -mDir);
                }
                m.Go.transform.position = m.Pos;
                if (m.Vel.sqrMagnitude > 1f) m.Go.transform.rotation = ModCameraUtil.SafeLookRotation(m.Vel);
            }
        }

        private int cachedManpadsPct = -1;
        private string cachedManpadsStatus = string.Empty;

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || !ManpadsEquipped || CombatSandbox.Demo.GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;

            Texture2D p = UI.TacticalTheme.ImGuiPixel;
            float w = Screen.width;
            float h = Screen.height;
            Color c = LockState.IsLocked ? UI.TacticalTheme.AccentNegative : UI.TacticalTheme.AccentPositive;

            GUI.color = c;
            float sz = 44f;
            GUI.DrawTexture(new Rect(w * 0.5f - sz, h * 0.5f - sz, sz * 2f, 2f), p);
            GUI.DrawTexture(new Rect(w * 0.5f - sz, h * 0.5f + sz, sz * 2f, 2f), p);
            GUI.DrawTexture(new Rect(w * 0.5f - sz, h * 0.5f - sz, 2f, sz * 2f), p);
            GUI.DrawTexture(new Rect(w * 0.5f + sz, h * 0.5f - sz, 2f, sz * 2f), p);
            GUI.color = Color.white;

            string status;
            if (LockState.IsLocked)
            {
                status = "ПЗРК ИГЛА-С · ЗАХВАТ ЦЕЛИ (100%) — ЛКМ ПУСК";
            }
            else
            {
                int pct = (int)(LockState.LockProgress01 * 100f);
                if (pct != cachedManpadsPct)
                {
                    cachedManpadsPct = pct;
                    cachedManpadsStatus = $"ПЗРК ИГЛА-С · Поиск ИК-цели... {pct}% ([Alt+J] убрать)";
                }
                status = cachedManpadsStatus;
            }
            UI.TacticalTheme.DrawHudChip(new Rect(w * 0.5f - 230f, h * 0.5f + sz + 12f, 460f, 26f), status, c, c, TextAnchor.MiddleCenter, 12);
        }
    }
}
