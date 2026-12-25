using System;

namespace DummyWarMod.Simulation
{
    /// <summary>
    /// Binary-measured DWM1 optical calibration for magnified scopes (real-world meters in mount-local space).
    /// Zero Unity dependencies so DummyWarMod.Tests can verify every optic's alignment invariants directly.
    ///
    /// Vanilla ScopeSight.Fit places the PiP "Optic" quad at (LensRear.z - 0.004f) with diameter (LensRadius * 2.04f)
    /// and places the scope camera at (LensFront.z + 0.010f).
    /// </summary>
    public readonly struct ScopeOpticalCalibration
    {
        public readonly int OpticTypeId;
        public readonly float MwpOffsetX;
        public readonly float MwpOffsetY;
        public readonly float MwpOffsetZ;
        public readonly float LensY;
        public readonly float LensRearZ;
        public readonly float LensFrontZ;
        public readonly float LensRadius;
        public readonly float BodyRearZ;
        public readonly float BodyFrontZ;
        public readonly float StudioReticleZ;

        public float OpticQuadZ => LensRearZ - 0.004f;
        public float ScopeCameraZ => LensFrontZ + 0.010f;

        /// <summary>
        /// Ensures the PiP quad sits cleanly 1..8 mm behind the rear housing rim (no occlusion, no z-fighting,
        /// no floating disc in mid-air) and the scope camera sits >= 5 mm ahead of the objective rim.
        /// </summary>
        public bool IsUnobstructedAndSeated =>
            LensRadius > 0.008f
            && LensY > 0.015f
            && OpticQuadZ < BodyRearZ - 0.001f
            && OpticQuadZ > BodyRearZ - 0.008f
            && ScopeCameraZ > BodyFrontZ + 0.005f;

        public ScopeOpticalCalibration(
            int opticTypeId,
            float mwpOffsetX,
            float mwpOffsetY,
            float mwpOffsetZ,
            float lensY,
            float lensRearZ,
            float lensFrontZ,
            float lensRadius,
            float bodyRearZ,
            float bodyFrontZ,
            float studioReticleZ)
        {
            OpticTypeId = opticTypeId;
            MwpOffsetX = mwpOffsetX;
            MwpOffsetY = mwpOffsetY;
            MwpOffsetZ = mwpOffsetZ;
            LensY = lensY;
            LensRearZ = lensRearZ;
            LensFrontZ = lensFrontZ;
            LensRadius = lensRadius;
            BodyRearZ = bodyRearZ;
            BodyFrontZ = bodyFrontZ;
            StudioReticleZ = studioReticleZ;
        }
    }

    public static class OpticCalibrationModel
    {
        // OpticType enum values match DummyWarMod.Weapons.OpticType:
        // 6=ACOG_4x, 7=Vortex_Razor_1_6x, 8=PSO1_4x, 9=Leupold_3_12x,
        // 10=Nightforce_4_16x, 11=FLIR_Thermal_2_8x, 12=NVG_1PN93_1_6x
        private static readonly ScopeOpticalCalibration[] ScopeTable =
        {
            // att_mwp_prism_scope_3x: raw lens sub[1] center (+0.0060, +0.0575), body Z=[-0.0620, +0.0620]
            new ScopeOpticalCalibration(
                opticTypeId: 6,
                mwpOffsetX: -0.0060f, mwpOffsetY: -0.0215f, mwpOffsetZ: -0.0120f,
                lensY: 0.0360f, lensRearZ: -0.0725f, lensFrontZ: 0.0560f, lensRadius: 0.0144f,
                bodyRearZ: -0.0740f, bodyFrontZ: 0.0500f, studioReticleZ: -0.0765f),

            // att_mwp_scope_4x: raw lens sub[1] center (+0.0057, +0.0631), body Z=[-0.1200, +0.1200]
            new ScopeOpticalCalibration(
                opticTypeId: 7,
                mwpOffsetX: -0.0057f, mwpOffsetY: -0.0241f, mwpOffsetZ: 0.0000f,
                lensY: 0.0390f, lensRearZ: -0.1185f, lensFrontZ: 0.1260f, lensRadius: 0.0160f,
                bodyRearZ: -0.1200f, bodyFrontZ: 0.1200f, studioReticleZ: -0.1225f),

            new ScopeOpticalCalibration(
                opticTypeId: 8,
                mwpOffsetX: -0.0057f, mwpOffsetY: -0.0241f, mwpOffsetZ: 0.0000f,
                lensY: 0.0390f, lensRearZ: -0.1185f, lensFrontZ: 0.1260f, lensRadius: 0.0160f,
                bodyRearZ: -0.1200f, bodyFrontZ: 0.1200f, studioReticleZ: -0.1225f),

            // att_mwp_scope_8x: raw lens sub[1] center (+0.0048, +0.0744), body Z=[-0.1850, +0.1850]
            new ScopeOpticalCalibration(
                opticTypeId: 9,
                mwpOffsetX: -0.0048f, mwpOffsetY: -0.0294f, mwpOffsetZ: -0.0250f,
                lensY: 0.0450f, lensRearZ: -0.2085f, lensFrontZ: 0.1660f, lensRadius: 0.0196f,
                bodyRearZ: -0.2100f, bodyFrontZ: 0.1600f, studioReticleZ: -0.2125f),

            new ScopeOpticalCalibration(
                opticTypeId: 10,
                mwpOffsetX: -0.0048f, mwpOffsetY: -0.0294f, mwpOffsetZ: -0.0250f,
                lensY: 0.0450f, lensRearZ: -0.2085f, lensFrontZ: 0.1660f, lensRadius: 0.0196f,
                bodyRearZ: -0.2100f, bodyFrontZ: 0.1600f, studioReticleZ: -0.2125f),

            // att_mwp_thermal_sight: raw rear lens sub[3] center (0.0000, +0.0480), body Z=[-0.0711, +0.0705]
            new ScopeOpticalCalibration(
                opticTypeId: 11,
                mwpOffsetX: 0.0000f, mwpOffsetY: -0.0070f, mwpOffsetZ: -0.0019f,
                lensY: 0.0410f, lensRearZ: -0.0715f, lensFrontZ: 0.0760f, lensRadius: 0.0182f,
                bodyRearZ: -0.0730f, bodyFrontZ: 0.0686f, studioReticleZ: -0.0755f),

            // att_mwp_night_sight: raw lens sub[1] center (+0.0051, +0.0706), mount sub[3] Y=[0, +0.0553] (center 0.0276), body Z=[-0.1050, +0.1050]
            new ScopeOpticalCalibration(
                opticTypeId: 12,
                mwpOffsetX: -0.0051f, mwpOffsetY: -0.0276f, mwpOffsetZ: 0.0000f,
                lensY: 0.0430f, lensRearZ: -0.1035f, lensFrontZ: 0.1110f, lensRadius: 0.0184f,
                bodyRearZ: -0.1050f, bodyFrontZ: 0.1050f, studioReticleZ: -0.1075f),

            // Own art (ModelArt/attachments.py) is authored at the mount, so it needs no offset.
            new ScopeOpticalCalibration(
                opticTypeId: 16,
                mwpOffsetX: 0f, mwpOffsetY: 0f, mwpOffsetZ: 0f,
                lensY: 0.0340f, lensRearZ: -0.0571f, lensFrontZ: 0.0662f, lensRadius: 0.0144f,
                bodyRearZ: -0.0586f, bodyFrontZ: 0.0602f, studioReticleZ: -0.0611f),

            new ScopeOpticalCalibration(
                opticTypeId: 17,
                mwpOffsetX: 0f, mwpOffsetY: 0f, mwpOffsetZ: 0f,
                lensY: 0.0460f, lensRearZ: -0.1691f, lensFrontZ: 0.1782f, lensRadius: 0.0182f,
                bodyRearZ: -0.1706f, bodyFrontZ: 0.1722f, studioReticleZ: -0.1731f)
        };

        // Raw X centers of the DWM1 lens submeshes before MwpOffsetX compensation (used for invariant checks).
        public static float GetRawLensCenterX(int opticTypeId)
        {
            switch (opticTypeId)
            {
                case 6: return 0.0060f;
                case 7:
                case 8: return 0.0057f;
                case 9:
                case 10: return 0.0048f;
                case 11: return 0.0000f;
                case 12: return 0.0051f;
                default: return 0.0f;
            }
        }

        public static float GetAlignedLensCenterX(in ScopeOpticalCalibration cal)
        {
            return GetRawLensCenterX(cal.OpticTypeId) + cal.MwpOffsetX;
        }

        public static bool TryGetScopeCalibration(int opticTypeId, out ScopeOpticalCalibration calibration)
        {
            for (int i = 0; i < ScopeTable.Length; i++)
            {
                if (ScopeTable[i].OpticTypeId == opticTypeId)
                {
                    calibration = ScopeTable[i];
                    return true;
                }
            }
            calibration = default;
            return false;
        }

        public static ScopeOpticalCalibration[] GetAllScopeCalibrations()
        {
            var copy = new ScopeOpticalCalibration[ScopeTable.Length];
            Array.Copy(ScopeTable, copy, ScopeTable.Length);
            return copy;
        }
    }
}
