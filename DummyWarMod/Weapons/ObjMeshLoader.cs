using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace DummyWarMod.Weapons
{
    /// <summary>
    /// Lightweight Wavefront .OBJ loader for optional custom 3D attachment models placed in
    /// BepInEx/plugins/DummyWarMod/Models/<modelKey>.obj.
    /// </summary>
    public static class ObjMeshLoader
    {
        private readonly struct ObjVertKey : IEquatable<ObjVertKey>
        {
            public readonly int V;
            public readonly int T;
            public readonly int N;

            public ObjVertKey(int v, int t, int n)
            {
                V = v;
                T = t;
                N = n;
            }

            public bool Equals(ObjVertKey other) => V == other.V && T == other.T && N == other.N;
            public override bool Equals(object obj) => obj is ObjVertKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = V;
                    h = (h * 397) ^ T;
                    h = (h * 397) ^ N;
                    return h;
                }
            }
        }

        private const long MaxObjFileBytes = 32L * 1024L * 1024L;
        private static readonly char[] WhitespaceSep = { ' ', '\t' };

        private static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();
        private static readonly HashSet<string> missingOrInvalid = new HashSet<string>();
        public static string ModelsDir;

        public static void ClearCache()
        {
            foreach (var kv in cache)
            {
                if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            }
            cache.Clear();
            missingOrInvalid.Clear();
        }

        public static Mesh TryLoad(string modelKey)
        {
            if (string.IsNullOrEmpty(modelKey) || string.IsNullOrEmpty(ModelsDir)) return null;
            if (modelKey.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || modelKey.Contains("..")) return null;
            if (missingOrInvalid.Contains(modelKey)) return null;

            if (cache.TryGetValue(modelKey, out Mesh cached))
            {
                if (cached != null) return cached;
                cache.Remove(modelKey); // Native Mesh was destroyed on scene unload -> reload cleanly
            }

            string path = Path.Combine(ModelsDir, modelKey + ".obj");
            if (!File.Exists(path))
            {
                missingOrInvalid.Add(modelKey);
                return null;
            }

            try
            {
                FileInfo fi = new FileInfo(path);
                if (fi.Length <= 0 || fi.Length > MaxObjFileBytes)
                {
                    Plugin.Log.LogWarning($"Skipped custom OBJ model {path}: invalid file size ({fi.Length} bytes)");
                    missingOrInvalid.Add(modelKey);
                    return null;
                }

                Mesh mesh = ParseObj(path, modelKey);
                if (mesh == null)
                {
                    Plugin.Log.LogWarning($"Custom OBJ model {path} contains no valid triangles; using built-in mesh.");
                    missingOrInvalid.Add(modelKey);
                    return null;
                }

                cache[modelKey] = mesh;
                Plugin.Log.LogInfo($"Loaded custom OBJ attachment model: {modelKey}.obj ({mesh.vertexCount} verts)");
                return mesh;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to parse OBJ model {path}: {ex.Message}");
                missingOrInvalid.Add(modelKey);
                return null;
            }
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool TryParseFloat(string s, CultureInfo ci, out float value)
        {
            return float.TryParse(s, NumberStyles.Float, ci, out value) && IsFinite(value);
        }

        private static int ResolveObjIndex(int rawIndex, int count)
        {
            if (rawIndex > 0) return rawIndex - 1;
            if (rawIndex < 0) return count + rawIndex;
            return -1; // 0 is invalid in 1-based Wavefront OBJ
        }

        private static Mesh ParseObj(string path, string name)
        {
            var rawV = new List<Vector3>();
            var rawN = new List<Vector3>();
            var rawT = new List<Vector2>();

            var outV = new List<Vector3>();
            var outN = new List<Vector3>();
            var outT = new List<Vector2>();
            var tris = new List<int>();
            var vertMap = new Dictionary<ObjVertKey, int>();
            var faceIdx = new List<int>(8);
            bool allVertsHaveNormals = true;

            var ci = CultureInfo.InvariantCulture;
            foreach (string rawLine in File.ReadLines(path))
            {
                if (string.IsNullOrEmpty(rawLine)) continue;
                int hashIdx = rawLine.IndexOf('#');
                string stripped = hashIdx >= 0 ? rawLine.Substring(0, hashIdx) : rawLine;
                string line = stripped.Trim().TrimStart('\uFEFF');
                if (line.Length < 2) continue;

                string[] parts = line.Split(WhitespaceSep, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;

                switch (parts[0])
                {
                    case "v" when parts.Length >= 4:
                        if (TryParseFloat(parts[1], ci, out float vx)
                            && TryParseFloat(parts[2], ci, out float vy)
                            && TryParseFloat(parts[3], ci, out float vz))
                        {
                            rawV.Add(new Vector3(vx, vy, vz));
                        }
                        break;

                    case "vn" when parts.Length >= 4:
                        if (TryParseFloat(parts[1], ci, out float nx)
                            && TryParseFloat(parts[2], ci, out float ny)
                            && TryParseFloat(parts[3], ci, out float nz))
                        {
                            Vector3 nVec = new Vector3(nx, ny, nz);
                            if (nVec.sqrMagnitude > 1e-12f) nVec.Normalize();
                            rawN.Add(nVec);
                        }
                        break;

                    case "vt" when parts.Length >= 3:
                        if (TryParseFloat(parts[1], ci, out float u)
                            && TryParseFloat(parts[2], ci, out float v))
                        {
                            rawT.Add(new Vector2(u, v));
                        }
                        break;

                    case "f" when parts.Length >= 4:
                        faceIdx.Clear();
                        bool faceValid = true;
                        for (int i = 1; i < parts.Length; i++)
                        {
                            string tok = parts[i];
                            string[] sub = tok.Split('/');
                            if (sub.Length == 0 || !int.TryParse(sub[0], NumberStyles.Integer, ci, out int rawVi))
                            {
                                faceValid = false;
                                break;
                            }

                            int vi = ResolveObjIndex(rawVi, rawV.Count);
                            if (vi < 0 || vi >= rawV.Count)
                            {
                                faceValid = false;
                                break;
                            }

                            int ti = -1;
                            if (sub.Length > 1 && !string.IsNullOrEmpty(sub[1])
                                && int.TryParse(sub[1], NumberStyles.Integer, ci, out int rawTi))
                            {
                                int resolvedT = ResolveObjIndex(rawTi, rawT.Count);
                                if (resolvedT >= 0 && resolvedT < rawT.Count) ti = resolvedT;
                            }

                            int ni = -1;
                            if (sub.Length > 2 && !string.IsNullOrEmpty(sub[2])
                                && int.TryParse(sub[2], NumberStyles.Integer, ci, out int rawNi))
                            {
                                int resolvedN = ResolveObjIndex(rawNi, rawN.Count);
                                if (resolvedN >= 0 && resolvedN < rawN.Count && rawN[resolvedN].sqrMagnitude > 1e-12f)
                                {
                                    ni = resolvedN;
                                }
                            }

                            if (ni < 0) allVertsHaveNormals = false;

                            var key = new ObjVertKey(vi, ti, ni);
                            if (!vertMap.TryGetValue(key, out int idx))
                            {
                                idx = outV.Count;
                                outV.Add(rawV[vi]);
                                outT.Add(ti >= 0 ? rawT[ti] : Vector2.zero);
                                outN.Add(ni >= 0 ? rawN[ni] : Vector3.up);
                                vertMap[key] = idx;
                            }
                            faceIdx.Add(idx);
                        }

                        if (!faceValid || faceIdx.Count < 3) break;

                        int v0 = faceIdx[0];
                        for (int i = 1; i < faceIdx.Count - 1; i++)
                        {
                            int v1 = faceIdx[i];
                            int v2 = faceIdx[i + 1];
                            if (v0 == v1 || v1 == v2 || v0 == v2) continue;
                            tris.Add(v0);
                            tris.Add(v1);
                            tris.Add(v2);
                        }
                        break;
                }
            }

            if (outV.Count == 0 || tris.Count < 3) return null;

            Mesh m = new Mesh
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (outV.Count >= 65535) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(outV);
            m.SetUVs(0, outT);
            m.SetTriangles(tris, 0);
            if (allVertsHaveNormals && rawN.Count > 0) m.SetNormals(outN);
            else m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }
}
