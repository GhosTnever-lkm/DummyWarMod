using System;
using DummyWarMod.Simulation;

namespace DummyWarMod.Tests
{
    internal static partial class Program
    {
        private static void TestNpcVisualPresentationContracts()
        {
            TestNpcNeutralArrivalPresentation();
            TestNpcFacialPresentation();
            TestNpcChildBlinkLayers();
            TestNpcClothIdlePresentation();
        }

        private static bool NpcVisualInRange(float x, float lo, float hi)
            => !float.IsNaN(x) && !float.IsInfinity(x) && x >= lo - 0.00001f && x <= hi + 0.00001f;

        private static void TestNpcNeutralArrivalPresentation()
        {
            float firstSeedOnset = -1f;
            bool arrivalSeedsDiffer = false;
            foreach (int seed in new[] { 0, 1, 13, -1, int.MinValue, int.MaxValue })
            {
                foreach (int fps in new[] { 30, 60, 120 })
                {
                    NeutralArrivalCue a = default, b = default;
                    float dt = 1f / fps, previous = 0f;
                    bool opened = false, ended = false;
                    float onset = 0f, end = 0f, max = 0f;
                    Assert(NeutralArrivalCueModel.Step(ref a, seed, true, dt) == 0f
                        && NeutralArrivalCueModel.Step(ref b, seed, true, dt) == 0f,
                        "Neutral presentation begins at zero (no initial pop)");
                    for (int i = 1; i <= fps * 5; i++)
                    {
                        float x = NeutralArrivalCueModel.Step(ref a, seed, true, dt);
                        float y = NeutralArrivalCueModel.Step(ref b, seed, true, dt);
                        Assert(NpcVisualInRange(x, 0f, 1f) && x == y, "Neutral cue bounded and deterministic");
                        Assert(Math.Abs(x - previous) <= 10f * dt + .0001f, "Neutral cue frame-to-frame continuity");
                        if (x > 0f)
                        {
                            Assert(!ended, "Neutral arrival cue does not repeat");
                            if (!opened) onset = i * dt;
                            opened = true;
                            max = Math.Max(max, x);
                        }
                        else if (opened && !ended) { ended = true; end = i * dt; }
                        previous = x;
                    }
                    if (fps == 120)
                    {
                        if (seed == 0) firstSeedOnset = onset;
                        else if (Math.Abs(onset - firstSeedOnset) > dt) arrivalSeedsDiffer = true;
                    }
                    Assert(opened && ended && max > .95f, "Neutral cue completes a visible pulse");
                    Assert(onset >= .69f && onset <= 2.5f + dt * 2f, "Neutral cue onset window");
                    Assert(end - onset >= .60f - dt * 2f && end - onset <= .60f + dt * 2f,
                        "Neutral cue duration window");
                    Assert(NeutralArrivalCueModel.Step(ref a, seed, true, dt) == 0f,
                        "Finished cue remains neutral");
                }

                NeutralArrivalCue interrupted = default;
                float frame = 1f / 120f;
                for (int i = 0; i < 400; i++)
                {
                    float x = NeutralArrivalCueModel.Step(ref interrupted, seed, false, frame);
                    Assert(x == 0f, "Neutral arrival waits for uninterrupted rest");
                }
                float value = 0f;
                for (int i = 0; i < 400 && value < .4f; i++)
                    value = NeutralArrivalCueModel.Step(ref interrupted, seed, true, frame);
                Assert(value >= .4f, "Neutral arrival cue can begin after rest");
                foreach (float invalid in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                    Assert(NeutralArrivalCueModel.Step(ref interrupted, seed, false, invalid) == value,
                        "Invalid dt freezes presentation state");
                for (int i = 0; i < 16; i++)
                {
                    float x = NeutralArrivalCueModel.Step(ref interrupted, seed, i > 0, frame);
                    Assert(NpcVisualInRange(x, 0f, value), "Interrupted cue releases monotonically");
                    value = x;
                }
                Assert(value == 0f, "Interrupted cue releases within bounded interval");
                for (int i = 0; i < 400; i++)
                    Assert(NeutralArrivalCueModel.Step(ref interrupted, seed, true, frame) == 0f,
                        "Returning to rest does not re-arm cue");
                interrupted = default;
                Assert(NeutralArrivalCueModel.Step(ref interrupted, seed, true, frame) == 0f,
                    "Reset presentation starts at rest");
            }
            Assert(arrivalSeedsDiffer, "Neutral arrival cue varies by cosmetic seed");
        }

        private static void TestNpcFacialPresentation()
        {
            float lastMouth = 1f, lastBrow = 0f;
            for (int i = 0; i <= 1000; i++)
            {
                float f = i * .001f;
                float mouth = CivilianFacialPresentationModel.MouthOpeningMultiplier(f, true);
                float brow = CivilianFacialPresentationModel.BrowLift01(f);
                Assert(NpcVisualInRange(mouth, 1f, 2.45f) && NpcVisualInRange(brow, 0f, 1f),
                    "Facial presentation bounded");
                Assert(mouth >= lastMouth - .00001f && mouth - lastMouth < .02f,
                    "Mouth expression continuous and nondecreasing near threshold");
                Assert(brow >= lastBrow - .00001f && brow - lastBrow < .02f,
                    "Brow expression continuous and nondecreasing");
                if (f <= .55f) Assert(Math.Abs(mouth - 1f) < .00001f, "Mouth neutral below threshold");
                Assert(CivilianFacialPresentationModel.MouthOpeningMultiplier(f, false) == 1f,
                    "Closed-only facial presentation gate");
                lastMouth = mouth;
                lastBrow = brow;
            }
            Assert(lastMouth > 1.2f && lastBrow > .9f, "Full expression has nonzero visible range");
            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                Assert(CivilianFacialPresentationModel.MouthOpeningMultiplier(invalid, true) == 1f,
                    "Invalid expression input produces neutral mouth");
                Assert(CivilianFacialPresentationModel.BrowLift01(invalid) == 0f,
                    "Invalid expression input produces neutral brow");
            }
            foreach (float dt in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f, 0f })
                Assert(CivilianFacialPresentationModel.ValidDelta(dt) == 0f, "Invalid presentation delta rejected");
            Assert(CivilianFacialPresentationModel.ValidDelta(.01f) == .01f
                && CivilianFacialPresentationModel.ValidDelta(1f) == .125f, "Visual timestep bounded");
            bool blinkSeedsDiffer = false;
            foreach (int seed in new[] { 0, 1, -1, int.MaxValue, int.MinValue })
            {
                Assert(CivilianFacialPresentationModel.ChildBlinkScale(0f, seed) == 1f,
                    "Blink starts open");
                foreach (float t in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f })
                    Assert(CivilianFacialPresentationModel.ChildBlinkScale(t, seed) == 1f,
                        "Invalid blink time produces open eyes");
                float lo = 1f, previous = 1f, firstBlink = -1f, priorBlink = -1f;
                int blinkCount = 0;
                for (int i = 0; i <= 2400; i++)
                {
                    float t = i / 120f;
                    float x = CivilianFacialPresentationModel.ChildBlinkScale(t, seed);
                    Assert(NpcVisualInRange(x, .06f, 1f), "Blink does not collapse eye mesh");
                    Assert(x == CivilianFacialPresentationModel.ChildBlinkScale(t, seed), "Blink deterministic");
                    Assert(Math.Abs(x - previous) <= .18f, "Blink transition is gradual at 120fps");
                    if (x < .9999f && previous >= .9999f)
                    {
                        if (firstBlink < 0f) firstBlink = t;
                        if (priorBlink >= 0f) Assert(t - priorBlink >= 3.08f && t - priorBlink <= 5.32f,
                            "Blink periodic interval is bounded");
                        priorBlink = t; blinkCount++;
                    }
                    lo = Math.Min(lo, x); previous = x;
                    if (seed != 0 && Math.Abs(x - CivilianFacialPresentationModel.ChildBlinkScale(t, 0)) > .1f)
                        blinkSeedsDiffer = true;
                }
                Assert(lo < .3f && blinkCount >= 3 && firstBlink >= .65f && firstBlink <= 3.57f,
                    "Blink has bounded onset and recurring visible close/open cycles");
            }
            Assert(blinkSeedsDiffer, "Blink patterns vary by cosmetic seed");
        }

        private static void TestNpcChildBlinkLayers()
        {
            foreach (float rest in new[] { 1f, .9999f, float.NaN, float.PositiveInfinity, float.NegativeInfinity, -1f, 0f, 2f })
            {
                foreach (bool pupil in new[] { false, true })
                {
                    ChildBlinkLayerPose pose = CivilianFacialPresentationModel.ChildBlinkLayer(rest, pupil);
                    Assert(pose.XMultiplier == 1f && pose.YMultiplier == 1f && pose.Visible,
                        "Invalid/open/reopened blink restores exact neutral layer pose");
                }
            }

            ChildBlinkLayerPose closedBright = CivilianFacialPresentationModel.ChildBlinkLayer(.06f, false);
            ChildBlinkLayerPose closedPupil = CivilianFacialPresentationModel.ChildBlinkLayer(.06f, true);
            Assert(!closedBright.Visible && closedBright.YMultiplier <= .0041f,
                "White and colored iris layers disappear only at negligible thickness");
            Assert(closedPupil.Visible && closedPupil.XMultiplier > 2f && closedPupil.XMultiplier * .009f < .030f
                && NpcVisualInRange(closedPupil.YMultiplier, .10f, .15f),
                "Dark pupil forms a thin bounded closed-eye crease within the original eye width");

            ChildBlinkLayerPose priorBright = closedBright, priorPupil = closedPupil;
            int visibilityChanges = 0;
            for (int i = 1; i <= 1000; i++)
            {
                float envelope = .06f + .94f * (i / 1000f);
                ChildBlinkLayerPose bright = CivilianFacialPresentationModel.ChildBlinkLayer(envelope, false);
                ChildBlinkLayerPose pupil = CivilianFacialPresentationModel.ChildBlinkLayer(envelope, true);
                Assert(bright.XMultiplier == 1f && NpcVisualInRange(bright.YMultiplier, .004f, 1f)
                    && pupil.Visible && NpcVisualInRange(pupil.XMultiplier, 1f, 2.45f)
                    && NpcVisualInRange(pupil.YMultiplier, .06f, 1f),
                    "Layer transforms remain finite, positive and bounded");
                Assert(bright.YMultiplier >= priorBright.YMultiplier - .00001f
                    && Math.Abs(bright.YMultiplier - priorBright.YMultiplier) < .015f
                    && Math.Abs(pupil.XMultiplier - priorPupil.XMultiplier) < .015f
                    && Math.Abs(pupil.YMultiplier - priorPupil.YMultiplier) < .015f,
                    "Layer transitions are continuous across closure and reopening thresholds");
                if (bright.Visible != priorBright.Visible)
                {
                    visibilityChanges++;
                    Assert(bright.YMultiplier < .01f && priorBright.YMultiplier < .01f,
                        "Bright renderer visibility changes only at negligible thickness");
                }
                priorBright = bright;
                priorPupil = pupil;
            }
            Assert(visibilityChanges == 1 && priorBright.Visible && priorBright.YMultiplier == 1f
                && priorPupil.XMultiplier == 1f && priorPupil.YMultiplier == 1f,
                "Reopening restores both types without a visible toggle or residual scale");

            // Match the existing staged gallery sample times across several independent seeds.
            foreach (int seed in new[] { 0, 1, -1, 13, int.MinValue, int.MaxValue })
            {
                float minimum = 1f, reopened = -1f;
                for (int i = 0; i <= 720; i++)
                {
                    float envelope = CivilianFacialPresentationModel.ChildBlinkScale(i / 120f, seed);
                    if (envelope < minimum) minimum = envelope;
                    if (minimum < .3f && envelope >= .9999f) { reopened = envelope; break; }
                }
                Assert(reopened >= .9999f && !CivilianFacialPresentationModel.ChildBlinkLayer(minimum, false).Visible
                    && CivilianFacialPresentationModel.ChildBlinkLayer(minimum, true).Visible
                    && CivilianFacialPresentationModel.ChildBlinkLayer(reopened, false).YMultiplier == 1f
                    && CivilianFacialPresentationModel.ChildBlinkLayer(reopened, true).XMultiplier == 1f,
                    "Existing sampled blink timing yields a closed crease and exact reopening");
            }
        }

        private static void TestNpcClothIdlePresentation()
        {
            bool seedsDiffer = false;
            foreach (int seed in new[] { 0, 1, -1, 23, int.MinValue, int.MaxValue })
            {
                Assert(CivilianClothIdleModel.EvaluateScale(0f, seed) == 1f, "Cloth initializes at rest scale");
                foreach (float invalid in new[] { -1f, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
                    Assert(CivilianClothIdleModel.EvaluateScale(invalid, seed) == 1f, "Invalid cloth time gives rest scale");
                float previous = 1f, max = 1f;
                for (int i = 0; i <= 1200; i++)
                {
                    float t = i / 120f;
                    float scale = CivilianClothIdleModel.EvaluateScale(t, seed);
                    Assert(NpcVisualInRange(scale, 1f, 1.010f), "Cloth scale strictly bounded (no model collapse)");
                    Assert(scale == CivilianClothIdleModel.EvaluateScale(t, seed), "Cloth idle deterministic");
                    Assert(Math.Abs(scale - previous) < .001f, "Cloth idle scale continuity");
                    if (seed != 0 && Math.Abs(scale - CivilianClothIdleModel.EvaluateScale(t, 0)) > .0001f)
                        seedsDiffer = true;
                    max = Math.Max(max, scale); previous = scale;
                }
                Assert(max > 1.0001f, "Cloth idle has a visible scale range");
            }
            Assert(seedsDiffer, "Cloth idle phase varies by cosmetic seed");
        }
    }
}
