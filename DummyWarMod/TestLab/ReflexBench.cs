using System.Collections;
using System.IO;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.Weapons;
using UnityEngine;

namespace DummyWarMod.TestLab
{
    // Fixed eye removes animation, recoil, input and target motion from the pixel check.
    // The shipped housings share one local mesh across weapons; also test the rail
    // translation and eye relief on every compatible kit (including slide mounts).
    internal static class ReflexBench
    {
        internal static IEnumerator Capture(string folder)
        {
            var stage = new GameObject("TestLab_ReflexBench");
            stage.transform.position = new Vector3(0f, -100f, 0f);
            var cam = stage.AddComponent<UnityEngine.Camera>();
            cam.enabled = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            cam.nearClipPlane = 0.006f;
            cam.farClipPlane = 0.6f;
            cam.aspect = 16f / 9f;
            int pairs = 0;
            int shots = 0;
            try
            {
                foreach (OpticSpec spec in AttachmentCatalog.Optics)
                {
                    if (!spec.IsReflex) continue;
                    foreach (bool preview in new[] { false, true })
                    {
                        bool longEyeCaptured = false, standardCaptured = false;
                        var optic = AttachmentMeshFactory.BuildOptic(stage.transform, spec, Vector3.zero, preview);
                        var axis = AttachmentMeshFactory.ReflexCenter(optic.transform, spec);
                        foreach (var weapon in WeaponCatalog.All)
                        {
                            if (weapon == null || !AttachmentCatalog.IsOpticCompatible(weapon, spec.Type)) continue;
                            var kit = CustomWeaponRegistry.EnsureKitBuilt(weapon) ?? weapon.Kit;
                            if (kit == null) { TestLabErrorListener.Record("Missing kit " + weapon.Id, false); continue; }
                            var top = WeaponMountLayout.For(kit, weapon, true).Top;
                            bool slide = weapon.Pistol && !preview;
                            float relief = preview ? ReflexWindow.PreviewDistance + axis.z : slide ? 0.42f : spec.EyeRelief;
                            cam.fieldOfView = preview ? 22f : 45f;
                            var eye = top + axis - Vector3.forward * relief;
                            optic.transform.localPosition = top - eye;
                            Vector3 lens = optic.transform.localPosition + axis;
                            if (!(lens.z > cam.nearClipPlane && lens.z < cam.farClipPlane && Mathf.Abs(lens.x) < 0.000001f && Mathf.Abs(lens.y) < 0.000001f))
                                TestLabErrorListener.Record($"Invalid sight axis {weapon.Id} {spec.Type}", false);
                            pairs++;
                            if (slide ? longEyeCaptured : standardCaptured) continue;
                            string mode = preview ? "studio" : slide ? "slide" : "ads";
                            string file = Path.Combine(folder, $"bench_{spec.Type}_{mode}.png");
                            if (PngWriter.CaptureCameraToPng(cam, file, 1280, 720)) shots++;
                            else TestLabErrorListener.Record("Static optic capture failed: " + file, false);
                            if (slide) longEyeCaptured = true; else standardCaptured = true;
                        }
                        optic.SetActive(false);
                        Object.Destroy(optic);
                        yield return null;
                    }
                }
                Plugin.Log.LogInfo($"[REFLEX_BENCH] pairsWithModes={pairs} isolatedFrames={shots}");
            }
            finally { Object.Destroy(stage); }
        }
    }
}
