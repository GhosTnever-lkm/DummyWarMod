using CombatSandbox;
using CombatSandbox.Demo;
using DummyWarMod.Simulation;
using DummyWarMod.TestLab;
using UnityEngine;

namespace DummyWarMod.Weapons
{
    /// <summary>Live readout of the rangefinder accessory: distance and bullet drop while the player aims.</summary>
    public sealed class RangefinderHud : MonoBehaviour
    {
        private const float MaxDistance = 1200f;
        private const float Interval = 0.12f;
        private static readonly RaycastHit[] hits = new RaycastHit[24];
        private float nextAt;
        private string line = "";
        private bool visible;

        private void Update()
        {
            BattleDirector dir = BattleDirector.Instance;
            bool aiming = dir != null && dir.Mode == BattleDirector.ViewMode.Possessed && dir.Possessed != null && dir.Possessed.Alive
                && (dir.AimingDownSights || Input.GetMouseButton(1));
            if (!aiming || TestLabConfig.IsHeadless) { visible = false; return; }
            if (Time.unscaledTime < nextAt) return;
            nextAt = Time.unscaledTime + Interval;

            CarriedRifle rifle = dir.Possessed.Body != null ? dir.Possessed.Body.Rifle : null;
            visible = rifle != null && WeaponModSystem.Instance != null && WeaponModSystem.Instance.HasAccessory(rifle, AccessoryType.Rangefinder);
            if (!visible) return;
            line = Measure(rifle, dir.Possessed.Body);
        }

        private static string Measure(CarriedRifle rifle, ArenaTarget owner)
        {
            Vector3 dir = rifle.Bore;
            if (!(dir.sqrMagnitude > 1e-6f)) return "ДАЛЬНОМЕР  ---";
            dir.Normalize();
            float best = MaxDistance;
            int count = Physics.RaycastNonAlloc(rifle.transform.position, dir, hits, MaxDistance, -5, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                RaycastHit h = hits[i];
                if (h.collider == null || h.distance < 0.5f || h.distance >= best || h.collider.transform.IsChildOf(rifle.transform)) continue;
                HitZone zone = ShotQuery.ZoneOf(h.collider);
                if (owner != null && (h.collider.transform.IsChildOf(owner.transform) || (zone != null && zone.Owner == owner.Body))) continue; // own arms and gear
                best = h.distance;
            }
            if (best >= MaxDistance) return "ДАЛЬНОМЕР  ---";
            string text = $"ДАЛЬНОМЕР  {best:0} м";
            if (rifle.Def != null && GunsmithModuleModel.TryDrop(best, rifle.Def.MuzzleVelocity, out float drop) && drop >= 0.01f)
                text += $"  ·  падение ≈{drop * 100f:0} см";
            return text;
        }

        private void OnGUI()
        {
            if (!visible || Event.current == null || Event.current.type != EventType.Repaint) return;
            if (GameMenu.Blocking || UI.ModUI.IsAnyWindowOpen || UI.OperatorLoadoutUI.IsOpen) return;
            UI.TacticalTheme.DrawHudChip(new Rect(Screen.width * 0.5f - 130f, Screen.height * 0.76f, 260f, 24f),
                line, UI.TacticalTheme.TextPrimary, UI.TacticalTheme.AccentPositive);
        }
    }
}
