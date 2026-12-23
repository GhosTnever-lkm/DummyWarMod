using System;

namespace DummyWarMod.Simulation
{
    public struct PenetrationStepInput
    {
        public float RemainingPower;
        public float IncomingSpeedMps;
        public float IncomingEnergy;
        public SimVec3 Direction;
        public SimVec3 HitNormal;
        public TissueSpec Tissue;
        public float ThicknessScale;   // 1.0 nominal segment chord; >1 oblique deep chord
        public float ArmorCostPenalty; // Extra penetration cost if armor degraded the round
        public float Seed01;           // Deterministic [0..1] for slight bone deflection azimuth jitter
    }

    public struct PenetrationStepResult
    {
        public float EnergyLost;
        public float RemainingPower;
        public float RemainingSpeedMps;
        public float RemainingEnergy;
        public SimVec3 ExitDirection;
        public bool DeflectedByBone;
        public float DeflectionDeg;
        public bool BulletExited;
        public bool BulletStopped;
    }

    public struct WallSplatterSpec
    {
        public bool ShouldCastWall;
        public float MaxRayDistanceM;
        public float FlightDelaySec;
        public float GravityDropM;
        public float BaseSizeM;
        public float TangentStretch;
        public float Intensity01;
        public bool ArterialBrightRed;
        public int DripCount;
        public float DripMaxLengthM;
        public float DripDurationSec;
    }

    public struct BarrierPenetrationResult
    {
        public bool Penetrated;
        public bool Ricocheted;
        public float RicochetProbability01;
        public float EffectiveThicknessM;
        public float ResidualEnergy;
        public float ResidualSpeedMps;
        public float EnergyLost;
        public float ExitDeflectionDeg;
    }

    /// <summary>
    /// Pure ballistic penetration, bone deflection, collateral exit-power budgeting,
    /// analytical backface-free exit-point geometry, and exit wall blood splatter model.
    /// </summary>
    public static class BallisticPenetrationModel
    {
        public const float MinExitPower = 0.32f;
        public const float MinExitSpeedMps = 95f;
        public const int MaxCollateralTargets = 3;
        public const float VesselSphereCastRadiusM = 0.022f;
        public const float MinWallRayDistM = 1.50f;
        public const float MaxWallRayDistM = 3.00f;

        private const float Deg2Rad = 0.0174532925f;

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(SimVec3 v) => IsFinite(v.X) && IsFinite(v.Y) && IsFinite(v.Z);

        /// <summary>
        /// Computes initial ballistic penetration power pool from mass (kg), muzzle/current speed (m/s),
        /// and projectile class (bullet vs buckshot pellet vs grenade fragment).
        /// Calibrated so:
        ///  - 9x19 pistol (~1.05): punches soft limbs, usually stops inside chest spine/bone.
        ///  - 5.45 / 5.56 rifle (~2.6): exits soft torso/lungs with enough power for 1 collateral target.
        ///  - 7.62x54R SVD/PKM (~4.3): breaks bone and punches through 1-2 targets.
        ///  - .338 / .50 BMG (~7.5..12.0): pierces 2-3 targets cleanly.
        ///  - Pellets/fragments (~0.45..0.85): dump 100% energy inside first body.
        /// </summary>
        public static float ComputeInitialPenetrationPower(float massKg, float speedMps, bool isFragment, bool isPellet)
        {
            if (float.IsNaN(massKg) || float.IsInfinity(massKg) || massKg <= 0f) massKg = 0.004f;
            if (float.IsNaN(speedMps) || float.IsInfinity(speedMps) || speedMps <= 0f) return 0f;

            // Kinetic energy in kJ (~0.45 kJ for 9mm, ~1.5 kJ for 5.45, ~3.3 kJ for 7.62x54R, ~16 kJ for .50 BMG)
            float keKj = 0.5f * massKg * speedMps * speedMps * 0.001f;
            float speedFactor = SimMath.Clamp(speedMps / 750f, 0.35f, 1.45f);
            float basePower = (float)Math.Pow(SimMath.Max(0.05f, keKj), 0.64) * 1.82f * (0.72f + 0.28f * speedFactor);

            if (isPellet) basePower *= 0.42f;
            else if (isFragment) basePower *= 0.56f;

            return SimMath.Clamp(basePower, 0.12f, 14.0f);
        }

        /// <summary>
        /// Evaluates a projectile traversing an anatomical tissue / bone / organ zone.
        /// Consumes from the penetrationPower pool, computes exact EnergyLost (proportional to stopped vs exit),
        /// applies bone deflection when grazing or punching through cortical/skull/spinal bone,
        /// and decides whether the projectile exits for collateral continuation or stops inside the body.
        /// </summary>
        public static PenetrationStepResult EvaluateTissuePass(in PenetrationStepInput input)
        {
            float remIn = (float.IsNaN(input.RemainingPower) || float.IsInfinity(input.RemainingPower)) ? 0f : SimMath.Max(0f, input.RemainingPower);
            float speedIn = (float.IsNaN(input.IncomingSpeedMps) || float.IsInfinity(input.IncomingSpeedMps)) ? 0f : SimMath.Max(0f, input.IncomingSpeedMps);
            float energyIn = (float.IsNaN(input.IncomingEnergy) || float.IsInfinity(input.IncomingEnergy)) ? 0f : SimMath.Max(0f, input.IncomingEnergy);

            SimVec3 dir = IsFinite(input.Direction) ? input.Direction.Normalized() : new SimVec3(0f, 0f, 1f);
            if (dir.SqrMagnitude < 1e-6f) dir = new SimVec3(0f, 0f, 1f);

            if (remIn <= 1e-4f || speedIn <= 1f || energyIn <= 1e-4f)
            {
                return new PenetrationStepResult
                {
                    EnergyLost = energyIn,
                    RemainingPower = 0f,
                    RemainingSpeedMps = 0f,
                    RemainingEnergy = 0f,
                    ExitDirection = dir,
                    BulletExited = false,
                    BulletStopped = true
                };
            }

            float thick = (float.IsNaN(input.ThicknessScale) || float.IsInfinity(input.ThicknessScale))
                ? 1.0f
                : SimMath.Clamp(input.ThicknessScale, 0.35f, 2.5f);
            float armorPen = (float.IsNaN(input.ArmorCostPenalty) || float.IsInfinity(input.ArmorCostPenalty))
                ? 0f
                : SimMath.Max(0f, input.ArmorCostPenalty);

            float tissueCost = IsFinite(input.Tissue.PenetrationCost) ? SimMath.Max(0.05f, input.Tissue.PenetrationCost) : 0.05f;
            float rawCost = tissueCost * thick + armorPen;

            // Glance angle against bone increases effective path length & deflection probability
            SimVec3 nrm = IsFinite(input.HitNormal) ? input.HitNormal.Normalized() : default;
            float cosImpact = nrm.SqrMagnitude > 1e-5f ? Math.Abs(SimVec3.Dot(dir, nrm)) : 1f;
            float glance01 = SimMath.Clamp01(1f - cosImpact);
            float boneDeflMax = IsFinite(input.Tissue.BoneDeflectionMaxDeg) ? input.Tissue.BoneDeflectionMaxDeg : 0f;
            bool isBone = boneDeflMax > 0.5f;
            if (isBone && glance01 > 0.25f)
            {
                rawCost *= 1f + glance01 * 0.45f;
            }

            float remAfter = remIn - rawCost;
            float powerRatio = remIn > 1e-5f ? SimMath.Clamp01(SimMath.Max(0f, remAfter) / remIn) : 0f;
            float speedAfter = speedIn * (float)Math.Sqrt(powerRatio);

            bool exits = remAfter >= MinExitPower && speedAfter >= MinExitSpeedMps;
            if (!exits)
            {
                return new PenetrationStepResult
                {
                    EnergyLost = energyIn, // 100% of remaining kinetic energy dumped into the segment!
                    RemainingPower = 0f,
                    RemainingSpeedMps = 0f,
                    RemainingEnergy = 0f,
                    ExitDirection = dir,
                    DeflectedByBone = false,
                    DeflectionDeg = 0f,
                    BulletExited = false,
                    BulletStopped = true
                };
            }

            // Bullet exits with remaining energy; EnergyLost is strictly proportional to dissipated energy!
            float energyAfter = SimMath.Clamp(energyIn * powerRatio, 0f, energyIn);
            float energyLost = SimMath.Clamp(energyIn - energyAfter, 0f, energyIn);

            // Bone deflection alters exit trajectory when round clips/punches bone
            SimVec3 outDir = dir;
            bool deflected = false;
            float deflDeg = 0f;
            if (isBone)
            {
                float seed = (float.IsNaN(input.Seed01) || float.IsInfinity(input.Seed01)) ? 0.5f : SimMath.Clamp01(input.Seed01);
                // Heavy high-power rounds (.338/.50) resist deflection much more than 5.45/9mm
                float powerResistance = SimMath.Clamp(1.6f / SimMath.Max(0.8f, remIn), 0.22f, 1.15f);
                float glanceBoost = 0.35f + 0.65f * glance01;
                deflDeg = SimMath.Clamp(boneDeflMax * glanceBoost * powerResistance, 1.5f, boneDeflMax);
                if (deflDeg >= 1.5f)
                {
                    outDir = ApplyBoneDeflection(dir, nrm, deflDeg, seed);
                    deflected = true;
                }
            }

            return new PenetrationStepResult
            {
                EnergyLost = energyLost,
                RemainingPower = remAfter,
                RemainingSpeedMps = speedAfter,
                RemainingEnergy = energyAfter,
                ExitDirection = outDir,
                DeflectedByBone = deflected,
                DeflectionDeg = deflDeg,
                BulletExited = true,
                BulletStopped = false
            };
        }

        private static SimVec3 ApplyBoneDeflection(SimVec3 dir, SimVec3 hitNormal, float angleDeg, float seed01)
        {
            SimVec3 awayAxis;
            if (hitNormal.SqrMagnitude > 1e-5f)
            {
                // Project hit normal orthogonal to incoming direction so bullet deflects outward along bone curvature
                float d = SimVec3.Dot(hitNormal, dir);
                SimVec3 perp = hitNormal - dir * d;
                if (perp.SqrMagnitude > 1e-5f)
                {
                    awayAxis = perp.Normalized();
                }
                else
                {
                    awayAxis = AnyOrthogonal(dir);
                }
            }
            else
            {
                awayAxis = AnyOrthogonal(dir);
            }

            // Add controlled deterministic lateral scatter around the outward normal
            SimVec3 ortho = SimVec3.Cross(dir, awayAxis).Normalized();
            float lateral = (seed01 - 0.5f) * 0.70f;
            SimVec3 deflectAxis = (awayAxis + ortho * lateral).Normalized();
            if (deflectAxis.SqrMagnitude < 1e-5f) return dir;

            float rad = angleDeg * Deg2Rad;
            return (dir * (float)Math.Cos(rad) + deflectAxis * (float)Math.Sin(rad)).Normalized();
        }

        private static SimVec3 AnyOrthogonal(SimVec3 v)
        {
            SimVec3 up = Math.Abs(v.Y) < 0.9f ? new SimVec3(0f, 1f, 0f) : new SimVec3(1f, 0f, 0f);
            return SimVec3.Cross(v, up).Normalized();
        }

        /// <summary>
        /// Backface-free analytical ray exit point through an axis-aligned local box (BoxCollider / OBB).
        /// Guaranteed to never rely on MeshCollider backface culling.
        /// </summary>
        public static bool TryComputeLocalBoxExit(
            SimVec3 entryLocal,
            SimVec3 dirLocal,
            SimVec3 boxCenter,
            SimVec3 halfExtents,
            out SimVec3 exitLocal,
            out SimVec3 exitNormalLocal,
            out float chordLength)
        {
            if (!IsFinite(entryLocal) || !IsFinite(dirLocal) || !IsFinite(boxCenter) || !IsFinite(halfExtents))
            {
                exitLocal = default;
                exitNormalLocal = new SimVec3(0f, 0f, 1f);
                chordLength = 0f;
                return false;
            }
            exitLocal = entryLocal;
            exitNormalLocal = dirLocal.Normalized();
            chordLength = 0f;

            SimVec3 d = dirLocal.Normalized();
            if (d.SqrMagnitude < 1e-6f) return false;

            float hx = SimMath.Max(0.01f, halfExtents.X);
            float hy = SimMath.Max(0.01f, halfExtents.Y);
            float hz = SimMath.Max(0.01f, halfExtents.Z);

            // Clamp entry slightly inside the box so grazing entries still produce a valid outward exit
            SimVec3 p = new SimVec3(
                SimMath.Clamp(entryLocal.X, boxCenter.X - hx * 0.995f, boxCenter.X + hx * 0.995f),
                SimMath.Clamp(entryLocal.Y, boxCenter.Y - hy * 0.995f, boxCenter.Y + hy * 0.995f),
                SimMath.Clamp(entryLocal.Z, boxCenter.Z - hz * 0.995f, boxCenter.Z + hz * 0.995f));

            float tExit = float.MaxValue;
            SimVec3 nOut = d;

            CheckSlabExit(p.X, d.X, boxCenter.X - hx, boxCenter.X + hx, new SimVec3(1f, 0f, 0f), ref tExit, ref nOut);
            CheckSlabExit(p.Y, d.Y, boxCenter.Y - hy, boxCenter.Y + hy, new SimVec3(0f, 1f, 0f), ref tExit, ref nOut);
            CheckSlabExit(p.Z, d.Z, boxCenter.Z - hz, boxCenter.Z + hz, new SimVec3(0f, 0f, 1f), ref tExit, ref nOut);

            if (tExit == float.MaxValue || tExit < 0f || !IsFinite(tExit))
                return false;

            chordLength = SimMath.Clamp(tExit, 0.02f, 0.90f);
            exitLocal = p + d * chordLength;
            exitNormalLocal = nOut;
            return true;
        }

        private static void CheckSlabExit(float origin, float dir, float minB, float maxB, SimVec3 axis, ref float bestT, ref SimVec3 bestNormal)
        {
            if (Math.Abs(dir) < 1e-6f) return;
            float bound = dir > 0f ? maxB : minB;
            float t = (bound - origin) / dir;
            if (t >= 0f && t < bestT)
            {
                bestT = t;
                bestNormal = dir > 0f ? axis : (axis * -1f);
            }
        }

        /// <summary>
        /// Backface-free analytical ray exit point through a local sphere (SphereCollider / capsule approximation).
        /// </summary>
        public static bool TryComputeLocalSphereExit(
            SimVec3 entryLocal,
            SimVec3 dirLocal,
            SimVec3 center,
            float radius,
            out SimVec3 exitLocal,
            out SimVec3 exitNormalLocal,
            out float chordLength)
        {
            if (!IsFinite(entryLocal) || !IsFinite(dirLocal) || !IsFinite(center))
            {
                exitLocal = default;
                exitNormalLocal = new SimVec3(0f, 0f, 1f);
                chordLength = 0f;
                return false;
            }
            if (!IsFinite(radius)) radius = 0f;
            radius = SimMath.Sanitize(radius);
            exitLocal = entryLocal;
            exitNormalLocal = dirLocal.Normalized();
            chordLength = 0f;

            SimVec3 d = dirLocal.Normalized();
            float r = SimMath.Max(0.015f, radius);
            if (d.SqrMagnitude < 1e-6f) return false;

            SimVec3 oc = entryLocal - center;
            float b = SimVec3.Dot(oc, d);
            float c = oc.SqrMagnitude - r * r;
            float disc = b * b - c;
            if (!IsFinite(disc)) return false;
            if (disc < 0f)
            {
                // Entry slightly outside radius -> project through sphere center chord
                float tProj = SimMath.Max(0.04f, -b + r * 0.65f);
                chordLength = SimMath.Clamp(tProj, 0.03f, 2f * r);
                exitLocal = entryLocal + d * chordLength;
                SimVec3 n = exitLocal - center;
                exitNormalLocal = n.SqrMagnitude > 1e-6f ? n.Normalized() : d;
                return true;
            }

            float tExit = -b + (float)Math.Sqrt(disc);
            if (tExit < 0.015f) tExit = SimMath.Max(0.03f, r * 0.5f);
            chordLength = SimMath.Clamp(tExit, 0.02f, 2f * r + 0.05f);
            exitLocal = entryLocal + d * chordLength;
            SimVec3 nrm = exitLocal - center;
            exitNormalLocal = nrm.SqrMagnitude > 1e-6f ? nrm.Normalized() : d;
            return true;
        }

        /// <summary>
        /// Computes exit wall splatter ray distance (strictly within 1.5..3.0 m) and decal geometry
        /// scaled by exit energy, wall impact angle (grazing streaks), and severed blood vessel profile.
        /// </summary>
        public static WallSplatterSpec EvaluateWallSplatter(
            float exitEnergy,
            float wallDistanceM,
            float hitCosAngle,
            in BleedProfile strongestBleed,
            bool hitMajorVessel)
        {
            if (float.IsNaN(exitEnergy) || float.IsInfinity(exitEnergy) || exitEnergy <= 0.05f)
                return default;

            float rawBleedMult = IsFinite(strongestBleed.WallSplatterMultiplier) ? strongestBleed.WallSplatterMultiplier : 1.0f;
            float bleedMult = SimMath.Clamp(rawBleedMult > 0.1f ? rawBleedMult : 1.0f, 0.6f, 2.4f);
            float energyNorm = SimMath.Clamp01(exitEnergy / 2.2f);

            // Ray length strictly within [1.5 .. 3.0] m: arterial/high-energy exit sprays farther!
            float maxRay = SimMath.Clamp(
                MinWallRayDistM + (MaxWallRayDistM - MinWallRayDistM) * (0.45f * energyNorm + 0.55f * SimMath.Clamp01((bleedMult - 0.8f) / 1.4f)),
                MinWallRayDistM,
                MaxWallRayDistM);
            if (hitMajorVessel)
            {
                maxRay = SimMath.Clamp(SimMath.Max(maxRay, 2.45f), MinWallRayDistM, MaxWallRayDistM);
            }

            float safeDist = (float.IsNaN(wallDistanceM) || float.IsInfinity(wallDistanceM)) ? maxRay + 1f : wallDistanceM;
            if (safeDist < 0.02f || safeDist > maxRay)
            {
                return new WallSplatterSpec
                {
                    ShouldCastWall = true,
                    MaxRayDistanceM = maxRay
                };
            }

            float distNorm = SimMath.Clamp01(safeDist / maxRay);
            float safeCos = (float.IsNaN(hitCosAngle) || float.IsInfinity(hitCosAngle)) ? 1f : SimMath.Clamp(Math.Abs(hitCosAngle), 0.15f, 1.0f);

            // Cone widens smoothly with distance from exit wound; arterial spray is dramatically broader
            float coneSize = (0.20f + 0.34f * distNorm) * (0.72f + 0.38f * energyNorm) * (0.75f + 0.35f * bleedMult);
            if (hitMajorVessel) coneSize *= 1.24f;
            coneSize = SimMath.Clamp(coneSize, 0.16f, 0.92f);

            // Oblique wall hits elongate splatter along the bullet tangent on the wall plane
            float stretch = SimMath.Clamp(1.0f / SimMath.Max(0.35f, safeCos), 1.0f, 2.85f);

            // Closer walls get richer dense impact; distant edge fades gracefully
            float intensity = SimMath.Clamp((1.05f - 0.52f * distNorm) * (0.65f + 0.35f * SimMath.Clamp01(bleedMult * 0.65f)), 0.25f, 1.0f);

            // Physical spray droplet flight speed (~11..24 m/s depending on exit energy & arterial pressure)
            float spraySpeedMps = SimMath.Clamp(11.5f + 9.5f * energyNorm + (hitMajorVessel ? 3.5f : 0f), 10.0f, 26.0f);
            float flightDelay = SimMath.Clamp(safeDist / spraySpeedMps, 0.01f, 0.26f);
            // Parabolic gravity drop over flight time: 0.5 * g * t^2 (clamped to realistic wall cone drop)
            float gravityDrop = SimMath.Clamp(0.5f * 9.81f * flightDelay * flightDelay, 0f, 0.34f);

            // Gravity runners / drips on vertical walls when splatter volume is rich enough
            int dripCount = 0;
            float dripMaxLen = 0f;
            float dripDur = 0f;
            if (intensity >= 0.42f)
            {
                dripCount = (hitMajorVessel || strongestBleed.IsArterial)
                    ? (intensity >= 0.72f ? 3 : 2)
                    : (intensity >= 0.68f ? 2 : 1);
                dripMaxLen = SimMath.Clamp(coneSize * (0.85f + 0.75f * intensity) * (hitMajorVessel ? 1.35f : 1.0f), 0.16f, 1.15f);
                dripDur = SimMath.Clamp(3.2f + dripMaxLen * 5.2f, 3.2f, 9.0f);
            }

            return new WallSplatterSpec
            {
                ShouldCastWall = true,
                MaxRayDistanceM = maxRay,
                FlightDelaySec = flightDelay,
                GravityDropM = gravityDrop,
                BaseSizeM = coneSize,
                TangentStretch = stretch,
                Intensity01 = intensity,
                ArterialBrightRed = hitMajorVessel || strongestBleed.IsArterial,
                DripCount = dripCount,
                DripMaxLengthM = dripMaxLen,
                DripDurationSec = dripDur
            };
        }

        /// <summary>
        /// Evaluates smooth viscous gravity drip progress [0..1] along a vertical wall
        /// (fast initial runoff while blood is wet, exponentially decelerating as surface absorbs &amp; viscosity rises).
        /// </summary>
        public static float EvaluateDripRunoffProgress01(float elapsedSec, float durationSec)
        {
            if (float.IsNaN(elapsedSec) || float.IsInfinity(elapsedSec) || elapsedSec <= 0f) return 0f;
            if (float.IsNaN(durationSec) || float.IsInfinity(durationSec) || durationSec <= 0.05f) return 1f;
            float u = SimMath.Clamp01(elapsedSec / durationSec);
            // Smooth viscous ease-out: 1 - (1 - u)^2.4
            return SimMath.Clamp01(1f - (float)Math.Pow(1f - u, 2.4));
        }

        /// <summary>
        /// Evaluates blood drying/oxidation darkening factor [0 = fresh bright wet blood .. 1 = dried dark maroon].
        /// </summary>
        public static float EvaluateBloodDrying01(float ageSec, float fullDrySec = 28f)
        {
            if (float.IsNaN(ageSec) || float.IsInfinity(ageSec) || ageSec <= 0f) return 0f;
            if (float.IsNaN(fullDrySec) || float.IsInfinity(fullDrySec) || fullDrySec <= 1f) return 1f;
            return SimMath.Clamp01(ageSec / fullDrySec);
        }

        /// <summary>
        /// Evaluates expanding death blood-pool diameter under a settled corpse (smooth ease-out pooling over 6..10s).
        /// </summary>
        public static float EvaluateDeathPoolDiameterM(float elapsedSec, float durationSec, float startDiameterM, float maxDiameterM)
        {
            float start = (float.IsNaN(startDiameterM) || float.IsInfinity(startDiameterM)) ? 0.16f : SimMath.Max(0.05f, startDiameterM);
            float maxD = (float.IsNaN(maxDiameterM) || float.IsInfinity(maxDiameterM)) ? 0.72f : SimMath.Max(start, maxDiameterM);
            if (float.IsNaN(elapsedSec) || float.IsInfinity(elapsedSec) || elapsedSec <= 0f) return start;
            if (float.IsNaN(durationSec) || float.IsInfinity(durationSec) || durationSec <= 0.1f) return maxD;

            float u = SimMath.Clamp01(elapsedSec / durationSec);
            float ease = 1f - (float)Math.Pow(1f - u, 2.2);
            return SimMath.Lerp(start, maxD, SimMath.Clamp01(ease));
        }

        /// <summary>
        /// Evaluates fading alpha [0..1] for bloody boot footprints left after stepping through wet floor blood.
        /// </summary>
        public static float EvaluateFootprintAlpha(int stepIndex, int maxSteps, float baseAlpha = 0.80f)
        {
            baseAlpha = SimMath.Sanitize(baseAlpha);
            if (stepIndex < 0 || maxSteps <= 0 || stepIndex >= maxSteps) return 0f;
            if (float.IsNaN(baseAlpha) || float.IsInfinity(baseAlpha) || baseAlpha <= 0f) return 0f;

            float frac = 1f - (float)stepIndex / maxSteps;
            return SimMath.Clamp01(baseAlpha * (0.20f + 0.80f * frac * frac));
        }

        /// <summary>
        /// Evaluates material barrier penetration, residual projectile kinetic energy,
        /// and shallow-angle ricochet probability with strict NaN/Infinity guards.
        /// </summary>
        public static BarrierPenetrationResult EvaluateBarrierPenetrationAndRicochet(
            float incomingEnergy,
            float incomingSpeedMps,
            float barrierThicknessM,
            float materialResistance,
            float materialHardness01,
            float incidenceCos,
            float rng01)
        {
            if (float.IsNaN(incomingEnergy) || float.IsInfinity(incomingEnergy) || incomingEnergy <= 0f
                || float.IsNaN(incomingSpeedMps) || float.IsInfinity(incomingSpeedMps) || incomingSpeedMps <= 1f)
            {
                return default;
            }

            float thick = (float.IsNaN(barrierThicknessM) || float.IsInfinity(barrierThicknessM))
                ? 0.05f : SimMath.Clamp(barrierThicknessM, 0.005f, 2.0f);
            float resist = (float.IsNaN(materialResistance) || float.IsInfinity(materialResistance))
                ? 1.0f : SimMath.Clamp(materialResistance, 0.05f, 25.0f);
            float hardness = (float.IsNaN(materialHardness01) || float.IsInfinity(materialHardness01))
                ? 0.5f : SimMath.Clamp01(materialHardness01);
            float cosAngle = (float.IsNaN(incidenceCos) || float.IsInfinity(incidenceCos))
                ? 1.0f : SimMath.Clamp(Math.Abs(incidenceCos), 0.05f, 1.0f);
            float u = (float.IsNaN(rng01) || float.IsInfinity(rng01))
                ? 0.5f : SimMath.Clamp01(rng01);

            float effectiveThick = thick / SimMath.Max(0.18f, cosAngle);
            float grazing01 = SimMath.Clamp01((0.46f - cosAngle) / 0.36f);
            float speedFactor = SimMath.Clamp01((incomingSpeedMps - 90f) / 450f);
            float ricochetProb = SimMath.Clamp01(grazing01 * grazing01 * (0.28f + 0.68f * hardness) * (0.55f + 0.45f * speedFactor));

            float ricRetain = SimMath.Clamp(0.28f + 0.36f * hardness + 0.16f * grazing01, 0.25f, 0.78f);
            if (incomingEnergy * ricRetain <= 0.04f || incomingSpeedMps * incomingSpeedMps * ricRetain < MinExitSpeedMps * MinExitSpeedMps)
                ricochetProb = 0f;
            if (cosAngle <= 0.46f && u < ricochetProb)
            {
                float ricEnergy = SimMath.Clamp(incomingEnergy * ricRetain, 0f, incomingEnergy);
                float ricSpeed = incomingSpeedMps * (float)Math.Sqrt(ricEnergy / incomingEnergy);
                float angleDeg = (float)(Math.Acos(cosAngle) / Deg2Rad);
                return new BarrierPenetrationResult
                {
                    Penetrated = false,
                    Ricocheted = true,
                    RicochetProbability01 = ricochetProb,
                    EffectiveThicknessM = effectiveThick,
                    ResidualEnergy = ricEnergy,
                    ResidualSpeedMps = ricSpeed,
                    EnergyLost = SimMath.Clamp(incomingEnergy - ricEnergy, 0f, incomingEnergy),
                    ExitDeflectionDeg = SimMath.Clamp(90f - angleDeg, 6f, 45f)
                };
            }

            float energyCost = effectiveThick * resist * 4.0f;
            float residualEnergy = incomingEnergy - energyCost;
            if (residualEnergy <= 0.04f)
            {
                return new BarrierPenetrationResult
                {
                    Penetrated = false,
                    Ricocheted = false,
                    RicochetProbability01 = ricochetProb,
                    EffectiveThicknessM = effectiveThick,
                    ResidualEnergy = 0f,
                    ResidualSpeedMps = 0f,
                    EnergyLost = incomingEnergy,
                    ExitDeflectionDeg = 0f
                };
            }

            residualEnergy = SimMath.Clamp(residualEnergy, 0f, incomingEnergy);
            float ratio = SimMath.Clamp01(residualEnergy / incomingEnergy);
            float residualSpeed = incomingSpeedMps * (float)Math.Sqrt(ratio);
            if (residualSpeed < MinExitSpeedMps)
            {
                return new BarrierPenetrationResult
                {
                    Penetrated = false,
                    Ricocheted = false,
                    RicochetProbability01 = ricochetProb,
                    EffectiveThicknessM = effectiveThick,
                    ResidualEnergy = 0f,
                    ResidualSpeedMps = 0f,
                    EnergyLost = incomingEnergy,
                    ExitDeflectionDeg = 0f
                };
            }

            float defl = SimMath.Clamp((1f - ratio) * 14f * (0.4f + 0.6f * (1f - cosAngle)), 0f, 16f);
            return new BarrierPenetrationResult
            {
                Penetrated = true,
                Ricocheted = false,
                RicochetProbability01 = ricochetProb,
                EffectiveThicknessM = effectiveThick,
                ResidualEnergy = residualEnergy,
                ResidualSpeedMps = residualSpeed,
                EnergyLost = SimMath.Clamp(incomingEnergy - residualEnergy, 0f, incomingEnergy),
                ExitDeflectionDeg = defl
            };
        }
    }
}
