namespace DummyWarMod.Simulation
{
    /// <summary>Private-to-one-actor presentation state. Reset to default when that actor is reused.</summary>
    public struct NeutralArrivalCue
    {
        internal byte Phase;
        internal double Age, Delay, ReleaseDuration;
        internal float Value, ReleaseFrom;
    }

    /// <summary>A short settling expression on the first uninterrupted spell of visual quiet.</summary>
    public static class NeutralArrivalCueModel
    {
        private const byte New = 0, Waiting = 1, Playing = 2, Releasing = 3, Finished = 4;
        private const double Rise = 0.16, Duration = 0.60, MaxRelease = 0.12;

        /// <summary>Return a cosmetic weight [0,1]. No world clock, random stream or rig access.</summary>
        public static float Step(ref NeutralArrivalCue state, int cosmeticSeed, bool visuallyAtRest, float dt)
        {
            if (state.Phase == Finished) return 0f;
            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt)) return state.Value;

            // A fresh or pooled actor gets a baseline sample, never a visible pop on its first frame.
            if (state.Phase == New)
            {
                state.Delay = DelayFor(cosmeticSeed);
                state.Phase = Waiting;
                return 0f;
            }

            if (state.Phase == Waiting)
            {
                if (!visuallyAtRest) { state.Age = 0d; return 0f; }
                state.Age += dt;
                if (state.Age < state.Delay) return 0f;
                state.Age -= state.Delay; // carry fractional frame time across the onset
                state.Phase = Playing;
            }
            else if (state.Phase == Playing)
            {
                if (!visuallyAtRest)
                {
                    state.Phase = Releasing;
                    state.ReleaseFrom = state.Value;
                    // An interruption cannot extend this cue beyond the natural end.
                    state.ReleaseDuration = System.Math.Min(MaxRelease, Duration - state.Age);
                    state.Age = 0d;
                }
                state.Age += dt;
            }
            else // already releasing: returning to rest does not re-arm the cue
            {
                state.Age += dt;
            }

            if (state.Phase == Releasing)
            {
                if (state.Age >= state.ReleaseDuration) return Finish(ref state);
                state.Value = state.ReleaseFrom * (1f - Smooth(state.Age / state.ReleaseDuration));
            }
            else
            {
                if (state.Age >= Duration) return Finish(ref state);
                state.Value = state.Age <= Rise ? Smooth(state.Age / Rise)
                    : 1f - Smooth((state.Age - Rise) / (Duration - Rise));
            }
            return state.Value;
        }

        private static float Finish(ref NeutralArrivalCue state)
        {
            state.Value = 0f;
            state.Phase = Finished;
            return 0f;
        }

        // Only called on [0,1]. Both ends have zero slope.
        private static float Smooth(double t) => (float)(t * t * (3d - 2d * t));

        private static double DelayFor(int seed)
        {
            unchecked
            {
                uint x = (uint)seed;
                x = (x ^ (x >> 16)) * 0x45d9f3bu;
                x = (x ^ (x >> 16)) * 0x45d9f3bu;
                x ^= x >> 16;
                return 0.70d + (x & 65535u) * (1.80d / 65535d);
            }
        }
    }
}
