using System;
using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.TestLab;
using HarmonyLib;
using UnityEngine;

namespace DummyWarMod.UI
{
    /// <summary>Short arc around the crosshair that shows where the player is being hit from.</summary>
    public sealed class HitDirectionHud : MonoBehaviour
    {
        private struct Mark
        {
            public Vector3 Travel;
            public float Time;
        }

        private static readonly Mark[] marks = new Mark[4];
        private static int next;

        private static void Add(ArenaTarget target, Vector3 travel)
        {
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Possessed == null || target == null || dir.Possessed.Body != target) return;
            travel.y = 0f;
            if (travel.sqrMagnitude < 1e-6f) return;
            marks[next] = new Mark { Travel = travel.normalized, Time = Time.unscaledTime };
            next = (next + 1) % marks.Length;
        }

        private void OnGUI()
        {
            if (Event.current == null || Event.current.type != EventType.Repaint) return;
            if (TestLabConfig.IsHeadless || GameMenu.Blocking || ModUI.IsAnyWindowOpen || OperatorLoadoutUI.IsOpen) return;
            if (ModConfig.ShowHitDirection == null || !ModConfig.ShowHitDirection.Value) return;
            BattleDirector dir = BattleDirector.Instance;
            if (dir == null || dir.Mode != BattleDirector.ViewMode.Possessed || dir.Possessed == null || dir.View == null) return;

            Texture2D px = TacticalTheme.ImGuiPixel;
            if (px == null) return;
            Color prev = GUI.color;
            float now = Time.unscaledTime;
            float yaw = dir.View.transform.eulerAngles.y;
            float cx = Screen.width * 0.5f, cy = Screen.height * 0.5f;
            float radius = Screen.height * 0.17f;
            float dot = Mathf.Max(3f, Screen.height * 0.006f);
            for (int i = 0; i < marks.Length; i++)
            {
                if (marks[i].Time <= 0f) continue;
                float alpha = HitDirectionModel.Alpha(now - marks[i].Time);
                if (alpha <= 0f) continue;
                float centre = HitDirectionModel.ScreenAngleDeg(marks[i].Travel.x, marks[i].Travel.z, yaw);
                for (int k = -9; k <= 9; k++)
                {
                    if (Mathf.Abs(k) == 4 || Mathf.Abs(k) == 7) continue;
                    float a = (centre + k * 1.6f) * 0.0174532925f;
                    float edge = 1f - Mathf.Abs(k) / 11f;
                    float size = dot * (0.45f + 0.75f * edge);
                    Color c = TacticalTheme.AccentNegative;
                    c.a = alpha * edge * 0.95f;
                    Rect markRect = new Rect(cx + Mathf.Sin(a) * radius - size * 0.5f, cy - Mathf.Cos(a) * radius - size * 0.5f, size, size);
                    // One-pixel keyline keeps the damage signal readable over snow or sky.
                    Color keyline = TacticalTheme.BgVoid;
                    keyline.a = c.a * 0.80f;
                    GUI.color = keyline;
                    GUI.DrawTexture(new Rect(markRect.x - 1f, markRect.y - 1f, markRect.width + 2f, markRect.height + 2f), px);
                    GUI.color = c;
                    GUI.DrawTexture(markRect, px);
                }
            }
            GUI.color = prev;
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Hit))]
        private static class Patch_ArenaTarget_Hit_Direction
        {
            private static void Postfix(ArenaTarget __instance, Vector3 direction)
            {
                try { Add(__instance, direction); }
                catch (Exception ex) { ModDiagnostics.LogCaught("HitDirectionHud.Hit", ex); }
            }
        }

        [HarmonyPatch(typeof(ArenaTarget), nameof(ArenaTarget.Blast))]
        private static class Patch_ArenaTarget_Blast_Direction
        {
            private static void Postfix(ArenaTarget __instance, Vector3 centre)
            {
                try
                {
                    if (__instance != null && __instance.Body != null && __instance.Body.Chest != null)
                        Add(__instance, __instance.Body.Chest.transform.position - centre);
                }
                catch (Exception ex) { ModDiagnostics.LogCaught("HitDirectionHud.Blast", ex); }
            }
        }
    }
}
