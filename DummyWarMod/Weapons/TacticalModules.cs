using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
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
        private static readonly List<TacticalModules> ActiveFlashlights = new List<TacticalModules>(16);
        private static readonly HashSet<int> ActiveFlashlightOwnerIds = new HashSet<int>();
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
        private bool registeredAsActiveFlashlight;
        private int trackedFlashlightOwnerId;
        private bool lastLaserHit;
        private float nextAiLaserRaycastAt;
        private Vector3 cachedLaserEndPos;
        private float cachedLaserBestDist = 160f;
        private bool cachedLaserHit;
        private GameObject volumeCone;
        private MeshRenderer volumeRenderer;
        private readonly MaterialPropertyBlock volumeProperties = new MaterialPropertyBlock();
        private Color laserBaseColor;
        private float nextVolumeProbeAt;
        private float volumeLength = 12f;

        private const int SolidMask = -5; // Everything except IgnoreRaycast
        private const float AiLaserRaycastIntervalSec = 0.083f; // ~12 Hz cap for non-player AI lasers (Intel UHD safe)

        public static bool HasAnyActiveFlashlight => ActiveFlashlights.Count > 0;
        public static bool IrLasersVisible => irVisOverride;

        /// <summary>
        /// Counts currently active SpotLight flashlights owned by non-player AI soldiers
        /// so squad-arming presets strictly obey the Intel UHD cap (&lt;= 2 active AI lights).
        /// </summary>
        public static int CountActiveAiFlashlights()
        {
            int count = 0;
            for (int i = ActiveFlashlights.Count - 1; i >= 0; i--)
            {
                TacticalModules tm = ActiveFlashlights[i];
                if (tm == null)
                {
                    ActiveFlashlights.RemoveAt(i);
                    continue;
                }
                if (tm.Rifle == null || !tm.Rifle.Held || tm.spotLight == null || !tm.spotLight.enabled) continue;
                CombatBrain b = tm.Rifle.Owner != null ? tm.Rifle.Owner.Brain : null;
                if (b != null && !b.PlayerControlled && b.Alive) count++;
            }
            return count;
        }

        /// <summary>
        /// Zero-GC O(1) query for night/dusk AI vision (CanSee): true if target currently holds a lit tactical flashlight.
        /// </summary>
        public static bool IsFlashlightOn(ArenaTarget target)
        {
            if (target == null || ActiveFlashlightOwnerIds.Count == 0) return false;
            return ActiveFlashlightOwnerIds.Contains(target.GetInstanceID());
        }

        /// <summary>
        /// Zero-GC query for night/dusk AI glare (AimWithError): true if viewerEye looking toward targetPos
        /// is inside an active tactical flashlight cone within maxDist meters.
        /// </summary>
        public static bool IsBlindedByFlashlight(Vector3 viewerEye, Vector3 targetPos, float maxDist = 16f)
        {
            return GetFlashlightBlindFactor(viewerEye, targetPos - viewerEye, maxDist) > 0.05f;
        }

        /// <summary>
        /// Returns smooth [0..1] glare intensity when viewerEye looking along viewerLookDir is blinded by an active flashlight.
        /// </summary>
        public static float GetFlashlightBlindFactor(Vector3 viewerEye, Vector3 viewerLookDir, float maxDist = 16f)
        {
            int count = ActiveFlashlights.Count;
            if (count == 0 || !(maxDist > 0.01f) || float.IsInfinity(maxDist)) return 0f;

            float lookSq = viewerLookDir.sqrMagnitude;
            bool hasLook = lookSq > 1e-6f && !float.IsInfinity(lookSq);
            Vector3 lookNorm = hasLook ? (viewerLookDir / Mathf.Sqrt(lookSq)) : Vector3.zero;
            float maxDistSq = maxDist * maxDist;
            float best = 0f;

            for (int i = count - 1; i >= 0; i--)
            {
                TacticalModules tm = ActiveFlashlights[i];
                if (tm == null)
                {
                    ActiveFlashlights.RemoveAt(i);
                    continue;
                }
                if (tm.Rifle == null || !tm.Rifle.Held || tm.FlashlightOrigin == null || tm.spotLight == null || !tm.spotLight.enabled)
                    continue;

                Vector3 lightPos = tm.FlashlightOrigin.position;
                Vector3 toViewer = viewerEye - lightPos;
                float distSq = toViewer.sqrMagnitude;
                if (distSq < 0.04f || distSq > maxDistSq) continue;

                float dist = Mathf.Sqrt(distSq);
                Vector3 toViewerNorm = toViewer / dist;

                Vector3 beamDir = tm.Rifle.Bore;
                float beamSq = beamDir.sqrMagnitude;
                beamDir = beamSq > 1e-6f ? (beamDir / Mathf.Sqrt(beamSq)) : tm.FlashlightOrigin.forward;

                float halfConeRad = Mathf.Clamp(tm.spotLight.spotAngle * 0.5f, 5f, 70f) * 0.017453292f;
                float cosHalf = Mathf.Cos(halfConeRad);
                float beamDot = Vector3.Dot(beamDir, toViewerNorm);
                if (beamDot < cosHalf) continue;

                if (hasLook)
                {
                    float lookDot = Vector3.Dot(lookNorm, -toViewerNorm);
                    if (lookDot < 0.40f) continue;
                }

                float distFactor = Mathf.Clamp01(1f - dist / maxDist);
                float coneFocus = Mathf.Clamp01((beamDot - cosHalf) / Mathf.Max(0.05f, 1f - cosHalf));
                float powerMult = tm.FlashlightKind == FlashlightType.HighPower_Flood ? 1.22f : 1.0f;
                float glare = Mathf.Clamp01(distFactor * (0.45f + 0.55f * coneFocus) * powerMult);
                if (glare > best) best = glare;
            }
            return best;
        }

        public static void SetIrLasersVisible(bool visible)
        {
            irVisOverride = visible;
            for (int i = AllInstances.Count - 1; i >= 0; i--)
            {
                if (AllInstances[i] == null) { AllInstances.RemoveAt(i); continue; }
                AllInstances[i].UpdateLaserVisibility();
            }
        }

        private void SyncActiveFlashlightRegistry(bool isLit)
        {
            // The registry is how bots notice and get blinded by a lamp: dim red light does neither.
            if (FlashlightKind == FlashlightType.Red_Night) isLit = false;
            if (isLit)
            {
                int ownerId = (Rifle != null && Rifle.Owner != null) ? Rifle.Owner.GetInstanceID() : 0;
                if (registeredAsActiveFlashlight && trackedFlashlightOwnerId == ownerId) return;

                if (!registeredAsActiveFlashlight)
                {
                    ActiveFlashlights.Add(this);
                    registeredAsActiveFlashlight = true;
                }
                if (trackedFlashlightOwnerId != ownerId)
                {
                    RemoveOwnerIdIfUnused(trackedFlashlightOwnerId);
                    trackedFlashlightOwnerId = ownerId;
                    if (ownerId != 0) ActiveFlashlightOwnerIds.Add(ownerId);
                }
            }
            else
            {
                if (!registeredAsActiveFlashlight && trackedFlashlightOwnerId == 0) return;
                if (registeredAsActiveFlashlight)
                {
                    ActiveFlashlights.Remove(this);
                    registeredAsActiveFlashlight = false;
                }
                if (trackedFlashlightOwnerId != 0)
                {
                    int oldId = trackedFlashlightOwnerId;
                    trackedFlashlightOwnerId = 0;
                    RemoveOwnerIdIfUnused(oldId);
                }
            }
        }

        private static void RemoveOwnerIdIfUnused(int ownerId)
        {
            if (ownerId == 0) return;
            for (int i = 0; i < ActiveFlashlights.Count; i++)
            {
                TacticalModules other = ActiveFlashlights[i];
                if (other != null && other.trackedFlashlightOwnerId == ownerId) return;
            }
            ActiveFlashlightOwnerIds.Remove(ownerId);
        }

        private void OnEnable()
        {
            if (!AllInstances.Contains(this)) AllInstances.Add(this);
            bool lightShow = spotLight != null && FlashlightEnabled && Rifle != null && Rifle.Held;
            if (spotLight != null) spotLight.enabled = lightShow;
            SyncActiveFlashlightRegistry(lightShow);
        }

        private void OnDisable()
        {
            AllInstances.Remove(this);
            if (beam != null) beam.enabled = false;
            if (dotObj != null) dotObj.SetActive(false);
            if (spotLight != null) spotLight.enabled = false;
            if (volumeCone != null) volumeCone.SetActive(false);
            SyncActiveFlashlightRegistry(false);
        }

        private void OnDestroy()
        {
            AllInstances.Remove(this);
            SyncActiveFlashlightRegistry(false);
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
            lastLaserHit = false;
            cachedLaserHit = false;
            cachedLaserBestDist = 160f;
            nextAiLaserRaycastAt = 0f;
            if (beam != null) { Destroy(beam.gameObject); beam = null; }
            if (dotObj != null) { Destroy(dotObj); dotObj = null; }
            if (beamMat != null) { Destroy(beamMat); beamMat = null; }
            if (dotMat != null) { Destroy(dotMat); dotMat = null; }
        }

        private void CleanupFlashlight()
        {
            if (volumeCone != null) { Destroy(volumeCone); volumeCone = null; volumeRenderer = null; }
            SyncActiveFlashlightRegistry(false);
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
                case LaserType.Violet_Compact: c = new Color(0.62f, 0.22f, 1f, 0.70f); break;
                case LaserType.Blue_Slim: c = new Color(0.16f, 0.46f, 1f, 0.72f); break;
                case LaserType.Amber_Combo: c = new Color(1f, 0.60f, 0.08f, 0.70f); break;
                default: c = new Color(1f, 0.12f, 0.08f, 0.65f); break;
            }

            if (cachedSpriteShader == null)
            {
                cachedSpriteShader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Standard");
            }
            if (cachedSpriteShader == null) return;

            beamMat = new Material(cachedSpriteShader) { color = c, hideFlags = HideFlags.HideAndDontSave };
            laserBaseColor = c;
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
            Vector3 initPos = LaserEmitter.position;
            beam.SetPosition(0, initPos);
            beam.SetPosition(1, initPos);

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
            if (FlashlightKind == FlashlightType.Long_Throw)
            {
                spotLight.range = 115f;
                spotLight.spotAngle = 17f;
                spotLight.intensity = 5.2f;
                spotLight.color = new Color(0.92f, 0.96f, 1f);
            }
            else if (FlashlightKind == FlashlightType.Red_Night)
            {
                spotLight.range = 26f;
                spotLight.spotAngle = 50f;
                spotLight.intensity = 2.2f;
                spotLight.color = new Color(1f, 0.10f, 0.06f);
            }
            spotLight.shadows = LightShadows.None; // Fast, zero shadow pass spike!
            bool lit = isActiveAndEnabled && FlashlightEnabled && Rifle != null && Rifle.Held;
            spotLight.enabled = lit;
            SyncActiveFlashlightRegistry(lit);
        }

        public void SetLaser(bool on)
        {
            LaserEnabled = on;
            UpdateLaserVisibility();
        }

        public void SetFlashlight(bool on)
        {
            FlashlightEnabled = on;
            bool lit = spotLight != null && isActiveAndEnabled && on && Rifle != null && Rifle.Held;
            if (spotLight != null) spotLight.enabled = lit;
            SyncActiveFlashlightRegistry(lit);
        }

        private bool ShouldUpdateLaserRaycast()
        {
            if (!LaserEnabled || LaserKind == LaserType.None || Rifle == null || !Rifle.Held) return false;
            // While an NVG/Thermal scope is armed, keep raycasting in LateUpdate so beam & dot positions stay fresh
            // for the PiP camera pass, while keeping them hidden from the naked-eye main camera!
            if (LaserKind == LaserType.IR_Tactical && !irVisOverride && !ThermalScopeEffect.IsNightVisionOrThermalActive) return false;
            return true;
        }

        private bool ShouldRenderLaser()
        {
            if (!LaserEnabled || LaserKind == LaserType.None || Rifle == null || !Rifle.Held) return false;
            // IR laser is strictly visible ONLY inside Thermal/NVG PiP rendering (OnPreRender..OnPostRender), NEVER in naked-eye main camera!
            if (LaserKind == LaserType.IR_Tactical && !irVisOverride && !ThermalScopeEffect.IsNvgOrThermalRendering) return false;
            return true;
        }

        private void UpdateLaserVisibility()
        {
            bool show = ShouldRenderLaser();
            if (beam != null) beam.enabled = show;
            if (dotObj != null)
            {
                bool showDot = show && lastLaserHit;
                if (dotObj.activeSelf != showDot) dotObj.SetActive(showDot);
            }
        }

        private void LateUpdate()
        {
            UpdateAtmosphericLight();
            if (Rifle == null)
            {
                SyncActiveFlashlightRegistry(false);
                return;
            }

            if (spotLight != null)
            {
                bool lightShow = FlashlightEnabled && Rifle.Held;
                if (spotLight.enabled != lightShow) spotLight.enabled = lightShow;
                SyncActiveFlashlightRegistry(lightShow);
            }
            else
            {
                SyncActiveFlashlightRegistry(false);
            }

            if (beam == null || LaserEmitter == null) return;

            if (!ShouldUpdateLaserRaycast())
            {
                lastLaserHit = false;
                if (beam.enabled) beam.enabled = false;
                if (dotObj != null && dotObj.activeSelf) dotObj.SetActive(false);
                return;
            }

            Vector3 origin = LaserEmitter.position;
            Vector3 dir = Rifle.Bore;
            float dirSq = dir.sqrMagnitude;
            if (!(dirSq >= 1e-6f) || float.IsInfinity(dirSq)
                || float.IsNaN(origin.x) || float.IsNaN(origin.y) || float.IsNaN(origin.z)
                || float.IsInfinity(origin.x) || float.IsInfinity(origin.y) || float.IsInfinity(origin.z))
                return;
            if (Mathf.Abs(dirSq - 1f) > 1e-3f) dir /= Mathf.Sqrt(dirSq);

            float maxDist = 160f;
            bool isNonPlayerAi = Rifle.Owner != null && Rifle.Owner.Brain != null && !Rifle.Owner.Brain.PlayerControlled;
            bool runRaycast = !isNonPlayerAi || Time.time >= nextAiLaserRaycastAt;

            Vector3 endPos;
            bool hitSomething;
            float best;

            if (runRaycast)
            {
                if (isNonPlayerAi)
                {
                    // Slight per-instance stagger avoids synchronized raycast spikes across a 6-man squad
                    float jitter = ((GetInstanceID() & 7) * 0.004f);
                    nextAiLaserRaycastAt = Time.time + AiLaserRaycastIntervalSec + jitter;
                }

                endPos = origin + dir * maxDist;
                hitSomething = false;
                best = maxDist;

                RagdollBody ownerBody = (Rifle.Owner != null) ? Rifle.Owner.Body : null;
                Transform rifleTf = Rifle.transform;
                int hitCount = Physics.RaycastNonAlloc(origin, dir, rayBuffer, maxDist, SolidMask, QueryTriggerInteraction.Ignore);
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

                cachedLaserEndPos = endPos;
                cachedLaserBestDist = best;
                cachedLaserHit = hitSomething;
            }
            else
            {
                best = cachedLaserBestDist;
                hitSomething = cachedLaserHit;
                endPos = hitSomething ? cachedLaserEndPos : (origin + dir * best);
            }

            lastLaserHit = hitSomething;
            beam.SetPosition(0, origin);
            beam.SetPosition(1, endPos);

            bool showLaser = ShouldRenderLaser();
            if (beam.enabled != showLaser) beam.enabled = showLaser;

            if (dotObj != null)
            {
                if (hitSomething)
                {
                    dotObj.transform.position = endPos;
                    float dotScale = Mathf.Clamp(0.012f + best * 0.0012f, 0.012f, 0.14f);
                    dotObj.transform.localScale = Vector3.one * dotScale;
                }
                bool showDot = showLaser && hitSomething;
                if (dotObj.activeSelf != showDot) dotObj.SetActive(showDot);
            }
        }

        internal void UpdateAtmosphericLight()
        {
            bool enabled = AtmosphericVisualsSystem.Enabled;
            if (Rifle == null || !Rifle.Held) { if (volumeCone != null) volumeCone.SetActive(false); return; }
            AtmosphericVisualSpec spec = AtmosphericVisualsSystem.EvaluateAt(Rifle.transform.position);
            if (beamMat != null)
            {
                Color hdr = new Color(laserBaseColor.r * spec.LaserHdrMultiplier, laserBaseColor.g * spec.LaserHdrMultiplier,
                    laserBaseColor.b * spec.LaserHdrMultiplier, laserBaseColor.a);
                beamMat.color = hdr;
                if (dotMat != null) dotMat.color = new Color(hdr.r, hdr.g, hdr.b, 1f);
            }
            Camera camera = ModCameraUtil.GetActiveCamera();
            bool show = enabled && FlashlightEnabled && spotLight != null && FlashlightOrigin != null && camera != null
                && (camera.transform.position - Rifle.transform.position).sqrMagnitude <= 30f * 30f;
            if (!show) { if (volumeCone != null) volumeCone.SetActive(false); return; }
            var air = AtmosphericVisualsSystem.Instance;
            if (air == null) return;
            air.WarmupAssets();
            if (air.ConeMesh == null || air.ConeMaterial == null) return;
            if (volumeCone == null)
            {
                volumeCone = new GameObject("DW_FlashlightVolume12") { hideFlags = HideFlags.HideAndDontSave };
                volumeCone.transform.SetParent(FlashlightOrigin, false);
                volumeCone.AddComponent<MeshFilter>().sharedMesh = air.ConeMesh;
                volumeRenderer = volumeCone.AddComponent<MeshRenderer>();
                volumeRenderer.sharedMaterial = air.ConeMaterial;
                volumeRenderer.shadowCastingMode = ShadowCastingMode.Off;
                volumeRenderer.receiveShadows = false;
            }
            volumeCone.SetActive(true);
            Vector3 bore = Rifle.Bore;
            if (bore.sqrMagnitude < 0.001f) bore = FlashlightOrigin.forward;
            bore.Normalize();
            if (Time.unscaledTime >= nextVolumeProbeAt)
            {
                nextVolumeProbeAt = Time.unscaledTime + 0.1f;
                volumeLength = Physics.Raycast(FlashlightOrigin.position + bore * 0.15f, bore, out RaycastHit hit,
                    18f, SolidMask, QueryTriggerInteraction.Ignore) ? Mathf.Max(0.2f, hit.distance) : 18f;
            }
            volumeCone.transform.rotation = ModCameraUtil.SafeLookRotation(bore);
            float radius = Mathf.Tan(spotLight.spotAngle * 0.008726646f) * volumeLength;
            volumeCone.transform.localScale = new Vector3(radius, radius, volumeLength);
            Color color = spotLight.color;
            // The open cone skin must not project a bright polygonal disc when viewed along its axis.
            float viewFade = GraphicsVfxModel.EvaluateConeViewFade(Vector3.Dot(camera.transform.forward, bore));
            volumeRenderer.enabled = viewFade > 0.001f;
            float density = spec.ConeDensity * viewFade;
            volumeProperties.SetColor("_TintColor", new Color(color.r, color.g, color.b, density));
            volumeProperties.SetColor("_Color", new Color(color.r * density, color.g * density, color.b * density, density));
            volumeProperties.SetColor("_EmissionColor", new Color(color.r * density, color.g * density, color.b * density, 1f));
            volumeRenderer.SetPropertyBlock(volumeProperties);
        }
    }
}
