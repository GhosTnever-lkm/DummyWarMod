namespace DummyWarMod.Simulation
{
    // Owns only the two settings that the range temporarily borrows from the sandbox.
    // A launch request and an already-active range can coexist when relaunching from the range.
    internal sealed class FiringRangeSession
    {
        private bool requested;
        private bool active;
        private bool previousAmmo;
        private bool previousAi;

        public void Request() => requested = true;

        // Every full replacement (even a reload with the same scene name) ends the old lease.
        // A menu or wrong destination consumes the request without starting another one.
        public bool ReplaceScene(bool isRangeDestination, ref bool ammo, ref bool disableAi)
        {
            bool setup = requested && isRangeDestination;
            Reset(ref ammo, ref disableAi);
            return setup;
        }

        public void Enter(ref bool ammo, ref bool disableAi)
        {
            if (!active)
            {
                previousAmmo = ammo;
                previousAi = disableAi;
                active = true;
            }
            ammo = true;
            disableAi = true;
        }

        public void Reset(ref bool ammo, ref bool disableAi)
        {
            requested = false;
            if (!active) return;
            ammo = previousAmmo;
            disableAi = previousAi;
            active = false;
        }
    }
}
