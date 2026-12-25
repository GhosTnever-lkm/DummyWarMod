using DummyWarMod.TestLab;
using UnityEngine;

namespace DummyWarMod.Tactics.TerminalBallistics
{
    /// <summary>
    /// What the eye catches of a bullet that is not a tracer: a faint streak of disturbed air close to the viewer,
    /// and a short hot scratch when it glances off something hard. Fixed pool, nothing is allocated per shot.
    /// </summary>
    internal sealed class BulletWakeFx : MonoBehaviour
    {
        private const int PoolSize = 40;
        private const float NearM = 26f;       // air streak is visible only around the viewer
        private const float RicochetM = 90f;

        private static BulletWakeFx instance;
        private static bool unavailable;

        private readonly LineRenderer[] lines = new LineRenderer[PoolSize];
        private readonly float[] born = new float[PoolSize];
        private readonly float[] life = new float[PoolSize];
        private readonly float[] width = new float[PoolSize];
        private readonly Color[] tint = new Color[PoolSize];
        private Material material;
        private int next;

        internal static int Drawn;

        private static BulletWakeFx Get()
        {
            if (instance != null || unavailable) return instance;
            Shader shader = Shader.Find("CombatSandbox/Tracer");
            if (shader == null) { unavailable = true; return null; }
            var go = new GameObject("DW_BulletWakes");
            BulletWakeFx fx = go.AddComponent<BulletWakeFx>();
            fx.material = new Material(shader);
            for (int i = 0; i < PoolSize; i++)
            {
                var child = new GameObject("Wake");
                child.transform.SetParent(go.transform, false);
                LineRenderer lr = child.AddComponent<LineRenderer>();
                lr.sharedMaterial = fx.material;
                lr.useWorldSpace = true;
                lr.positionCount = 2;
                lr.enabled = false;
                fx.lines[i] = lr;
            }
            instance = fx;
            return fx;
        }

        /// <summary>One flight step from a to b. hardRicochet: it has just glanced off stone or metal.</summary>
        internal static void Trace(Vector3 a, Vector3 b, float speed, bool tracer, bool ricocheted, float energyJ)
        {
            if (TestLabConfig.IsHeadless || !(speed > 150f)) return;
            if (tracer && !ricocheted) return;
            Camera cam = ModCameraUtil.GetActiveCamera();
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            Vector3 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (!(lenSq > 0.04f) || lenSq > 4000f) return;
            float t = Mathf.Clamp01(Vector3.Dot(eye - a, ab) / lenSq);
            float dist = Vector3.Distance(eye, a + ab * t);
            float reach = ricocheted ? RicochetM : NearM;
            if (!(dist < reach)) return;
            BulletWakeFx fx = Get();
            if (fx == null) return;

            float near = 1f - dist / reach;
            int i = fx.next;
            fx.next = (i + 1) % PoolSize;
            LineRenderer lr = fx.lines[i];
            if (lr == null) return;
            lr.SetPosition(0, a);
            lr.SetPosition(1, b);
            fx.born[i] = Time.time;
            if (ricocheted)
            {
                fx.life[i] = 0.07f;
                fx.width[i] = Mathf.Max(0.012f, dist * 0.0014f);
                fx.tint[i] = new Color(1.5f, 0.85f, 0.38f, 0.55f * (0.35f + 0.65f * near));
            }
            else
            {
                float strength = Mathf.Clamp01(energyJ / 3000f) * 0.6f + 0.4f;
                fx.life[i] = 0.13f;
                fx.width[i] = 0.014f + 0.010f * strength;
                fx.tint[i] = new Color(0.80f, 0.84f, 0.90f, 0.13f * near * strength);
            }
            fx.Draw(i, 0f);
            lr.enabled = true;
            Drawn++;
        }

        private void Draw(int i, float age01)
        {
            Color c = tint[i];
            c.a *= (1f - age01) * (1f - age01);
            float w = width[i] * (1f + 1.8f * age01); // the disturbed air spreads as it fades
            lines[i].startWidth = w * 0.8f;
            lines[i].endWidth = w;
            lines[i].startColor = new Color(c.r, c.g, c.b, c.a * 0.6f);
            lines[i].endColor = c;
        }

        private void LateUpdate()
        {
            for (int i = 0; i < PoolSize; i++)
            {
                LineRenderer lr = lines[i];
                if (lr == null || !lr.enabled) continue;
                float age01 = (Time.time - born[i]) / Mathf.Max(0.01f, life[i]);
                if (age01 >= 1f) { lr.enabled = false; continue; }
                Draw(i, age01);
            }
        }

        private void OnDestroy()
        {
            if (material != null) Destroy(material);
            if (instance == this) instance = null;
        }
    }
}
