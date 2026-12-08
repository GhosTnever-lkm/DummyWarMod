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
            if (stoppedByArmor)
            {
                return new ClusterPerforationState
                {
                    Region = region,
                    SideIndex = sideIndex,
                    LocalCenter = localPoint,
                    LocalRayDir = localDir.Normalized(),
                    HitCount = 1,
                    CumulativeEnergy = impactEnergy * 0.35f,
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
                st.CumulativeEnergy += SimMath.Max(0.2f, impactEnergy);
                st.LocalCenter = SimVec3.Lerp(st.LocalCenter, localPoint, 0.28f);
                st.LocalRayDir = (st.LocalRayDir * 0.7f + dirNorm * 0.3f).Normalized();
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
                    CumulativeEnergy = SimMath.Max(0.2f, impactEnergy)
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

            bool instantHeavyBlowthrough = impactEnergy >= 5.5f; // .50 BMG / 4-gauge KS-23 close blast / .338 point-blank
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
            float e = SimMath.Clamp(impactEnergy, 0.25f, 18.0f);
            int hits = SimMath.Max(1, cluster.HitCount);
            float cumE = SimMath.Max(e, cluster.CumulativeEnergy);
            float eNorm = (float)Math.Pow(e, 0.45);
            float cumScale = 1f + SimMath.Clamp((hits - 1) * 0.26f, 0f, 0.95f);

            float maxRadius;
            float maxDepth;
            switch (region)
            {
                case AnatomicalRegion.Chest:
                case AnatomicalRegion.Pelvis:
                    maxRadius = 0.098f;
                    maxDepth = 0.064f;
                    break;
                case AnatomicalRegion.Head:
                    maxRadius = 0.066f;
                    maxDepth = 0.042f;
                    break;
                case AnatomicalRegion.Thigh:
                    maxRadius = 0.062f;
                    maxDepth = 0.038f;
                    break;
                case AnatomicalRegion.Hand:
                case AnatomicalRegion.Foot:
                    maxRadius = 0.026f;
                    maxDepth = 0.014f;
                    break;
                default:
                    maxRadius = 0.044f;
                    maxDepth = 0.024f;
                    break;
            }

            float baseRadius = isBluntArmorDent
                ? 0.026f + 0.010f * eNorm
                : ((isExitWound ? 0.025f + 0.018f * eNorm : 0.016f + 0.011f * eNorm) * cumScale);

            float baseDepth = isBluntArmorDent
                ? 0.010f + 0.005f * eNorm
                : ((isExitWound ? 0.015f + 0.013f * eNorm : 0.010f + 0.008f * eNorm) * cumScale);

            float radius = SimMath.Clamp(baseRadius, 0.012f, maxRadius);
            float depth = SimMath.Clamp(baseDepth, 0.006f, maxDepth);
            float rim = isBluntArmorDent ? depth * 0.14f : (isExitWound ? depth * 0.38f : depth * 0.22f);

            bool limbRegion = region == AnatomicalRegion.Thigh || region == AnatomicalRegion.Shin
                || region == AnatomicalRegion.UpperArm || region == AnatomicalRegion.Forearm;

            bool punchHole = !isBluntArmorDent && cluster.Stage == PerforationStage.ThroughPerforation && cluster.HoleRadiusMeters > 0.015f;
            bool boneShards = !isBluntArmorDent && (boneFractured || punchHole || (hits >= 2 && (region == AnatomicalRegion.Chest || region == AnatomicalRegion.Head)));

            return new DeformationSpec
            {
                CraterRadiusMeters = radius,
                CraterDepthMeters = depth,
                RimBulgeMeters = rim,
                RippleStrength = SimMath.Clamp(0.005f + 0.004f * eNorm, 0.004f, 0.024f),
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
            float r = spec.CraterRadiusMeters * (0.85f + angularJitter01 * 0.30f);
            float outerR = r * 1.75f;
            if (dist >= outerR) return 0f;

            if (dist < r)
            {
                float t = dist / SimMath.Max(0.001f, r);
                float falloff = 1f - t * t * (3f - 2f * t);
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
