using System.Collections.Generic;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.CameraFx;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Full CQB point-blank firing fixes:
    /// 1. BattleDirector.Control Postfix: removes 0.5m aimPoint blind spot &amp; 0.71m 3rd-person Drive dead zone,
    ///    and smoothly retracts stock ("compressed ready") when aiming at targets inside barrel length.
    /// 2. CarriedRifle.KeepOutOfWalls Postfix: softens wall barrel pitch-up (60 deg -> 14 deg) when an enemy
    ///    is within 2.0m ahead so doorways/corridors never lock point-blank defense.
    /// 3. CombatBrain.Shoot Prefix: projects aimPoint forward along the real firing line during CQB contact
    ///    so vanilla's angle &gt; 35 deg guard never silently swallows point-blank shots.
    /// 4. Ballistics.Fire Prefix: when the muzzle touches or clips inside an enemy HitZone collider, shifts
    ///    spawn back to the rifle chamber so the first ray step reliably hits the target.
    /// </summary>
    public static class CloseQuartersFirePatches
    {
        private static readonly RaycastHit[] scratchHits = new RaycastHit[16];
        private static readonly List<CombatBrain> scratchEnemies = new List<CombatBrain>(16);
        private static CarriedRifle pendingFpRetractRifle;
        private static float pendingFpRetractMeters;
        private static int pendingFpRetractFrame = -1;

        private static bool HasEnemyInCqbFront(CombatBrain owner, Vector3 origin, Vector3 forward, float maxDist)
        {
            if (owner == null || TacticalCombatManager.Instance == null) return false;
            scratchEnemies.Clear();
            TacticalCombatManager.Instance.SoldierGrid.QueryRadius(origin.x, origin.z, maxDist, scratchEnemies);
            bool found = false;
            for (int i = 0; i < scratchEnemies.Count; i++)
            {
                CombatBrain b = scratchEnemies[i];
                if (b == null || b == owner || !b.Alive || b.Team == owner.Team) continue;
                Vector3 toEnemy = TacticalCombatManager.SafePos(b) - origin;
                toEnemy.y = 0f;
                float sq = toEnemy.sqrMagnitude;
                if (sq > maxDist * maxDist) continue;
                if (sq < 0.35f * 0.35f) { found = true; break; }
                Vector3 fwdFlat = forward;
                fwdFlat.y = 0f;
                if (fwdFlat.sqrMagnitude > 1e-4f && Vector3.Dot(fwdFlat.normalized, toEnemy.normalized) > 0.2f)
                {
                    found = true;
                    break;
                }
            }
            scratchEnemies.Clear();
            return found;
        }

        [HarmonyPatch(typeof(BattleDirector), "Control")]
        private static class Patch_BattleDirector_Control_Cqb
        {
            private static void Postfix(BattleDirector __instance)
            {
                if (__instance == null || __instance.Possessed == null || !__instance.Possessed.Alive) return;
                if (__instance.InPeriscope || __instance.InGunSight) return;
                if (WeaponCameraController.RearViewActive || WeaponCameraController.SideCamActive) return;

                CombatBrain possessed = __instance.Possessed;
                ArenaTarget at = possessed.Body;
                if (at == null || at.Body == null || at.Body.Chest == null || at.Vehicle != null) return;
                Camera cam = __instance.View;
                if (cam == null) return;

                // 1. Short raycast catching targets in vanilla's 0.06..0.50m blind spot!
                Vector3 camPos = cam.transform.position;
                Vector3 camFwd = cam.transform.forward;
                int hitCount = Physics.RaycastNonAlloc(camPos, camFwd, scratchHits, 2.2f, -5, QueryTriggerInteraction.Ignore);
                float bestDist = float.MaxValue;
                Vector3 closeHitPt = Vector3.zero;
                bool hasCloseTarget = false;
                for (int i = 0; i < hitCount; i++)
                {
                    RaycastHit h = scratchHits[i];
                    if (h.collider == null || h.distance < 0.06f || h.distance >= bestDist) continue;
                    HitZone hz = ShotQuery.ZoneOf(h.collider);
                    if (hz != null && hz.Owner == at.Body) continue;
                    bestDist = h.distance;
                    closeHitPt = h.point;
                    hasCloseTarget = true;
                }

                if (hasCloseTarget && bestDist < 1.8f)
                {
                    if (TacticalReflectionCache.DirectorAimPointRef != null)
                        TacticalReflectionCache.DirectorAimPointRef(__instance) = closeHitPt;
                    PlayerInput inp = possessed.Input;
                    inp.AimPoint = closeHitPt;
                    possessed.Input = inp;
                }

                CarriedRifle rifle = at.Rifle;
                if (!at.Armed || rifle == null || rifle.ReloadProgress != 0f) return;

                bool aimingOrFiring = (TacticalReflectionCache.DirectorAimOnRef != null && TacticalReflectionCache.DirectorAimOnRef(__instance))
                    || __instance.TestAim
                    || __instance.TestFire
                    || (Input.GetMouseButton(0) && Cursor.lockState == CursorLockMode.Locked && !CommandWheel.Open);
                if (!aimingOrFiring) return;

                Vector3 shoulderPos = TacticalReflectionCache.DirectorShoulderSetRef != null && TacticalReflectionCache.DirectorShoulderSetRef(__instance)
                    && TacticalReflectionCache.DirectorShoulderRef != null
                    ? TacticalReflectionCache.DirectorShoulderRef(__instance)
                    : at.Body.Chest.transform.position + Vector3.up * 0.25f;

                Vector3 effectiveAim = hasCloseTarget && bestDist < 1.8f
                    ? closeHitPt
                    : (TacticalReflectionCache.DirectorAimPointRef != null ? TacticalReflectionCache.DirectorAimPointRef(__instance) : possessed.Input.AimPoint);
                float targetDistFromShoulder = Vector3.Distance(shoulderPos, effectiveAim);
                float barrelLen = Mathf.Max(0.20f, rifle.MuzzleLocal.z);
                float retract = CloseQuartersFireModel.ComputeRetractMeters(targetDistFromShoulder, barrelLen, rifle.Pistol, rifle.Rocket);
                if (retract <= 0.001f && (!hasCloseTarget || targetDistFromShoulder >= 0.72f)) return;

                // 2. Drive weapon cleanly even inside vanilla's 0.71m 3rd-person dead zone with smooth CQB stock retraction!
                bool isLong = !rifle.Pistol && !rifle.Rocket;
                if (!__instance.FirstPerson)
                {
                    Vector3 aimVec = effectiveAim - (shoulderPos + Vector3.up * (isLong ? (rifle.BoreHeight - 0.02f) : rifle.BoreHeight));
                    Vector3 aimDir = aimVec.sqrMagnitude > 0.04f ? aimVec.normalized : camFwd;
                    if (aimDir.sqrMagnitude < 1e-4f) aimDir = rifle.transform.forward;
                    Quaternion rot = ModCameraUtil.SafeLookRotation(aimDir, Vector3.up);
                    Vector3 grip = isLong ? rifle.GripForButt(shoulderPos, rot) : shoulderPos;
                    rifle.Drive(grip - aimDir * retract, rot);
                }
                else if (hasCloseTarget && retract > 0.01f)
                {
                    float aimBlend = TacticalReflectionCache.DirectorAimBlendRef != null
                        ? Mathf.Clamp01(TacticalReflectionCache.DirectorAimBlendRef(__instance))
                        : 0f;
                    float fpRetract = retract * 0.55f * (1f - aimBlend * 0.70f);
                    if (fpRetract > 0.005f)
                    {
                        pendingFpRetractRifle = rifle;
                        pendingFpRetractMeters = fpRetract;
                        pendingFpRetractFrame = Time.frameCount;
                    }
                }
            }
        }

        [HarmonyPatch(typeof(CarriedRifle), "KeepOutOfWalls")]
        private static class Patch_CarriedRifle_KeepOutOfWalls_Cqb
        {
            private static void Postfix(CarriedRifle __instance, ref Vector3 grip, ref Quaternion rotation)
            {
                if (__instance == null || __instance.Owner == null || __instance.Owner.Brain == null) return;
                if (__instance.Rocket) return;
                if (__instance == pendingFpRetractRifle && Time.frameCount == pendingFpRetractFrame && pendingFpRetractMeters > 0.001f)
                {
                    grip -= (rotation * Vector3.forward) * pendingFpRetractMeters;
                }
                float rawWallPush = TacticalReflectionCache.RifleWallPushRef != null ? TacticalReflectionCache.RifleWallPushRef(__instance) : 0f;
                if (rawWallPush <= 0.05f) return;

                Vector3 fwd = rotation * Vector3.forward;
                if (!HasEnemyInCqbFront(__instance.Owner.Brain, grip, fwd, 2.2f)) return;

                var clamp = CloseQuartersFireModel.EvaluateWallPushClamp(rawWallPush, enemyWithinCqbRange: true, __instance.Pistol);
                float extraBack = Mathf.Clamp(rawWallPush - ( __instance.Pistol ? 0.05f : 0.10f), 0f, Mathf.Max(0f, clamp.MaxBackSlideM - (__instance.Pistol ? 0.05f : 0.10f)));
                if (extraBack > 0.001f) grip -= fwd * extraBack;

                // Undo excessive barrel pitch-up caused by walls/doorframes during close enemy contact
                float rawBack = Mathf.Min(rawWallPush, __instance.Pistol ? 0.05f : 0.10f);
                float vanillaPitch = Mathf.Clamp01((rawWallPush - rawBack) / 0.35f) * 60f;
                if (vanillaPitch > clamp.MaxPitchDeg + 0.5f)
                {
                    float undoPitch = vanillaPitch - clamp.MaxPitchDeg;
                    rotation *= Quaternion.Euler(-undoPitch, 0f, 0f);
                }
            }
        }

        [HarmonyPatch(typeof(CombatBrain), "Shoot", new[] { typeof(Vector3), typeof(float) })]
        private static class Patch_CombatBrain_Shoot_Cqb
        {
            private static void Prefix(CombatBrain __instance, ref Vector3 aimPoint)
            {
                if (__instance == null || TacticalReflectionCache.BrainTargetRef == null) return;
                ArenaTarget target = TacticalReflectionCache.BrainTargetRef(__instance);
                if (target == null || !target.Armed || target.Rifle == null || target.Body == null || target.Body.Chest == null) return;

                CarriedRifle rifle = target.Rifle;
                Vector3 muzzle = rifle.Muzzle;
                bool isFirstAds = __instance.PlayerControlled && __instance.Input.Aim && __instance.Input.FirstPerson;
                Vector3 firingLine = isFirstAds ? rifle.SightLine : rifle.Bore;
                if (firingLine.sqrMagnitude < 1e-4f) return;
                firingLine.Normalize();

                Vector3 toAim = aimPoint - muzzle;
                float toAimMag = toAim.magnitude;
                Vector3 toAimDir = toAimMag > 0.005f ? toAim / toAimMag : -firingLine;
                float angleDeg = Vector3.Angle(firingLine, toAimDir);
                float fwdDot = Vector3.Dot(firingLine, toAimDir);
                float distFromShoulder = Vector3.Distance(target.Body.Chest.transform.position, aimPoint);

                if (CloseQuartersFireModel.ShouldRelaxShootAngle(__instance.PlayerControlled, distFromShoulder, angleDeg, fwdDot))
                {
                    Vector3 safeDir = firingLine;
                    if (__instance.PlayerControlled && BattleDirector.Instance != null && BattleDirector.Instance.View != null)
                    {
                        Vector3 camFwd = BattleDirector.Instance.View.transform.forward;
                        if (camFwd.sqrMagnitude > 1e-4f && Vector3.Angle(firingLine, camFwd) < 40f)
                            safeDir = camFwd.normalized;
                    }
                    aimPoint = muzzle + safeDir * 4.5f;
                }
            }
        }

        [HarmonyPatch(typeof(Ballistics), nameof(Ballistics.Fire))]
        private static class Patch_Ballistics_Fire_ChamberCqb
        {
            private static void Prefix(ArenaTarget shooter, ref Vector3 muzzle, Vector3 direction)
            {
                if (shooter == null || !shooter.Armed || shooter.Rifle == null || shooter.Body == null) return;
                CarriedRifle rifle = shooter.Rifle;
                Vector3 chamberPos = rifle.transform.TransformPoint(new Vector3(0f, rifle.BoreHeight, 0.02f));
                Vector3 seg = muzzle - chamberPos;
                float len = seg.magnitude;
                if (len <= 0.08f || len >= 1.2f) return;
                Vector3 dir = seg / len;

                int hits = Physics.RaycastNonAlloc(chamberPos, dir, scratchHits, len + 0.08f, -5, QueryTriggerInteraction.Ignore);
                float nearestDist = float.MaxValue;
                bool foundEnemyZone = false;
                for (int i = 0; i < hits; i++)
                {
                    RaycastHit h = scratchHits[i];
                    if (h.collider == null || h.distance >= nearestDist) continue;
                    HitZone hz = ShotQuery.ZoneOf(h.collider);
                    if (hz == null || hz.Owner == null || hz.Owner == shooter.Body) continue;
                    if (shooter.Vehicle != null && shooter.Vehicle.Holds(h.collider)) continue;
                    nearestDist = h.distance;
                    foundEnemyZone = true;
                }

                if (foundEnemyZone && CloseQuartersFireModel.ShouldStartBulletAtChamber(nearestDist, len))
                {
                    // Pull projectile spawn back in front of the enemy collider (never behind the rifle chamber!)
                    float pullBack = Mathf.Max(0f, nearestDist - 0.04f);
                    muzzle = chamberPos + dir * pullBack;
                }
            }
        }
    }
}
