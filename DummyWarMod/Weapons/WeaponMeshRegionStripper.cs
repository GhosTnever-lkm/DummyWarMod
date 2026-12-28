using System;
using System.Collections.Generic;
using UnityEngine;

namespace DummyWarMod.Weapons
{
    // Only operate on clones. Cutting triangles at a height threshold used to open
    // holes in the receiver. A removable sight must be a whole welded component.
    internal static class WeaponMeshRegionStripper
    {
        private static readonly Dictionary<(Mesh, Vector3, string, bool, bool, bool), Mesh> cache =
            new Dictionary<(Mesh, Vector3, string, bool, bool, bool), Mesh>();

        public static void ClearCache()
        {
            foreach (var pair in cache)
                if (pair.Value != null && pair.Value != pair.Key.Item1) UnityEngine.Object.Destroy(pair.Value);
            cache.Clear();
            foreach (var pair in shortMags) if (pair.Value != null) UnityEngine.Object.Destroy(pair.Value);
            shortMags.Clear();
        }

        private static readonly Dictionary<Mesh, Mesh> shortMags = new Dictionary<Mesh, Mesh>();

        /// <summary>Magazine whose lower part is folded flat at cutY, so a drum can take its place. The original is untouched.</summary>
        internal static Mesh ShortenMagazine(Mesh source, float cutY, float rear, float front)
        {
            if (shortMags.TryGetValue(source, out Mesh done) && done != null) return done;
            Mesh result = UnityEngine.Object.Instantiate(source);
            Vector3[] vertices = source.vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                if (vertices[i].y >= cutY) continue;
                vertices[i].y = cutY;
                vertices[i].z = Mathf.Clamp(vertices[i].z, rear, front);
            }
            result.vertices = vertices;
            result.hideFlags = HideFlags.HideAndDontSave;
            result.RecalculateBounds();
            return shortMags[source] = result;
        }

        private static int Root(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        private static bool IsSight(string id, Bounds b)
        {
            // Bounds in local space relative to the bore, with Z in rifle space.
            // Narrow windows protect front posts, dust covers and integral rails.
            float lo = b.min.y, hi = b.max.y, z = b.center.z;
            switch (id)
            {
                case "svd": return z > -0.10f && z < 0.24f && (lo > 0.038f ||
                    (b.max.x < -0.006f && hi > 0.050f && b.size.z < 0.06f));
                case "urgi": return z > -0.03f && z < 0.38f && lo > 0.021f && hi > 0.043f;
                case "uar10": return z > 0f && z < 0.40f && lo > 0.022f && hi > 0.06f;
                case "ak74m": return z > 0.035f && z < 0.17f && lo > 0.045f && hi > 0.065f;
                case "hk416": case "ak12": case "m4a1": case "scarh":
                    return Math.Abs(z) < 0.04f && lo > 0.029f && hi > 0.045f && b.size.z < 0.05f;
                case "mp7": return z > -0.11f && z < 0.115f && lo > 0.028f && hi > 0.035f && b.size.z < 0.037f;
                case "vector": case "m60":
                    return z > -0.13f && z < 0.15f && lo > 0.025f && hi > 0.055f && b.size.z < 0.045f;
                default: return false;
            }
        }

        private static bool RemoveParts(Mesh source, Vector3[] vertices, Vector3 offset, string id, bool optic, bool grip, ref Mesh result)
        {
            if (!IsCandidate(id)) return false;
            int[] parent = new int[vertices.Length];
            var welded = new Dictionary<Vector3, int>(vertices.Length);
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!welded.TryGetValue(vertices[i], out int j)) welded[vertices[i]] = j = i;
                parent[i] = j;
            }
            var groups = new int[source.subMeshCount][];
            for (int sub = 0; sub < groups.Length; sub++)
            {
                int[] t = groups[sub] = source.GetTriangles(sub);
                for (int i = 0; i < t.Length; i += 3)
                {
                    int root = Root(parent, t[i]);
                    parent[Root(parent, t[i + 1])] = root;
                    parent[Root(parent, t[i + 2])] = root;
                }
            }
            var bounds = new Dictionary<int, Bounds>();
            for (int i = 0; i < vertices.Length; i++)
            {
                int r = Root(parent, i);
                Vector3 p = vertices[i] + offset;
                if (!bounds.TryGetValue(r, out Bounds b)) b = new Bounds(p, Vector3.zero);
                else b.Encapsulate(p);
                bounds[r] = b;
            }
            var removed = new HashSet<int>();
            foreach (var pair in bounds)
            {
                var b = pair.Value;
                bool foregrip = (id == "ak74m" && b.min.z > 0.30f && b.max.z < 0.38f && b.min.y < -0.10f)
                    || (id == "mp7" && b.min.z > 0.066f && b.max.z < 0.157f && b.min.y < -0.043f && b.max.y < -0.025f);
                if ((optic && IsSight(id, b)) || (grip && foregrip)) removed.Add(pair.Key);
            }
            if (removed.Count == 0) return false;
            result = UnityEngine.Object.Instantiate(source);
            for (int sub = 0; sub < groups.Length; sub++)
            {
                int[] t = groups[sub];
                int n = 0;
                for (int i = 0; i < t.Length; i += 3)
                {
                    if (removed.Contains(Root(parent, t[i]))) continue;
                    t[n++] = t[i]; t[n++] = t[i + 1]; t[n++] = t[i + 2];
                }
                if (n == t.Length) continue;
                result.SetTriangles(new List<int>(new ArraySegment<int>(t, 0, n)), sub, calculateBounds: false);
            }
            return true;
        }

        private static bool IsCandidate(string id) => id == "svd" || id == "urgi" || id == "uar10" || id == "ak74m"
            || id == "hk416" || id == "ak12" || id == "m4a1" || id == "scarh" || id == "vector" || id == "mp7" || id == "m60";

        internal static Mesh Fit(Mesh source, Vector3 position, WeaponMountLayout layout, bool optic, bool stock, bool grip = false)
        {
            if (layout.Assembly != null) return source;
            optic &= IsCandidate(layout.Id);
            stock &= position.z + source.bounds.min.z < layout.Joint.z;
            grip &= layout.Id == "mp7" || layout.Id == "ak74m";
            if (!optic && !stock && !grip) return source;
            var key = (source, position, layout.Id, optic, stock, grip);
            if (cache.TryGetValue(key, out Mesh cached) && cached != null) return cached;
            Mesh result = null;
            Vector3[] vertices = source.vertices;
            if (optic || grip) RemoveParts(source, vertices, position - new Vector3(layout.Muzzle.x, layout.Muzzle.y, 0f), layout.Id, optic, grip, ref result);
            if (stock)
            {
                // Fold the baked rear section inside the replacement's end plate.
                // Preserve seam vertices and topology, including open-frame stocks.
                if (result == null) result = UnityEngine.Object.Instantiate(source);
                for (int i = 0; i < vertices.Length; i++)
                {
                    Vector3 p = vertices[i] + position;
                    float dz = layout.Joint.z - p.z;
                    if (dz <= 0f) continue;
                    float t = Mathf.Clamp01(dz / 0.012f);
                    p.x = Mathf.Lerp(p.x, layout.Joint.x, t * 0.98f);
                    p.y = Mathf.Lerp(p.y, layout.Joint.y, t * 0.98f);
                    p.z = layout.Joint.z - Mathf.Min(0.004f, dz);
                    vertices[i] = p - position;
                }
                result.vertices = vertices;
            }
            if (result != null)
            {
                result.hideFlags = HideFlags.HideAndDontSave;
                result.RecalculateBounds();
            }
            return cache[key] = result ?? source;
        }
    }
}
