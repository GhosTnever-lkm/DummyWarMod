using System;
using System.Collections.Generic;
using CombatSandbox;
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
                    case CandidateType.HostileVehicle:
                        targetVehicle = c.Vehicle;
                        activeContext = RadialContextKind.HostileVehicle;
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
                HasFlashbang = hasFlash,
                TargetDistanceM = targetDistance,
                TargetInVehicle = targetBrain != null && targetBrain.Body != null && targetBrain.Body.Vehicle != null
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
                    if (activeSubmenu == RadialSubmenuKind.SurrenderDialogue)
                    {
                        subtitle = Loc("Выберите реплику требования сдачи", "Choose surrender callout");
                    }
                    else if (activePage == 0)
                    {
                        subtitle = RadialInteractionModel.IsSurrenderInRange(targetDistance)
                            ? Loc("Противник в прицеле • [Tab] Ещё команды", "Hostile targeted • [Tab] More orders")
                            : Loc("Дальний контакт (>26 м) • [Tab] Поддержка", "Distant hostile (>26 m) • [Tab] Support");
                    }
                    else
                    {
                        subtitle = Loc("Стр. 2: Фокус · Дым · Разведка · CAS · FPV", "Page 2: Focus · Smoke · Recon · CAS · FPV");
                    }
                    break;
                }
                case RadialContextKind.HostileVehicle:
                {
                    string vn = targetVehicle != null && !string.IsNullOrEmpty(targetVehicle.Kind) ? targetVehicle.Kind : Loc("Техника", "Vehicle");
                    title = $"{vn} ({targetDistance:0.0} м)";
                    subtitle = Loc("Вражеская техника • Фокус / Миномёт / FPV", "Hostile vehicle • Focus / Mortar / FPV");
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
        //  RETICLE-FIRST, REAL-BONE, LOS-VERIFIED MULTI-TARGET CONTEXT DETECTION
        // =========================================================================
        private static readonly RaycastHit[] losHitsScratch = new RaycastHit[12];
        private static readonly RaycastHit[] reticleHitsScratch = new RaycastHit[16];

        private static bool IsHostileVehicle(Vehicle v, CombatBrain player)
        {
            if (v == null || player == null) return false;
            if (player.Body != null && player.Body.Vehicle == v) return false;
            if (v.Riders != null)
            {
                for (int i = 0; i < v.Riders.Length; i++)
                {
                    ArenaTarget r = v.Riders[i];
                    if (r != null && r.Brain != null && r.Brain.Alive && r.Brain.Team != player.Team
                        && r.Brain.Captive == CombatBrain.Captivity.None)
                    {
                        return true;
                    }
                }
            }
            return v.Team >= 0 && v.Team != player.Team;
        }

        private static bool HasClearLineOfSight(Vector3 eye, Vector3 targetPos, CombatBrain player = null, Vehicle targetVeh = null)
        {
            Vector3 diff = targetPos - eye;
            float dist = diff.magnitude;
            if (float.IsNaN(dist) || float.IsInfinity(dist)) return false;
            if (dist <= 0.65f) return true;
            Vector3 dir = diff / dist;
            int hits = Physics.RaycastNonAlloc(eye + dir * 0.18f, dir, losHitsScratch, dist - 0.32f, LosObstacleMask, QueryTriggerInteraction.Ignore);
            Vehicle playerVeh = (player != null && player.Body != null) ? player.Body.Vehicle : null;
            for (int i = 0; i < hits; i++)
            {
                Collider col = losHitsScratch[i].collider;
                if (col == null) continue;
                Rigidbody rb = col.attachedRigidbody;
                if (rb != null && !rb.isKinematic && rb.mass < 95f) continue;
                if (col.GetComponentInParent<CarriedRifle>() != null || col.GetComponentInParent<RagdollBody>() != null) continue;
                if (targetVeh != null && targetVeh.Holds(col)) continue;
                if (playerVeh != null && playerVeh.Holds(col)) continue;
                return false;
            }
            return true;
        }

        private static void GetActorBodyPoints(CombatBrain c, out Vector3 head, out Vector3 chest, out Vector3 pelvis)
        {
            Vector3 basePos = TacticalCombatManager.SafePos(c);
            pelvis = basePos;
            chest = basePos + Vector3.up * 0.30f;
            head = basePos + Vector3.up * 0.65f;
            RagdollBody rb = (c != null && c.Body != null) ? c.Body.Body : null;
            if (rb == null) return;
            if (rb.Pelvis != null && rb.Pelvis.Body != null) pelvis = rb.Pelvis.Body.position;
            if (rb.Chest != null && rb.Chest.Body != null) chest = rb.Chest.Body.position;
            if (rb.Head != null && rb.Head.Body != null) head = rb.Head.Body.position;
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
            GetActorBodyPoints(player, out Vector3 playerHeadPos, out _, out _);
            ArenaTarget playerBody = player.Body;
            RagdollBody playerRagdoll = playerBody != null ? playerBody.Body : null;
            Vehicle playerVeh = playerBody != null ? playerBody.Vehicle : null;

            // 0. Direct reticle raycast (includes layer 8 HitZones so enemies in doorways/windows/cover lock cleanly!)
            CombatBrain directBrain = null;
            Vehicle directVehicle = null;
            GameObject directDoor = null;
            float directDoorDist = 999f;
            Vector3 directDoorPoint = Vector3.zero;
            float bestSolidDist = 999f;
            Vector3 bestSolidPoint = Vector3.zero;
            int rMask = ~((1 << 2) | (1 << 29));

            int rHits = Physics.RaycastNonAlloc(camPos + camFwd * 0.15f, camFwd, reticleHitsScratch, 105f, rMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < rHits; i++)
            {
                RaycastHit rh = reticleHitsScratch[i];
                Collider col = rh.collider;
                if (col == null || rh.distance >= bestSolidDist) continue;
                HitZone hz = ShotQuery.ZoneOf(col);
                if (hz != null && hz.Owner != null)
                {
                    if (playerRagdoll != null && hz.Owner == playerRagdoll) continue;
                    CombatBrain hb = hz.Owner.GetComponent<CombatBrain>();
                    if (hb == null) hb = hz.Owner.GetComponentInParent<CombatBrain>();
                    if (hb != null && hb.Alive)
                    {
                        bestSolidDist = rh.distance;
                        bestSolidPoint = rh.point;
                        directBrain = hb;
                        directVehicle = hb.Body != null ? hb.Body.Vehicle : null;
                        directDoor = null;
                    }
                    continue;
                }
                if (col.GetComponentInParent<CarriedRifle>() != null) continue;
                Rigidbody rb = col.attachedRigidbody;
                if (rb != null && !rb.isKinematic && rb.mass < 95f) continue;
                if (playerVeh != null && playerVeh.Holds(col)) continue;

                Vehicle hitVeh = col.GetComponentInParent<Vehicle>();
                if (hitVeh != null)
                {
                    bestSolidDist = rh.distance;
                    bestSolidPoint = rh.point;
                    directBrain = null;
                    directVehicle = hitVeh;
                    directDoor = null;
                    continue;
                }

                bestSolidDist = rh.distance;
                bestSolidPoint = rh.point;
                directBrain = null;
                directVehicle = null;
                directDoor = (rh.distance <= 3.2f && LooksLikeDoor(col.gameObject)) ? col.gameObject : null;
                if (directDoor != null) { directDoorDist = rh.distance; directDoorPoint = rh.point; }
            }

            if (bestSolidDist < 990f)
                targetAimPoint = bestSolidPoint;
            else
                targetAimPoint = playerPos + new Vector3(camFwd.x, 0f, camFwd.z).normalized * 18f;

            if (directDoor != null)
            {
                candidates.Add(new TargetCandidate
                {
                    Type = CandidateType.Door,
                    DoorObj = directDoor,
                    Distance = directDoorDist,
                    Score = RadialInteractionModel.ScoreTargetCandidateEx(0f, directDoorDist, 30f, 3.2f, RadialContextKind.Door, isDirectReticleHit: true),
                    WorldPos = directDoorPoint,
                    IsDirectHit = true
                });
            }

            // 1. Visible actors using real Head/Chest/Pelvis bone coordinates (enemies up to 100m, allies/POWs up to 32m)
            bool checkHeadFallback = !dir.FirstPerson;
            var all = CombatBrain.All;
            for (int i = 0; i < all.Count; i++)
            {
                CombatBrain c = all[i];
                if (c == null || c == player || !c.Alive) continue;
                bool isPow = c.Captive != CombatBrain.Captivity.None;
                bool isHostile = c.Team != player.Team && !isPow;
                float maxDist = isHostile ? RadialInteractionModel.MaxHostileTargetDistM : RadialInteractionModel.MaxAllyTargetDistM;

                GetActorBodyPoints(c, out Vector3 headPos, out Vector3 chestPos, out Vector3 pelvisPos);
                float dist = Vector3.Distance(camPos, chestPos);
                if (float.IsNaN(dist) || float.IsInfinity(dist) || dist < 0.35f || dist > maxDist) continue;

                bool isDirect = directBrain == c;
                float maxAng = RadialInteractionModel.ComputeActorConeDeg(dist, isHostile);
                float bestAng = 999f;
                Vector3 bestPt = chestPos;
                bool hasVisibleBone = isDirect;

                Vector3[] pts = { headPos, chestPos, pelvisPos };
                for (int p = 0; p < 3; p++)
                {
                    Vector3 toP = pts[p] - camPos;
                    float pd = toP.magnitude;
                    if (pd < 0.25f) continue;
                    float ang = Vector3.Angle(camFwd, toP / pd);
                    if (ang >= bestAng) continue;
                    if (!isDirect && ang > maxAng) continue;
                    if (isDirect || HasClearLineOfSight(camPos, pts[p], player, c.Body != null ? c.Body.Vehicle : null)
                        || (checkHeadFallback && HasClearLineOfSight(playerHeadPos, pts[p], player, c.Body != null ? c.Body.Vehicle : null)))
                    {
                        bestAng = ang;
                        bestPt = pts[p];
                        hasVisibleBone = true;
                    }
                }
                if (!hasVisibleBone) continue;

                RadialContextKind ctxKind = isPow ? RadialContextKind.Prisoner : (isHostile ? RadialContextKind.ArmedEnemy : RadialContextKind.Ally);
                float score = RadialInteractionModel.ScoreTargetCandidateEx(isDirect ? 0f : bestAng, dist, maxAng, maxDist, ctxKind, isDirect);
                if (float.IsNaN(score) || float.IsInfinity(score)) continue;
                candidates.Add(new TargetCandidate
                {
                    Type = CandidateType.Actor,
                    Brain = c,
                    Distance = dist,
                    Score = score,
                    WorldPos = bestPt,
                    IsDirectHit = isDirect
                });
            }

            // 2. Ground weapon (<= 3.4m AND strictly inside 28 deg cone so dropped guns never hijack enemy aiming!)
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
                    if (wAng <= 28f)
                    {
                        float wScore = RadialInteractionModel.ScoreTargetCandidateEx(wAng, wDist, 28f, 3.4f, RadialContextKind.GroundWeapon, false);
                        if (!float.IsNaN(wScore) && !float.IsInfinity(wScore))
                        {
                            candidates.Add(new TargetCandidate
                            {
                                Type = CandidateType.GroundWeapon,
                                Weapon = hoveredWpn,
                                Distance = wDist,
                                Score = wScore,
                                WorldPos = hoveredWpn.transform.position
                            });
                        }
                    }
                }
            }

            // 3. Visible Vehicles (HostileVehicle up to 100m, friendly/empty up to 10m)
            var vehicles = Vehicle.All;
            if (vehicles != null)
            {
                for (int i = 0; i < vehicles.Count; i++)
                {
                    Vehicle v = vehicles[i];
                    if (v == null || v == playerVeh) continue;
                    bool hostileVeh = IsHostileVehicle(v, player);
                    Vector3 vPos = v.Body != null ? v.Body.position : v.transform.position;
                    Vector3 vAim = vPos + Vector3.up * 1.2f;
                    Vector3 toV = vAim - camPos;
                    float distSq = toV.sqrMagnitude;
                    float vMaxDist = hostileVeh ? RadialInteractionModel.MaxHostileTargetDistM : 10f;
                    if (distSq > vMaxDist * vMaxDist || distSq < 0.25f) continue;
                    float dist = Mathf.Sqrt(distSq);
                    float ang = Vector3.Angle(camFwd, toV / dist);
                    bool isDirectV = directVehicle == v;
                    float vMaxAng = hostileVeh ? RadialInteractionModel.ComputeActorConeDeg(dist, true) : 30f;
                    if (!isDirectV && (ang > vMaxAng || !HasClearLineOfSight(camPos, vAim, player, v))) continue;

                    RadialContextKind vKind = hostileVeh ? RadialContextKind.HostileVehicle : RadialContextKind.Vehicle;
                    float vScore = RadialInteractionModel.ScoreTargetCandidateEx(isDirectV ? 0f : ang, dist, vMaxAng, vMaxDist, vKind, isDirectV);
                    if (float.IsNaN(vScore) || float.IsInfinity(vScore)) continue;
                    candidates.Add(new TargetCandidate
                    {
                        Type = hostileVeh ? CandidateType.HostileVehicle : CandidateType.Vehicle,
                        Vehicle = v,
                        Distance = dist,
                        Score = vScore,
                        WorldPos = vPos + Vector3.up * 1.5f,
                        IsDirectHit = isDirectV
                    });
                }
            }

            candidates.Sort((a, b) => (float.IsNaN(a.Score) ? 1 : (float.IsNaN(b.Score) ? -1 : a.Score.CompareTo(b.Score))));
            if (candidates.Count > 6) candidates.RemoveRange(6, candidates.Count - 6);
        }

        private void TickPassiveTargetHint(BattleDirector dir, CombatBrain player)
        {
            if (isOpen || ModConfig.ShowRadialTargetHint == null || !ModConfig.ShowRadialTargetHint.Value)
            {
                passiveHintText = null;
                return;
            }
            if (Time.unscaledTime < nextPassiveScanAt) return;
            nextPassiveScanAt = Time.unscaledTime + 0.10f;

            ScanVisibleCandidates(dir, player);
            if (candidates.Count == 0)
            {
                passiveHintText = null;
                return;
            }

            TargetCandidate top = candidates[0];
            RadialLanguage lang = ActiveLang;
            switch (top.Type)
            {
                case CandidateType.Actor:
                    if (top.Brain != null && top.Brain.Captive != CombatBrain.Captivity.None)
                    {
                        passiveHintAccent = RadialAccentKind.Warn;
                        passiveHintText = $"[Y] {RadialInteractionModel.ContextBadge(RadialContextKind.Prisoner, lang)} · {top.Brain.name} ({top.Distance:0} м)";
                    }
                    else if (top.Brain != null && top.Brain.Team != player.Team)
                    {
                        passiveHintAccent = RadialAccentKind.Danger;
                        passiveHintText = $"[Y] {RadialInteractionModel.ContextBadge(RadialContextKind.ArmedEnemy, lang)} · {top.Brain.name} ({top.Distance:0} м)";
                    }
                    else if (top.Brain != null)
                    {
                        passiveHintAccent = RadialAccentKind.Good;
                        passiveHintText = $"[Y] {RadialInteractionModel.ContextBadge(RadialContextKind.Ally, lang)} · {top.Brain.name} ({top.Distance:0} м)";
                    }
                    else passiveHintText = null;
                    break;
                case CandidateType.HostileVehicle:
                {
                    string vn = top.Vehicle != null && !string.IsNullOrEmpty(top.Vehicle.Kind) ? top.Vehicle.Kind : Loc("Техника", "Vehicle");
                    passiveHintAccent = RadialAccentKind.Danger;
                    passiveHintText = $"[Y] {RadialInteractionModel.ContextBadge(RadialContextKind.HostileVehicle, lang)} · {vn} ({top.Distance:0} м)";
                    break;
                }
                case CandidateType.Vehicle:
                {
                    string vn = top.Vehicle != null && !string.IsNullOrEmpty(top.Vehicle.Kind) ? top.Vehicle.Kind : Loc("Техника", "Vehicle");
                    passiveHintAccent = RadialAccentKind.Info;
                    passiveHintText = $"[Y] {RadialInteractionModel.ContextBadge(RadialContextKind.Vehicle, lang)} · {vn} ({top.Distance:0} м)";
                    break;
                }
                case CandidateType.Door:
                    passiveHintAccent = RadialAccentKind.Warn;
                    passiveHintText = $"[Y] {RadialInteractionModel.ContextBadge(RadialContextKind.Door, lang)} ({top.Distance:0.0} м)";
                    break;
                default:
                    passiveHintText = null;
                    break;
            }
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
