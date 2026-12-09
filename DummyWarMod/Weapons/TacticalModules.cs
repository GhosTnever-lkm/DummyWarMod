using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using UnityEngine;
using UnityEngine.Rendering;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Attached to a customized CarriedRifle to drive live functional Laser (LineRenderer + dot)
    /// and Tactical Flashlight (SpotLight), respecting shooter body exclusion and IR visibility.
    /// </summary>
    public sealed class TacticalModules : MonoBehaviour
    {
        private static readonly List<TacticalModules> AllInstances = new List<TacticalModules>();
        private static readonly RaycastHit[] rayBuffer = new RaycastHit[24];
        private static Shader cachedSpriteShader;
        private static bool irVisOverride;

        public CarriedRifle Rifle;
        public LaserType LaserKind;
        public FlashlightType FlashlightKind;
        public bool LaserEnabled;
        public bool FlashlightEnabled;

        public Transform LaserEmitter;
        public Transform FlashlightOrigin;

        private LineRenderer beam;
        private GameObject dotObj;
        private Material beamMat;
        private Material dotMat;
        private Light spotLight;

        private const int SolidMask = -5; // Everything except IgnoreRaycast

        public static void SetIrLasersVisible(bool visible)
        {
            irVisOverride = visible;
            for (int i = 0; i < AllInstances.Count; i++)
            {
                if (AllInstances[i] != null) AllInstances[i].UpdateLaserVisibility();
            }
        }

        private void OnEnable()
        {
            if (!AllInstances.Contains(this)) AllInstances.Add(this);
        }

        private void OnDisable()
        {
            AllInstances.Remove(this);
            if (beam != null) beam.enabled = false;
            if (dotObj != null) dotObj.SetActive(false);
            if (spotLight != null) spotLight.enabled = false;
        }

        private void OnDestroy()
        {
            AllInstances.Remove(this);
            CleanupLaser();
            CleanupFlashlight();
        }

        public void ClearModules()
        {
            LaserKind = LaserType.None;
            FlashlightKind = FlashlightType.None;
            LaserEnabled = false;
            FlashlightEnabled = false;
            LaserEmitter = null;
            FlashlightOrigin = null;
            CleanupLaser();
            CleanupFlashlight();
        }

        private void CleanupLaser()
        {
            if (beam != null) { Destroy(beam.gameObject); beam = null; }
            if (dotObj != null) { Destroy(dotObj); dotObj = null; }
            if (beamMat != null) { Destroy(beamMat); beamMat = null; }
            if (dotMat != null) { Destroy(dotMat); dotMat = null; }
        }

        private void CleanupFlashlight()
        {
            if (spotLight != null) { Destroy(spotLight.gameObject); spotLight = null; }
        }

        public void Configure(CarriedRifle rifle, LaserType laser, bool laserOn, Transform emitter,
            FlashlightType lightType, bool lightOn, Transform lightOrigin)
        {
            Rifle = rifle;
            LaserKind = laser;
            LaserEnabled = laserOn;
            LaserEmitter = emitter;
            FlashlightKind = lightType;
            FlashlightEnabled = lightOn;
            FlashlightOrigin = lightOrigin;

            if (isActiveAndEnabled && !AllInstances.Contains(this))
                AllInstances.Add(this);

            SetupLaser();
            SetupFlashlight();
        }

        private void SetupLaser()
        {
            CleanupLaser();

            if (LaserKind == LaserType.None || LaserEmitter == null) return;

            Color c;
            switch (LaserKind)
            {
                case LaserType.Green_Perst4: c = new Color(0.12f, 1f, 0.28f, 0.65f); break;
                case LaserType.IR_Tactical: c = new Color(0.92f, 1f, 0.95f, 0.78f); break;
                default: c = new Color(1f, 0.12f, 0.08f, 0.65f); break;
            }

            if (cachedSpriteShader == null)
            {
                cachedSpriteShader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
            }
            if (cachedSpriteShader == null) return;

            beamMat = new Material(cachedSpriteShader) { color = c, hideFlags = HideFlags.HideAndDontSave };
            dotMat = new Material(cachedSpriteShader) { color = new Color(c.r, c.g, c.b, 1f), hideFlags = HideFlags.HideAndDontSave };

            GameObject beamGo = new GameObject("ModLaserBeam");
            beamGo.transform.SetParent(LaserEmitter, false);
            beam = beamGo.AddComponent<LineRenderer>();
            beam.useWorldSpace = true;
            beam.positionCount = 2;
            beam.startWidth = 0.0022f;
            beam.endWidth = 0.0038f;
            beam.sharedMaterial = beamMat;
            beam.shadowCastingMode = ShadowCastingMode.Off;
            beam.receiveShadows = false;
            beam.numCapVertices = 2;

            dotObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dotObj.name = "ModLaserDot";
            Collider dotCol = dotObj.GetComponent<Collider>();
            if (dotCol != null) Destroy(dotCol);
            MeshRenderer mr = dotObj.GetComponent<MeshRenderer>();
            mr.sharedMaterial = dotMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            dotObj.SetActive(false);

            UpdateLaserVisibility();
        }

        private void SetupFlashlight()
        {
            CleanupFlashlight();
            if (FlashlightKind == FlashlightType.None || FlashlightOrigin == null) return;

            GameObject lightGo = new GameObject("ModFlashlightSpot");
            lightGo.transform.SetParent(FlashlightOrigin, false);
            lightGo.transform.localPosition = Vector3.zero;
            lightGo.transform.localRotation = Quaternion.identity;

            spotLight = lightGo.AddComponent<Light>();
            spotLight.type = LightType.Spot;
            bool flood = FlashlightKind == FlashlightType.HighPower_Flood;
            spotLight.range = flood ? 72f : 48f;
            spotLight.spotAngle = flood ? 54f : 36f;
            spotLight.intensity = flood ? 4.2f : 3.1f;
            spotLight.color = flood ? new Color(1f, 0.98f, 0.93f) : new Color(1f, 0.95f, 0.86f);
            spotLight.shadows = LightShadows.None; // Fast, zero shadow pass spike!
            spotLight.enabled = FlashlightEnabled && Rifle != null && Rifle.Held;
        }

        public void SetLaser(bool on)
        {
            LaserEnabled = on;
            UpdateLaserVisibility();
        }

        public void SetFlashlight(bool on)
        {
            FlashlightEnabled = on;
            if (spotLight != null) spotLight.enabled = on && Rifle != null && Rifle.Held;
        }

        private bool ShouldRenderLaser()
        {
            if (!LaserEnabled || LaserKind == LaserType.None || Rifle == null || !Rifle.Held) return false;
            if (LaserKind == LaserType.IR_Tactical && !irVisOverride) return false;
            return true;
        }

        private void UpdateLaserVisibility()
        {
            bool show = ShouldRenderLaser();
            if (beam != null) beam.enabled = show;
            if (!show && dotObj != null) dotObj.SetActive(false);
        }

        private void LateUpdate()
        {
            if (Rifle == null) return;

            if (spotLight != null)
            {
                bool lightShow = FlashlightEnabled && Rifle.Held;
                if (spotLight.enabled != lightShow) spotLight.enabled = lightShow;
            }

            if (beam == null || LaserEmitter == null) return;

            bool showLaser = ShouldRenderLaser();
            if (beam.enabled != showLaser) beam.enabled = showLaser;
            if (!showLaser)
            {
                if (dotObj != null && dotObj.activeSelf) dotObj.SetActive(false);
                return;
            }

            Vector3 origin = LaserEmitter.position;
            Vector3 dir = Rifle.Bore;
            float dirSq = dir.sqrMagnitude;
            if (dirSq < 1e-6f) return;
            if (Mathf.Abs(dirSq - 1f) > 1e-3f) dir /= Mathf.Sqrt(dirSq);

            float maxDist = 160f;
            Vector3 endPos = origin + dir * maxDist;
            bool hitSomething = false;

            RagdollBody ownerBody = (Rifle.Owner != null) ? Rifle.Owner.Body : null;
            Transform rifleTf = Rifle.transform;
            int hitCount = Physics.RaycastNonAlloc(origin, dir, rayBuffer, maxDist, SolidMask, QueryTriggerInteraction.Ignore);
            float best = maxDist;
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit h = rayBuffer[i];
                if (h.collider == null || h.distance < 0.08f || h.distance >= best) continue;
                Transform ht = h.collider.transform;
                if (ht == rifleTf || ht.IsChildOf(rifleTf)) continue;
                HitZone hz = ShotQuery.ZoneOf(h.collider);
                if (hz != null && ownerBody != null && hz.Owner == ownerBody) continue;
                best = h.distance;
                endPos = h.point - dir * 0.008f;
                hitSomething = true;
            }

            beam.SetPosition(0, origin);
            beam.SetPosition(1, endPos);

            if (dotObj != null)
            {
                dotObj.SetActive(hitSomething);
                if (hitSomething)
                {
                    dotObj.transform.position = endPos;
                    float dotScale = Mathf.Clamp(0.012f + best * 0.0012f, 0.012f, 0.14f);
                    dotObj.transform.localScale = Vector3.one * dotScale;
                }
            }
        }
    }
}
