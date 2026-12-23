using System;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestSoundPassWeaponBanks()
        {
            int compactLength = 0;
            foreach (bool marksman in new[] { false, true })
            {
                float[] first = CombatSoundMix.BuildReport(marksman, 0, out float firstRms);
                if (!marksman) compactLength = first.Length;
                else Assert(first.Length > compactLength, "M110 report must sustain longer than X95");
                for (int variant = 0; variant < 3; variant++)
                {
                    float[] pcm = CombatSoundMix.BuildReport(marksman, variant, out float rms);
                    Assert(pcm[0] == 0f && pcm[pcm.Length - 1] == 0f, "Report edges must not click");
                    double sum = 0;
                    bool differs = false;
                    for (int i = 0; i < pcm.Length; i++)
                    {
                        Assert(Math.Abs(pcm[i]) < 0.87f, "Nonfinite or clipped generated shot");
                        sum += pcm[i] * pcm[i];
                        differs |= first[i] != pcm[i];
                    }
                    Assert(differs == (variant != 0), "Shot variants must be distinct and repeatable");
                    Assert(firstRms > 0.01f && Math.Abs(Math.Sqrt(sum / pcm.Length) - rms) < 0.00001,
                        "Calibration must use the actual rendered PCM");
                }
            }

            var env = AtmosphereWeatherModel.EvaluateAcoustics(false, 0);
            var rifle = TacticalAudioModel.GetWeaponLoudnessProfile("x95", false, false, false, false, 850f, 0.00402f);
            var dmr = TacticalAudioModel.GetWeaponLoudnessProfile("m110", false, false, true, false, 790f, 0.0113f);
            var quietRifle = TacticalAudioModel.GetWeaponLoudnessProfile("x95", false, false, false, true, 850f, 0.00402f);
            var quietDmr = TacticalAudioModel.GetWeaponLoudnessProfile("m110", false, false, true, true, 790f, 0.0113f);
            Assert(dmr.TargetShotGain > rifle.TargetShotGain && dmr.TailPitch < rifle.TailPitch
                && dmr.MaxAudibleRangeM > rifle.MaxAudibleRangeM, "M110 must carry farther with a lower, longer tail");
            Assert(quietDmr.TailStrength > quietRifle.TailStrength && quietDmr.TailStrength < rifle.TailStrength
                && quietDmr.HasSupersonicCrack && quietRifle.HasSupersonicCrack, "Suppression should soften both distinct reports, not erase the pass");
            var single = TacticalAudioModel.EvaluateGunshotLayers(2f, in rifle, in env, 1f, 1, 24f, true);
            var burst = TacticalAudioModel.EvaluateGunshotLayers(2f, in rifle, in env, 0.08f, 5, 24f, true);
            Assert(burst.TailGain < single.TailGain && burst.ClosePunchGain == single.ClosePunchGain,
                "Automatic fire should reduce accumulated tails, not lose shot events");
        }

        private static void TestSoundPassSpatialMix()
        {
            var ear = SimVec3.Zero;
            var right = new SimVec3(1f, 0f, 0f);
            var pass = BulletAcousticModel.EvaluateFlyby(new SimVec3(1f, 0f, -5f), right, ear, right, 810f, 0.004f);
            var next = BulletAcousticModel.EvaluateFlyby(right, new SimVec3(1f, 0f, 5f), ear, right, 810f, 0.004f);
            Assert(pass.StereoPan > 0f && pass.IsNearEarSnap && next.Kind == BulletPassKind.None,
                "A segment-boundary pass should sound once on the right");
            var left = BulletAcousticModel.EvaluateFlyby(new SimVec3(-1f, 0f, -5f), new SimVec3(-1f, 0f, 5f), ear, right, 810f, 0.004f);
            Assert(left.StereoPan < 0f && left.Volume01 == pass.Volume01, "Mirrored flyby must preserve level");
            float crack = CombatSoundMix.FlybyGain(1f, 0.96f, true, out float snap);
            Assert(snap > 0f && crack > snap && crack + snap <= 0.901f, "Near-ear layers must share peak headroom");
            Assert(BulletAcousticModel.EvaluateRicochetVolume(4f, 350f, true) > BulletAcousticModel.EvaluateRicochetVolume(4f, 95f, true)
                && BulletAcousticModel.EvaluateRicochetVolume(32f, 350f, true) == 0f, "Ricochet must decay with speed and range");
            Assert(Math.Abs(CombatSoundMix.EchoDelay(12f, 56.6f, 50f) - 0.2f) < 0.001f, "Echo should use both path legs");
            var blast = TacticalAudioModel.EvaluateExplosionLayers(0f, 30f, true);
            Assert(blast.ClosePunchGain * 0.68f + blast.DistantRumbleGain * 0.74f < 0.95f,
                "Close blast should leave headroom even with simultaneous rumble");
        }

        private static void TestSoundPassEventBudget()
        {
            var events = new SoundEventWindow(2, 0.04f, 0.5f);
            Assert(events.Admit(0f, SimVec3.Zero) && !events.Admit(0.01f, new SimVec3(0.1f, 0f, 0f)),
                "Duplicate event at the same point must be suppressed even on the first frame");
            Assert(events.Admit(0.01f, SimVec3.Forward) && !events.Admit(0.02f, SimVec3.Up), "Allow separate sources up to the budget");
            Assert(events.Admit(0.045f, SimVec3.Zero) && !events.Admit(0.045f, SimVec3.Forward), "Only expired entries may be recycled");
            events.Clear();
            Assert(events.Admit(0f, SimVec3.Zero), "Scene changes must reset cooldowns");
            var env = AtmosphereWeatherModel.EvaluateAcoustics(false, 0);
            FootstepAudioPlan Step(FootstepSurfaceKind surface, float d) =>
                TacticalAudioModel.EvaluateFootstep(surface, 3f, 0f, d, 8f, false, false, true, false, env, false);
            Assert(Step(FootstepSurfaceKind.Metal, 3f).FootGain01 > Step(FootstepSurfaceKind.Grass, 3f).FootGain01
                && Step(FootstepSurfaceKind.Metal, 22f).FootGain01 == 0f, "Material and range cues should remain audible");
            Assert(CombatSoundMix.MaskingGain(AudioBusPriority.FarShotOrTail, 0.2f) < 0.7f
                && CombatSoundMix.MaskingGain(AudioBusPriority.FarShotOrTail, 0f) == 1f
                && CombatSoundMix.MaskingGain(AudioBusPriority.FootstepOrFoley, 0.2f) == 1f,
                "Duck distant tails during movement and speech only, never the close step itself");
        }
    }
}
