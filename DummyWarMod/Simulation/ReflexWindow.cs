namespace DummyWarMod.Simulation
{
    // Bounds of the unobstructed projection through the shipped DWM1 hoods,
    // measured in metres from the mount, including the -1 mm saddle offset.
    public static class ReflexWindow
    {
        public const float PreviewDistance = 0.088f;
        public static float CenterHeight(bool isHolo, float eyeBehindMount)
        {
            // A deep hood projects the two edges at different apparent scales.
            // Solve (center - floor) / dFloor == (roof - center) / dRoof.
            float eye = eyeBehindMount >= 0.05f && eyeBehindMount <= 1f ? eyeBehindMount : PreviewDistance;
            float floor = isHolo ? 0.0240688f : 0.0209609f;
            float roof = isHolo ? 0.041869f : 0.032802f;
            float dFloor = eye + (isHolo ? 0.03512f : -0.01154f);
            float dRoof = eye + (isHolo ? 0.02979f : 0.02916f);
            return floor + (roof - floor) * dFloor / (dFloor + dRoof);
        }
    }
}
