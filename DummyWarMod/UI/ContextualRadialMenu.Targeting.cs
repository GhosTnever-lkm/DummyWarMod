using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Diagnostics;
using DummyWarMod.Simulation;
using DummyWarMod.Tactics;
using DummyWarMod.Weapons;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    public sealed partial class ContextualRadialMenu
    {
        private void ApplySelectedCandidate(BattleDirector dir, CombatBrain player)
        {
            targetBrain = null;
            targetVehicle = null;
            targetDoor = null;
            targetWeapon = null;
            targetDistance = 0f;

            if (player.Body != null && player.Body.Vehicle != null)
            {
                targetVehicle = player.Body.Vehicle;
                activeContext = RadialContextKind.Vehicle;
            }
            else if (candidates.Count > 0 && candidateIndex >= 0 && candidateIndex < candidates.Count)
            {
                TargetCandidate c = candidates[candidateIndex];
                targetDistance = c.Distance;
                switch (c.Type)
                {
                    case CandidateType.Actor:
                        targetBrain = c.Brain;
                        if (c.Brain.Captive != CombatBrain.Captivity.None) activeContext = RadialContextKind.Prisoner;
                        else if (c.Brain.Team != player.Team) activeContext = RadialContextKind.ArmedEnemy;
                        else activeContext = RadialContextKind.Ally;
                        break;
                    case CandidateType.Vehicle:
                        targetVehicle = c.Vehicle;
                        activeContext = RadialContextKind.Vehicle;
                        break;
                    case CandidateType.Door:
                        targetDoor = c.DoorObj;
                        activeContext = RadialContextKind.Door;
                        break;
                    case CandidateType.GroundWeapon:
                        targetWeapon = c.Weapon;
                        activeContext = RadialContextKind.GroundWeapon;
                        break;
                }
            }
            else
            {
                activeContext = RadialContextKind.Environment;
            }

            RefreshWheelFromCurrentState(dir, player);
        }

        private void RefreshWheelFromCurrentState(BattleDirector dir, CombatBrain player)
        {
            RadialContextState ctxState = BuildCurrentContextState(player, out string targetTitle, out string targetSub);
            activeSectors = RadialInteractionModel.BuildSectors(in ctxState);

            centerBadgeText.text = RadialInteractionModel.ContextBadge(activeContext, ctxState.Language, activeSubmenu);
            centerBadgeText.color = AccentColor(ContextAccent(activeContext));
            centerTargetText.text = targetTitle;
            centerHintText.text = targetSub;

            int pages = RadialInteractionModel.GetPageCount(activeContext, activeSubmenu);
            string footer = "";
            if (activeSubmenu == RadialSubmenuKind.SurrenderDialogue)
            {
                footer = Loc("1-4 выбор • ПКМ назад", "1-4 pick • RMB back");
            }
            else
            {
                if (candidates.Count >= 2)
                    footer = Loc($"Цель {candidateIndex + 1}/{candidates.Count} [Колесо]", $"Target {candidateIndex + 1}/{candidates.Count} [Scroll]");
                if (pages > 1)
                {
                    string pg = Loc($"Стр.{activePage + 1}/{pages} [Tab]", $"P.{activePage + 1}/{pages} [Tab]");
                    footer = footer.Length > 0 ? (footer + " · " + pg) : (pg + Loc(" / Колесо", " / Scroll"));
                }
                if (footer.Length == 0)
                    footer = Loc("1-6 · Флик · ПКМ отмена", "1-6 · Flick · RMB cancel");
            }
            if (centerFooterText != null) centerFooterText.text = footer;

            int count = Math.Min(activeSectors.Count, MaxSectorSlots);
            for (int i = 0; i < MaxSectorSlots; i++)
            {
                SectorSlotView view = slotViews[i];
                if (i >= count)
                {
                    view.Root.gameObject.SetActive(false);
                    continue;
                }

                RadialSectorDef sec = activeSectors[i];
                view.Root.gameObject.SetActive(true);
                RadialInteractionModel.ComputeSectorPosition(i, count, WheelRadiusPx, out float sx, out float sy);
                view.Root.anchoredPosition = new Vector2(sx, sy);
                view.CurrentScale = 1f;
                view.Root.localScale = Vector3.one;

                if (view.KeyBadge != null) view.KeyBadge.text = (i + 1).ToString();
                view.IconText.text = sec.Icon;
                view.LabelText.text = sec.Label;
                view.HintText.text = sec.Hint;
                if (view.HoldFill != null) view.HoldFill.fillAmount = 0f;

                Color acc = AccentColor(sec.Accent);
                view.AccentBar.color = sec.Enabled ? acc : TacticalTheme.BorderHairline;
                view.IconText.color = sec.Enabled ? acc : TacticalTheme.TextMuted;
                view.LabelText.color = sec.Enabled ? TacticalTheme.TextPrimary : TacticalTheme.TextMuted;
                view.HintText.color = sec.Enabled ? TacticalTheme.TextSecondary : TacticalTheme.TextMuted;
                view.Bg.color = sec.Enabled ? TacticalTheme.BgPanel : TacticalTheme.BgPanelSoft;
                if (view.Border != null) view.Border.color = sec.Enabled ? TacticalTheme.BorderSubtle : TacticalTheme.BorderHairline;
            }
        }

        private RadialContextState BuildCurrentContextState(CombatBrain player, out string title, out string subtitle)
        {
            RadialLanguage lang = ActiveLang;
            bool playerArmed = player.Body != null && player.Body.Armed && player.Body.Rifle != null;
            bool playerHasAmmo = playerArmed && !player.Body.Rifle.Empty;
            bool playerInVeh = player.Body != null && player.Body.Vehicle != null;
            bool playerWounded = player.Severity > 0.08f;
            bool hasFlash = FlashbangSystem.Instance != null
                && (FlashbangSystem.PlayerFlashbangs > 0 || PlayerSandboxController.InfiniteAmmoEnabled);

            var st = new RadialContextState
            {
                Kind = activeContext,
                Submenu = activeSubmenu,
                Language = lang,
                PageIndex = activePage,
                PlayerArmed = playerArmed,
                PlayerHasAmmo = playerHasAmmo,
                PlayerInVehicle = playerInVeh,
                PlayerWounded = playerWounded,
                HasFlashbang = hasFlash
            };

            switch (activeContext)
            {
                case RadialContextKind.Prisoner:
                {
                    SoldierTacticalState tst = targetBrain != null ? TacticalCombatManager.Instance?.GetState(targetBrain) : null;
                    st.TargetWounded = targetBrain != null && targetBrain.Severity > 0.10f;
                    st.TargetDisarmed = tst != null && tst.CompletelyDisarmed;
                    st.TargetBound = tst != null && tst.HandsBound;
                    st.TargetInterrogated = tst != null && tst.Interrogated;
                    st.TargetTreated = tst != null && tst.TreatedByCaptor;
                    st.NearbyPrisonerCount = CountNearbyPrisoners(player, 16f);
                    title = targetBrain != null ? $"{targetBrain.name} ({targetDistance:0.0} м)" : Loc("Пленный", "Prisoner");
                    string tags = (st.TargetDisarmed ? Loc("Обыскан", "Searched") : Loc("⚠ Не обыскан", "⚠ Unsearched"))
                        + (st.TargetBound ? Loc(" · Связан", " · Bound") : "")
                        + (st.TargetWounded ? Loc(" · Ранен", " · Wounded") : "");
                    subtitle = tags;
                    break;
                }
                case RadialContextKind.ArmedEnemy:
                {
                    st.TargetArmed = targetBrain != null && targetBrain.Body != null && targetBrain.Body.Armed;
                    title = targetBrain != null ? $"{targetBrain.name} ({targetDistance:0.0} м)" : Loc("Противник", "Hostile");
                    subtitle = activeSubmenu == RadialSubmenuKind.SurrenderDialogue
                        ? Loc("Выберите реплику требования сдачи", "Choose surrender callout")
                        : Loc("Противник в прицеле • [1] Диалог сдачи", "Hostile in sight • [1] Surrender dialogue");
                    break;
                }
                case RadialContextKind.Ally:
                {
                    st.TargetWounded = targetBrain != null && targetBrain.Severity > 0.10f;
                    title = targetBrain != null ? $"{targetBrain.name} ({targetDistance:0.0} м)" : Loc("Союзник", "Ally");
                    subtitle = activePage == 0
                        ? Loc("Личный приказ бойцу • [Tab] Весь отряд", "Direct order to unit • [Tab] Whole squad")
                        : Loc("Команды всему отряду • [Tab] Личный приказ", "Squad-wide orders • [Tab] Single unit");
                    break;
                }
                case RadialContextKind.Door:
                {
                    st.DoorIsOpen = targetDoor != null && openedDoorIds.Contains(targetDoor.GetInstanceID());
                    title = Loc($"Дверь ({targetDistance:0.0} м)", $"Door ({targetDistance:0.0} m)");
                    subtitle = st.DoorIsOpen ? Loc("Открыта • Выберите действие", "Open • Choose action") : Loc("Закрыта • Проверить / Выбить / Флешка", "Closed • Check / Breach / Flash");
                    break;
                }
                case RadialContextKind.Vehicle:
                {
                    st.VehicleFlipped = targetVehicle != null && !targetVehicle.Upright;
                    title = targetVehicle != null && !string.IsNullOrEmpty(targetVehicle.Kind) ? targetVehicle.Kind : Loc("Техника", "Vehicle");
                    subtitle = playerInVeh ? Loc("Вы внутри техники", "Inside vehicle") : $"{targetDistance:0.0} м";
                    break;
                }
                case RadialContextKind.GroundWeapon:
                {
                    st.CanScavengeAmmo = CanScavengeFrom(player, targetWeapon);
                    title = targetWeapon != null && targetWeapon.Def != null ? targetWeapon.Def.Name : Loc("Оружие", "Weapon");
                    subtitle = targetWeapon != null && targetWeapon.Def != null ? $"{targetWeapon.Def.Caliber} • {targetDistance:0.0} м" : "";
                    break;
                }
                default:
                {
                    title = Loc("Тактика и отряд", "Squad & Tactics");
                    subtitle = activePage == 0
                        ? Loc("Быстрые приказы · Крик за укрытие · [Tab] Ещё", "Quick tactics · Blind shout · [Tab] More")
                        : Loc("Стр. 2: Медик · Ракета · Патроны · Погода", "Page 2: Medic · Flare · Ammo · Weather");
                    break;
                }
            }
            return st;
        }

        // =========================================================================
        //  LOS-VERIFIED MULTI-TARGET CONTEXT DETECTION
        // =========================================================================
        private static bool HasClearLineOfSight(Vector3 eye, Vector3 targetPos)
        {
            Vector3 diff = targetPos - eye;
            float dist = diff.magnitude;
            if (float.IsNaN(dist) || float.IsInfinity(dist)) return false;
            if (dist <= 0.65f) return true;
            return !Physics.Raycast(eye + (diff / dist) * 0.25f, diff / dist, dist - 0.45f, LosObstacleMask, QueryTriggerInteraction.Ignore);
        }

        private static bool LooksLikeDoor(GameObject go)
        {
            if (go == null) return false;
            string low = go.name.ToLowerInvariant();
            return low.Contains("door") || low.Contains("двер") || low.Contains("gate") || low.Contains("plank");
        }

        private void ScanVisibleCandidates(BattleDirector dir, CombatBrain player)
        {
            candidates.Clear();

            Camera cam = dir.View != null ? dir.View : ModCameraUtil.GetActiveCamera();
            Vector3 camPos = cam != null ? cam.transform.position : TacticalCombatManager.SafePos(player) + Vector3.up * 1.5f;
            Vector3 camFwd = cam != null ? cam.transform.forward : player.transform.forward;
            Vector3 playerPos = TacticalCombatManager.SafePos(player);

            // Compute aimed world point & check for Door directly ahead (<= 3.2m)
            if (Physics.Raycast(camPos + camFwd * 0.35f, camFwd, out RaycastHit aimHit, 95f, LosObstacleMask, QueryTriggerInteraction.Ignore))
            {
                targetAimPoint = aimHit.point;
                if (aimHit.distance <= 3.2f && aimHit.collider != null && LooksLikeDoor(aimHit.collider.gameObject))
                {
                    candidates.Add(new TargetCandidate
                    {
                        Type = CandidateType.Door,
                        DoorObj = aimHit.collider.gameObject,
                        Distance = aimHit.distance,
                        Score = RadialInteractionModel.ScoreTargetCandidateSafe(0f, float.IsNaN(aimHit.distance) || float.IsInfinity(aimHit.distance) ? 999f : aimHit.distance, 30f, 3.2f, isPrisoner: false, isDoor: true),
                        WorldPos = aimHit.point
                    });
                }
            }
            else
            {
                targetAimPoint = playerPos + new Vector3(camFwd.x, 0f, camFwd.z).normalized * 18f;
            }

            // 1. Visible actors (Prisoner / ArmedEnemy / Ally) — STRICT LOS check so walls NEVER leak targets!
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain c = all[i];
                if (c == null || c == player || !c.Alive) continue;
                Vector3 basePos = TacticalCombatManager.SafePos(c);
                Vector3 chestPos = basePos + Vector3.up * 1.05f;
                Vector3 headPos = basePos + Vector3.up * 1.52f;
                Vector3 toC = chestPos - camPos;
                float distSq = toC.sqrMagnitude;
                if (distSq < 0.16f || distSq > 576f) continue;
                float dist = Mathf.Sqrt(distSq);

                float ang = Vector3.Angle(camFwd, toC / dist);
                float maxAng = c.Team != player.Team ? 24f : 22f;
                if (ang > maxAng) continue;

                // Two-ray LOS check (chest or head must be genuinely visible!)
                if (!HasClearLineOfSight(camPos, chestPos) && !HasClearLineOfSight(camPos, headPos))
                    continue;

                bool isPow = c.Captive != CombatBrain.Captivity.None;
                float score = RadialInteractionModel.ScoreTargetCandidateSafe(ang, dist, maxAng, 24f, isPow);
                if (float.IsNaN(score) || float.IsInfinity(score)) continue;
                candidates.Add(new TargetCandidate
                {
                    Type = CandidateType.Actor,
                    Brain = c,
                    Distance = dist,
                    Score = score,
                    WorldPos = headPos
                });
            }

            // 2. Ground weapon (only if very close <= 3.4m)
            CarriedRifle hoveredWpn = WeaponDropPickupSystem.Instance != null ? WeaponDropPickupSystem.Instance.HoveredWeapon : null;
            if (hoveredWpn != null && hoveredWpn.Def != null && !hoveredWpn.Held)
            {
                float wDistSq = (hoveredWpn.transform.position - playerPos).sqrMagnitude;
                if (wDistSq <= 11.56f)
                {
                    float wDist = Mathf.Sqrt(wDistSq);
                    Vector3 toW = hoveredWpn.transform.position - camPos;
                    float toWSq = toW.sqrMagnitude;
                    float wAng = toWSq > 0.01f ? Vector3.Angle(camFwd, toW / Mathf.Sqrt(toWSq)) : 0f;
                    candidates.Add(new TargetCandidate
                    {
                        Type = CandidateType.GroundWeapon,
                        Weapon = hoveredWpn,
                        Distance = wDist,
                        Score = RadialInteractionModel.ScoreTargetCandidateSafe(wAng, wDist, 180f, 3.4f, isPrisoner: false) - 1.5f,
                        WorldPos = hoveredWpn.transform.position
                    });
                }
            }

            // 3. Nearby visible Vehicle (<= 9.5m)
            var vehicles = Vehicle.All;
            if (vehicles != null)
            {
                for (int i = 0; i < vehicles.Count; i++)
                {
                    Vehicle v = vehicles[i];
                    if (v == null) continue;
                    Vector3 vPos = v.Body != null ? v.Body.position : v.transform.position;
                    Vector3 toV = vPos - camPos;
                    float distSq = toV.sqrMagnitude;
                    if (distSq > 90.25f || distSq < 0.25f) continue;
                    float dist = Mathf.Sqrt(distSq);
                    float ang = Vector3.Angle(camFwd, toV / dist);
                    if (ang > 30f) continue;
                    if (!HasClearLineOfSight(camPos, vPos + Vector3.up * 1.1f)) continue;
                    candidates.Add(new TargetCandidate
                    {
                        Type = CandidateType.Vehicle,
                        Vehicle = v,
                        Distance = dist,
                        Score = RadialInteractionModel.ScoreTargetCandidateSafe(ang, dist, 30f, 9.5f, isPrisoner: false),
                        WorldPos = vPos + Vector3.up * 1.5f
                    });
                }
            }

            candidates.Sort((a, b) => (float.IsNaN(a.Score) ? 1 : (float.IsNaN(b.Score) ? -1 : a.Score.CompareTo(b.Score))));
            if (candidates.Count > 6) candidates.RemoveRange(6, candidates.Count - 6);
        }

        private static int CountNearbyPrisoners(CombatBrain player, float radius)
        {
            if (player == null) return 0;
            Vector3 pPos = TacticalCombatManager.SafePos(player);
            float radiusSq = radius * radius;
            int n = 0;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain c = all[i];
                if (c == null || !c.Alive || c.Team == player.Team || c.Captive == CombatBrain.Captivity.None) continue;
                if ((TacticalCombatManager.SafePos(c) - pPos).sqrMagnitude <= radiusSq) n++;
            }
            return n;
        }

        private static bool CanScavengeFrom(CombatBrain player, CarriedRifle groundGun)
        {
            if (player == null || groundGun == null || groundGun.Def == null) return false;
            if (groundGun.Rounds <= 0) return false;
            CarriedRifle held = player.Body != null ? player.Body.Rifle : null;
            if (held == null || held.Def == null) return false;
            return string.Equals(held.Def.Caliber, groundGun.Def.Caliber, StringComparison.OrdinalIgnoreCase);
        }
    }
}
