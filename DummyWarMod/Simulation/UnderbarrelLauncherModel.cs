using System;

namespace DummyWarMod.Simulation
{
    public enum UglAmmoKind
    {
        Vog25Frag = 0,
        Gdm40Smoke = 1,
        Vg40Incendiary = 2
    }

    public struct UglStepResult
    {
        public SimVec3 Position;
        public SimVec3 Velocity;
        public float TraveledMeters;
        public bool IsArmed;
    }

    /// <summary>
    /// Pure simulation model for 40mm Underbarrel Grenade Launcher (GP-25 / M203):
    /// - 76 m/s muzzle velocity, parabolic gravity arc, 12m minimum safety arming distance
    /// - 3 selectable 40mm rounds: VOG-25 HE Frag, GDM-40 Instant Smoke, VG-40 Incendiary
    /// </summary>
    public static class UnderbarrelLauncherModel
    {
        public const float MuzzleVelocityMps = 76f;
        public const float GravityMps2 = 9.81f;
        public const float ArmingDistanceMeters = 12f;
        public const int DefaultAmmoCount = 6;
        public const float ReloadCooldownSec = 1.85f;
        public const float Vog25BlastPower = 5.4f;
        public const float Vog25SplashRadius = 4.6f;

        public static UglAmmoKind CycleAmmo(UglAmmoKind current)
        {
            if (current == UglAmmoKind.Vog25Frag) return UglAmmoKind.Gdm40Smoke;
            if (current == UglAmmoKind.Gdm40Smoke) return UglAmmoKind.Vg40Incendiary;
            return UglAmmoKind.Vog25Frag;
        }

        public static UglStepResult StepProjectile(
            SimVec3 pos,
            SimVec3 vel,
            float traveledMeters,
            float windX,
            float windZ,
            float dt)
        {
            pos = SimMath.SanitizeVec(pos);
            vel = SimMath.SanitizeVec(vel);
            traveledMeters = SimMath.SanitizePositive(traveledMeters);
            windX = SimMath.Sanitize(windX);
            windZ = SimMath.Sanitize(windZ);
            dt = SimMath.SafeDt(dt, 0.1f);

            SimVec3 nextVel = SimMath.SanitizeVec(new SimVec3(
                vel.X + windX * 0.08f * dt,
                vel.Y - GravityMps2 * dt,
                vel.Z + windZ * 0.08f * dt));

            SimVec3 nextPos = SimMath.SanitizeVec(new SimVec3(
                pos.X + nextVel.X * dt,
                pos.Y + nextVel.Y * dt,
                pos.Z + nextVel.Z * dt));

            float dx = nextPos.X - pos.X;
            float dy = nextPos.Y - pos.Y;
            float dz = nextPos.Z - pos.Z;
            float stepDist = SimMath.Sqrt(dx * dx + dy * dy + dz * dz);
            float nextDist = SimMath.SanitizePositive(traveledMeters + stepDist, traveledMeters);

            return new UglStepResult
            {
                Position = nextPos,
                Velocity = nextVel,
                TraveledMeters = nextDist,
                IsArmed = nextDist >= ArmingDistanceMeters
            };
        }

        public static string GetAmmoLabel(UglAmmoKind kind)
        {
            switch (kind)
            {
                case UglAmmoKind.Gdm40Smoke: return "ГДМ-40 (ДЫМ)";
                case UglAmmoKind.Vg40Incendiary: return "ВГ-40 (ЗАЖИГ.)";
                default: return "ВОГ-25 (ОСКОЛ.)";
            }
        }
    }
}
