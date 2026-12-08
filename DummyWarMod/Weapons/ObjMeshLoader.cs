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
        private static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();
        public static string ModelsDir;

        public static Mesh TryLoad(string modelKey)
        {
            if (string.IsNullOrEmpty(modelKey) || string.IsNullOrEmpty(ModelsDir)) return null;
            if (cache.TryGetValue(modelKey, out Mesh cached)) return cached;

            string path = Path.Combine(ModelsDir, modelKey + ".obj");
            if (!File.Exists(path))
            {
                cache[modelKey] = null;
                return null;
            }

            try
            {
                Mesh mesh = ParseObj(path, modelKey);
                cache[modelKey] = mesh;
                Plugin.Log.LogInfo($"Loaded custom OBJ attachment model: {modelKey}.obj ({mesh.vertexCount} verts)");
                return mesh;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"Failed to parse OBJ model {path}: {ex.Message}");
                cache[modelKey] = null;
                return null;
            }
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
            var vertMap = new Dictionary<string, int>();

            var ci = CultureInfo.InvariantCulture;
            foreach (string rawLine in File.ReadLines(path))
            {
                string line = rawLine.Trim();
                if (line.Length < 2 || line[0] == '#') continue;

                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;

                switch (parts[0])
                {
                    case "v" when parts.Length >= 4:
                        rawV.Add(new Vector3(
                            float.Parse(parts[1], ci),
                            float.Parse(parts[2], ci),
                            float.Parse(parts[3], ci)));
                        break;
                    case "vn" when parts.Length >= 4:
                        rawN.Add(new Vector3(
                            float.Parse(parts[1], ci),
                            float.Parse(parts[2], ci),
                            float.Parse(parts[3], ci)));
                        break;
                    case "vt" when parts.Length >= 3:
                        rawT.Add(new Vector2(
                            float.Parse(parts[1], ci),
                            float.Parse(parts[2], ci)));
                        break;
                    case "f" when parts.Length >= 4:
                        int[] faceIdx = new int[parts.Length - 1];
                        for (int i = 1; i < parts.Length; i++)
                        {
                            string tok = parts[i];
                            if (!vertMap.TryGetValue(tok, out int idx))
                            {
                                string[] sub = tok.Split('/');
                                int vi = int.Parse(sub[0], ci);
                                vi = vi > 0 ? vi - 1 : rawV.Count + vi;
                                Vector3 v = (vi >= 0 && vi < rawV.Count) ? rawV[vi] : Vector3.zero;

                                Vector2 uv = Vector2.zero;
                                if (sub.Length > 1 && !string.IsNullOrEmpty(sub[1]))
                                {
                                    int ti = int.Parse(sub[1], ci);
                                    ti = ti > 0 ? ti - 1 : rawT.Count + ti;
                                    if (ti >= 0 && ti < rawT.Count) uv = rawT[ti];
                                }

                                Vector3 n = Vector3.up;
                                if (sub.Length > 2 && !string.IsNullOrEmpty(sub[2]))
                                {
                                    int ni = int.Parse(sub[2], ci);
                                    ni = ni > 0 ? ni - 1 : rawN.Count + ni;
                                    if (ni >= 0 && ni < rawN.Count) n = rawN[ni];
                                }

                                idx = outV.Count;
                                outV.Add(v);
                                outT.Add(uv);
                                outN.Add(n);
                                vertMap[tok] = idx;
                            }
                            faceIdx[i - 1] = idx;
                        }
                        for (int i = 1; i < faceIdx.Length - 1; i++)
                        {
                            tris.Add(faceIdx[0]);
                            tris.Add(faceIdx[i]);
                            tris.Add(faceIdx[i + 1]);
                        }
                        break;
                }
            }

            Mesh m = new Mesh { name = name };
            if (outV.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(outV);
            m.SetUVs(0, outT);
            m.SetTriangles(tris, 0);
            if (rawN.Count > 0) m.SetNormals(outN);
            else m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }
}
