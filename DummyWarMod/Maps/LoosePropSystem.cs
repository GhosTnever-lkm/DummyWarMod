using System;
using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace DummyWarMod.Maps
{
    /// <summary>
    /// Loose boxes, canisters and barrels on the procedural arenas. They are ordinary rigidbodies:
    /// soldiers kick them, bullets push and spin them, explosions throw them unless a wall is in the way.
    /// Placed after the NavMesh bake and beside walls, so bot routes stay the same.
    /// </summary>
    public static class LoosePropSystem
    {
        private const int WallMask = 1 << 0;
        private static readonly List<Rigidbody> props = new List<Rigidbody>(24);

        public static int Count => props.Count;

        public static void Scatter(Transform root, Vector3 origin, Vector3 navBounds, float spawnX, int seed,
            Material boxMat, Material canMat, Material barrelMat)
        {
            props.Clear();
            if (root == null || ModConfig.EnableLooseProps == null || !ModConfig.EnableLooseProps.Value) return;

            var rng = new SimRng(seed);
            float hx = Mathf.Max(4f, Mathf.Min(navBounds.x * 0.5f - 7f, spawnX - 3f));
            float hz = Mathf.Max(4f, navBounds.z * 0.5f - 8f);
            for (int attempt = 0; attempt < 110 && props.Count < LoosePropModel.MaxProps; attempt++)
            {
                Vector3 p = origin + new Vector3(rng.Range(-hx, hx), 0.1f, rng.Range(-hz, hz));
                float ang = rng.Range(0f, 6.2831853f);
                if (!NavMesh.SamplePosition(p, out NavMeshHit nav, 1.2f, -1)) continue;

                // Only spots with a wall close by
                Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 eye = nav.position + Vector3.up * 0.45f;
                if (!Physics.Raycast(eye, dir, out RaycastHit wall, 2.6f, WallMask, QueryTriggerInteraction.Ignore)) continue;
                if (Mathf.Abs(wall.normal.y) > 0.2f || wall.rigidbody != null) continue;

                LoosePropSpec spec = LoosePropModel.Pick(rng.NextFloat());
                float reach = Mathf.Max(spec.Width, spec.Depth) * 0.72f;
                Vector3 pos = new Vector3(wall.point.x, nav.position.y, wall.point.z) + wall.normal * (reach + 0.03f);
                pos.y += spec.Height * 0.5f + 0.03f;
                if (Physics.CheckSphere(pos + Vector3.up * 0.06f, Mathf.Min(reach, spec.Height * 0.5f) * 0.9f, WallMask, QueryTriggerInteraction.Ignore)) continue;

                GameObject go = GameObject.CreatePrimitive(spec.Round ? PrimitiveType.Cylinder : PrimitiveType.Cube);
                go.name = "LooseProp_" + spec.Kind;
                go.layer = 0;
                go.transform.SetParent(root, false);
                go.transform.position = pos;
                go.transform.rotation = Quaternion.Euler(0f, rng.Range(0f, 360f), 0f);
                go.transform.localScale = new Vector3(spec.Width, spec.Round ? spec.Height * 0.5f : spec.Height, spec.Depth);
                MeshFilter mf = go.GetComponent<MeshFilter>();
                if (mf != null)
                {
                    if (spec.Kind == LoosePropKind.Box)
                        mf.sharedMesh = DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("LooseCrate", DummyWarMod.Simulation.WorldModelBuilder.LooseCrate);
                    else if (spec.Kind == LoosePropKind.Canister)
                        mf.sharedMesh = DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("LooseCanister", DummyWarMod.Simulation.WorldModelBuilder.LooseCanister);
                    else
                        mf.sharedMesh = DummyWarMod.Tactics.ProceduralMeshCache.GetOrBuild("LooseBarrel", DummyWarMod.Simulation.WorldModelBuilder.LooseBarrel);
                }
                Renderer r = go.GetComponent<Renderer>();
                Material mat = spec.Kind == LoosePropKind.Box ? boxMat : (spec.Kind == LoosePropKind.Canister ? canMat : barrelMat);
                if (r != null && mat != null) r.sharedMaterial = mat;

                Rigidbody rb = go.AddComponent<Rigidbody>();
                rb.mass = spec.MassKg;
                rb.drag = 0.05f;
                rb.angularDrag = 0.35f;
                rb.maxDepenetrationVelocity = 2.0f;
                props.Add(rb);
            }
            Plugin.Log?.LogInfo($"[LooseProps] Placed {props.Count} loose props");
        }

        private static void Push(Rigidbody rb, Vector3 dir, float impulse, Vector3 point)
        {
            Vector3 j = dir * impulse;
            if (float.IsNaN(j.x) || float.IsNaN(j.y) || float.IsNaN(j.z)) return;
            rb.AddForceAtPosition(j, point, ForceMode.Impulse);
        }

        [HarmonyPatch(typeof(ShotEffects), nameof(ShotEffects.Impact))]
        private static class Patch_ShotEffects_Impact_LooseProps
        {
            private static void Postfix(RaycastHit hit, Vector3 direction)
            {
                if (props.Count == 0) return;
                try
                {
                    Rigidbody rb = hit.rigidbody;
                    if (rb == null || !props.Contains(rb)) return;
                    Push(rb, direction.normalized, LoosePropModel.BulletImpulse(rb.mass), hit.point);
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("LooseProps.Impact", ex);
                }
            }
        }

        [HarmonyPatch(typeof(ReconstructionDemo), nameof(ReconstructionDemo.Detonate))]
        private static class Patch_Detonate_LooseProps
        {
            private static void Postfix(Vector3 centre, float power)
            {
                if (props.Count == 0) return;
                try
                {
                    for (int i = 0; i < props.Count; i++)
                    {
                        Rigidbody rb = props[i];
                        if (rb == null) continue;
                        Vector3 to = rb.worldCenterOfMass - centre;
                        float dist = to.magnitude;
                        float dv = LoosePropModel.BlastDeltaV(dist, power);
                        if (dv <= 0f) continue;
                        Vector3 dir = dist > 0.05f ? to / dist : Vector3.up;
                        bool shielded = dist > 0.6f
                            && Physics.Raycast(centre + Vector3.up * 0.25f, dir, out RaycastHit h, dist - 0.3f, WallMask, QueryTriggerInteraction.Ignore)
                            && h.rigidbody == null;
                        if (shielded) dv *= 0.12f;
                        Vector3 lift = (dir + Vector3.up * 0.45f).normalized;
                        Push(rb, lift, dv * rb.mass, rb.worldCenterOfMass + Vector3.up * 0.08f);
                    }
                }
                catch (Exception ex)
                {
                    ModDiagnostics.LogCaught("LooseProps.Detonate", ex);
                }
            }
        }
    }
}
