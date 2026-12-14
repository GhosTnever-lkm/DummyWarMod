using System;

namespace DummyWarMod.Simulation
{
    public enum LiveAmmoKind
    {
        FMJ = 0,
        AP = 1,
        HP = 2,
        Subsonic = 3,
        Tracer = 4
    }

    public struct WindState
    {
        public float SpeedMps;
        public float AzimuthDeg;
        public float WindX;
        public float WindZ;
    }

    public struct SuppressorThermalState
    {
        public float Heat01;
        public float NoiseLeakMultiplier;
        public bool GasBlowbackActive;
    }

    public struct AmmoBallisticProfile
    {
        public float VelocityScale;
        public float PenetrationScale;
        public float FleshDamageScale;
        public float NoiseScale;
        public bool IsSupersonicCapable;
        public bool VisibleTracer;
    }

    /// <summary>
    /// Pure-logic model for Pillar B (#11-#20):
    /// Dynamic Wind, Crosswind Drift, Scope Zeroing (100-400m), Barrel Mirage,
    /// Suppressor Overheat/Wear, Bolt Lock on Empty, Live Ammo Switcher, Dry-Fire, DOPE, Tap-Rack-Bang.
    /// </summary>
    public static class AdvancedBallisticsModel
    {
        public static readonly float[] ZeroingPresetsMeters = { 100f, 200f, 300f, 400f };

        public static WindState StepWind(float simTimeSec, int weatherMode, float baseAzimuthDeg = 42f)
        {
            if (float.IsNaN(simTimeSec) || float.IsInfinity(simTimeSec)) simTimeSec = 0f;
            if (float.IsNaN(baseAzimuthDeg) || float.IsInfinity(baseAzimuthDeg)) baseAzimuthDeg = 0f;
            simTimeSec = SimMath.Sanitize(simTimeSec); baseAzimuthDeg = SimMath.Sanitize(baseAzimuthDeg);
            // weatherMode: 0=Clear, 1=Overcast, 2=Rain, 3=HeavyFog
            float baseSpeed = weatherMode == 2 ? 9.5f : (weatherMode == 1 ? 5.2f : (weatherMode == 3 ? 2.4f : 3.2f));
            float gust = (float)Math.Sin(simTimeSec * 0.21f) * 1.8f + (float)Math.Sin(simTimeSec * 0.67f) * 0.9f;
            float speed = SimMath.Clamp(baseSpeed + gust, 0.4f, 14.0f);
            float az = (baseAzimuthDeg + (float)Math.Sin(simTimeSec * 0.08f) * 22f + 360f) % 360f;
            double rad = az * (Math.PI / 180.0);

            return new WindState
            {
                SpeedMps = speed,
                AzimuthDeg = az,
                WindX = (float)Math.Sin(rad) * speed,
                WindZ = (float)Math.Cos(rad) * speed
            };
        }

        public static float ComputeCrosswindDriftMeters(
            float distanceMeters, float muzzleVelocityMps, float crosswindMps, float ballisticDragK = 0.00055f)
        {
            distanceMeters = SimMath.Sanitize(distanceMeters); muzzleVelocityMps = SimMath.Sanitize(muzzleVelocityMps); crosswindMps = SimMath.Sanitize(crosswindMps); ballisticDragK = SimMath.Sanitize(ballisticDragK);
            float d = SimMath.Clamp(distanceMeters, 1f, 1500f);
            float v = SimMath.Clamp(muzzleVelocityMps, 120f, 1500f);
            float t = d / v;
            // Lag-time crosswind drift approximation: W * (t_actual - t_vacuum)
            float lag = ballisticDragK * d * t * 0.52f;
            return crosswindMps * lag;
        }

        public static float ComputeZeroElevationDeg(float zeroDistanceMeters, float muzzleVelocityMps)
        {
            zeroDistanceMeters = SimMath.Sanitize(zeroDistanceMeters); muzzleVelocityMps = SimMath.Sanitize(muzzleVelocityMps);
            float z = SimMath.Clamp(zeroDistanceMeters, 25f, 600f);
            float v = SimMath.Clamp(muzzleVelocityMps, 120f, 1500f);
            float t = z / v;
            float drop = 0.5f * 9.81f * t * t;
            return (float)(Math.Atan2(drop, z) * (180.0 / Math.PI));
        }

        public static float CycleZeroingMeters(float currentMeters, int direction)
        {
            if (float.IsNaN(currentMeters) || float.IsInfinity(currentMeters)) currentMeters = 0f;
            currentMeters = SimMath.Sanitize(currentMeters);
            int idx = 0;
            float bestDiff = float.MaxValue;
            for (int i = 0; i < ZeroingPresetsMeters.Length; i++)
            {
                float diff = Math.Abs(ZeroingPresetsMeters[i] - currentMeters);
                if (diff < bestDiff) { bestDiff = diff; idx = i; }
            }
            int next = SimMath.Clamp(idx + (direction >= 0 ? 1 : -1), 0, ZeroingPresetsMeters.Length - 1);
            return ZeroingPresetsMeters[next];
        }

        public static float ComputeBarrelMirageIntensity(float barrelHeat01)
        {
            barrelHeat01 = SimMath.Sanitize(barrelHeat01);
            if (barrelHeat01 <= 0.55f) return 0f;
            return SimMath.Clamp((barrelHeat01 - 0.55f) / 0.45f, 0f, 1f);
        }

        public static SuppressorThermalState StepSuppressorHeat(float currentHeat01, bool firedShot, float dt)
        {
            currentHeat01 = SimMath.Sanitize(currentHeat01); dt = SimMath.SafeDt(dt);
            float h = currentHeat01;
            if (firedShot) h += 0.065f;
            h = SimMath.Clamp(h - 0.032f * SimMath.Clamp(dt, 0f, 1f), 0f, 1f);

            float leak = 1.0f + Math.Max(0f, h - 0.45f) * 0.85f;
            return new SuppressorThermalState
            {
                Heat01 = h,
                NoiseLeakMultiplier = leak,
                GasBlowbackActive = h > 0.72f
            };
        }

        public static AmmoBallisticProfile GetAmmoProfile(LiveAmmoKind kind)
        {
            switch (kind)
            {
                case LiveAmmoKind.AP:
                    return new AmmoBallisticProfile { VelocityScale = 1.04f, PenetrationScale = 1.42f, FleshDamageScale = 0.88f, NoiseScale = 1.05f, IsSupersonicCapable = true, VisibleTracer = false };
                case LiveAmmoKind.HP:
                    return new AmmoBallisticProfile { VelocityScale = 0.96f, PenetrationScale = 0.62f, FleshDamageScale = 1.32f, NoiseScale = 1.00f, IsSupersonicCapable = true, VisibleTracer = false };
                case LiveAmmoKind.Subsonic:
                    return new AmmoBallisticProfile { VelocityScale = 0.36f, PenetrationScale = 0.68f, FleshDamageScale = 0.84f, NoiseScale = 0.45f, IsSupersonicCapable = false, VisibleTracer = false };
                case LiveAmmoKind.Tracer:
                    return new AmmoBallisticProfile { VelocityScale = 1.00f, PenetrationScale = 0.96f, FleshDamageScale = 1.00f, NoiseScale = 1.02f, IsSupersonicCapable = true, VisibleTracer = true };
                default:
                    return new AmmoBallisticProfile { VelocityScale = 1.00f, PenetrationScale = 1.00f, FleshDamageScale = 1.00f, NoiseScale = 1.00f, IsSupersonicCapable = true, VisibleTracer = false };
            }
        }

        public static string GetAmmoLabel(LiveAmmoKind kind)
        {
            switch (kind)
            {
                case LiveAmmoKind.AP: return "ББ (AP)";
                case LiveAmmoKind.HP: return "Экспанс. (HP)";
                case LiveAmmoKind.Subsonic: return "Дозвук (УС)";
                case LiveAmmoKind.Tracer: return "Трассер";
                default: return "Оболоч. (FMJ)";
            }
        }

        public static bool ShouldBoltLockOpen(int magAmmo) => magAmmo <= 0;

        public static bool TryTapRackBangClear(ref bool isJammed, ref float jamCooldownSec)
        {
            if (!isJammed) return false;
            isJammed = false;
            jamCooldownSec = 0.55f;
            return true;
        }
    }
}
