using System.Runtime.CompilerServices;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// The game replants the feet around the drifting pelvis, so on a slope a standing man creeps downhill.
    /// While he is asked not to move, hold his centre of mass over the spot where he stopped.
    /// </summary>
    [HarmonyPatch(typeof(ArenaTarget), "Balance")]
    internal static class SlopeHoldPatches
    {
        private sealed class Anchor { public bool Set; public Vector3 At; public float Grounded; }

        private static readonly ConditionalWeakTable<ArenaTarget, Anchor> anchors = new ConditionalWeakTable<ArenaTarget, Anchor>();
        private static readonly AccessTools.FieldRef<ArenaTarget, Vector3> requested =
            AccessTools.FieldRefAccess<ArenaTarget, Vector3>("requestedVelocity");
        private static readonly AccessTools.FieldRef<ArenaTarget, Vector3[]> normals =
            AccessTools.FieldRefAccess<ArenaTarget, Vector3[]>("plantedNormal");

        private static void Postfix(ArenaTarget __instance, float authority, bool recovering)
        {
            Anchor a = anchors.GetOrCreateValue(__instance);
            Vector3 want = requested(__instance);
            Vector3[] n = normals(__instance);
            // Contact flickers on a slope: a step without it must not move the anchor.
            if (__instance.IsGrounded) a.Grounded = Time.fixedTime;
            if (recovering || Time.fixedTime - a.Grounded > 0.3f || want.x * want.x + want.z * want.z > 0.01f
                || n == null || !(SlopeHoldModel.IsSlope(n[0].y) || SlopeHoldModel.IsSlope(n[1].y)))
            {
                a.Set = false;
                return;
            }

            Vector3 com = __instance.Body.CenterOfMass;
            Vector3 v = __instance.Body.CenterVelocity();
            if (!a.Set) { a.Set = true; a.At = com; }
            float dx = a.At.x - com.x, dz = a.At.z - com.z;
            if (SlopeHoldModel.MustRelease(dx, dz, v.x, v.z)) { a.Set = false; return; }
            SlopeHoldModel.Accel(dx, dz, v.x, v.z, out float ax, out float az);
            __instance.Body.Pelvis.Body.AddForce(new Vector3(ax, 0f, az) * (__instance.Body.TotalMass * authority), ForceMode.Force);
        }
    }

    /// <summary>
    /// The game probes 3 cm under the middle of the sole's bounds. On a slope those bounds hang below the middle,
    /// so from about 15 degrees a planted foot counts as airborne and the man loses his footing.
    /// </summary>
    [HarmonyPatch(typeof(ArenaTarget), "Supported")]
    internal static class SlopeFootContactPatch
    {
        private static void Postfix(HitZone part, ref Vector3 point, ref bool __result)
        {
            if (__result || !part || part.Region != BodyRegion.Foot || part.Severed || !part.Shape) return;
            Bounds b = part.Shape.bounds;
            float reach = Mathf.Max(b.extents.x, b.extents.z);
            Vector3 from = new Vector3(b.center.x, b.min.y + reach + 0.04f, b.center.z);
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, reach + 0.07f, -261, QueryTriggerInteraction.Ignore)
                || hit.normal.y < 0.5f || !SlopeHoldModel.IsSlope(hit.normal.y)) return;
            // The highest the middle of a sole can hang over a slope it stands on.
            float lift = reach * Mathf.Sqrt(1f - hit.normal.y * hit.normal.y) / hit.normal.y;
            if (hit.point.y - b.min.y > lift + 0.04f) return;
            point = hit.point;
            __result = true;
        }
    }

    /// <summary>The free camera of the scenario editor and of the spectator flies through walls and vehicles.</summary>
    [HarmonyPatch(typeof(BattleDirector), "Fly")]
    internal static class FreeCameraNoclipPatch
    {
        private static bool Prefix(Vector3 from, Vector3 delta, ref Vector3 __result)
        {
            __result = from + delta;
            return false;
        }
    }
}
