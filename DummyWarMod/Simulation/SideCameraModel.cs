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

    public struct RearViewHoldState
    {
        public bool KeyPending;
        public float HeldSec;
        public bool Active;
        public float Blend01;
    }

    public struct RearViewInput
    {
        public bool Enabled;
        public bool IsThirdPersonAllowed;
        public bool MenuOrUiBlocking;
        public bool AltHeld;
        public bool KeyDown;
        public bool KeyHeld;
        public bool AimOrFirePressed;
        public bool ViewSwitchPressed;
        public float DeltaSec;
    }

    public struct RearViewStepOutput
    {
        public bool Active;
        public float Blend01;
        public bool SuppressVanillaRestDown;
        public bool EmitShortTapRest;
    }

    public struct RearViewPose
    {
        public float RearYawDeg;
        public float RearPitchDeg;
        public float RightOffsetM;
        public float UpOffsetM;
        public float BackDistanceM;
    }

    /// <summary>
    /// Pure-logic state machine for Hold-C 3rd-person Rear-View ("rear-view mirror").
    /// Short tap C (&lt;0.20s) preserves vanilla weapon rest; hold C (&gt;=0.20s) looks 180 deg behind
    /// while WASD continues moving forward and mouse still steers movement heading.
    /// Aim/Fire/V/UI immediately snaps back forward. Zero UnityEngine dependencies.
    /// </summary>
    public static class RearViewCameraModel
    {
        public const float HoldThresholdSec = 0.20f;
        public const float BlendInSpeed = 10.0f;
        public const float BlendOutSpeed = 14.0f;

        public static RearViewStepOutput Step(ref RearViewHoldState state, in RearViewInput input)
        {
            float dt = SimMath.Clamp(SimMath.Sanitize(input.DeltaSec), 0f, 0.25f);
            state.HeldSec = SimMath.Clamp(SimMath.Sanitize(state.HeldSec), 0f, 10f);
            state.Blend01 = SimMath.Clamp01(SimMath.Sanitize(state.Blend01));

            if (!input.Enabled || input.AltHeld || !input.IsThirdPersonAllowed || input.MenuOrUiBlocking)
            {
                state = default;
                return default;
            }

            if (input.AimOrFirePressed || input.ViewSwitchPressed)
            {
                state = default;
                return default;
            }

            bool suppressRest = false;
            bool emitShortTap = false;

            if (input.KeyDown)
            {
                state.KeyPending = true;
                state.HeldSec = 0f;
                suppressRest = true;
            }

            if (state.KeyPending && input.KeyHeld)
            {
                state.HeldSec = SimMath.Min(10f, state.HeldSec + dt);
                suppressRest = true;
                if (state.HeldSec >= HoldThresholdSec)
                {
                    state.Active = true;
                }
            }
            else if (!input.KeyHeld)
            {
                if (state.KeyPending && !state.Active && state.HeldSec < HoldThresholdSec)
                {
                    emitShortTap = true;
                }
                state.KeyPending = false;
                state.HeldSec = 0f;
                state.Active = false;
            }

            float target = state.Active ? 1f : 0f;
            float speed = state.Active ? BlendInSpeed : BlendOutSpeed;
            if (state.Blend01 < target)
                state.Blend01 = SimMath.Min(target, state.Blend01 + speed * dt);
            else if (state.Blend01 > target)
                state.Blend01 = SimMath.Max(target, state.Blend01 - speed * dt);

            return new RearViewStepOutput
            {
                Active = state.Active,
                Blend01 = state.Blend01,
                SuppressVanillaRestDown = suppressRest,
                EmitShortTapRest = emitShortTap
            };
        }

        public static RearViewPose ComputeRearPose(float camYawDeg, float camPitchDeg, bool inVehicle)
        {
            float yaw = SimMath.Sanitize(camYawDeg);
            float pitch = SimMath.Sanitize(camPitchDeg);
            return new RearViewPose
            {
                RearYawDeg = yaw + 180f,
                RearPitchDeg = SimMath.Clamp(pitch * 0.45f + 6f, -15f, 28f),
                RightOffsetM = inVehicle ? 0f : -0.36f,
                UpOffsetM = inVehicle ? 0.8f : 0.42f,
                BackDistanceM = inVehicle ? 4.2f : 2.25f
            };
        }
    }
}
