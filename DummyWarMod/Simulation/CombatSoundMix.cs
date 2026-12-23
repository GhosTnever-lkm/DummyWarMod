using System;

namespace DummyWarMod.Simulation
{
    // Short fixed-size window: collapse duplicate callbacks at the same point,
    // not simultaneous events on opposite sides of the listener.
    public sealed class SoundEventWindow
    {
        private readonly SimVec3[] positions;
        private readonly float[] times;
        private readonly float interval;
        private readonly float radiusSq;
        private int count;
        private int next;

        public SoundEventWindow(int capacity, float intervalSec, float radiusM)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            positions = new SimVec3[capacity];
            times = new float[capacity];
            interval = intervalSec;
            radiusSq = radiusM * radiusM;
        }

        public void Clear() => count = next = 0;

        public bool Full(float now) => count == times.Length && now - times[next] < interval;

        public bool Admit(float now, SimVec3 position)
        {
            if (Full(now)) return false;
            for (int i = 0; i < count; i++)
            {
                if (now - times[i] < interval && (position - positions[i]).SqrMagnitude <= radiusSq)
                    return false;
            }
            times[next] = now;
            positions[next] = position;
            next = (next + 1) % times.Length;
            if (count < times.Length) count++;
            return true;
        }
    }

    public static class CombatSoundMix
    {
        public const int SampleRate = 22050;

        // Only synthesized on startup if no dedicated recording is installed.
        // Compact: sharp short report; DMR: longer low body and slower pressure decay.
        public static float[] BuildReport(bool marksman, int variant, out float rms)
        {
            var rng = new SimRng((marksman ? 7129 : 953) + variant);
            float duration = marksman ? 0.32f : 0.19f;
            float[] data = new float[(int)(SampleRate * duration)];
            float low = 0f;
            double rawEnergy = 0;
            float bodyHz = (marksman ? 91f : 156f) + variant * 2f;
            for (int i = 0; i < data.Length; i++)
            {
                float t = i / (float)SampleRate;
                float noise = rng.NextFloat() * 2f - 1f;
                low += (noise - low) * (marksman ? 0.13f : 0.25f);
                float attack = (noise - low) * (float)Math.Exp(-t * (marksman ? 87f : 115f));
                float body = (float)Math.Sin(2.0 * Math.PI * bodyHz * t * (1.0 - t));
                float pressure = (body * 0.46f + low * 1.65f) * (float)Math.Exp(-5.5f * t / duration);
                float edge = Math.Min(1f, Math.Min(i / 8f, (data.Length - 1 - i) / 80f));
                data[i] = (attack + pressure) * edge;
                rawEnergy += data[i] * data[i];
            }
            var profile = TacticalAudioModel.GetWeaponLoudnessProfile(marksman ? "m110" : "x95", false, false, marksman, false,
                marksman ? 790f : 850f, marksman ? 0.0113f : 0.00402f);
            float gain = profile.TargetRmsLinear / (float)Math.Sqrt(rawEnergy / data.Length);
            double energy = 0;
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = TacticalAudioModel.ApplySoftLimitedMakeup(data[i], gain) * 0.88f;
                energy += data[i] * data[i];
            }
            rms = (float)Math.Sqrt(energy / data.Length);
            return data;
        }

        public static float MaskingGain(AudioBusPriority priority, float cueRemainingSec)
        {
            // Let speech and close movement cut through the tail bed without raising peaks.
            float depth = priority == AudioBusPriority.FarShotOrTail ? 0.42f
                : priority == AudioBusPriority.MidShot ? 0.23f : 0f;
            return 1f - depth * SimMath.Clamp01(cueRemainingSec / 0.12f);
        }

        public static float EchoDelay(float sourceToWall, float wallToEar, float sourceToEar)
        {
            // A reflected path cannot precede the direct wave, including at grazing angles.
            return Math.Max(sourceToEar, sourceToWall + wallToEar) / TacticalAudioModel.SpeedOfSoundMps;
        }

        public static float FlybyGain(float volume, float caliberGain, bool nearEar, out float snap)
        {
            float total = SimMath.Clamp01(SimMath.Sanitize(volume)) * SimMath.Clamp(caliberGain, 0f, 0.9f);
            snap = nearEar ? total * 0.38f : 0f;
            return total - snap;
        }
    }
}
