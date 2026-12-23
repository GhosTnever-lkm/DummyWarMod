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
    /// Runtime system for Dynamic Fire Patches &amp; Incendiary/Thermite Grenades ([Alt+I] / [O]):
    /// burning ground zones with flickering light, infantry thermal damage, vehicle engine ignition,
    /// and 2.8x faster extinguishing during rain weather.
    /// </summary>
    public sealed class FireSpreadSystem : MonoBehaviour
    {
        public static FireSpreadSystem Instance { get; private set; }

        private sealed class FireZone
        {
            public GameObject Root;
            public Transform FlameVisual;
            public Light FireLight;
            public Vector3 Center;
            public float Radius;
            public float AgeSec;
            public float RemainingSec;
        }

        private readonly List<FireZone> zones = new List<FireZone>(FireSpreadModel.MaxFireZones + 2);
        private float nextDamageTick;

        private Mesh meshSphere;
        private Material matFlame;
        private Material matEmber;

        public int ActiveFireCount => zones.Count;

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
            if (matFlame != null) Destroy(matFlame);
            if (matEmber != null) Destroy(matEmber);
            if (Instance == this) Instance = null;
        }

        public void ClearAll()
        {
            for (int i = 0; i < zones.Count; i++)
            {
                if (zones[i].Root != null) Destroy(zones[i].Root);
            }
            zones.Clear();
        }

        private void EnsureAssets()
        {
            if (meshSphere != null) return;
            GameObject sp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            meshSphere = Instantiate(sp.GetComponent<MeshFilter>().sharedMesh);
            meshSphere.hideFlags = HideFlags.HideAndDontSave;
            Destroy(sp);

            Shader sh = Shader.Find("Standard") ?? Shader.Find("Diffuse");
            if (sh != null)
            {
                matFlame = new Material(sh) { color = new Color(1.0f, 0.44f, 0.08f), hideFlags = HideFlags.HideAndDontSave };
                matFlame.SetFloat("_Metallic", 0f);
                matFlame.SetFloat("_Glossiness", 0.05f);
                matFlame.EnableKeyword("_EMISSION");
                matFlame.SetColor("_EmissionColor", new Color(1.75f, 0.70f, 0.12f));

                matEmber = new Material(sh) { color = new Color(0.92f, 0.18f, 0.04f), hideFlags = HideFlags.HideAndDontSave };
                matEmber.SetFloat("_Metallic", 0f);
                matEmber.SetFloat("_Glossiness", 0.05f);
                matEmber.EnableKeyword("_EMISSION");
                matEmber.SetColor("_EmissionColor", new Color(1.15f, 0.24f, 0.04f));
            }
        }

        public bool ThrowIncendiaryAhead()
        {
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return false;
            Vector3 target = cam.transform.position + cam.transform.forward * 12f;
            if (Physics.Raycast(cam.transform.position, cam.transform.forward, out RaycastHit hit, 28f))
                target = hit.point;
            else if (Physics.Raycast(target + Vector3.up * 6f, Vector3.down, out RaycastHit downHit, 20f))
                target = downHit.point;

            SpawnFireZone(target, FireSpreadModel.DefaultDurationSec, FireSpreadModel.DefaultRadiusMeters);
            CombatImmersionSystem.Instance?.PushRadioSitrep("Зажигательная смесь / термит воспламенился!");
            return true;
        }

        public void SpawnFireZone(Vector3 center, float durationSec = FireSpreadModel.DefaultDurationSec, float radius = FireSpreadModel.DefaultRadiusMeters)
        {
            if (zones.Count >= FireSpreadModel.MaxFireZones)
            {
                if (zones[0].Root != null) Destroy(zones[0].Root);
                zones.RemoveAt(0);
            }

            GameObject root = new GameObject("DW_FireZone");
            root.transform.position = center;
            Transform flameVisual = null;
            Light fireLight = null;

            if (!TestLabConfig.IsHeadless)
            {
                EnsureAssets();
                var core = new GameObject("FlameCore");
                core.transform.SetParent(root.transform, false);
                core.transform.localPosition = new Vector3(0f, 0.35f, 0f);
                core.transform.localScale = new Vector3(radius * 0.9f, 0.75f, radius * 0.9f);
                core.AddComponent<MeshFilter>().sharedMesh = meshSphere;
                MeshRenderer flameMr = core.AddComponent<MeshRenderer>();
                flameMr.sharedMaterial = matFlame;
                flameMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                flameMr.receiveShadows = false;
                flameVisual = core.transform;

                var ember = new GameObject("EmberBase");
                ember.transform.SetParent(root.transform, false);
                ember.transform.localPosition = new Vector3(0f, 0.06f, 0f);
                ember.transform.localScale = new Vector3(radius * 1.35f, 0.12f, radius * 1.35f);
                ember.AddComponent<MeshFilter>().sharedMesh = meshSphere;
                MeshRenderer emberMr = ember.AddComponent<MeshRenderer>();
                emberMr.sharedMaterial = matEmber;
                emberMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                emberMr.receiveShadows = false;

                fireLight = root.AddComponent<Light>();
                fireLight.type = LightType.Point;
                fireLight.range = radius * 3.5f;
                fireLight.intensity = 2.8f;
                fireLight.color = new Color(1.0f, 0.48f, 0.14f);
            }

            zones.Add(new FireZone
            {
                Root = root,
                FlameVisual = flameVisual,
                FireLight = fireLight,
                Center = center,
                Radius = radius,
                AgeSec = 0f,
                RemainingSec = durationSec
            });
        }

        private void Update()
        {
            if (!TestLabConfig.IsHeadless && !GameMenu.Blocking && !UI.ModUI.IsAnyWindowOpen && !SandboxEditor.Typing)
            {
                bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
                if (alt && Input.GetKeyDown(KeyCode.I))
                {
                    ThrowIncendiaryAhead();
                }
            }

            if (zones.Count == 0) return;

            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            bool isRaining = DynamicWeatherAndAcousticsSystem.Instance != null && (int)DynamicWeatherAndAcousticsSystem.Instance.CurrentWeather == 2;
            bool doDamage = Time.time >= nextDamageTick;
            if (doDamage) nextDamageTick = Time.time + 0.35f;

            var brains = CombatBrain.All;

            for (int i = zones.Count - 1; i >= 0; i--)
            {
                FireZone z = zones[i];
                z.AgeSec += dt;
                var step = FireSpreadModel.StepFireZone(z.AgeSec, z.RemainingSec, isRaining, dt);
                z.RemainingSec = step.RemainingSec;

                if (step.Extinguished || z.Root == null)
                {
                    if (z.Root != null) Destroy(z.Root);
                    zones.RemoveAt(i);
                    continue;
                }

                if (z.FlameVisual != null)
                {
                    float flicker = 0.85f + 0.25f * Mathf.Sin(Time.time * 17f + i * 2.1f);
                    z.FlameVisual.localScale = new Vector3(z.Radius * 0.85f * step.Intensity01, 0.75f * step.Intensity01 * flicker, z.Radius * 0.85f * step.Intensity01);
                }
                if (z.FireLight != null)
                {
                    z.FireLight.intensity = 2.8f * step.Intensity01 * (0.88f + 0.20f * Mathf.Sin(Time.time * 23f + i));
                }

                if (doDamage)
                {
                    for (int b = 0; b < brains.Count; b++)
                    {
                        CombatBrain br = brains[b];
                        if (br == null || !br.Alive || br.Body == null || br.Body.Body == null || br.Body.Body.Pelvis == null || br.Body.Body.Pelvis.Body == null) continue;
                        float dist = Vector3.Distance(z.Center, br.Body.Body.Pelvis.Body.position);
                        if (dist < z.Radius)
                        {
                            float dmg = FireSpreadModel.ComputeBurnDamageAtDistance(dist, z.Radius, step.DpsAtCenter, 0.35f);
                            if (dmg > 0f && br.Body.Health > 0f)
                                br.Body.Health = Mathf.Max(0f, br.Body.Health - dmg);
                        }
                    }
                }
            }
        }
    }
}
