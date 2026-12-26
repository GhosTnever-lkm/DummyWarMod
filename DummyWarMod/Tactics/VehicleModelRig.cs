using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// One per vehicle model: switches mesh LODs by on-screen size, spins and springs the wheels cut out
    /// of the hull mesh, and darkens/scorches the paint as the vehicle loses condition. Purely visual:
    /// it never touches physics, damage or AI. Work is time-sliced and allocation-free per frame.
    /// </summary>
    public sealed class VehicleModelRig : MonoBehaviour
    {
        private const float LodInterval = 0.2f;
        private const float DamageInterval = 0.5f;
        private const float RadToDeg = 57.2957795f;
        private const float DegToRad = 0.0174532925f;

        private Vehicle vehicle;
        private TacticalVehicle tacticalVehicle;
        private bool tracked;
        private bool damageLook;
        private int lod0Triangles;
        private float size;

        /// <summary>Visual steering angle (deg) for wheeled TacticalVehicles that do not use WheelColliders.</summary>
        public float VisualSteerDeg;

        private MeshRenderer[] lod0, lod1, lod2, damageRenderers;
        private Material[] baseMaterials;
        private int level;
        private float nextLodCheck;

        private Transform[] wheels;
        private Vector3[] wheelRest;
        private float[] wheelRadius, wheelSpin, wheelOffset;
        private bool[] wheelSprings;
        private int[] wheelCollider;
        private WheelCollider[] colliders;
        private float[] colliderZ, colliderBase, colliderOffset, colliderX, colliderSteer;
        private bool collidersResolved;
        private float frontAxleZ, secondAxleZ;
        private Vector3 lastPos;
        private float lastYaw;

        private int stage;
        private float nextDamageCheck;

        private static readonly Dictionary<Material, Material[]> damagedCopies = new Dictionary<Material, Material[]>();
        private static Texture2D[] sootTextures;

        /// <summary>Adds the rig to a vehicle root after its model was instantiated.</summary>
        public static VehicleModelRig Attach(GameObject root, Transform[] wheels, ExternalVehicleMeshLoader.VehicleModelBundle bundle,
            bool tracked, Vehicle vehicle, bool damageLook, TacticalVehicle tacticalVehicle = null)
        {
            if (root == null) return null;
            if (bundle == null && (wheels == null || wheels.Length == 0)) return null;
            var rig = root.AddComponent<VehicleModelRig>();
            rig.vehicle = vehicle;
            rig.tacticalVehicle = tacticalVehicle;
            rig.tracked = tracked;
            rig.damageLook = damageLook && (vehicle != null || tacticalVehicle != null);
            rig.lod0Triangles = bundle != null ? bundle.Lod0Triangles : 0;
            rig.size = (bundle != null && bundle.Size > 0f) ? bundle.Size : 6f;
            rig.CollectRenderers(root.transform);
            rig.SetupWheels(wheels, bundle);
            rig.lastPos = root.transform.position;
            rig.lastYaw = root.transform.eulerAngles.y;
            // spread periodic checks of many vehicles over different frames
            float phase = (root.GetInstanceID() & 7) * 0.025f;
            rig.nextLodCheck = Time.time + phase;
            rig.nextDamageCheck = Time.time + phase * 2f;
            return rig;
        }

        /// <summary>Procedural-only overload (e.g. Ural ZU-23 without a DWM2 bundle).</summary>
        public static VehicleModelRig AttachProcedural(GameObject root, Transform[] wheels, float wheelRadius,
            bool tracked, TacticalVehicle tacticalVehicle, bool damageLook)
        {
            if (root == null || wheels == null || wheels.Length == 0) return null;
            var rig = root.AddComponent<VehicleModelRig>();
            rig.tacticalVehicle = tacticalVehicle;
            rig.tracked = tracked;
            rig.damageLook = damageLook && tacticalVehicle != null;
            rig.size = 6.6f;
            rig.CollectRenderers(root.transform);
            rig.SetupProceduralWheels(wheels, wheelRadius);
            rig.lastPos = root.transform.position;
            rig.lastYaw = root.transform.eulerAngles.y;
            float phase = (root.GetInstanceID() & 7) * 0.025f;
            rig.nextLodCheck = Time.time + phase;
            rig.nextDamageCheck = Time.time + phase * 2f;
            return rig;
        }

        private void CollectRenderers(Transform root)
        {
            var l0 = new List<MeshRenderer>();
            var l1 = new List<MeshRenderer>();
            var l2 = new List<MeshRenderer>();
            MeshRenderer[] all = root.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                string n = all[i].gameObject.name;
                bool ours = n.StartsWith("HullMesh_", StringComparison.Ordinal) || n.StartsWith("TurretMesh_", StringComparison.Ordinal)
                    || n.StartsWith("GunMesh_", StringComparison.Ordinal) || n.StartsWith("WheelMesh_", StringComparison.Ordinal);
                if (!ours) continue;
                if (n.EndsWith("_LOD1", StringComparison.Ordinal)) l1.Add(all[i]);
                else if (n.EndsWith("_LOD2", StringComparison.Ordinal)) l2.Add(all[i]);
                else l0.Add(all[i]);
            }
            lod0 = l0.ToArray();
            lod1 = l1.ToArray();
            lod2 = l2.ToArray();
            var dmg = new List<MeshRenderer>(l0.Count + l1.Count + l2.Count);
            dmg.AddRange(l0); dmg.AddRange(l1); dmg.AddRange(l2);
            damageRenderers = dmg.ToArray();
            baseMaterials = new Material[damageRenderers.Length];
            for (int i = 0; i < damageRenderers.Length; i++) baseMaterials[i] = damageRenderers[i].sharedMaterial;
            if (lod1.Length == 0 && lod2.Length == 0) level = 0;
        }

        private void SetupWheels(Transform[] w, ExternalVehicleMeshLoader.VehicleModelBundle bundle)
        {
            if (w == null || bundle == null || bundle.Wheels == null || w.Length != bundle.Wheels.Length) return;
            wheels = w;
            int n = w.Length;
            wheelRest = new Vector3[n];
            wheelRadius = new float[n];
            wheelSpin = new float[n];
            wheelOffset = new float[n];
            wheelSprings = new bool[n];
            wheelCollider = new int[n];
            float lowest = float.MaxValue;
            for (int i = 0; i < n; i++) lowest = Mathf.Min(lowest, bundle.Wheels[i].Center.y);
            for (int i = 0; i < n; i++)
            {
                wheelRest[i] = w[i].localPosition;
                wheelRadius[i] = Mathf.Max(0.1f, bundle.Wheels[i].Radius);
                // on tracked hulls only the road wheels ride the ground; idlers and sprockets are fixed to the hull
                wheelSprings[i] = !tracked || bundle.Wheels[i].Center.y < lowest + 0.12f;
                wheelCollider[i] = -1;
            }
            ComputeSteerAxles();
        }

        private void SetupProceduralWheels(Transform[] w, float radius)
        {
            wheels = w;
            int n = w.Length;
            wheelRest = new Vector3[n];
            wheelRadius = new float[n];
            wheelSpin = new float[n];
            wheelOffset = new float[n];
            wheelSprings = new bool[n];
            wheelCollider = new int[n];
            float safeR = Mathf.Max(0.1f, radius);
            for (int i = 0; i < n; i++)
            {
                wheelRest[i] = w[i].localPosition;
                wheelRadius[i] = safeR;
                wheelSprings[i] = false;
                wheelCollider[i] = -1;
            }
            ComputeSteerAxles();
        }

        private void ComputeSteerAxles()
        {
            frontAxleZ = float.MinValue;
            secondAxleZ = float.MinValue;
            if (wheelRest == null || tracked) return;
            for (int i = 0; i < wheelRest.Length; i++)
            {
                float z = wheelRest[i].z;
                if (z > frontAxleZ + 0.25f)
                {
                    secondAxleZ = frontAxleZ;
                    frontAxleZ = z;
                }
                else if (z < frontAxleZ - 0.25f && z > secondAxleZ + 0.25f)
                {
                    secondAxleZ = z;
                }
            }
        }

        // Physics wheels are created after Model(); pair them on first use.
        private void ResolveColliders()
        {
            collidersResolved = true;
            if (wheels == null) return;
            WheelCollider[] found = GetComponentsInChildren<WheelCollider>(true);
            if (found == null || found.Length == 0) return;
            colliders = found;
            colliderZ = new float[found.Length];
            colliderX = new float[found.Length];
            colliderBase = new float[found.Length];
            colliderOffset = new float[found.Length];
            colliderSteer = new float[found.Length];
            for (int c = 0; c < found.Length; c++)
            {
                // WheelCollider.center is stripped in DummyWar; vanilla Vehicle.cs places each collider GO at wheel.At with zero center.
                Vector3 local = transform.InverseTransformPoint(found[c].transform.position);
                colliderZ[c] = local.z;
                colliderX[c] = local.x;
                colliderBase[c] = float.NaN;
                colliderSteer[c] = 0f;
            }
            for (int i = 0; i < wheels.Length; i++)
            {
                float best = float.MaxValue;
                for (int c = 0; c < found.Length; c++)
                {
                    if (Mathf.Sign(colliderX[c]) != Mathf.Sign(wheelRest[i].x)) continue;
                    float d = Mathf.Abs(colliderZ[c] - wheelRest[i].z);
                    if (d < best) { best = d; wheelCollider[i] = c; }
                }
            }
        }

        private void LateUpdate()
        {
            try
            {
                float now = Time.time;
                if (now >= nextLodCheck)
                {
                    nextLodCheck = now + LodInterval;
                    UpdateLod();
                }
                if (damageLook && now >= nextDamageCheck)
                {
                    nextDamageCheck = now + DamageInterval;
                    UpdateDamage();
                }
                UpdateWheels(Time.deltaTime);
            }
            catch (Exception ex)
            {
                ModDiagnostics.LogCaught("VehicleModelRig.LateUpdate", ex);
                enabled = false;
            }
        }

        private void UpdateLod()
        {
            if (lod1.Length == 0 && lod2.Length == 0) return;
            Camera cam = ModCameraUtil.GetActiveCamera();
            int next = 0;
            if (cam != null)
            {
                float dist = Vector3.Distance(cam.transform.position, transform.position);
                next = VehicleRunningGearModel.LodLevel(dist, size, cam.fieldOfView, QualitySettings.lodBias, lod0Triangles, level);
            }
            if (next == level) return;
            level = next;
            SetEnabled(lod0, level == 0);
            SetEnabled(lod1, level == 1);
            SetEnabled(lod2, level == 2);
        }

        private static void SetEnabled(MeshRenderer[] list, bool on)
        {
            for (int i = 0; i < list.Length; i++) if (list[i] != null) list[i].enabled = on;
        }

        private void UpdateWheels(float dt)
        {
            if (wheels == null || dt <= 0f) return;
            Vector3 pos = transform.position;
            float yaw = transform.eulerAngles.y;
            Vector3 moved = pos - lastPos;
            float forward = Vector3.Dot(moved, transform.forward);
            float yawDelta = Mathf.DeltaAngle(lastYaw, yaw) * DegToRad;
            lastPos = pos;
            lastYaw = yaw;
            if (level != 0) return; // wheels are baked into LOD1/LOD2
            if ((vehicle != null && vehicle.Wrecked) || (tacticalVehicle != null && tacticalVehicle.IsDestroyed)) return;
            if (!collidersResolved) ResolveColliders();

            if (colliders != null)
            {
                Quaternion invRootRot = Quaternion.Inverse(transform.rotation);
                for (int c = 0; c < colliders.Length; c++)
                {
                    WheelCollider col = colliders[c];
                    if (col == null) continue;
                    col.GetWorldPose(out Vector3 wp, out Quaternion wq);
                    float y = transform.InverseTransformPoint(wp).y;
                    // WheelCollider.steerAngle getter is stripped; derive steer from the local +X axis (invariant to X rolling spin).
                    if (!tracked)
                    {
                        Vector3 localRight = invRootRot * (wq * Vector3.right);
                        colliderSteer[c] = VehicleRunningGearModel.ExtractSteerDegrees(localRight.x, localRight.z);
                    }
                    // offset from the slowly tracked resting height: shows bumps and body roll, not static sag
                    colliderBase[c] = float.IsNaN(colliderBase[c]) ? y : VehicleRunningGearModel.Smooth(colliderBase[c], y, dt, 1.5f);
                    colliderOffset[c] = Mathf.Clamp(y - colliderBase[c], -col.suspensionDistance, col.suspensionDistance);
                }
            }

            for (int i = 0; i < wheels.Length; i++)
            {
                Transform w = wheels[i];
                if (w == null) continue;
                float distance = forward - yawDelta * wheelRest[i].x; // outer side of a turn rolls further
                float steer = 0f;
                float target = 0f;
                int c = wheelCollider[i];
                if (c >= 0 && colliders[c] != null)
                {
                    WheelCollider col = colliders[c];
                    // linear speed of the physics wheel, re-expressed for the drawn wheel's radius
                    if (col.isGrounded || !tracked) distance = col.rpm * (2f * 3.14159265f * col.radius / 60f) * dt;
                    if (!tracked) steer = colliderSteer[c];
                    if (wheelSprings[i])
                        target = tracked ? SideOffset(wheelRest[i].x, wheelRest[i].z, col.suspensionDistance) : colliderOffset[c];
                }
                else if (!tracked && Mathf.Abs(VisualSteerDeg) > 0.05f && wheelRest[i].z > 0.20f)
                {
                    if (Mathf.Abs(wheelRest[i].z - frontAxleZ) <= 0.30f) steer = VisualSteerDeg;
                    else if (secondAxleZ > 0.20f && Mathf.Abs(wheelRest[i].z - secondAxleZ) <= 0.30f) steer = VisualSteerDeg * 0.55f;
                }
                wheelSpin[i] = VehicleRunningGearModel.WrapDegrees(wheelSpin[i] + VehicleRunningGearModel.SpinDegrees(distance, wheelRadius[i]));
                wheelOffset[i] = VehicleRunningGearModel.Smooth(wheelOffset[i], target, dt);
                w.localPosition = wheelRest[i] + new Vector3(0f, wheelOffset[i], 0f);
                w.localRotation = steer != 0f ? Quaternion.Euler(0f, steer, 0f) * Quaternion.Euler(wheelSpin[i], 0f, 0f) : Quaternion.Euler(wheelSpin[i], 0f, 0f);
            }
        }

        // Tracked hulls have fewer physics stations than road wheels: interpolate along the side.
        private readonly float[] sideZ = new float[16];
        private readonly float[] sideOff = new float[16];

        private float SideOffset(float x, float z, float travel)
        {
            int n = 0;
            for (int c = 0; c < colliders.Length && n < sideZ.Length; c++)
            {
                if (colliders[c] == null || Mathf.Sign(colliderX[c]) != Mathf.Sign(x)) continue;
                sideZ[n] = colliderZ[c];
                sideOff[n] = colliderOffset[c];
                n++;
            }
            return VehicleRunningGearModel.StationOffset(z, sideZ, sideOff, n, travel);
        }

        private void UpdateDamage()
        {
            if (vehicle != null && vehicle.Wrecked) { damageLook = false; return; } // the game paints wrecks itself
            if (tacticalVehicle != null && tacticalVehicle.IsDestroyed) { damageLook = false; return; }
            float cond = vehicle != null ? vehicle.Condition
                : (tacticalVehicle != null && tacticalVehicle.Spec.MaxHp > 0f ? Mathf.Clamp01(tacticalVehicle.CurrentHp / tacticalVehicle.Spec.MaxHp) : 1f);
            int next = VehicleRunningGearModel.NextDamageStage(stage, cond);
            if (next == stage) return;
            stage = next;
            for (int i = 0; i < damageRenderers.Length; i++)
            {
                MeshRenderer r = damageRenderers[i];
                if (r == null || baseMaterials[i] == null) continue;
                r.sharedMaterial = stage == 0 ? baseMaterials[i] : DamagedCopy(baseMaterials[i], stage);
            }
        }

        /// <summary>Shared darkened + soot-detailed copy of a vehicle material (cached: at most 3 per material).</summary>
        private static Material DamagedCopy(Material src, int stage)
        {
            if (!damagedCopies.TryGetValue(src, out Material[] copies))
            {
                copies = new Material[4];
                damagedCopies[src] = copies;
            }
            if (copies[stage] != null) return copies[stage];
            var m = new Material(src) { name = src.name + " (damage " + stage + ")", enableInstancing = true, hideFlags = HideFlags.HideAndDontSave };
            float tint = VehicleRunningGearModel.DamageTint(stage);
            Color c = src.color;
            m.color = new Color(c.r * tint, c.g * tint, c.b * tint, c.a);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", src.GetFloat("_Glossiness") * VehicleRunningGearModel.DamageGloss(stage));
            Texture2D soot = SootTexture(stage);
            if (soot != null && m.HasProperty("_DetailAlbedoMap"))
            {
                m.SetTexture("_DetailAlbedoMap", soot);
                m.SetTextureScale("_DetailAlbedoMap", new Vector2(3f, 3f));
                m.EnableKeyword("_DETAIL_MULX2");
            }
            copies[stage] = m;
            return m;
        }

        private static Texture2D SootTexture(int stage)
        {
            if (stage < 1 || stage > 3) return null;
            if (sootTextures == null) sootTextures = new Texture2D[4];
            if (sootTextures[stage] != null) return sootTextures[stage];
            const int size = 128;
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    byte v = (byte)Mathf.Clamp(Mathf.RoundToInt(VehicleRunningGearModel.SootValue(stage, x, y, size) * 255f), 0, 255);
                    px[y * size + x] = new Color32(v, v, v, 255);
                }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "DW_VehicleSoot" + stage,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixels32(px);
            tex.Apply(true, true);
            sootTextures[stage] = tex;
            return tex;
        }
    }
}
