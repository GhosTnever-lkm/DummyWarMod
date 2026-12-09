using System;
using System.Collections.Generic;

namespace DummyWarMod.Simulation
{
    public enum PerforationStage
    {
        SurfaceEntry = 0,
        DeepTornCrater = 1,
        ThroughPerforation = 2 // "Сквозная дыра" — full through-and-through geometric cavity!
    }

    public struct DeformationSpec
    {
        public float CraterRadiusMeters;
        public float CraterDepthMeters;
        public float RimBulgeMeters;
        public float RippleStrength;
        public bool ShouldKinkBone;
        public float KinkAngleDeg;
        public PerforationStage Stage;
        public bool PunchThroughHole;
        public float ThroughHoleRadiusMeters;
        public bool EjectRibOrBoneShards;
        public int ClusterHitCount;
        public float ClusterCumulativeEnergy;
    }

    public struct ClusterPerforationState
    {
        public AnatomicalRegion Region;
        public int SideIndex;
        public SimVec3 LocalCenter;
        public SimVec3 LocalRayDir;
        public int HitCount;
        public float CumulativeEnergy;
        public PerforationStage Stage;
        public float HoleRadiusMeters;
    }

    /// <summary>
    /// Tracks cumulative multi-shot damage at the same local body spot so repeated hits (e.g. 3+ rifle shots
    /// into the chest, 2 sniper rounds, or 1 .50 BMG / 4-gauge blast) escalate from surface crater -> deep torn flesh
    /// -> full 3D THROUGH-AND-THROUGH PERFORATED HOLE ("пробить дыру насквозь") without breaking physics colliders!
    /// </summary>
    public sealed class WoundClusterTracker
    {
        private const int MaxClusters = 14;
        private readonly List<ClusterPerforationState> clusters = new List<ClusterPerforationState>(MaxClusters);

        public IReadOnlyList<ClusterPerforationState> Clusters => clusters;

        public void Reset() => clusters.Clear();

        public ClusterPerforationState RecordImpact(
            AnatomicalRegion region,
            int sideIndex,
            SimVec3 localPoint,
            SimVec3 localDir,
            float impactEnergy,
            bool stoppedByArmor)
        {
            float safeEnergy = (float.IsNaN(impactEnergy) || float.IsInfinity(impactEnergy) || impactEnergy < 0f) ? 0.5f : impactEnergy;
            if (stoppedByArmor)
            {
                return new ClusterPerforationState
                {
                    Region = region,
                    SideIndex = sideIndex,
                    LocalCenter = localPoint,
                    LocalRayDir = localDir.Normalized(),
                    HitCount = 1,
                    CumulativeEnergy = safeEnergy * 0.35f,
                    Stage = PerforationStage.SurfaceEntry,
                    HoleRadiusMeters = 0f
                };
            }

            float mergeRadius = (region == AnatomicalRegion.Chest || region == AnatomicalRegion.Pelvis) ? 0.072f
                : (region == AnatomicalRegion.Head || region == AnatomicalRegion.Thigh ? 0.052f : 0.040f);
            float mergeSq = mergeRadius * mergeRadius;

            int foundIdx = -1;
            float bestSq = mergeSq;
            for (int i = 0; i < clusters.Count; i++)
            {
                var c = clusters[i];
                if (c.Region != region || c.SideIndex != sideIndex) continue;
                float dSq = (c.LocalCenter - localPoint).SqrMagnitude;
                if (dSq <= bestSq)
                {
                    bestSq = dSq;
                    foundIdx = i;
                }
            }

            SimVec3 dirNorm = localDir.SqrMagnitude > 1e-6f ? localDir.Normalized() : new SimVec3(0f, 0f, 1f);
            ClusterPerforationState st;
            if (foundIdx >= 0)
            {
                st = clusters[foundIdx];
                st.HitCount++;
                st.CumulativeEnergy += SimMath.Max(0.2f, safeEnergy);
                st.LocalCenter = SimVec3.Lerp(st.LocalCenter, localPoint, 0.28f);
                SimVec3 blendedDir = st.LocalRayDir * 0.7f + dirNorm * 0.3f;
                st.LocalRayDir = blendedDir.SqrMagnitude > 1e-6f ? blendedDir.Normalized() : dirNorm;
            }
            else
            {
                if (clusters.Count >= MaxClusters) clusters.RemoveAt(0);
                st = new ClusterPerforationState
                {
                    Region = region,
                    SideIndex = sideIndex,
                    LocalCenter = localPoint,
                    LocalRayDir = dirNorm,
                    HitCount = 1,
                    CumulativeEnergy = SimMath.Max(0.2f, safeEnergy)
                };
                foundIdx = clusters.Count;
                clusters.Add(st);
            }

            // Evaluate perforation escalation!
            bool canPerforateThrough = region == AnatomicalRegion.Chest
                || region == AnatomicalRegion.Pelvis
                || region == AnatomicalRegion.Thigh
                || region == AnatomicalRegion.Head;

            float throughEnergyThreshold = (region == AnatomicalRegion.Chest || region == AnatomicalRegion.Pelvis) ? 3.25f
                : (region == AnatomicalRegion.Head ? 3.80f : 3.40f);

            bool instantHeavyBlowthrough = safeEnergy >= 5.5f; // .50 BMG / 4-gauge KS-23 close blast / .338 point-blank
            bool multiShotPerforation = (st.HitCount >= 3 && st.CumulativeEnergy >= throughEnergyThreshold)
                || (st.HitCount >= 2 && st.CumulativeEnergy >= throughEnergyThreshold * 1.38f);

            if (canPerforateThrough && (instantHeavyBlowthrough || multiShotPerforation))
            {
                st.Stage = PerforationStage.ThroughPerforation;
                float maxHoleR = (region == AnatomicalRegion.Chest || region == AnatomicalRegion.Pelvis) ? 0.056f
                    : (region == AnatomicalRegion.Thigh ? 0.036f : 0.034f);
                float excess = SimMath.Max(0f, st.CumulativeEnergy - throughEnergyThreshold);
                st.HoleRadiusMeters = SimMath.Clamp(0.027f + excess * 0.0045f + (st.HitCount - 2) * 0.0042f, 0.025f, maxHoleR);
            }
            else if (st.HitCount >= 2 || st.CumulativeEnergy >= 1.95f)
            {
                st.Stage = PerforationStage.DeepTornCrater;
                st.HoleRadiusMeters = 0f;
            }
            else
            {
                st.Stage = PerforationStage.SurfaceEntry;
                st.HoleRadiusMeters = 0f;
            }

            clusters[foundIdx] = st;
            return st;
        }
    }

    /// <summary>
    /// Pure simulation math for localized bullet/fragment body mesh deformation & through-and-through perforation.
    /// </summary>
    public static class DeformationModel
    {
        public static DeformationSpec ComputeImpactDeformation(
            AnatomicalRegion region,
            float impactEnergy,
            bool isExitWound,
            bool isBluntArmorDent,
            bool boneFractured,
            in ClusterPerforationState cluster = default)
        {
            float safeEnergy = (float.IsNaN(impactEnergy) || float.IsInfinity(impactEnergy) || impactEnergy < 0f) ? 0.5f : impactEnergy;
            float e = SimMath.Clamp(safeEnergy, 0.25f, 18.0f);
            int hits = SimMath.Max(1, cluster.HitCount);
            float safeCum = (float.IsNaN(cluster.CumulativeEnergy) || float.IsInfinity(cluster.CumulativeEnergy)) ? e : cluster.CumulativeEnergy;
            float cumE = SimMath.Max(e, safeCum);
            float eNorm = SimMath.Pow(e, 0.45f);
            float eFactor = SimMath.Clamp01((eNorm - 0.55f) / 1.85f);
            float depthFactor = SimMath.Clamp01((eNorm - 0.50f) / 1.40f);
            float cumScale = hits <= 1 ? 1f : (1f + SimMath.Clamp((hits - 1) * 0.22f, 0f, 0.72f));

            float radius;
            float depth;
            float rim;

            if (isBluntArmorDent)
            {
                // Compact metallic/helmet dent: 1.2..1.9cm radius, 4..8mm depth
                radius = SimMath.Lerp(0.012f, 0.019f, eFactor);
                depth = SimMath.Lerp(0.0040f, 0.0080f, eFactor);
                rim = depth * 0.14f;
            }
            else if (isExitWound)
            {
                // Wider, ragged exit blowout (1.5..2.8cm single-hit), distinct everted rim lip
                float minExitR = 0.015f;
                float maxExitR;
                float multiExitCapR;
                float multiExitCapD;
                switch (region)
                {
                    case AnatomicalRegion.Chest:
                    case AnatomicalRegion.Pelvis:
                        maxExitR = 0.028f;
                        multiExitCapR = 0.044f;
                        multiExitCapD = 0.028f;
                        break;
                    case AnatomicalRegion.Head:
                        maxExitR = 0.025f;
                        multiExitCapR = 0.032f;
                        multiExitCapD = 0.022f;
                        break;
                    case AnatomicalRegion.Hand:
                    case AnatomicalRegion.Foot:
                        maxExitR = 0.019f;
                        multiExitCapR = 0.022f;
                        multiExitCapD = 0.014f;
                        break;
                    default:
                        maxExitR = 0.022f;
                        multiExitCapR = 0.028f;
                        multiExitCapD = 0.020f;
                        break;
                }

                float singleR = SimMath.Lerp(minExitR, maxExitR, eFactor);
                float singleD = SimMath.Lerp(0.0090f, 0.0185f, eFactor);
                radius = hits <= 1 ? SimMath.Clamp(singleR, minExitR, maxExitR) : SimMath.Clamp(singleR * cumScale, minExitR, multiExitCapR);
                depth = hits <= 1 ? SimMath.Clamp(singleD, 0.0090f, 0.0190f) : SimMath.Clamp(singleD * cumScale, 0.0090f, multiExitCapD);
                rim = depth * 0.45f;
            }
            else
            {
                // Tight, crisp gunshot entry puncture (NEVER a giant smooth bowl!)
                float minEntryR;
                float maxEntryR;
                float multiEntryCapR;
                float multiEntryCapD;
                switch (region)
                {
                    case AnatomicalRegion.Head:
                        minEntryR = 0.008f;
                        maxEntryR = 0.015f;
                        multiEntryCapR = 0.026f;
                        multiEntryCapD = 0.018f;
                        break;
                    case AnatomicalRegion.Chest:
                    case AnatomicalRegion.Pelvis:
                        minEntryR = 0.010f;
                        maxEntryR = 0.019f;
                        multiEntryCapR = 0.036f;
                        multiEntryCapD = 0.022f;
                        break;
                    case AnatomicalRegion.Hand:
                    case AnatomicalRegion.Foot:
                        minEntryR = 0.008f;
                        maxEntryR = 0.012f;
                        multiEntryCapR = 0.018f;
                        multiEntryCapD = 0.012f;
                        break;
                    default:
                        minEntryR = 0.008f;
                        maxEntryR = 0.014f;
                        multiEntryCapR = 0.024f;
                        multiEntryCapD = 0.016f;
                        break;
                }

                float singleR = SimMath.Lerp(minEntryR, maxEntryR, eFactor);
                float singleD = SimMath.Lerp(0.0040f, 0.0110f, depthFactor);
                radius = hits <= 1 ? SimMath.Clamp(singleR, minEntryR, maxEntryR) : SimMath.Clamp(singleR * cumScale, minEntryR, multiEntryCapR);
                depth = hits <= 1 ? SimMath.Clamp(singleD, 0.0040f, 0.0110f) : SimMath.Clamp(singleD * cumScale, 0.0040f, multiEntryCapD);
                rim = depth * 0.22f;
            }

            bool limbRegion = region == AnatomicalRegion.Thigh || region == AnatomicalRegion.Shin
                || region == AnatomicalRegion.UpperArm || region == AnatomicalRegion.Forearm;

            bool punchHole = !isBluntArmorDent && cluster.Stage == PerforationStage.ThroughPerforation && cluster.HoleRadiusMeters > 0.015f;
            bool boneShards = !isBluntArmorDent && (boneFractured || punchHole || (hits >= 2 && (region == AnatomicalRegion.Chest || region == AnatomicalRegion.Head)));

            return new DeformationSpec
            {
                CraterRadiusMeters = radius,
                CraterDepthMeters = depth,
                RimBulgeMeters = rim,
                RippleStrength = SimMath.Clamp(0.003f + 0.0025f * eNorm, 0.003f, 0.014f),
                ShouldKinkBone = boneFractured && limbRegion,
                KinkAngleDeg = (boneFractured && limbRegion) ? SimMath.Clamp(14f + eNorm * 9f, 14f, 34f) : 0f,
                Stage = cluster.Stage,
                PunchThroughHole = punchHole,
                ThroughHoleRadiusMeters = punchHole ? cluster.HoleRadiusMeters : 0f,
                EjectRibOrBoneShards = boneShards,
                ClusterHitCount = hits,
                ClusterCumulativeEnergy = cumE
            };
        }

        public static float EvaluateRadialProfile(float dist, in DeformationSpec spec, float angularJitter01)
        {
            if (float.IsNaN(dist) || float.IsInfinity(dist)) return 0f;
            if (dist < 0f) dist = 0f;
            float safeJitter = (float.IsNaN(angularJitter01) || float.IsInfinity(angularJitter01)) ? 0.5f : SimMath.Clamp01(angularJitter01);
            float r = spec.CraterRadiusMeters * (0.88f + safeJitter * 0.24f);
            float outerR = r * 1.38f;
            if (dist >= outerR) return 0f;

            if (dist < r)
            {
                float t = SimMath.Clamp01(dist / SimMath.Max(0.001f, r));
                float falloff = SimMath.Pow(1f - t, 2.2f);
                return spec.CraterDepthMeters * falloff;
            }
            else
            {
                float u = (dist - r) / SimMath.Max(0.001f, outerR - r);
                float wave = (float)Math.Sin(Math.PI * SimMath.Clamp01(u));
                return -spec.RimBulgeMeters * wave;
            }
        }
    }
}
