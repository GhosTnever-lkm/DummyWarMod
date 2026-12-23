using System;

namespace DummyWarMod.Simulation
{
    public enum VehicleFaction : byte
    {
        Neutral = 0,
        Alpha = 1,
        Bravo = 2
    }

    public enum VehicleAiTargetKind : byte
    {
        None = 0,
        Infantry = 1,
        EnemyVehicle = 2
    }

    public struct VehicleAiInput
    {
        public VehicleSpec Spec;
        public float CurrentHp;
        public float HullYawDeg;
        public float TurretLocalYawDeg;
        public float GunPitchDeg;
        public SimVec3 VehiclePos;
        public VehicleAiTargetKind TargetKind;
        public SimVec3 TargetPos;
        public SimVec3 TargetVel;
        public bool HasLineOfSight;
        public float NearestFriendlyToTargetDist;
        public bool ObstacleAhead;
        public bool RearBlocked;
        public float AvoidanceTurn;
        public bool Immobilized;
        public bool FriendlyNearby;
        public float FriendlyAdvance;
        public float RelocationTurn;
        public float DeltaTime;
    }

    public struct VehicleAiOutput
    {
        public float DesiredThrottle;         // -1..1
        public float DesiredSteer;            // -1..1
        public float NewTurretLocalYawDeg;
        public float NewGunPitchDeg;
        public bool ShouldFire;
        public bool IsRetreating;
        public float AimErrorDeg;
    }

    /// <summary>
    /// Pure tactical AI brain for military vehicle crews (Tanks, APCs, IFVs, Armored Cars, Guntrucks).
    /// Handles target lead calculation, optimal engagement range, frontal armor angling,
    /// turret/gun slew limits, friendly-fire safety, and wounded-hull reverse retreat.
    /// </summary>
    public static class VehicleAiModel
    {
        public static float GetOptimalMinRange(VehicleTypeId typeId)
        {
            switch (typeId)
            {
                case VehicleTypeId.Tank_T72B3: return 26f;
                case VehicleTypeId.IFV_BMP2M: return 22f;
                case VehicleTypeId.APC_BTR82A: return 20f;
                case VehicleTypeId.Guntruck_UralZU23: return 48f;
                default: return 16f;
            }
        }

        public static float GetOptimalMaxRange(VehicleTypeId typeId)
        {
            switch (typeId)
            {
                case VehicleTypeId.Tank_T72B3: return 58f;
                case VehicleTypeId.IFV_BMP2M: return 48f;
                case VehicleTypeId.APC_BTR82A: return 44f;
                case VehicleTypeId.Guntruck_UralZU23: return 86f;
                default: return 36f;
            }
        }

        // Lower is better. Score clear candidates before doing a potentially expensive visibility query.
        public static float TargetCost(VehicleTypeId id, VehicleAiTargetKind kind, float distance, bool visible)
        {
            float weight = 1f;
            if (kind == VehicleAiTargetKind.EnemyVehicle)
            {
                switch (id)
                {
                    case VehicleTypeId.Tank_T72B3: weight = 0.44f; break;
                    case VehicleTypeId.IFV_BMP2M: weight = 0.85f; break;
                    case VehicleTypeId.ArmoredCar_TigrM: weight = 1.85f; break;
                    default: weight = 1.25f; break;
                }
            }
            return distance * weight + (visible ? 0f : 120f);
        }

        public static float GetTurretSlewDegPerSec(VehicleTypeId typeId)
        {
            switch (typeId)
            {
                case VehicleTypeId.Tank_T72B3: return 34f;
                case VehicleTypeId.IFV_BMP2M: return 52f;
                case VehicleTypeId.APC_BTR82A: return 56f;
                case VehicleTypeId.Guntruck_UralZU23: return 74f;
                default: return 70f;
            }
        }

        public static SimVec3 ComputeLeadAimPoint(
            SimVec3 shooterPos,
            SimVec3 targetPos,
            SimVec3 targetVel,
            float projectileSpeed)
        {
            projectileSpeed = SimMath.Sanitize(projectileSpeed);
            float dist = SimVec3.Distance(shooterPos, targetPos);
            float speed = Math.Max(30f, projectileSpeed);
            float flightTime = SimMath.Clamp(dist / speed, 0f, 1.8f);
            // Compensate slightly for shell gravity drop (0.5 * g * t^2)
            float dropComp = 0.5f * 9.81f * flightTime * flightTime;
            return new SimVec3(
                targetPos.X + targetVel.X * flightTime,
                targetPos.Y + targetVel.Y * flightTime + dropComp,
                targetPos.Z + targetVel.Z * flightTime);
        }

        public static float NormalizeDeltaAngleDeg(float angle)
        {
            if (float.IsNaN(angle) || float.IsInfinity(angle)) angle = 0f;
            angle = SimMath.Sanitize(angle);
            float a = angle % 360f;
            if (a > 180f) a -= 360f;
            if (a < -180f) a += 360f;
            return a;
        }

        public static float MoveTowardsAngleDeg(float current, float target, float maxDelta)
        {
            if (float.IsNaN(current) || float.IsInfinity(current)) current = 0f;
            if (float.IsNaN(target) || float.IsInfinity(target)) target = 0f;
            if (float.IsNaN(maxDelta) || float.IsInfinity(maxDelta)) maxDelta = 0f;
            current = SimMath.Sanitize(current); target = SimMath.Sanitize(target); maxDelta = SimMath.Sanitize(maxDelta);
            float delta = NormalizeDeltaAngleDeg(target - current);
            if (Math.Abs(delta) <= maxDelta) return target;
            return current + Math.Sign(delta) * maxDelta;
        }

        public static VehicleAiOutput Step(in VehicleAiInput inp)
        {
            var res = new VehicleAiOutput
            {
                NewTurretLocalYawDeg = inp.TurretLocalYawDeg,
                NewGunPitchDeg = inp.GunPitchDeg,
                AimErrorDeg = 180f
            };

            if (inp.CurrentHp <= 0.01f || inp.TargetKind == VehicleAiTargetKind.None)
            {
                // Return turret slowly forward when idle
                float dtIdle = SimMath.Clamp(inp.DeltaTime, 0.001f, 0.2f);
                res.NewTurretLocalYawDeg = MoveTowardsAngleDeg(inp.TurretLocalYawDeg, 0f, 22f * dtIdle);
                res.NewGunPitchDeg = MoveTowardsAngleDeg(inp.GunPitchDeg, 0f, 15f * dtIdle);
                return res;
            }

            float dt = SimMath.Clamp(inp.DeltaTime, 0.001f, 0.2f);
            float hpFrac = inp.Spec.MaxHp > 0f ? inp.CurrentHp / inp.Spec.MaxHp : 0f;

            SimVec3 aimPt = ComputeLeadAimPoint(inp.VehiclePos, inp.TargetPos, inp.TargetVel, inp.Spec.CannonMuzzleSpeed);
            float dx = aimPt.X - inp.VehiclePos.X;
            float dy = aimPt.Y - (inp.VehiclePos.Y + inp.Spec.TurretPivotY);
            float dz = aimPt.Z - inp.VehiclePos.Z;
            float horizDist = (float)Math.Sqrt(dx * dx + dz * dz);

            float desiredWorldYaw = (float)(Math.Atan2(dx, dz) * (180.0 / Math.PI));
            float desiredTurretLocalYaw = NormalizeDeltaAngleDeg(desiredWorldYaw - inp.HullYawDeg);
            float desiredPitch = SimMath.Clamp(-(float)(Math.Atan2(dy, Math.Max(0.5f, horizDist)) * (180.0 / Math.PI)), -20f, 10f);

            float slew = GetTurretSlewDegPerSec(inp.Spec.TypeId) * dt;
            res.NewTurretLocalYawDeg = MoveTowardsAngleDeg(inp.TurretLocalYawDeg, desiredTurretLocalYaw, slew);
            res.NewGunPitchDeg = MoveTowardsAngleDeg(inp.GunPitchDeg, desiredPitch, slew * 0.7f);

            float yawErr = Math.Abs(NormalizeDeltaAngleDeg(desiredTurretLocalYaw - res.NewTurretLocalYawDeg));
            float pitchErr = Math.Abs(desiredPitch - res.NewGunPitchDeg);
            res.AimErrorDeg = (float)Math.Sqrt(yawErr * yawErr + pitchErr * pitchErr);

            // Hull positioning: keep frontal armor angled (~12 deg diamond) toward threat!
            float minRange = GetOptimalMinRange(inp.Spec.TypeId);
            float maxRange = GetOptimalMaxRange(inp.Spec.TypeId);
            float hullDelta = NormalizeDeltaAngleDeg(desiredWorldYaw - inp.HullYawDeg);

            bool criticalDamage = hpFrac <= 0.35f;
            var id = inp.Spec.TypeId;
            bool coveringExit = id == VehicleTypeId.APC_BTR82A && inp.FriendlyNearby;
            bool tooClose = horizDist < minRange * (id == VehicleTypeId.Guntruck_UralZU23 ? 1f : 0.72f);
            res.IsRetreating = !inp.Immobilized && !coveringExit && (criticalDamage || tooClose);

            if (inp.Immobilized || coveringExit)
            {
                // Remain a firing platform; do not reverse over dismounting infantry.
                res.DesiredThrottle = 0f;
            }
            else if (res.IsRetreating)
            {
                // Reverse while keeping thick frontal armor facing enemy!
                res.DesiredThrottle = inp.RearBlocked ? 0f : -0.65f;
                res.DesiredSteer = SimMath.Clamp(hullDelta / 35f, -0.75f, 0.75f);
            }
            else if (inp.ObstacleAhead)
            {
                res.DesiredThrottle = inp.RearBlocked ? 0f : -0.55f;
                res.DesiredSteer = inp.AvoidanceTurn != 0f ? inp.AvoidanceTurn : (hullDelta >= 0f ? 0.9f : -0.9f);
            }
            else if (id == VehicleTypeId.IFV_BMP2M && inp.FriendlyNearby)
            {
                // Follow the screen, but never run ahead of it.
                res.DesiredThrottle = inp.FriendlyAdvance > 5f && horizDist > minRange ? 0.32f : 0f;
                res.DesiredSteer = SimMath.Clamp(hullDelta / 32f, -1f, 1f);
            }
            else if (id == VehicleTypeId.ArmoredCar_TigrM && inp.RelocationTurn != 0f && horizDist <= maxRange)
            {
                res.DesiredThrottle = 0.60f;
                res.DesiredSteer = SimMath.Clamp((hullDelta + 78f * inp.RelocationTurn) / 30f, -1f, 1f);
            }
            else if (horizDist > maxRange || (!inp.HasLineOfSight && id != VehicleTypeId.Tank_T72B3))
            {
                // Advance toward engagement envelope
                res.DesiredThrottle = Math.Abs(hullDelta) > 65f ? 0.25f : 0.85f;
                res.DesiredSteer = SimMath.Clamp(hullDelta / 30f, -1f, 1f);
            }
            else
            {
                // Inside optimal combat envelope: hold steady firing platform and angle front armor
                float angleTarget = hullDelta > 0f ? hullDelta - 12f : hullDelta + 12f;
                res.DesiredThrottle = 0f;
                res.DesiredSteer = Math.Abs(hullDelta) > 22f ? SimMath.Clamp(angleTarget / 35f, -0.6f, 0.6f) : 0f;
            }

            // Friendly fire safety check for explosive splash cannons
            float safeFriendlyRadius = inp.Spec.CannonSplashRadius * 1.45f + 2.5f;
            bool safeFromFriendlies = inp.NearestFriendlyToTargetDist >= safeFriendlyRadius;
            float maxFireErr = SimMath.Clamp(85f / Math.Max(1f, horizDist), 0.8f, 4f);

            res.ShouldFire = inp.HasLineOfSight
                && safeFromFriendlies
                && horizDist <= 115f
                && horizDist >= 5.5f
                && res.AimErrorDeg <= maxFireErr;

            return res;
        }
    }
}
