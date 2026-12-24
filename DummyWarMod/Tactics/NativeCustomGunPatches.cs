using CombatSandbox.Demo;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Tactics
{
    /// <summary>
    /// The stock mount elevates the gun about the turret ring. Fine for a pintle machine gun, but a tank gun
    /// 1.4 m ahead of the ring climbs out of its mantlet. Our vehicles elevate about the trunnion instead.
    /// </summary>
    internal static class NativeCustomGunPatches
    {
        private static readonly AccessTools.FieldRef<GunMount, Vehicle> vehicleOf =
            AccessTools.FieldRefAccess<GunMount, Vehicle>("vehicle");

        private static bool Ours(GunMount g, out Vehicle v)
        {
            v = vehicleOf(g);
            return v is NativeCustomVehicleBase;
        }

        [HarmonyPatch(typeof(GunMount), "At")]
        private static class Patch_At
        {
            private static bool Prefix(GunMount __instance, Vector3 gunSpace, ref Vector3 __result)
            {
                if (!Ours(__instance, out Vehicle v)) return true;
                __result = v.World(__instance.Pivot + Quaternion.Euler(0f, __instance.Yaw, 0f)
                    * (__instance.GunLocal + Quaternion.Euler(-__instance.Pitch, 0f, 0f) * gunSpace));
                return false;
            }
        }

        [HarmonyPatch(typeof(GunMount), "Bearing")]
        private static class Patch_Bearing
        {
            private static void Postfix(GunMount __instance, Vector3 point, ref float wantPitch)
            {
                if (!Ours(__instance, out Vehicle v)) return;
                Vector3 d = v.Local(point) - __instance.Pivot;
                float flat = Mathf.Max(0.5f, new Vector2(d.x, d.z).magnitude - __instance.GunLocal.z);
                wantPitch = Mathf.Atan2(d.y - __instance.GunLocal.y, flat) * 57.29578f;
            }
        }

        [HarmonyPatch(typeof(GunMount), "Visual")]
        private static class Patch_Visual
        {
            private static void Postfix(GunMount __instance)
            {
                if (!Ours(__instance, out _) || !__instance.Cradle || !__instance.Gun) return;
                __instance.Cradle.localPosition = __instance.GunLocal;
                __instance.Gun.localPosition = Vector3.back * __instance.Kick;
            }
        }

        [HarmonyPatch(typeof(GunMount), "Shoot")]
        private static class Patch_Shoot
        {
            private static void Postfix(GunMount __instance, ArenaTarget gunner)
            {
                if (__instance.Def == null || __instance.Def.Id != NativeT72B3Vehicle.GunId || !Ours(__instance, out Vehicle v)) return;
                Quaternion bore = __instance.BoreRotation;
                var shell = new GameObject("TankShellFuse").AddComponent<TankShellFuse>();
                shell.transform.position = __instance.SightAt + bore * new Vector3(0f, -0.14f, 0.3f);
                shell.Velocity = bore * Vector3.forward * __instance.Def.MuzzleVelocity;
                shell.Gunner = gunner;
                shell.Own = v;
            }
        }

        /// <summary>The game's rounds never burst, so the tank's high-explosive shell carries its own fuse.</summary>
        private sealed class TankShellFuse : MonoBehaviour
        {
            private static readonly RaycastHit[] hits = new RaycastHit[16];
            public Vector3 Velocity;
            public ArenaTarget Gunner;
            public Vehicle Own;
            private float age;

            private void FixedUpdate()
            {
                float dt = Time.fixedDeltaTime;
                Vector3 step = Velocity * dt;
                float length = step.magnitude;
                int count = Physics.RaycastNonAlloc(transform.position, step / length, hits, length, -5, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue;
                Vector3 at = Vector3.zero;
                for (int i = 0; i < count; i++)
                {
                    RaycastHit h = hits[i];
                    if (h.distance >= best || (Own && (Own.Owns(h.collider) || Own.Holds(h.collider)))) continue;
                    best = h.distance;
                    at = h.point + h.normal * 0.12f;
                }
                if (best < float.MaxValue)
                {
                    if (ReconstructionDemo.Instance) ReconstructionDemo.Instance.Detonate(at, Gunner, 2.6f, 1.5f);
                    Destroy(gameObject);
                    return;
                }
                transform.position += step;
                Velocity += Physics.gravity * dt;
                age += dt;
                if (age > 5f) Destroy(gameObject);
            }
        }
    }
}
