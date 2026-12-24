using System;

namespace DummyWarMod.Simulation
{
    public struct LeanTuning
    {
        public bool Enabled;
        public bool ToggleMode;
        public float SpeedMultiplier;
        public float DepthMultiplier;

        public static LeanTuning Default => new LeanTuning
        {
            Enabled = true,
            ToggleMode = false,
            SpeedMultiplier = 1.0f,
            DepthMultiplier = 1.0f
        };
    }

    public struct LeanInputState
    {
        public float ManualAxis;
        public bool PressedLeft;
        public bool PressedRight;
        public float AutoCoverLean;
        public bool IsSprinting;
        public bool IsProne;
        public bool InVehicle;
        public bool IsAlive;
    }

    public struct LeanStepResult
    {
        public float LeanValue;
        public int ToggledSide;
        public float TargetLean;
        public float CameraTotalRollDeg;
        public float ChestExtraRollDeg;
        public float FirstPersonLateralOffsetM;
        public float FirstPersonDropOffsetM;
        public float AdsLateralOffsetM;
        public float AdsDropOffsetM;
        public float ThirdPersonShoulderX;
    }

    /// <summary>
    /// Pure-logic kinematics and state resolver for enhanced tactical leaning (Q/E).
    /// Eliminates the vanilla double-smoothing lag (4/s -> 4/s), deepens torso roll &amp; camera peek
    /// safely within RagdollBody/BalanceError tolerances, supports Hold &amp; Toggle modes,
    /// and scales anti-sway damping so standing stabilization never fights leaning.
    /// Zero UnityEngine dependencies so it is 100% unit-testable.
    /// </summary>
    public static class TacticalLeanModel
    {
        public const float VanillaCameraRate = 4.0f;
        public const float BaseCameraEnterRate = 11.5f;
        public const float BaseCameraReturnRate = 13.0f;
        public const float BaseBodyPlayerRate = 14.5f;
        public const float BaseBodyAiRate = 6.5f;

        public const float VanillaChestRollDeg = 17.0f;
        public const float BaseTargetChestRollDeg = 30.0f;
        public const float MaxSafeChestRollDeg = 36.0f;

        public const float VanillaCameraRollDeg = 7.0f;
        public const float BaseCameraRollDeg = 14.0f;
        public const float MaxCameraRollDeg = 19.0f;

        public const float BaseFirstPersonLateralM = 0.24f;
        public const float MaxFirstPersonLateralM = 0.34f;
        public const float BaseFirstPersonDropM = 0.032f;

        public const float BaseAdsLateralM = 0.12f;
        public const float MaxAdsLateralM = 0.17f;
        public const float BaseAdsDropM = 0.008f;

        public const float PlayerChestAngularYLimitDeg = 52.0f;
        public const float PlayerChestAngularZLimitDeg = 54.0f;
        public const float AiChestAngularYLimitDeg = 46.0f;
        public const float AiChestAngularZLimitDeg = 48.0f;

        public const float SmoothOutBand = 0.18f;
        public const float SmoothOutMinFactor = 0.45f;

        public const float DefaultThirdPersonBaseX = 0.55f;

        public static int ResolveToggleSide(int currentSide, bool pressedLeft, bool pressedRight, bool forceReset)
        {
            if (forceReset) return 0;
            if (pressedLeft && !pressedRight) return currentSide == -1 ? 0 : -1;
            if (pressedRight && !pressedLeft) return currentSide == 1 ? 0 : 1;
            return currentSide < -1 ? -1 : (currentSide > 1 ? 1 : currentSide);
        }

        public static LeanStepResult StepCameraLean(
            float currentLean,
            int currentToggledSide,
            in LeanInputState input,
            in LeanTuning tuning,
            float dt)
        {
            float safeCurrent = SimMath.Clamp(SimMath.Sanitize(currentLean), -1f, 1f);
            float safeDt = SimMath.Clamp(SimMath.Sanitize(dt), 0f, 0.1f);
            float speed = SimMath.Clamp(SimMath.Sanitize(tuning.SpeedMultiplier, 1f), 0.5f, 2.0f);
            float depth = SimMath.Clamp(SimMath.Sanitize(tuning.DepthMultiplier, 1f), 0.5f, 1.4f);
            float autoLean = SimMath.Clamp(SimMath.Sanitize(input.AutoCoverLean), -1f, 1f);
            float manualAxis = SimMath.Clamp(SimMath.Sanitize(input.ManualAxis), -1f, 1f);

            bool forceReset = !input.IsAlive || input.InVehicle || input.IsProne || input.IsSprinting;

            int newSide;
            float target;
            if (tuning.Enabled && tuning.ToggleMode)
            {
                newSide = ResolveToggleSide(currentToggledSide, input.PressedLeft, input.PressedRight, forceReset);
                if (newSide != 0)
                    target = (float)newSide;
                else
                    target = forceReset ? 0f : autoLean;
            }
            else
            {
                newSide = 0;
                if (forceReset)
                    target = 0f;
                else if (Math.Abs(manualAxis) > 0.01f)
                    target = manualAxis;
                else
                    target = autoLean;
            }

            float nextLean;
            if (!tuning.Enabled)
            {
                nextLean = MoveTowards(safeCurrent, target, safeDt * VanillaCameraRate);
                return new LeanStepResult
                {
                    LeanValue = nextLean,
                    ToggledSide = 0,
                    TargetLean = target,
                    CameraTotalRollDeg = VanillaCameraRollDeg,
                    ChestExtraRollDeg = 0f,
                    FirstPersonLateralOffsetM = 0f,
                    FirstPersonDropOffsetM = 0f,
                    AdsLateralOffsetM = 0f,
                    AdsDropOffsetM = 0f,
                    ThirdPersonShoulderX = DefaultThirdPersonBaseX
                };
            }

            float rate;
            if (target * safeCurrent < -0.001f)
            {
                rate = BaseCameraReturnRate * speed * 1.15f;
            }
            else if (Math.Abs(target) < Math.Abs(safeCurrent) || Math.Abs(target) < 0.001f)
            {
                rate = BaseCameraReturnRate * speed;
            }
            else
            {
                rate = BaseCameraEnterRate * speed;
            }

            nextLean = SmoothApproach(safeCurrent, target, rate, safeDt);

            float camRollDeg = SimMath.Clamp(BaseCameraRollDeg * depth, VanillaCameraRollDeg, MaxCameraRollDeg);
            float extraChestDeg = ComputeExtraChestRollDeg(nextLean, depth);
            float latOffset = SimMath.Clamp(nextLean * BaseFirstPersonLateralM * depth, -MaxFirstPersonLateralM, MaxFirstPersonLateralM);
            float dropOffset = Math.Abs(nextLean) * BaseFirstPersonDropM * depth;
            float adsLatOffset = SimMath.Clamp(nextLean * BaseAdsLateralM * depth, -MaxAdsLateralM, MaxAdsLateralM);
            float adsDropOffset = Math.Abs(nextLean) * BaseAdsDropM * depth;
            float thirdPersonX = ComputeThirdPersonShoulderX(DefaultThirdPersonBaseX, nextLean, depth);

            return new LeanStepResult
            {
                LeanValue = nextLean,
                ToggledSide = newSide,
                TargetLean = target,
                CameraTotalRollDeg = camRollDeg,
                ChestExtraRollDeg = extraChestDeg,
                FirstPersonLateralOffsetM = latOffset,
                FirstPersonDropOffsetM = dropOffset,
                AdsLateralOffsetM = adsLatOffset,
                AdsDropOffsetM = adsDropOffset,
                ThirdPersonShoulderX = thirdPersonX
            };
        }

        public static float StepBodyLean(
            float currentBodyLean,
            float targetOrdersLean,
            bool isPlayer,
            in LeanTuning tuning,
            float dt)
        {
            float safeCurrent = SimMath.Clamp(SimMath.Sanitize(currentBodyLean), -1f, 1f);
            float safeTarget = SimMath.Clamp(SimMath.Sanitize(targetOrdersLean), -1f, 1f);
            float safeDt = SimMath.Clamp(SimMath.Sanitize(dt), 0f, 0.1f);
            if (!tuning.Enabled)
                return MoveTowards(safeCurrent, safeTarget, safeDt * VanillaCameraRate);

            float speed = SimMath.Clamp(SimMath.Sanitize(tuning.SpeedMultiplier, 1f), 0.5f, 2.0f);
            float rate = isPlayer ? BaseBodyPlayerRate * speed : BaseBodyAiRate;
            return SmoothApproach(safeCurrent, safeTarget, rate, safeDt);
        }

        public static float ComputePreVanillaBodyLean(float currentBodyLean, float desiredBodyLean, float targetOrdersLean, float dt)
        {
            float safeCur = SimMath.Clamp(SimMath.Sanitize(currentBodyLean), -1f, 1f);
            float safeDesired = SimMath.Clamp(SimMath.Sanitize(desiredBodyLean), -1f, 1f);
            float safeTarget = SimMath.Clamp(SimMath.Sanitize(targetOrdersLean), -1f, 1f);
            float safeDt = SimMath.Clamp(SimMath.Sanitize(dt), 0f, 0.1f);
            float vanillaStep = safeDt * VanillaCameraRate;
            // Vanilla will execute MoveTowards(pre, safeTarget, vanillaStep).
            // If safeDesired already reached safeTarget, returning safeDesired makes vanilla a no-op.
            if (Math.Abs(safeTarget - safeDesired) <= 1e-5f) return safeDesired;
            // Otherwise back off from safeDesired toward safeCur by at most vanillaStep so vanilla lands on safeDesired.
            float signToTarget = safeTarget > safeDesired ? 1f : -1f;
            float backed = safeDesired - signToTarget * vanillaStep;
            // Never back past safeCur in the wrong direction.
            if (signToTarget > 0f && backed < safeCur) return safeCur;
            if (signToTarget < 0f && backed > safeCur) return safeCur;
            return SimMath.Clamp(backed, -1f, 1f);
        }

        public static float ComputeExtraChestRollDeg(float lean, float depthMultiplier)
        {
            float safeLean = SimMath.Clamp(SimMath.Sanitize(lean), -1f, 1f);
            float safeDepth = SimMath.Clamp(SimMath.Sanitize(depthMultiplier, 1f), 0.5f, 1.4f);
            float targetMax = SimMath.Clamp(
                VanillaChestRollDeg + (BaseTargetChestRollDeg - VanillaChestRollDeg) * safeDepth,
                VanillaChestRollDeg,
                MaxSafeChestRollDeg);
            return safeLean * (targetMax - VanillaChestRollDeg);
        }

        public static float ComputeThirdPersonShoulderX(float baseOffsetX, float lean, float depthMultiplier)
        {
            float safeBase = SimMath.Sanitize(baseOffsetX, DefaultThirdPersonBaseX);
            float absBase = Math.Abs(safeBase);
            float safeLean = SimMath.Clamp(SimMath.Sanitize(lean), -1f, 1f);
            float safeDepth = SimMath.Clamp(SimMath.Sanitize(depthMultiplier, 1f), 0.5f, 1.4f);

            if (safeLean >= 0f)
            {
                float rightTarget = safeBase + 0.38f * safeDepth;
                return safeBase + (rightTarget - safeBase) * safeLean;
            }
            else
            {
                float t = -safeLean;
                float leftTarget = -(absBase + 0.25f * safeDepth);
                return safeBase + (leftTarget - safeBase) * t;
            }
        }

        public static float ComputeAntiSwayDampScale(float currentBodyLean, float targetOrdersLean)
        {
            float safeCur = SimMath.Clamp(SimMath.Sanitize(currentBodyLean), -1f, 1f);
            float safeTgt = SimMath.Clamp(SimMath.Sanitize(targetOrdersLean), -1f, 1f);
            if (Math.Abs(safeTgt - safeCur) > 0.04f) return 0.15f;
            return 1.0f;
        }

        private static float SmoothApproach(float current, float target, float rate, float dt)
        {
            float diff = target - current;
            float absDiff = Math.Abs(diff);
            if (absDiff <= 1e-6f || rate <= 0f || dt <= 0f) return current;
            float t = SimMath.Clamp(absDiff / SmoothOutBand, 0f, 1f);
            float factor = SmoothOutMinFactor + (1f - SmoothOutMinFactor) * t;
            float maxDelta = dt * rate * factor;
            if (absDiff <= maxDelta) return target;
            return current + (diff > 0f ? maxDelta : -maxDelta);
        }

        private static float MoveTowards(float current, float target, float maxDelta)
        {
            if (maxDelta <= 0f) return current;
            float diff = target - current;
            if (Math.Abs(diff) <= maxDelta) return target;
            return current + (diff > 0f ? maxDelta : -maxDelta);
        }
    }
}
