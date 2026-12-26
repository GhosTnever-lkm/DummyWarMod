using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    public enum DragCurve { G1 = 0, G7 = 1, Sphere = 2 }

    public enum BulletCore
    {
        Lead = 0,        // jacketed lead (M80, M193, pistol ball)
        MildSteel = 1,   // LPS, PS, 7N6, SS109
        HardSteel = 2,   // 7N10/7N13/7N22, SP-6, M855A1, SS190
        Carbide = 3
    }

    /// <summary>
    /// One loading of one cartridge. Mass, calibre and ballistic coefficient are published figures; the mild-steel
    /// depth is back-calculated from published "N mm at N m" figures where they exist and estimated otherwise.
    /// </summary>
    public sealed class BulletSpec
    {
        public string Key;
        public string Name;
        public float MassKg;
        public float DiameterM;
        public float Bc;                 // lb/in^2 against Curve
        public DragCurve Curve;
        public BulletCore Core;
        public float RefVelocityMs;      // velocity the two depths below belong to
        public float SteelMm;            // mild steel at RefVelocityMs, square hit
        public float GelCm;              // 10% gelatin at RefVelocityMs
        public float YawFactor;          // presented-area growth once it tumbles in a dense solid
        public float WoundFactor;        // tissue disruption per joule, 1 = plain ball
        public float FragmentSpeedMs;    // above it the bullet breaks up in tissue (0: never)

        public float SectionalKgM2 => MassKg / (0.7853982f * DiameterM * DiameterM);
    }

    /// <summary>
    /// Exterior, barrier and armour ballistics driven by the bullet itself instead of one generic curve.
    /// No UnityEngine dependency.
    /// </summary>
    public static class BulletSpecModel
    {
        public const float AirDensity = 1.225f;
        private const float BcToKgM2 = 703.07f;
        private const float SteelExponent = 1.43f; // de Marre-type thickness/velocity exponent

        // Standard-projectile drag coefficients (Mach, Cd).
        private static readonly float[] G7 =
        {
            0f, .1198f, .60f, .1194f, .70f, .1197f, .80f, .1242f, .85f, .1306f, .90f, .1464f, .95f, .2054f, 1.00f, .3803f,
            1.05f, .4043f, 1.10f, .4014f, 1.20f, .3884f, 1.30f, .3732f, 1.40f, .3580f, 1.50f, .3440f, 1.60f, .3315f,
            1.80f, .3117f, 2.00f, .2980f, 2.20f, .2864f, 2.40f, .2752f, 2.60f, .2643f, 2.80f, .2533f, 3.00f, .2424f,
            3.20f, .2313f, 3.50f, .2154f, 4.00f, .1939f
        };
        private static readonly float[] G1 =
        {
            0f, .2629f, .50f, .2032f, .60f, .2034f, .70f, .2165f, .80f, .2546f, .90f, .3415f, .95f, .4084f, 1.00f, .4805f,
            1.05f, .5427f, 1.10f, .5883f, 1.20f, .6393f, 1.30f, .6589f, 1.40f, .6621f, 1.60f, .6474f, 1.80f, .6210f,
            2.00f, .5934f, 2.20f, .5694f, 2.50f, .5397f, 3.00f, .5133f, 3.50f, .5030f, 4.00f, .5006f
        };
        private static readonly float[] Ball =
        {
            0f, .47f, .50f, .50f, .70f, .54f, .80f, .58f, .90f, .67f, 1.00f, .80f, 1.10f, .88f, 1.20f, .93f,
            1.50f, 1.00f, 2.00f, 1.00f, 3.00f, .95f, 4.00f, .93f
        };

        private static BulletSpec S(string key, string name, float grams, float mm, float bc, DragCurve curve, BulletCore core,
            float refV, float steelMm, float gelCm, float yaw, float wound, float fragV = 0f) => new BulletSpec
            {
                Key = key, Name = name, MassKg = grams * 0.001f, DiameterM = mm * 0.001f, Bc = bc, Curve = curve, Core = core,
                RefVelocityMs = refV, SteelMm = steelMm, GelCm = gelCm, YawFactor = yaw, WoundFactor = wound, FragmentSpeedMs = fragV
            };

        private const DragCurve Rifle = DragCurve.G7, Blunt = DragCurve.G1, Shot = DragCurve.Sphere;

        private static readonly BulletSpec[] specs =
        {
            S("545_7n6", "5.45×39 7Н6", 3.43f, 5.60f, .168f, Rifle, BulletCore.MildSteel, 880f, 10.1f, 50f, 1.45f, 1.08f),
            S("545_7n22", "5.45×39 7Н22", 3.69f, 5.60f, .170f, Rifle, BulletCore.HardSteel, 890f, 20.0f, 54f, 1.25f, 0.98f),
            S("556_m855", "5.56×45 M855", 4.02f, 5.70f, .151f, Rifle, BulletCore.MildSteel, 930f, 12.0f, 37f, 1.45f, 1.05f, 760f),
            S("556_m855a1", "5.56×45 M855A1", 4.02f, 5.70f, .152f, Rifle, BulletCore.HardSteel, 950f, 17.5f, 36f, 1.25f, 1.12f, 700f),
            S("556_mk262", "5.56×45 Mk 262", 4.99f, 5.70f, .190f, Rifle, BulletCore.Lead, 838f, 8.5f, 36f, 1.60f, 1.20f, 640f),
            S("762x39_ps", "7.62×39 ПС", 7.90f, 7.92f, .152f, Rifle, BulletCore.MildSteel, 718f, 10.6f, 74f, 1.30f, 0.92f),
            S("762x39_bp", "7.62×39 БП", 7.90f, 7.92f, .152f, Rifle, BulletCore.HardSteel, 730f, 16.0f, 74f, 1.18f, 0.88f),
            S("762x54_lps", "7.62×54R ЛПС", 9.60f, 7.92f, .187f, Rifle, BulletCore.MildSteel, 828f, 13.5f, 66f, 1.35f, 1.00f),
            S("762x54_7n1", "7.62×54R 7Н1", 9.80f, 7.92f, .206f, Rifle, BulletCore.MildSteel, 823f, 12.5f, 60f, 1.40f, 1.05f),
            S("762x54_7n13", "7.62×54R 7Н13", 9.40f, 7.92f, .187f, Rifle, BulletCore.HardSteel, 828f, 17.0f, 68f, 1.20f, 0.95f),
            S("762x51_m80", "7.62×51 M80", 9.50f, 7.82f, .200f, Rifle, BulletCore.Lead, 847f, 11.5f, 65f, 1.45f, 1.02f),
            S("762x51_m118", "7.62×51 M118LR", 11.34f, 7.82f, .243f, Rifle, BulletCore.Lead, 790f, 11.0f, 58f, 1.55f, 1.12f),
            S("762x51_ap", "7.62×51 M61 AP", 9.80f, 7.82f, .205f, Rifle, BulletCore.HardSteel, 838f, 18.5f, 68f, 1.18f, 0.93f),
            S("9x39_sp5", "9×39 СП-5", 16.8f, 9.25f, .265f, Rifle, BulletCore.MildSteel, 290f, 4.5f, 70f, 1.30f, 1.05f),
            S("9x39_sp6", "9×39 СП-6", 16.0f, 9.25f, .255f, Rifle, BulletCore.HardSteel, 295f, 8.6f, 74f, 1.12f, 0.95f),
            S("9x19_fmj", "9×19 FMJ", 8.00f, 9.01f, .149f, Blunt, BulletCore.Lead, 360f, 2.6f, 66f, 1.10f, 0.92f),
            S("9x19_7n21", "9×19 7Н21", 5.20f, 9.01f, .110f, Blunt, BulletCore.HardSteel, 460f, 6.2f, 58f, 1.05f, 0.88f),
            S("9x18_fmj", "9×18 ПМ", 6.10f, 9.27f, .108f, Blunt, BulletCore.MildSteel, 315f, 1.9f, 52f, 1.10f, 0.90f),
            S("45acp_fmj", ".45 ACP FMJ", 14.9f, 11.48f, .195f, Blunt, BulletCore.Lead, 255f, 1.9f, 64f, 1.08f, 1.00f),
            S("50ae", ".50 AE", 19.4f, 12.70f, .185f, Blunt, BulletCore.Lead, 470f, 4.6f, 60f, 1.10f, 1.12f),
            S("46x30_ap", "4.6×30 AP SX", 2.00f, 4.65f, .070f, Rifle, BulletCore.HardSteel, 735f, 6.6f, 30f, 1.15f, 0.90f),
            S("57x28_ss190", "5.7×28 SS190", 2.02f, 5.70f, .060f, Rifle, BulletCore.HardSteel, 715f, 6.0f, 28f, 1.20f, 0.98f),
            S("338_lapua", ".338 Lapua 250gr", 16.2f, 8.60f, .310f, Rifle, BulletCore.Lead, 905f, 19.0f, 75f, 1.40f, 1.12f),
            S("338_ap", ".338 Lapua AP", 16.1f, 8.60f, .290f, Rifle, BulletCore.Carbide, 905f, 29.0f, 88f, 1.12f, 0.98f),
            S("50bmg_m33", ".50 BMG M33", 42.8f, 12.98f, .340f, Rifle, BulletCore.MildSteel, 887f, 28.0f, 120f, 1.20f, 1.20f),
            S("50bmg_m2ap", ".50 BMG M2 AP", 45.9f, 12.98f, .350f, Rifle, BulletCore.HardSteel, 856f, 36.0f, 130f, 1.10f, 1.10f),
            S("12_00buck", "12/76 картечь 00", 3.50f, 8.40f, .0f, Shot, BulletCore.Lead, 400f, 1.6f, 40f, 1.00f, 1.00f),
            S("23_buck", "23×75 картечь", 7.20f, 10.6f, .0f, Shot, BulletCore.Lead, 385f, 2.2f, 48f, 1.00f, 1.05f)
        };
        private static readonly Dictionary<string, BulletSpec> byKey = Index();

        private static Dictionary<string, BulletSpec> Index()
        {
            var d = new Dictionary<string, BulletSpec>(StringComparer.Ordinal);
            foreach (BulletSpec s in specs) d[s.Key] = s;
            return d;
        }

        public static IReadOnlyList<BulletSpec> All => specs;
        public static BulletSpec Get(string key) => key != null && byKey.TryGetValue(key, out BulletSpec s) ? s : null;

        /// <summary>
        /// Finds the loading a weapon really fires from its calibre text, bullet mass and selected ammunition.
        /// Null for grenades, rockets and unknown calibres (they keep the game's own numbers).
        /// </summary>
        public static BulletSpec Resolve(string caliber, float massKg, AmmoVariantKind variant)
        {
            if (string.IsNullOrEmpty(caliber)) return null;
            massKg = SimMath.Sanitize(massKg);
            string s = caliber.ToLowerInvariant().Replace("×", "x").Replace("х", "x").Replace(" ", "");
            bool ap = variant == AmmoVariantKind.AP || s.EndsWith("ap", StringComparison.Ordinal);

            if (s.Contains("vog") || s.Contains("pg-") || s.Contains("40mm") || s.Contains("85mm")) return null;
            BulletSpec r;
            if (s.Contains("12.7x99") || s.Contains("50bmg")) r = Get(ap ? "50bmg_m2ap" : "50bmg_m33");
            else if (s.Contains("338")) r = Get(ap ? "338_ap" : "338_lapua");
            else if (s.Contains("7.62x54")) r = Get(ap ? "762x54_7n13" : massKg > 0.0097f ? "762x54_7n1" : "762x54_lps");
            else if (s.Contains("7.62x51") || s.Contains(".308")) r = Get(ap ? "762x51_ap" : massKg > 0.0105f ? "762x51_m118" : "762x51_m80");
            else if (s.Contains("7.62x39")) r = Get(ap ? "762x39_bp" : "762x39_ps");
            else if (s.Contains("5.56")) r = Get(ap || s.Contains("a1") ? "556_m855a1" : massKg > 0.0046f ? "556_mk262" : "556_m855");
            else if (s.Contains("5.45")) r = Get(ap || s.Contains("7н22") || s.Contains("7n22") ? "545_7n22" : "545_7n6");
            else if (s.Contains("9x39")) r = Get(ap || s.Contains("сп-6") || s.Contains("sp-6") ? "9x39_sp6" : "9x39_sp5");
            else if (s.Contains("9x19")) r = Get(ap ? "9x19_7n21" : "9x19_fmj");
            else if (s.Contains("9x18")) r = Get("9x18_fmj");
            else if (s.Contains(".45")) r = Get("45acp_fmj");
            else if (s.Contains(".50action") || s.Contains(".50ae")) r = Get("50ae");
            else if (s.Contains("4.6x30")) r = Get("46x30_ap");
            else if (s.Contains("5.7x28")) r = Get("57x28_ss190");
            else if (s.Contains("23x75")) r = Get("23_buck");
            else if (s.StartsWith("12", StringComparison.Ordinal)) r = Get("12_00buck");
            else return null;

            if (variant == AmmoVariantKind.HP && r != null && r.Curve != DragCurve.Sphere) return Expanding(r);
            return r;
        }

        private static readonly Dictionary<string, BulletSpec> hollow = new Dictionary<string, BulletSpec>(StringComparer.Ordinal);

        private static BulletSpec Expanding(BulletSpec b)
        {
            if (hollow.TryGetValue(b.Key, out BulletSpec h)) return h;
            h = S(b.Key + "_hp", b.Name + " HP", b.MassKg * 1000f, b.DiameterM * 1000f, b.Bc * 0.95f, b.Curve, BulletCore.Lead,
                b.RefVelocityMs, b.SteelMm * 0.62f, b.GelCm * 0.52f, b.YawFactor * 1.7f, 1.34f, b.FragmentSpeedMs);
            hollow[b.Key] = h;
            return h;
        }

        public static float DragCoefficient(DragCurve curve, float mach)
        {
            mach = SimMath.Sanitize(mach);
            float[] t = curve == DragCurve.G7 ? G7 : curve == DragCurve.G1 ? G1 : Ball;
            if (mach <= t[0]) return t[1];
            for (int i = 2; i < t.Length; i += 2)
            {
                if (mach > t[i]) continue;
                return SimMath.Lerp(t[i - 1], t[i + 1], (mach - t[i - 2]) / (t[i] - t[i - 2]));
            }
            return t[t.Length - 1];
        }

        /// <summary>Velocity decay per metre (1/m) at this speed; a tumbling bullet pays far more.</summary>
        public static float DragPerMeter(BulletSpec b, float speedMs, bool tumbling)
        {
            speedMs = SimMath.Sanitize(speedMs);
            if (b == null || !(speedMs > 0f)) return 0f;
            float sectional = b.Curve == DragCurve.Sphere ? b.MassKg / (b.DiameterM * b.DiameterM) : b.Bc * BcToKgM2;
            float k = AirDensity * 0.3926991f * DragCoefficient(b.Curve, speedMs / BallisticsModel.SpeedOfSoundMs) / sectional;
            return tumbling && b.Curve != DragCurve.Sphere ? k * 3.6f : k;
        }

        /// <summary>
        /// Drop below the bore line (m) and time of flight (s) every stepM metres, for sights, scopes and AI hold-over.
        /// </summary>
        public static void Tabulate(BulletSpec b, float muzzleMs, float stepM, float[] drops, float[] times)
        {
            const float h = 1f / 240f;
            float x = 0f, y = 0f, vx = SimMath.Clamp(SimMath.Sanitize(muzzleMs), 1f, 2000f), vy = 0f, time = 0f;
            int i = 1;
            for (int n = 0; n < 4000 && i < drops.Length && vx > 30f; n++)
            {
                float speed = SimMath.Sqrt(vx * vx + vy * vy);
                float keep = SimMath.Exp(-DragPerMeter(b, speed, false) * speed * h);
                float nvx = vx * keep, nvy = vy * keep - 9.81f * h;
                float nx = x + (vx + nvx) * 0.5f * h, ny = y + (vy + nvy) * 0.5f * h;
                for (; i < drops.Length && nx >= i * stepM; i++)
                {
                    float f = (i * stepM - x) / Math.Max(1e-4f, nx - x);
                    drops[i] = -(y + (ny - y) * f);
                    if (times != null) times[i] = time + h * f;
                }
                x = nx; y = ny; vx = nvx; vy = nvy; time += h;
            }
            for (; i < drops.Length; i++)
            {
                drops[i] = drops[i - 1] * 1.2f + 5f;
                if (times != null) times[i] = times[i - 1] * 1.12f + 0.1f;
            }
        }

        /// <summary>Mild steel this bullet holes on a square hit at this speed (mm).</summary>
        public static float SteelPenetrationMm(BulletSpec b, float speedMs, bool tumbling)
        {
            speedMs = SimMath.Sanitize(speedMs);
            if (b == null || !(speedMs > 0f)) return 0f;
            return b.SteelMm * SimMath.Pow(speedMs / b.RefVelocityMs, SteelExponent) * (tumbling ? 0.45f : 1f);
        }

        private static void Resistance(ObstacleMaterial m, out float strengthPa, out float inertia, out bool tumbles)
        {
            // Pressure on the nose = strength + inertia * v^2 (Poncelet)
            tumbles = true;
            switch (m)
            {
                case ObstacleMaterial.Glass: strengthPa = 6.0e7f; inertia = 1100f; tumbles = false; break;
                case ObstacleMaterial.PlasterDrywall: strengthPa = 5.0e6f; inertia = 350f; break;
                case ObstacleMaterial.Wood: strengthPa = 2.5e7f; inertia = 220f; break;
                case ObstacleMaterial.EarthSandbag: strengthPa = 3.0e7f; inertia = 960f; break;
                case ObstacleMaterial.Brick: strengthPa = 2.0e8f; inertia = 630f; tumbles = false; break;
                default: strengthPa = 5.0e8f; inertia = 1200f; tumbles = false; break;
            }
        }

        /// <summary>Speed left after thicknessM metres of the material; 0 when it stays inside.</summary>
        public static float SpeedAfterBarrier(BulletSpec b, float speedMs, float thicknessM, ObstacleMaterial material, float incidence, bool tumbling)
        {
            speedMs = SimMath.Sanitize(speedMs); thicknessM = SimMath.Sanitize(thicknessM);
            incidence = SimMath.Clamp(SimMath.Sanitize(incidence), 0.1f, 1f);
            if (b == null || !(speedMs > 0f)) return 0f;
            thicknessM = Math.Max(0.0005f, thicknessM);

            if (material == ObstacleMaterial.SteelArmor || material == ObstacleMaterial.SheetMetal)
            {
                float mm = thicknessM * 1000f;
                // Car bodies, drums and gates are modelled as solid boxes: in reality two thin skins.
                if (material == ObstacleMaterial.SheetMetal) mm = Math.Min(mm, 2.4f / incidence);
                float cap = SteelPenetrationMm(b, speedMs, tumbling);
                if (mm >= cap) return 0f;
                float limit = speedMs * SimMath.Pow(mm / cap, 1f / SteelExponent);
                return SimMath.Sqrt(Math.Max(0f, speedMs * speedMs - limit * limit)) * 0.97f;
            }

            Resistance(material, out float strength, out float inertia, out bool yaws);
            float sectional = b.SectionalKgM2 / (tumbling ? 2.4f : yaws ? b.YawFactor : 1f);
            if (material == ObstacleMaterial.Concrete || material == ObstacleMaterial.Brick)
                sectional *= b.Core == BulletCore.Lead ? 0.82f : b.Core >= BulletCore.HardSteel ? 1.18f : 1f;
            float q = strength / inertia;
            float v2 = (speedMs * speedMs + q) * SimMath.Exp(-2f * inertia * thicknessM / sectional) - q;
            return v2 > 0f ? SimMath.Sqrt(v2) : 0f;
        }

        /// <summary>Flattest-to-steepest angle (degrees from the surface) that still throws the bullet back.</summary>
        public static float CriticalRicochetDeg(BulletSpec b, ObstacleMaterial material, float speedMs)
        {
            float deg;
            switch (material)
            {
                case ObstacleMaterial.SteelArmor: deg = 24f; break;
                case ObstacleMaterial.SheetMetal: deg = 11f; break;
                case ObstacleMaterial.Concrete: deg = 21f; break;
                case ObstacleMaterial.Brick: deg = 16f; break;
                case ObstacleMaterial.EarthSandbag: deg = 12f; break;
                case ObstacleMaterial.Wood: deg = 9f; break;
                case ObstacleMaterial.Glass: deg = 13f; break;
                default: deg = 5f; break;
            }
            if (b != null)
            {
                if (b.Core >= BulletCore.HardSteel) deg *= 1.15f;           // a hard core skips instead of splashing
                else if (b.Core == BulletCore.Lead && speedMs > 600f) deg *= 0.85f; // fast lead breaks up
            }
            return deg * SimMath.Lerp(1.2f, 0.92f, SimMath.Clamp01((SimMath.Sanitize(speedMs) - 250f) / 600f));
        }

        public struct BarrierResult
        {
            public bool Penetrated;
            public bool Ricocheted;
            public float ExitSpeed;
            public SimVec3 ExitDirection;
            public bool Tumbling;
        }

        /// <summary>Ricochet, perforation or stop for one hit on the world.</summary>
        public static BarrierResult EvaluateBarrier(BulletSpec b, SimVec3 direction, SimVec3 normal, float speedMs, float thicknessM,
            ObstacleMaterial material, bool tumbling, float rng01, float rngB01, SimVec3 scatter)
        {
            BarrierResult r = default;
            speedMs = SimMath.Sanitize(speedMs);
            SimVec3 dir = direction.Normalized();
            r.ExitDirection = dir;
            if (b == null || !(speedMs > 60f) || !(dir.SqrMagnitude > 0.5f) || float.IsNaN(dir.SqrMagnitude)) return r;
            SimVec3 n = normal.Normalized();
            if (!(n.SqrMagnitude > 0.5f)) n = -dir;
            if (SimVec3.Dot(dir, n) > 0f) n = -n;
            if (float.IsNaN(scatter.SqrMagnitude) || float.IsInfinity(scatter.SqrMagnitude)) scatter = SimVec3.Zero;
            rng01 = SimMath.Clamp01(SimMath.Sanitize(rng01)); rngB01 = SimMath.Clamp01(SimMath.Sanitize(rngB01));

            float incidence = SimMath.Clamp01(-SimVec3.Dot(dir, n));
            float angle = (float)(Math.Asin(incidence) * 57.29578);
            float critical = CriticalRicochetDeg(b, material, speedMs);
            float x = angle / critical;
            float chance = x >= 1f ? 0f : 0.96f * (1f - x * x * x);
            if (rng01 < chance)
            {
                // Hard faces give a flatter exit than the approach, soft ground throws the bullet up more steeply.
                bool soft = material == ObstacleMaterial.EarthSandbag || material == ObstacleMaterial.Wood;
                float exitDeg = SimMath.Clamp(angle * (soft ? SimMath.Lerp(1.0f, 1.9f, rngB01) : SimMath.Lerp(0.35f, 0.95f, rngB01)), 0.6f, 32f);
                float keep = SimMath.Clamp((soft ? 0.80f : 0.92f) - (soft ? 0.42f : 0.38f) * x, 0.3f, 0.92f);
                SimVec3 along = dir + n * incidence;
                along = along.SqrMagnitude > 1e-8f ? along.Normalized() : SimVec3.Cross(n, SimVec3.Up).Normalized();
                SimVec3 side = SimVec3.Cross(n, along);
                along = (along + side * (scatter.X * 0.12f * (0.4f + x))).Normalized();
                float rad = exitDeg * 0.0174532925f;
                r.ExitDirection = (along * (float)Math.Cos(rad) + n * (float)Math.Sin(rad)).Normalized();
                r.ExitSpeed = speedMs * keep;
                r.Ricocheted = r.ExitSpeed >= 70f;
                r.Tumbling = true;
                return r;
            }

            float left = SpeedAfterBarrier(b, speedMs, thicknessM, material, incidence, tumbling);
            if (left < 70f) return r;
            float lost = 1f - left / speedMs;
            SimVec3 outDir = (dir + scatter * (0.004f + 0.13f * lost * lost * (b.Core >= BulletCore.HardSteel ? 0.6f : 1f))).Normalized();
            if (!(SimVec3.Dot(outDir, n) < 0f)) outDir = dir;
            r.Penetrated = true;
            r.ExitSpeed = left;
            r.ExitDirection = outDir;
            r.Tumbling = tumbling || rngB01 < SimMath.Clamp01((lost - 0.04f) * 2.2f);
            return r;
        }

        /// <summary>
        /// Penetration budget in tissue: half from bone-breaking energy (the existing scale), half from gelatin depth,
        /// so ball 9 mm goes through a chest while a fragmenting 5.56 stays shallower than its energy suggests.
        /// </summary>
        public static float TissuePower(BulletSpec b, float speedMs, bool tumbling, bool isPellet)
        {
            speedMs = SimMath.Sanitize(speedMs);
            if (b == null || !(speedMs > 0f)) return 0f;
            float energyPart = BallisticPenetrationModel.ComputeInitialPenetrationPower(b.MassKg, speedMs, false, isPellet);
            if (isPellet) return energyPart;
            float depth = b.GelCm * SimMath.Pow(SimMath.Clamp(speedMs / b.RefVelocityMs, 0.05f, 1.3f), 0.75f);
            if (tumbling) depth *= 0.55f;
            // Slower than its break-up speed the bullet stays whole and drives deeper.
            if (b.FragmentSpeedMs > 0f && speedMs < b.FragmentSpeedMs) depth *= 1.3f;
            return SimMath.Clamp(0.5f * energyPart + 0.5f * depth * 0.040f, 0.12f, 14f);
        }

        public static float WoundFactor(BulletSpec b, float speedMs, bool tumbling)
        {
            if (b == null) return 1f;
            float f = b.WoundFactor;
            if (b.FragmentSpeedMs > 0f && SimMath.Sanitize(speedMs) >= b.FragmentSpeedMs) f *= 1.24f;
            return SimMath.Clamp(tumbling ? f * 1.12f : f, 0.6f, 1.8f);
        }

        /// <summary>
        /// Push a body really receives: the momentum the bullet lost (N*s), direction change included.
        /// A rifle bullet stopped by a man is worth 3..9 N*s: it moves 80 kg by centimetres per second, never throws him.
        /// </summary>
        public static float DeliveredMomentumNs(float massKg, float speedInMs, SimVec3 dirIn, float speedOutMs, SimVec3 dirOut)
        {
            return DeliveredMomentumVectorNs(massKg, speedInMs, dirIn, speedOutMs, dirOut).Magnitude;
        }

        /// <summary>Conserved vector, not its magnitude along the original flight direction.
        /// Deflection transfers sideways momentum; a central stop adds no invented spin.</summary>
        public static SimVec3 DeliveredMomentumVectorNs(float massKg, float speedInMs, SimVec3 dirIn, float speedOutMs, SimVec3 dirOut)
        {
            float mass = SimMath.Clamp(SimMath.Sanitize(massKg), 0f, 1f);
            float incoming = SimMath.Clamp(SimMath.Sanitize(speedInMs), 0f, 2000f);
            float outgoing = SimMath.Clamp(SimMath.Sanitize(speedOutMs), 0f, incoming);
            return (dirIn.Normalized() * incoming - dirOut.Normalized() * outgoing) * mass;
        }

        public const float PlateSteelMm = 16f;   // hard rifle plate, expressed in the same mild-steel scale
        public const float HelmetSteelMm = 4.3f; // aramid combat helmet

        /// <summary>Hard armour against this very bullet at this very speed. Energy stays on the game's normalized scale.</summary>
        public static ArmorEvalResult EvaluateArmor(BulletSpec b, float speedMs, bool tumbling, bool isPlate, int priorDamage,
            float energy, float incidenceDot, float rng01)
        {
            energy = SimMath.Sanitize(energy);
            if (b == null || energy <= 0f) return new ArmorEvalResult { Outcome = ArmorOutcome.NoArmor, ResidualEnergy = energy };
            float dot = SimMath.Clamp(SimMath.Sanitize(incidenceDot), 0.05f, 1f);
            float u = SimMath.Clamp01(SimMath.Sanitize(rng01));
            int prior = Math.Max(0, priorDamage);
            float wall = isPlate ? Math.Max(4f, PlateSteelMm - 2.2f * prior) : Math.Max(1.4f, HelmetSteelMm - 0.7f * prior);
            wall /= SimMath.Pow(dot, isPlate ? 0.8f : 1.1f);
            float ratio = SteelPenetrationMm(b, speedMs, tumbling) / wall;
            bool through = u < SimMath.Clamp01((ratio - 0.9f) / 0.2f);
            int wear = energy >= 5.2f ? 3 : energy >= 3.1f ? 2 : energy >= 0.8f ? 1 : 0;

            if (through)
            {
                return new ArmorEvalResult
                {
                    Outcome = isPlate ? ArmorOutcome.PenetratedPlate : ArmorOutcome.PenetratedHelmet,
                    ResidualEnergy = energy * SimMath.Clamp(1f - 0.72f / SimMath.Pow(Math.Max(1f, ratio), 1.4f), 0.28f, 0.95f),
                    BackfaceTrauma = isPlate ? SimMath.Clamp(6f + energy * 3f, 6f, 32f) : 6f,
                    KnockdownForce = energy >= 3.1f || !isPlate,
                    PlateDamageAdded = isPlate ? Math.Max(1, wear) : 0,
                    HelmetDamageAdded = isPlate ? 0 : Math.Max(1, wear)
                };
            }
            return new ArmorEvalResult
            {
                Outcome = isPlate ? ArmorOutcome.StoppedByPlate : ArmorOutcome.DeflectedByHelmet,
                BackfaceTrauma = isPlate ? SimMath.Clamp(3f + energy * 10f, 5f, 68f) : SimMath.Clamp(12f + energy * 5f, 12f, 32f),
                KnockdownForce = energy >= 3.1f || (!isPlate && energy > 1f && u < 0.35f),
                HelmetConcussion = !isPlate,
                PlateDamageAdded = isPlate ? wear : 0,
                HelmetDamageAdded = isPlate ? 0 : wear
            };
        }
    }
}
