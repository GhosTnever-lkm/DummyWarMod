using CombatSandbox;
using CombatSandbox.Demo;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DummyWarMod
{
    /// <summary>
    /// Centralized camera, quaternion, and frame-delta safety helpers.
    /// Eliminates repeated Camera.main tag lookups per frame, ensures BattleDirector.View
    /// takes precedence, and prevents Unity console spam / NaN quaternions on zero vectors.
    /// </summary>
    public static class ModCameraUtil
    {
        private static int cachedMainFrame = -1;
        private static UnityEngine.Camera cachedMain;

        static ModCameraUtil()
        {
            SceneManager.sceneLoaded += (_, __) => InvalidateCache();
        }

        /// <summary>
        /// Returns the active gameplay camera: prefers BattleDirector.Instance.View,
        /// falling back to a per-frame cached Camera.main lookup.
        /// </summary>
        public static UnityEngine.Camera GetActiveCamera()
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir != null && dir.View != null)
                return dir.View;

            int frame = Time.frameCount;
            if (cachedMainFrame != frame || cachedMain == null)
            {
                cachedMainFrame = frame;
                cachedMain = UnityEngine.Camera.main;
            }
            return cachedMain;
        }

        /// <summary>
        /// Invalidates the cached Camera.main reference (e.g., on scene load).
        /// </summary>
        public static void InvalidateCache()
        {
            cachedMainFrame = -1;
            cachedMain = null;
        }

        /// <summary>
        /// Safe replacement for Quaternion.LookRotation(forward) that never produces
        /// NaN quaternions or spams "Look rotation viewing vector is zero".
        /// </summary>
        public static Quaternion SafeLookRotation(Vector3 forward)
        {
            return SafeLookRotation(forward, Vector3.up);
        }

        /// <summary>
        /// Safe replacement for Quaternion.LookRotation(forward, upwards) that guards
        /// against zero-length, collinear, and NaN/Infinity vectors.
        /// </summary>
        public static Quaternion SafeLookRotation(Vector3 forward, Vector3 upwards)
        {
            if (float.IsNaN(forward.x) || float.IsNaN(forward.y) || float.IsNaN(forward.z) ||
                float.IsInfinity(forward.x) || float.IsInfinity(forward.y) || float.IsInfinity(forward.z))
            {
                return Quaternion.identity;
            }

            float fwdSqr = forward.sqrMagnitude;
            if (fwdSqr < 1e-6f)
                return Quaternion.identity;

            if (float.IsNaN(upwards.x) || float.IsNaN(upwards.y) || float.IsNaN(upwards.z) ||
                float.IsInfinity(upwards.x) || float.IsInfinity(upwards.y) || float.IsInfinity(upwards.z) ||
                upwards.sqrMagnitude < 1e-6f)
            {
                upwards = Vector3.up;
            }

            // If forward and upwards are nearly collinear, pick an alternate up axis.
            Vector3 fwdNorm = forward / Mathf.Sqrt(fwdSqr);
            Vector3 upNorm = upwards.normalized;
            if (Mathf.Abs(Vector3.Dot(fwdNorm, upNorm)) > 0.9995f)
            {
                upNorm = Mathf.Abs(fwdNorm.y) < 0.9f ? Vector3.up : Vector3.forward;
            }

            return Quaternion.LookRotation(fwdNorm, upNorm);
        }

        /// <summary>
        /// Clamps frame delta time to [0, maxDt] and sanitizes NaN/Infinity/negative values.
        /// </summary>
        public static float SafeClampDt(float dt, float maxDt = 0.05f)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f)
                return 0f;
            if (maxDt <= 0f || float.IsNaN(maxDt) || float.IsInfinity(maxDt))
                maxDt = 0.05f;
            return dt > maxDt ? maxDt : dt;
        }
    }
}
