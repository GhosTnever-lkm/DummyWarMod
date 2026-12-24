using System;

namespace DummyWarMod.Simulation
{
    public enum TacticalCameraViewMode
    {
        ThirdPerson = 0,
        FirstPerson = 1,
        HelmetCam = 2,
        SideCam = 3,
        GunCam = 4
    }

    public struct SideCameraPose
    {
        public float RightM;
        public float UpM;
        public float ForwardM;
        public float FovDeg;
        public float RollDeg;
    }

    /// <summary>
    /// Pure-logic pose and cycle resolver for the cinematic Side Shoulder Camera (SideCam).
    /// Frames the rifle buttstock, receiver, magazine, barrel, and sleeve cleanly from the side
    /// with crisp wide-angle FOV (94 deg hip -> 72 deg aim zoom), left/right swapping (Alt+V),
    /// and seamless lean (Q/E) integration. Zero UnityEngine dependencies.
    /// </summary>
    public static class SideCameraModel
    {
        public const float HipFovDeg = 94.0f;
        public const float AimFovDeg = 72.0f;

        public const float HipSideOffsetM = 0.25f;
        public const float AimSideOffsetM = 0.20f;
        public const float HipUpOffsetM = 0.02f;
        public const float AimUpOffsetM = 0.01f;
        public const float HipForwardOffsetM = -0.06f;
        public const float AimForwardOffsetM = 0.02f;

        public const float LeanRollScaleDeg = 12.0f;
        public const float LeanExtraLateralM = 0.20f;
        public const float LeanDropM = 0.028f;

        public static int NormalizeSide(int sideSign) => sideSign < 0 ? -1 : 1;

        public static int ToggleSide(int currentSide) => NormalizeSide(currentSide) > 0 ? -1 : 1;

        public static TacticalCameraViewMode NextViewMode(
            TacticalCameraViewMode current,
            bool helmetCamEnabled,
            bool sideCamEnabled,
            bool gunCamEnabled,
            bool hasRifle)
        {
            bool canGun = gunCamEnabled && hasRifle;
            switch (current)
            {
                case TacticalCameraViewMode.ThirdPerson:
                    return TacticalCameraViewMode.FirstPerson;
                case TacticalCameraViewMode.FirstPerson:
                    if (helmetCamEnabled) return TacticalCameraViewMode.HelmetCam;
                    if (sideCamEnabled) return TacticalCameraViewMode.SideCam;
                    if (canGun) return TacticalCameraViewMode.GunCam;
                    return TacticalCameraViewMode.ThirdPerson;
                case TacticalCameraViewMode.HelmetCam:
                    if (sideCamEnabled) return TacticalCameraViewMode.SideCam;
                    if (canGun) return TacticalCameraViewMode.GunCam;
                    return TacticalCameraViewMode.ThirdPerson;
                case TacticalCameraViewMode.SideCam:
                    return canGun ? TacticalCameraViewMode.GunCam : TacticalCameraViewMode.ThirdPerson;
                case TacticalCameraViewMode.GunCam:
                default:
                    return TacticalCameraViewMode.ThirdPerson;
            }
        }

        public static SideCameraPose ComputePose(
            int sideSign,
            float aimBlend01,
            float lean,
            float leanDepthMultiplier,
            bool isProne)
        {
            int s = NormalizeSide(sideSign);
            float a = SimMath.Clamp(SimMath.Sanitize(aimBlend01), 0f, 1f);
            float l = SimMath.Clamp(SimMath.Sanitize(lean), -1f, 1f);
            float rawDepth = SimMath.Sanitize(leanDepthMultiplier, 1f);
            float d = SimMath.Clamp(rawDepth <= 0f ? 1f : rawDepth, 0.5f, 1.4f);

            float baseRight = s * (HipSideOffsetM + (AimSideOffsetM - HipSideOffsetM) * a);
            float baseUp = HipUpOffsetM + (AimUpOffsetM - HipUpOffsetM) * a;
            float baseFwd = HipForwardOffsetM + (AimForwardOffsetM - HipForwardOffsetM) * a;

            if (isProne)
            {
                baseUp += 0.04f;
                baseFwd -= 0.02f;
            }

            float leanLat = l * LeanExtraLateralM * d;
            float leanDrop = Math.Abs(l) * LeanDropM * d;
            float fov = HipFovDeg + (AimFovDeg - HipFovDeg) * a;
            float roll = -l * SimMath.Clamp(LeanRollScaleDeg * d, 6f, 17f);

            return new SideCameraPose
            {
                RightM = baseRight + leanLat,
                UpM = baseUp - leanDrop,
                ForwardM = baseFwd,
                FovDeg = fov,
                RollDeg = roll
            };
        }
    }
}
