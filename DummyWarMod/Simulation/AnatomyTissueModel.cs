using System;

namespace DummyWarMod.Simulation
{
    public enum TissueKind
    {
        SoftFlesh = 0,
        DenseOrgan = 1,
        VitalOrgan = 2,
        MajorVessel = 3,
        CorticalBone = 4,
        SkullBone = 5,
        SpinalColumn = 6,
        JointCartilage = 7
    }

    public struct BleedProfile
    {
        public float BaseRateMlPerSec;
        public float ArterialPulseFactor;
        public bool IsArterial;
        public bool IsInternal;
        public float WallSplatterMultiplier;

        public static BleedProfile PickStronger(in BleedProfile a, in BleedProfile b)
        {
            float scoreA = a.BaseRateMlPerSec * (a.IsArterial ? 1.55f : 1.0f) * SimMath.Max(0.5f, a.WallSplatterMultiplier);
            float scoreB = b.BaseRateMlPerSec * (b.IsArterial ? 1.55f : 1.0f) * SimMath.Max(0.5f, b.WallSplatterMultiplier);
            return scoreB > scoreA ? b : a;
        }
    }

    public struct TissueSpec
    {
        public TissueKind Kind;
        public float PenetrationCost;
        public float ImpulseMultiplier;
        public float BoneDeflectionMaxDeg;
        public float DeflectionGlanceThreshold;
        public float MinEnergyToFracture;
        public BleedProfile Bleed;
    }

    // Local coordinates keep the last track attached to the hit limb even after a pose change.
    public struct AnatomyPath
    {
        public AnatomicalRegion Region;
        public int Side;
        public SimVec3 Entry, End;
        public AnatomicalOrgan Organs, FirstOrgan;
        public BoneFractureFlags Contacts, Fractures, FirstBone;
        public bool OrganFirst, Stopped;
    }

    /// <summary>
    /// Pure anatomical tissue property table mapping organs, skeletal bones, and blood vessels
    /// to ballistic penetration cost, kinetic impulse transfer multiplier, bone deflection limits,
    /// and arterial/venous/internal bleeding &amp; exit splatter profiles.
    /// </summary>
    public static class AnatomyTissueModel
    {
        // Resolve a single hit-zone chord, not the entire forward ray. The energy here is
        // the game's local wound budget; only the ballistic pipeline changes round velocity.
        public static AnatomyPath TracePath(AnatomicalRegion region, SimVec3 entry, SimVec3 exit, int side, float energy)
        {
            var path = new AnatomyPath { Region = region, Side = side, Entry = entry, End = entry, Stopped = true };
            SimVec3 delta = exit - entry;
            float length = SimMath.Sanitize(delta.Magnitude);
            float remaining = SimMath.Sanitize(energy);
            if (remaining <= 0f || length <= 0.0001f || length > 1.8f) return path;

            float thickness = region == AnatomicalRegion.Chest || region == AnatomicalRegion.Pelvis ? 0.24f : 0.14f;
            float resolution = region == AnatomicalRegion.Forearm || region == AnatomicalRegion.Hand ? 0.012f : 0.025f;
            int slices = Math.Min(12, 1 + (int)(length / resolution));
            float fleshCost = ForRegionBase(region).PenetrationCost * length / (thickness * slices);
            const AnatomicalOrgan skeleton = AnatomicalOrgan.Jaw | AnatomicalOrgan.CervicalSpine |
                AnatomicalOrgan.ThoracicSpine | AnatomicalOrgan.LumbarSpine | AnatomicalOrgan.PelvisBone |
                AnatomicalOrgan.FemurOrKnee | AnatomicalOrgan.ArmShoulderBone;

            // Heavy calibers (.338 / .50 BMG / high-velocity 7.62x54R close) generate temporary cavitation
            // that honestly damages adjacent internal organs rather than using artificial HP bars.
            float cavRadius = (remaining >= 3.0f && (region == AnatomicalRegion.Head || region == AnatomicalRegion.Chest || region == AnatomicalRegion.Pelvis))
                ? SimMath.Clamp((remaining - 2.8f) * 0.012f, 0f, 0.048f)
                : 0f;

            // A miss or soft graze needs only one geometry query, not a scan of every slice.
            var possibleBones = AnatomyModel.TraceBones(region, entry, exit, side, 1f);
            var possibleOrgans = AnatomyModel.TraceOrgans(region, entry, exit, side, cavRadius) & ~skeleton;
            for (int i = 1; i <= slices; i++)
            {
                SimVec3 start = path.End;
                if ((possibleBones & ~path.Contacts) == 0 && (possibleOrgans & ~path.Organs) == 0)
                {
                    float cost = fleshCost * (slices + 1 - i);
                    path.Stopped = remaining < cost;
                    path.End = path.Stopped ? start + (exit - start) * (remaining / cost) : exit;
                    return path;
                }
                path.End = entry + delta * (i / (float)slices);
                if (remaining < fleshCost)
                {
                    path.End = start + (path.End - start) * (remaining / fleshCost);
                    return path;
                }
                remaining -= fleshCost;
                // Test geometry independently of fracture threshold. Count each structure
                // once even when several slices intersect the same capsule or ellipsoid.
                var bones = (possibleBones & ~path.Contacts) == 0 ? BoneFractureFlags.None
                    : AnatomyModel.TraceBones(region, start, path.End, side, 1f) & ~path.Contacts;
                var organs = (possibleOrgans & ~path.Organs) == 0 ? AnatomicalOrgan.None
                    : AnatomyModel.TraceOrgans(region, start, path.End, side, cavRadius) & possibleOrgans & ~path.Organs;
                while (bones != 0)
                {
                    var bone = (BoneFractureFlags)((int)bones & -(int)bones);
                    bones &= ~bone;
                    var spec = ForBone(bone);
                    if (path.FirstBone == 0) path.FirstBone = bone;
                    path.Contacts |= bone;
                    if (remaining >= spec.MinEnergyToFracture)
                    {
                        path.Fractures |= bone;
                        // Preserve legacy neurological and limb responses without a second tissue charge.
                        switch (bone)
                        {
                            case BoneFractureFlags.CervicalVertebrae: path.Organs |= AnatomicalOrgan.CervicalSpine; break;
                            case BoneFractureFlags.ThoracicVertebrae: path.Organs |= AnatomicalOrgan.ThoracicSpine; break;
                            case BoneFractureFlags.LumbarVertebrae: path.Organs |= AnatomicalOrgan.LumbarSpine; break;
                            case BoneFractureFlags.JawMandible: path.Organs |= AnatomicalOrgan.Jaw; break;
                            case BoneFractureFlags.PelvicGirdle: path.Organs |= AnatomicalOrgan.PelvisBone; break;
                            case BoneFractureFlags.LeftHumerusForearm:
                            case BoneFractureFlags.RightHumerusForearm: path.Organs |= AnatomicalOrgan.ArmShoulderBone; break;
                            case BoneFractureFlags.LeftFemurShaft:
                            case BoneFractureFlags.RightFemurShaft: path.Organs |= AnatomicalOrgan.FemurOrKnee; break;
                        }
                    }
                    remaining -= spec.PenetrationCost;
                    if (remaining <= 0f) return path;
                }

                while (organs != 0)
                {
                    var organ = (AnatomicalOrgan)((int)organs & -(int)organs);
                    organs &= ~organ;
                    if (path.FirstOrgan == 0)
                    {
                        path.FirstOrgan = organ;
                        path.OrganFirst = path.FirstBone == 0;
                    }
                    path.Organs |= organ;
                    remaining -= ForOrgan(organ).PenetrationCost;
                    if (remaining <= 0f) return path;
                }
            }
            path.Stopped = false;
            return path;
        }

        public static TissueSpec ForKind(TissueKind kind)
        {
            switch (kind)
            {
                case TissueKind.SoftFlesh:
                    return new TissueSpec
                    {
                        Kind = TissueKind.SoftFlesh,
                        PenetrationCost = 0.42f,
                        ImpulseMultiplier = 0.85f,
                        BoneDeflectionMaxDeg = 0f,
                        DeflectionGlanceThreshold = 0f,
                        MinEnergyToFracture = 999f,
                        Bleed = new BleedProfile
                        {
                            BaseRateMlPerSec = 4.5f,
                            ArterialPulseFactor = 0.05f,
                            IsArterial = false,
                            IsInternal = false,
                            WallSplatterMultiplier = 1.0f
                        }
                    };

                case TissueKind.DenseOrgan:
                    return new TissueSpec
                    {
                        Kind = TissueKind.DenseOrgan,
                        PenetrationCost = 0.58f,
                        ImpulseMultiplier = 0.96f,
                        BoneDeflectionMaxDeg = 0f,
                        DeflectionGlanceThreshold = 0f,
                        MinEnergyToFracture = 999f,
                        Bleed = new BleedProfile
                        {
                            BaseRateMlPerSec = 16.0f,
                            ArterialPulseFactor = 0.25f,
                            IsArterial = false,
                            IsInternal = true,
                            WallSplatterMultiplier = 1.35f
                        }
                    };

                case TissueKind.VitalOrgan:
                    return new TissueSpec
                    {
                        Kind = TissueKind.VitalOrgan,
                        PenetrationCost = 0.65f,
                        ImpulseMultiplier = 1.05f,
                        BoneDeflectionMaxDeg = 0f,
                        DeflectionGlanceThreshold = 0f,
                        MinEnergyToFracture = 999f,
                        Bleed = new BleedProfile
                        {
                            BaseRateMlPerSec = 32.0f,
                            ArterialPulseFactor = 0.72f,
                            IsArterial = true,
                            IsInternal = true,
                            WallSplatterMultiplier = 1.75f
                        }
                    };

                case TissueKind.MajorVessel:
                    return new TissueSpec
                    {
                        Kind = TissueKind.MajorVessel,
                        PenetrationCost = 0.28f,
                        ImpulseMultiplier = 0.80f,
                        BoneDeflectionMaxDeg = 0f,
                        DeflectionGlanceThreshold = 0f,
                        MinEnergyToFracture = 999f,
                        Bleed = new BleedProfile
                        {
                            BaseRateMlPerSec = 52.0f,
                            ArterialPulseFactor = 1.0f,
                            IsArterial = true,
                            IsInternal = false,
                            WallSplatterMultiplier = 2.15f
                        }
                    };

                case TissueKind.CorticalBone:
                    return new TissueSpec
                    {
                        Kind = TissueKind.CorticalBone,
                        PenetrationCost = 0.92f,
                        ImpulseMultiplier = 1.38f,
                        BoneDeflectionMaxDeg = 16.5f,
                        DeflectionGlanceThreshold = 0.65f,
                        MinEnergyToFracture = 0.55f,
                        Bleed = new BleedProfile
                        {
                            BaseRateMlPerSec = 9.0f,
                            ArterialPulseFactor = 0.12f,
                            IsArterial = false,
                            IsInternal = false,
                            WallSplatterMultiplier = 1.25f
                        }
                    };

                case TissueKind.SkullBone:
                    return new TissueSpec
                    {
                        Kind = TissueKind.SkullBone,
                        PenetrationCost = 1.05f,
                        ImpulseMultiplier = 1.48f,
                        BoneDeflectionMaxDeg = 22.0f,
                        DeflectionGlanceThreshold = 0.70f,
                        MinEnergyToFracture = 0.62f,
                        Bleed = new BleedProfile
                        {
                            BaseRateMlPerSec = 14.0f,
                            ArterialPulseFactor = 0.30f,
                            IsArterial = true,
                            IsInternal = false,
                            WallSplatterMultiplier = 1.65f
                        }
                    };

                case TissueKind.SpinalColumn:
                    return new TissueSpec
                    {
                        Kind = TissueKind.SpinalColumn,
                        PenetrationCost = 1.18f,
                        ImpulseMultiplier = 1.42f,
                        BoneDeflectionMaxDeg = 14.0f,
                        DeflectionGlanceThreshold = 0.60f,
                        MinEnergyToFracture = 0.58f,
                        Bleed = new BleedProfile
                        {
                            BaseRateMlPerSec = 11.0f,
                            ArterialPulseFactor = 0.15f,
                            IsArterial = false,
                            IsInternal = true,
                            WallSplatterMultiplier = 1.20f
                        }
                    };

                case TissueKind.JointCartilage:
                    return new TissueSpec
                    {
                        Kind = TissueKind.JointCartilage,
                        PenetrationCost = 0.74f,
                        ImpulseMultiplier = 1.28f,
                        BoneDeflectionMaxDeg = 12.0f,
                        DeflectionGlanceThreshold = 0.58f,
                        MinEnergyToFracture = 0.48f,
                        Bleed = new BleedProfile
                        {
                            BaseRateMlPerSec = 8.0f,
                            ArterialPulseFactor = 0.10f,
                            IsArterial = false,
                            IsInternal = false,
                            WallSplatterMultiplier = 1.15f
                        }
                    };

                default:
                    return ForKind(TissueKind.SoftFlesh);
            }
        }

        public static TissueSpec ForOrgan(AnatomicalOrgan organ)
        {
            switch (organ)
            {
                case AnatomicalOrgan.Heart:
                case AnatomicalOrgan.Brain:
                    return ForKind(TissueKind.VitalOrgan);
                case AnatomicalOrgan.Aorta:
                {
                    var spec = ForKind(TissueKind.MajorVessel);
                    spec.Bleed.BaseRateMlPerSec = 68.0f;
                    spec.Bleed.IsInternal = true;
                    spec.Bleed.WallSplatterMultiplier = 2.35f;
                    return spec;
                }
                case AnatomicalOrgan.CarotidArtery:
                {
                    var spec = ForKind(TissueKind.MajorVessel);
                    spec.Bleed.BaseRateMlPerSec = 58.0f;
                    spec.Bleed.WallSplatterMultiplier = 2.25f;
                    return spec;
                }
                case AnatomicalOrgan.FemoralArtery:
                {
                    var spec = ForKind(TissueKind.MajorVessel);
                    spec.Bleed.BaseRateMlPerSec = 48.0f;
                    spec.Bleed.WallSplatterMultiplier = 2.05f;
                    return spec;
                }
                case AnatomicalOrgan.BrachialArtery:
                {
                    var spec = ForKind(TissueKind.MajorVessel);
                    spec.Bleed.BaseRateMlPerSec = 34.0f;
                    spec.Bleed.WallSplatterMultiplier = 1.80f;
                    return spec;
                }
                case AnatomicalOrgan.SubclavianArtery:
                {
                    var spec = ForKind(TissueKind.MajorVessel);
                    spec.Bleed.BaseRateMlPerSec = 56.0f;
                    spec.Bleed.WallSplatterMultiplier = 2.20f;
                    return spec;
                }
                case AnatomicalOrgan.IliacArtery:
                {
                    var spec = ForKind(TissueKind.MajorVessel);
                    spec.Bleed.BaseRateMlPerSec = 58.0f;
                    spec.Bleed.IsInternal = true;
                    spec.Bleed.WallSplatterMultiplier = 2.15f;
                    return spec;
                }
                case AnatomicalOrgan.PoplitealArtery:
                {
                    var spec = ForKind(TissueKind.MajorVessel);
                    spec.Bleed.BaseRateMlPerSec = 42.0f;
                    spec.Bleed.WallSplatterMultiplier = 1.95f;
                    return spec;
                }
                case AnatomicalOrgan.RadialArtery:
                {
                    var spec = ForKind(TissueKind.MajorVessel);
                    spec.Bleed.BaseRateMlPerSec = 26.0f;
                    spec.Bleed.WallSplatterMultiplier = 1.65f;
                    return spec;
                }
                case AnatomicalOrgan.VenaCava:
                {
                    var spec = ForKind(TissueKind.MajorVessel);
                    spec.Bleed.BaseRateMlPerSec = 54.0f;
                    spec.Bleed.IsArterial = false;
                    spec.Bleed.IsInternal = true;
                    spec.Bleed.ArterialPulseFactor = 0.25f;
                    spec.Bleed.WallSplatterMultiplier = 1.85f;
                    return spec;
                }
                case AnatomicalOrgan.LeftLung:
                case AnatomicalOrgan.RightLung:
                case AnatomicalOrgan.Trachea:
                case AnatomicalOrgan.Diaphragm:
                {
                    var spec = ForKind(TissueKind.DenseOrgan);
                    spec.PenetrationCost = 0.44f; // Air-filled lungs resist less than liver
                    spec.Bleed.BaseRateMlPerSec = 18.0f;
                    spec.Bleed.WallSplatterMultiplier = 1.50f;
                    return spec;
                }
                case AnatomicalOrgan.Liver:
                case AnatomicalOrgan.Spleen:
                case AnatomicalOrgan.Kidneys:
                case AnatomicalOrgan.StomachGut:
                    return ForKind(TissueKind.DenseOrgan);
                case AnatomicalOrgan.CervicalSpine:
                case AnatomicalOrgan.ThoracicSpine:
                case AnatomicalOrgan.LumbarSpine:
                    return ForKind(TissueKind.SpinalColumn);
                case AnatomicalOrgan.PelvisBone:
                case AnatomicalOrgan.FemurOrKnee:
                case AnatomicalOrgan.ArmShoulderBone:
                case AnatomicalOrgan.Jaw:
                    return ForKind(TissueKind.CorticalBone);
                default:
                    return ForKind(TissueKind.SoftFlesh);
            }
        }

        public static TissueSpec ForBone(BoneFractureFlags bone)
        {
            if ((bone & BoneFractureFlags.SkullCranium) != 0)
                return ForKind(TissueKind.SkullBone);
            if ((bone & (BoneFractureFlags.CervicalVertebrae | BoneFractureFlags.ThoracicVertebrae | BoneFractureFlags.LumbarVertebrae)) != 0)
                return ForKind(TissueKind.SpinalColumn);
            if ((bone & (BoneFractureFlags.LeftKneeJoint | BoneFractureFlags.RightKneeJoint | BoneFractureFlags.LeftElbowJoint | BoneFractureFlags.RightElbowJoint | BoneFractureFlags.LeftAnkleJoint | BoneFractureFlags.RightAnkleJoint)) != 0)
                return ForKind(TissueKind.JointCartilage);
            if ((bone & BoneFractureFlags.RibCageSternum) != 0)
            {
                var spec = ForKind(TissueKind.CorticalBone);
                spec.PenetrationCost = 0.68f;
                spec.BoneDeflectionMaxDeg = 11.5f;
                spec.MinEnergyToFracture = 0.42f;
                return spec;
            }
            if ((bone & BoneFractureFlags.JawMandible) != 0)
            {
                var spec = ForKind(TissueKind.CorticalBone);
                spec.PenetrationCost = 0.62f;
                spec.BoneDeflectionMaxDeg = 13.0f;
                spec.MinEnergyToFracture = 0.40f;
                return spec;
            }
            return ForKind(TissueKind.CorticalBone);
        }

        public static TissueSpec ForRegionBase(AnatomicalRegion region)
        {
            var spec = ForKind(TissueKind.SoftFlesh);
            switch (region)
            {
                case AnatomicalRegion.Head:
                    spec.PenetrationCost = 0.72f;
                    spec.ImpulseMultiplier = 1.20f;
                    spec.Bleed.BaseRateMlPerSec = 14.0f;
                    spec.Bleed.WallSplatterMultiplier = 1.55f;
                    break;
                case AnatomicalRegion.Chest:
                    spec.PenetrationCost = 0.82f;
                    spec.ImpulseMultiplier = 1.05f;
                    spec.Bleed.BaseRateMlPerSec = 12.0f;
                    spec.Bleed.WallSplatterMultiplier = 1.30f;
                    break;
                case AnatomicalRegion.Pelvis:
                    spec.PenetrationCost = 0.88f;
                    spec.ImpulseMultiplier = 1.08f;
                    spec.Bleed.BaseRateMlPerSec = 11.0f;
                    spec.Bleed.WallSplatterMultiplier = 1.25f;
                    break;
                case AnatomicalRegion.Thigh:
                    spec.PenetrationCost = 0.64f;
                    spec.ImpulseMultiplier = 0.98f;
                    spec.Bleed.BaseRateMlPerSec = 9.0f;
                    spec.Bleed.WallSplatterMultiplier = 1.15f;
                    break;
                case AnatomicalRegion.UpperArm:
                case AnatomicalRegion.Shin:
                    spec.PenetrationCost = 0.46f;
                    spec.ImpulseMultiplier = 0.90f;
                    spec.Bleed.BaseRateMlPerSec = 6.5f;
                    spec.Bleed.WallSplatterMultiplier = 1.0f;
                    break;
                default: // Forearm, Hand, Foot
                    spec.PenetrationCost = 0.34f;
                    spec.ImpulseMultiplier = 0.82f;
                    spec.Bleed.BaseRateMlPerSec = 4.5f;
                    spec.Bleed.WallSplatterMultiplier = 0.85f;
                    break;
            }
            return spec;
        }
    }
}
