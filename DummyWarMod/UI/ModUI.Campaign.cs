using System;
using System.Collections.Generic;
using CombatSandbox.Demo;
using DummyWarMod.Missions;
using DummyWarMod.Simulation;
using UnityEngine;
using UnityEngine.UI;

namespace DummyWarMod.UI
{
    /// <summary>Campaign page of the mod menu and the result card after a campaign battle.</summary>
    public sealed partial class ModUI
    {
        private const int CampaignTab = 3;
        private const float PageWidth = 694f;

        private bool confirmNewCampaign;
        private bool confirmRetreat;
        private int campaignDeskPage; // 0: orders, 1: roster, 2: log; UI state only.

        public void OpenCampaign() => OpenCampaignPage(0);

        private void OpenCampaignPage(int page)
        {
            campaignDeskPage = page;
            confirmRetreat = false;
            confirmNewCampaign = false;
            menuTab = CampaignTab;
            SetWindows(true, false);
        }

        /// <summary>Redraws the page without jumping back to the top.</summary>
        private void RefreshCampaignPage()
        {
            ScrollRect scroll = menuPanelObj != null ? menuPanelObj.GetComponentInChildren<ScrollRect>() : null;
            Vector2 at = scroll != null && scroll.content != null ? scroll.content.anchoredPosition : Vector2.zero;
            RebuildMenu();
            scroll = menuPanelObj.GetComponentInChildren<ScrollRect>();
            if (scroll != null && scroll.content != null)
                scroll.content.anchoredPosition = SquadCampaignSystem.Instance?.HasSaveError == true ? Vector2.zero : at;
        }

        private float BuildCampaignMenuContent(RectTransform content, float y)
        {
            SquadCampaignSystem campaign = SquadCampaignSystem.Instance;
            if (campaign == null) return y;
            SquadCampaignRoster r = campaign.Roster;

            if (campaign.HasSaveError)
            {
                y = AddParagraph(content, y, "Изменения кампании не удалось сохранить. После перезапуска они могут быть потеряны.", 45f, TacticalTheme.AccentWarning);
                AddWideButton(content, y, "ПОВТОРИТЬ СОХРАНЕНИЕ", TacticalButtonStyle.Secondary, () =>
                {
                    campaign.Save();
                    RefreshCampaignPage();
                }, 36f);
                y -= 46f;
            }

            if (r.Outcome == CampaignOutcome.NotStarted) return BuildCampaignIntro(content, y, campaign);

            MissionDirector md = MissionDirector.Instance;
            bool onMission = md != null && md.ActiveDef != null && md.ActiveDef.IsCampaign
                && (md.IsAwaitingStart || md.State.Status == MissionStatus.Active);

            if (!onMission) confirmRetreat = false;
            y = BuildCampaignHeader(content, y, r);
            y = BuildDeskNav(content, y, r);
            if (campaignDeskPage == 1)
                return BuildCampaignSquad(content, y, campaign, locked: onMission || r.Outcome != CampaignOutcome.Running);
            if (campaignDeskPage == 2)
            {
                y = BuildCampaignHistory(content, y, r);
                return !onMission && r.Outcome == CampaignOutcome.Running ? BuildCampaignRestart(content, y, campaign) : y;
            }
            if (onMission) return BuildCampaignOnMission(content, y, md);
            return r.Outcome == CampaignOutcome.Running ? BuildCampaignChoices(content, y, campaign) : BuildCampaignEnding(content, y, campaign);
        }

        private float BuildCampaignIntro(RectTransform content, float y, SquadCampaignSystem campaign)
        {
            DeskLabel(content, "КАМПАНИЯ    /    БРИФИНГ", 14, TacticalTheme.AccentBrass, 8, y, PageWidth, 22, true);
            DeskLabel(content, "Операция «Рубеж»", 30, TacticalTheme.TextPrimary, 8, y - 23, PageWidth, 45, true);
            y -= 80;
            y = BuildDeskMetrics(content, y, new[] { "ЭТАПЫ", "СОСТАВ ОТРЯДА", "МЕСТ В ГРУППЕ" },
                new[] { CampaignModel.Stages.Length, CampaignModel.SquadSize, CampaignModel.TeamSize });
            y = AddParagraph(content, y, "Один отряд проходит операцию от первого задания до последнего. Выбирайте, кто выйдет на задание, а кто останется восстанавливаться.", 38f);
            y = AddParagraph(content, y, "Опыт повышает точность. Усталость и подавление снижают боеспособность; ранения требуют времени. Погибшие в строй не возвращаются.", 42f);
            y = AddParagraph(content, y, "Отдых и поражения дают противнику время усилиться. После начала боя выход с карты считается отступлением.", 40f, TacticalTheme.AccentWarning);
            AddWideButton(content, y, "НАЧАТЬ ОПЕРАЦИЮ", TacticalButtonStyle.PrimaryOrange, () =>
            {
                campaignDeskPage = 0;
                campaign.StartNewCampaign();
                RebuildMenu();
            });
            return y - 56f;
        }

        private float BuildCampaignHeader(RectTransform content, float y, SquadCampaignRoster r)
        {
            int total = CampaignModel.Stages.Length;
            int current = Mathf.Clamp(r.Stage, 0, total - 1);
            string name = r.Outcome == CampaignOutcome.Won ? "Рубеж взят" : CampaignModel.Stages[current].TitleRu;
            DeskLabel(content, "ОПЕРАЦИЯ «РУБЕЖ»", 14, TacticalTheme.AccentBrass, 8, y, 410, 22, true);
            DeskLabel(content, $"ДЕНЬ {r.Day:00}    /    ЭТАП {current + 1:00} ИЗ {total:00}", 14,
                TacticalTheme.TextSecondary, 415, y, PageWidth - 407, 22, true, TextAnchor.MiddleRight);
            DeskLabel(content, name, 28, TacticalTheme.TextPrimary, 8, y - 23, PageWidth, 38, true);
            y -= 68f;
            // One continuous route strip. The log lists all stage names at normal reading size.
            const float gap = 4f;
            float w = (PageWidth - gap * (total - 1)) / total;
            for (int i = 0; i < total; i++)
            {
                bool done = r.Outcome == CampaignOutcome.Won || i < r.Stage;
                bool now = i == r.Stage && r.Outcome == CampaignOutcome.Running;
                DeskRule(content, "Stage_" + i, 8f + i * (w + gap), y, w, now ? 5f : 3f,
                    done ? TacticalTheme.AccentPositive : now ? TacticalTheme.AccentBrass : TacticalTheme.BorderSubtle);
            }
            return y - 16f;
        }

        private float BuildDeskNav(RectTransform content, float y, SquadCampaignRoster r)
        {
            string[] labels = { "ЗАДАНИЕ", "ОТРЯД  /  " + r.Members.Count, "ЖУРНАЛ" };
            const float gap = 4f;
            float w = (PageWidth - gap * 2f) / 3f;
            for (int i = 0; i < labels.Length; i++)
            {
                int page = i;
                Button nav = TacticalTheme.CreateButton(content, labels[i],
                    page == campaignDeskPage ? TacticalButtonStyle.Selected : TacticalButtonStyle.Ghost, () =>
                    {
                        if (campaignDeskPage == page) return;
                        campaignDeskPage = page;
                        confirmNewCampaign = false;
                        confirmRetreat = false;
                        RebuildMenu();
                    }, 15, bold: true, objName: "CampaignDesk_" + i);
                Place((RectTransform)nav.transform, new Vector2(0, 1), new Vector2(8 + i * (w + gap), y), new Vector2(w, 38));
            }
            return y - 52f;
        }

        private static float BuildDeskMetrics(RectTransform content, float y, string[] labels, int[] values)
        {
            Image band = TacticalTheme.CreatePanel(content, "CampaignManifest", TacticalTheme.BgCard, raycast: false);
            Place(band.rectTransform, new Vector2(0, 1), new Vector2(8, y), new Vector2(PageWidth, 55));
            float w = PageWidth / labels.Length;
            for (int i = 0; i < labels.Length; i++)
            {
                float x = i * w;
                if (i > 0) DeskRule(band.transform, "ColumnRule", x, -10, 1, 35, TacticalTheme.BorderHairline);
                DeskLabel(band.transform, labels[i], 12, TacticalTheme.TextSecondary, x + 10, -4, w - 16, 18, true);
                DeskLabel(band.transform, values[i].ToString(), 21, TacticalTheme.TextPrimary, x + 10, -21, w - 16, 29, true);
            }
            return y - 65f;
        }

        private static string EnemyForecastRu(SquadCampaignRoster r)
        {
            int change = CampaignModel.EnemyChange(r);
            if (change == 0) return "Силы противника обычные";
            var why = new List<string>();
            if (r.Alarm > 0) why.Add("подтянул резервы");
            if (r.Alarm < 0) why.Add("понёс потери в прошлом бою");
            if (r.Intel) why.Add("есть документы");
            if (r.EnemyCutMissions > 0) why.Add("ослаблен вашей победой");
            return $"Противник {(change > 0 ? "сильнее" : "слабее")} обычного ({change:+0;-0}): {string.Join(", ", why)}";
        }

        private float BuildCampaignChoices(RectTransform content, float y, SquadCampaignSystem campaign)
        {
            SquadCampaignRoster r = campaign.Roster;
            CampaignStage stage = CampaignModel.CurrentStage(r);
            DeskLabel(content, stage.Options.Length > 1 ? "ПРИКАЗ    /    ВЫБЕРИТЕ НАПРАВЛЕНИЕ" : "ПРИКАЗ НА ВЫХОД", 14,
                TacticalTheme.AccentBrass, 8, y, PageWidth, 22, true);
            y = AddParagraph(content, y - 24, stage.BriefRu, 22f, TacticalTheme.TextPrimary);
            if (stage.Options.Length > 1)
                y = AddParagraph(content, y, "Выбор закрывает другое направление после победы.", 20f, TacticalTheme.AccentBrass);

            string problem = CampaignModel.WhyCannotFightRu(r);
            foreach (CampaignOption option in stage.Options)
            {
                CampaignOption chosen = option;
                MissionDefinition def = CampaignModel.BuildBattle(r, option);
                Image card = TacticalTheme.CreatePanel(content, "CampaignOption_" + option.MissionId, TacticalTheme.BgCard, raycast: false);
                Place(card.rectTransform, new Vector2(0, 1), new Vector2(8, y), new Vector2(PageWidth, 150));
                DeskRule(card.transform, "Keyline", 0, 0, 3, 48, TacticalTheme.AccentBrass);

                string waves = def.TotalWaves > 1 ? $", волн: {def.TotalWaves}" : "";
                float p = -8;
                p = DeskFlow(card.transform, def.ShortTitleRu, 21, TacticalTheme.TextPrimary, 16, p, PageWidth - 32, 27, true) - 2;
                p = DeskFlow(card.transform, $"{def.MapNameRu}  /  {MissionCatalog.LightingLabelRu(def.RecommendedLighting)}  /  {def.AllyCount} против {def.EnemyCount}{waves}",
                    14, TacticalTheme.TextSecondary, 16, p, PageWidth - 32, 21) - 4;
                p = DeskFlow(card.transform, def.ObjectiveShortRu, 16, TacticalTheme.TextPrimary, 16, p, PageWidth - 32, 23) - 8;
                DeskRule(card.transform, "RewardDivider", 16, p, PageWidth - 32, 1, TacticalTheme.BorderHairline);
                float foot = p - 6;
                float bottom = DeskFlow(card.transform, "За победу: " + option.RewardRu, 14, TacticalTheme.TextSecondary, 16,
                    foot, PageWidth - 185, 35);
                float h = -Mathf.Min(bottom, foot - 36) + 8;
                card.rectTransform.sizeDelta = new Vector2(PageWidth, h);

                Button go = TacticalTheme.CreateButton(card.transform, "В БОЙ", problem == null ? TacticalButtonStyle.PrimaryOrange : TacticalButtonStyle.Secondary, () =>
                {
                    if (CampaignModel.WhyCannotFightRu(campaign.Roster) != null) return;
                    SetWindows(false, false);
                    campaign.Launch(chosen);
                }, 14, bold: true);
                go.interactable = problem == null;
                Place((RectTransform)go.transform, new Vector2(1, 1), new Vector2(-12, foot), new Vector2(138, 36));
                y -= h + 10;
            }
            if (problem != null) y = AddParagraph(content, y, problem, 42f, TacticalTheme.AccentWarning);

            Button rest = TacticalTheme.CreateButton(content, "День отдыха", TacticalButtonStyle.Secondary, () =>
            {
                campaign.TakeRestDay();
                RefreshCampaignPage();
            }, 13, bold: true);
            Place((RectTransform)rest.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(150f, 36f));
            Text hint = TacticalTheme.CreateText(content,
                r.Alarm < CampaignModel.MaxAlarm ? "Усталость спадёт, раненые станут на день ближе к строю. Противник усилится на 1." : "Противник уже собрал все резервы, хуже от отдыха не станет.",
                12, TacticalTheme.TextSecondary);
            Place(hint.rectTransform, new Vector2(0f, 1f), new Vector2(170f, y), new Vector2(520f, 36f));
            return AddParagraph(content, y - 45, EnemyForecastRu(r), 22);
        }

        private float BuildCampaignOnMission(RectTransform content, float y, MissionDirector md)
        {
            y = AddSection(content, y, "ОТРЯД НА ЗАДАНИИ");
            y = AddParagraph(content, y, md.ActiveDef.ShortTitleRu + ". " + (md.IsAwaitingStart
                ? "Бой ещё не начат, задание можно отменить без последствий."
                : "При отступлении выжившие вернутся, но бой будет проигран."), 38f);

            if (md.IsAwaitingStart)
            {
                confirmRetreat = false;
                AddWideButton(content, y, "Отменить задание", TacticalButtonStyle.Danger, () =>
                {
                    MissionDirector.StopActiveMission();
                    RebuildMenu();
                });
                return y - 56f;
            }

            AddWideButton(content, y, confirmRetreat ? "Подтвердить отступление: бой будет проигран" : "Отступить",
                TacticalButtonStyle.Danger, () =>
            {
                if (!confirmRetreat)
                {
                    confirmRetreat = true;
                    RefreshCampaignPage();
                    return;
                }
                confirmRetreat = false;
                SetWindows(false, false);
                md.RetreatFromCampaign();
            });
            y -= 56f;

            if (confirmRetreat)
            {
                AddWideButton(content, y, "Продолжить бой", TacticalButtonStyle.Secondary, () =>
                {
                    confirmRetreat = false;
                    RefreshCampaignPage();
                }, 34f);
                y -= 46f;
            }
            return y;
        }
        private float BuildCampaignEnding(RectTransform content, float y, SquadCampaignSystem campaign)
        {
            SquadCampaignRoster r = campaign.Roster;
            bool won = r.Outcome == CampaignOutcome.Won;
            y = AddSection(content, y, won ? "ПОБЕДА" : "ОПЕРАЦИЯ ПРОВАЛЕНА");
            y = AddParagraph(content, y, won
                ? $"Рубеж взят за {r.Day} дн. Дошли бойцов: {r.Members.Count}, потеряно: {r.TotalLosses}."
                : $"Отряд погиб на этапе «{CampaignModel.Stages[Mathf.Clamp(r.Stage, 0, CampaignModel.Stages.Length - 1)].TitleRu}», день {r.Day}.",
                22f, won ? TacticalTheme.AccentPositive : TacticalTheme.AccentNegative);
            AddWideButton(content, y, "НОВАЯ ОПЕРАЦИЯ", TacticalButtonStyle.PrimaryOrange, () =>
            {
                campaignDeskPage = 0;
                campaign.StartNewCampaign();
                RebuildMenu();
            });
            return y - 56f;
        }

        private float BuildCampaignSquad(RectTransform content, float y, SquadCampaignSystem campaign, bool locked)
        {
            SquadCampaignRoster r = campaign.Roster;
            if (r.Members.Count == 0) return y;
            int ready = 0;
            foreach (SquadMemberRecord m in r.Members) if (m.CanFight) ready++;
            y = BuildDeskMetrics(content, y, new[] { "В СТРОЮ", "РАНЕНЫ", "РЕЗЕРВ", "ПОДМОГА", "ПОТЕРИ" },
                new[] { ready, r.Members.Count - ready, r.Reserves, r.ReliefsLeft, r.TotalLosses });
            y = AddSection(content, y, $"ВЕДОМОСТЬ ОТРЯДА   /   В ГРУППЕ {CampaignModel.DeployedCount(r)} ИЗ {CampaignModel.TeamSize}");
            if (!locked)
            {
                AddWideButton(content, y, "Выбрать самых боеспособных", TacticalButtonStyle.Ghost, () =>
                {
                    CampaignModel.PickTeam(r, rebuild: true);
                    campaign.Save();
                    RefreshCampaignPage();
                }, 34f);
                y -= 42f;
            }
            foreach (SquadMemberRecord m in r.Members) y = BuildSoldierRow(content, y, campaign, m, locked);
            return y - 4f;
        }

        private float BuildSoldierRow(RectTransform content, float y, SquadCampaignSystem campaign, SquadMemberRecord member, bool locked)
        {
            SquadCampaignRoster r = campaign.Roster;
            Image row = TacticalTheme.CreatePanel(content, "Soldier_" + member.Id, TacticalTheme.BgCard, raycast: false);
            Place(row.rectTransform, new Vector2(0, 1), new Vector2(8, y), new Vector2(PageWidth, 100));
            if (member.Deployed || !member.CanFight)
                DeskRule(row.transform, "Readiness", 0, 0, 3, 32,
                    member.CanFight ? TacticalTheme.AccentBrass : TacticalTheme.AccentWarning);
            float py = DeskFlow(row.transform, member.Callsign + "   /   " + member.Role, 18, TacticalTheme.TextPrimary, 12, -5, 338, 25, true);
            int next = SquadCampaignModel.XpForNextLevel(member.VeteranLevel);
            string xp = next > 0 ? $"{member.ExperienceXp}/{next} опыта" : "высший уровень";
            py = DeskFlow(row.transform, $"{member.GetRankRu()} · ур. {member.VeteranLevel} · {xp}", 14, TacticalTheme.TextSecondary, 12, py, 338, 19);
            py = DeskFlow(row.transform, $"Боёв: {member.MissionsSurvived}  /  устранений: {member.Kills}",
                13, TacticalTheme.TextSecondary, 12, py, 338, 18);
            string character = BotPersonalityModel.ArchetypeNameRu(SquadCampaignSystem.CharacterOf(member).Archetype).ToLowerInvariant();
            py = DeskFlow(row.transform, $"{character} · {CampaignModel.RolePerkRu(member.Role)}", 13,
                TacticalTheme.TextSecondary, 12, py, 338, 18);
            AddGauge(row, 364f, -8f, "Мораль", member.Morale01, member.Morale01 < 0.4f ? TacticalTheme.AccentNegative : TacticalTheme.AccentPositive);
            AddGauge(row, 364f, -34f, "Усталость", member.Fatigue01, member.Fatigue01 > 0.6f ? TacticalTheme.AccentWarning : TacticalTheme.AccentBrass);
            float aim = 1f / CampaignModel.GetCombatEffect(r, member).AimErrorMult - 1f;
            DeskLabel(row.transform, $"Меткость {Mathf.RoundToInt(aim * 100f):+0;-0;0}%", 13,
                aim < -0.005f ? TacticalTheme.AccentWarning : TacticalTheme.TextSecondary, 364, -60, 143, 20);
            float rowH = Mathf.Max(88, -py + 6);
            row.rectTransform.sizeDelta = new Vector2(PageWidth, rowH);
            DeskRule(row.transform, "RowRule", 0, -rowH + 1, PageWidth, 1, TacticalTheme.BorderHairline);

            string state = member.CanFight ? (member.Deployed ? "ИДЁТ В БОЙ" : "ОТДЫХАЕТ") : $"РАНЕН, ДНЕЙ: {member.WoundedDays}";
            TacticalButtonStyle style = !member.CanFight ? TacticalButtonStyle.Danger : (member.Deployed ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary);
            Button deploy = TacticalTheme.CreateButton(row.transform, state, style, () =>
            {
                if (!CampaignModel.ToggleDeployed(r, member)) return;
                campaign.Save();
                RefreshCampaignPage();
            }, 12, bold: true);
            deploy.interactable = !locked && member.CanFight && (member.Deployed || CampaignModel.DeployedCount(r) < CampaignModel.TeamSize);
            Place((RectTransform)deploy.transform, new Vector2(1f, 1f), new Vector2(-10f, -8f), new Vector2(156f, 33f));

            WeaponDef weapon = WeaponCatalog.Get(member.PreferredWeaponId);
            Button arm = TacticalTheme.CreateButton(row.transform, (weapon != null ? weapon.Name : member.PreferredWeaponId) + "  »", TacticalButtonStyle.Secondary, () =>
            {
                member.PreferredWeaponId = SquadCampaignModel.NextWeapon(member);
                campaign.Save();
                RefreshCampaignPage();
            }, 12);
            arm.interactable = !locked;
            Place((RectTransform)arm.transform, new Vector2(1f, 1f), new Vector2(-10f, -47f), new Vector2(156f, 33f));
            return y - rowH - 3;
        }

        private float BuildCampaignHistory(RectTransform content, float y, SquadCampaignRoster r)
        {
            y = AddSection(content, y, "МАРШРУТ ОПЕРАЦИИ");
            for (int i = 0; i < CampaignModel.Stages.Length; i++)
            {
                bool done = r.Outcome == CampaignOutcome.Won || i < r.Stage;
                bool now = i == r.Stage && r.Outcome == CampaignOutcome.Running;
                string flag = done ? "ПРОЙДЕН" : now ? "ТЕКУЩИЙ" : "ВПЕРЕДИ";
                DeskLabel(content, (i + 1).ToString("00"), 14, TacticalTheme.TextSecondary, 12, y, 46, 24, true);
                DeskLabel(content, CampaignModel.Stages[i].TitleRu, 16, TacticalTheme.TextPrimary, 58, y, 460, 24, now);
                DeskLabel(content, flag, 12, done ? TacticalTheme.AccentPositive : now ? TacticalTheme.AccentBrass : TacticalTheme.TextMuted,
                    520, y, 172, 24, true, TextAnchor.MiddleRight);
                y -= 26;
            }
            y -= 8;
            if (r.Fallen.Count > 0)
            {
                y = AddSection(content, y, $"НЕ ВЕРНУЛИСЬ ({r.Fallen.Count})");
                for (int i = r.Fallen.Count - 1; i >= 0; i--)
                {
                    FallenSoldierRecord f = r.Fallen[i];
                    y = AddParagraph(content, y, $"{f.Callsign}, {f.Rank.ToLowerInvariant()}, {f.Role.ToLowerInvariant()}  ·  {(f.Captured ? "попал в плен" : "погиб")}: {f.PlaceRu}, день {f.Day}  ·  боёв {f.Missions}, убил {f.Kills}", 20f);
                }
                y -= 6f;
            }
            y = AddSection(content, y, "ЖУРНАЛ");
            for (int i = r.Journal.Count - 1; i >= Mathf.Max(0, r.Journal.Count - 8); i--) y = AddParagraph(content, y, r.Journal[i], 20f);
            return y - 6f;
        }

        private float BuildCampaignRestart(RectTransform content, float y, SquadCampaignSystem campaign)
        {
            AddWideButton(content, y, confirmNewCampaign ? "Точно начать заново? Этот отряд будет потерян" : "Начать операцию заново",
                confirmNewCampaign ? TacticalButtonStyle.Danger : TacticalButtonStyle.Ghost, () =>
            {
                bool restart = confirmNewCampaign;
                confirmNewCampaign = !confirmNewCampaign;
                if (restart)
                {
                    campaignDeskPage = 0;
                    campaign.StartNewCampaign();
                    RebuildMenu();
                }
                else RefreshCampaignPage();
            }, 34f);
            return y - 46f;
        }

        // ---------------------------------------------------------------- result card

        private void RebuildCampaignResultCard(MissionDefinition def, MissionRuntimeState st, CampaignReport report)
        {
            DestroyMissionResultCard();
            bool win = st.Status == MissionStatus.Victory;
            Color headerCol = win ? TacticalTheme.AccentPositive : TacticalTheme.AccentNegative;

            Image card = TacticalTheme.CreatePanel(root, "MissionResultCard", TacticalTheme.BgPanel, TacticalTheme.BorderSubtle, raycast: true);
            card.gameObject.AddComponent<TacticalCanvasFade>();
            Place(card.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(640f, 220f));
            missionResultObj = card.gameObject;

            DeskRule(card.transform, "ResultMark", 0, 0, 4, 70, headerCol);
            DeskLabel(card.transform, "ОПЕРАЦИЯ «РУБЕЖ»    /    ОТЧЁТ", 14, TacticalTheme.AccentBrass, 22, -12, 596, 22, true);
            DeskLabel(card.transform, win ? "Задание выполнено" : "Задание провалено", 27, headerCol, 22, -34, 596, 40, true);
            float y = DeskFlow(card.transform, $"{def.ShortTitleRu}. {st.ResultReasonRu}", 15,
                TacticalTheme.TextSecondary, 22, -77, 596, 24) - 10;
            DeskRule(card.transform, "ResultRule", 22, y, 596, 1, TacticalTheme.BorderSubtle);
            y -= 6;
            foreach (SoldierReport s in report.Soldiers)
            {
                float left = DeskFlow(card.transform, s.Callsign, 16, TacticalTheme.TextPrimary, 22, y, 180, 26, true);
                float right = DeskFlow(card.transform, FateRu(s), 14, FateColor(s.Fate), 204, y, 414, 26);
                y = Mathf.Min(left, right);
            }
            if (report.Recruits.Count > 0)
                y = DeskFlow(card.transform, "Пополнение: " + string.Join(", ", report.Recruits), 14, TacticalTheme.TextSecondary, 22, y, 596, 26);
            y = DeskFlow(card.transform, report.ConsequenceRu, 15, TacticalTheme.AccentBrass, 22, y - 4, 596, 28);
            card.rectTransform.sizeDelta = new Vector2(640, -y + 78);

            Button squad = TacticalTheme.CreateButton(card.transform, "К отряду", TacticalButtonStyle.PrimaryOrange, () =>
            {
                MissionDirector.Instance?.DismissResultCard();
                DestroyMissionResultCard();
                OpenCampaignPage(1);
            }, 14, bold: true);
            Place((RectTransform)squad.transform, new Vector2(0f, 0f), new Vector2(26f, 18f), new Vector2(288f, 42f));

            Button close = TacticalTheme.CreateButton(card.transform, "Остаться на поле боя", TacticalButtonStyle.Secondary, () =>
            {
                MissionDirector.Instance?.DismissResultCard();
                DestroyMissionResultCard();
                SyncCursor();
            }, 14);
            Place((RectTransform)close.transform, new Vector2(1f, 0f), new Vector2(-26f, 18f), new Vector2(288f, 42f));
            TacticalTheme.ApplyTypography(card.transform);
        }

        private static string FateRu(SoldierReport s)
        {
            string kills = s.Kills > 0 ? $"  ·  убил {s.Kills}" : "";
            if (s.Fate == SoldierFate.Killed) return "погиб" + kills;
            if (s.Fate == SoldierFate.Captured) return "попал в плен" + kills;
            string state = s.Fate == SoldierFate.Wounded ? $"ранен, дней: {s.WoundedDays}" : "цел";
            return state + kills + $"  ·  опыт +{s.XpGained}" + (s.LevelUp > 0 ? $"  ·  новый уровень {s.LevelUp}" : "");
        }

        private static Color FateColor(SoldierFate fate)
            => fate == SoldierFate.Fine ? TacticalTheme.AccentPositive
                : (fate == SoldierFate.Wounded ? TacticalTheme.AccentWarning : TacticalTheme.AccentNegative);

        // ---------------------------------------------------------------- small helpers

        private static Text DeskLabel(Transform parent, string value, int size, Color color, float x, float top,
            float width, float height, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft)
        {
            Text t = TacticalTheme.CreateText(parent, value, size, color, align, bold, wrap: true);
            Place(t.rectTransform, new Vector2(0, 1), new Vector2(x, top), new Vector2(width, height));
            return t;
        }

        private static float DeskFlow(Transform parent, string value, int size, Color color, float x, float top,
            float width, float minHeight, bool bold = false)
        {
            Text t = DeskLabel(parent, value, size, color, x, top, width, minHeight, bold);
            float h = Mathf.Max(minHeight, Mathf.Ceil(t.preferredHeight) + 3f);
            t.rectTransform.sizeDelta = new Vector2(width, h);
            return top - h;
        }

        private static void DeskRule(Transform parent, string name, float x, float top, float width, float height, Color color)
            => Place(TacticalTheme.CreateHairline(parent, name, color).rectTransform,
                new Vector2(0, 1), new Vector2(x, top), new Vector2(width, height));

        private static float AddParagraph(RectTransform content, float y, string text, float height, Color? color = null)
            => DeskFlow(content, text, 15, color ?? TacticalTheme.TextSecondary, 12, y, PageWidth - 16, height) - 5;

        private static void AddWideButton(RectTransform content, float y, string label, TacticalButtonStyle style, Action onClick, float height = 44f)
        {
            Button b = TacticalTheme.CreateButton(content, label, style, onClick, 14, bold: true);
            Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(PageWidth, height));
        }

        private static void AddGauge(Image row, float x, float top, string label, float value01, Color color)
        {
            DeskLabel(row.transform, label, 12, TacticalTheme.TextSecondary, x, top, 89, 16);
            DeskLabel(row.transform, Mathf.RoundToInt(Mathf.Clamp01(value01) * 100f) + "%", 12, color,
                x + 87, top, 53, 16, true, TextAnchor.MiddleRight);
            DeskRule(row.transform, "Track", x, top - 18, 140, 3, TacticalTheme.BarTrack);
            DeskRule(row.transform, "Fill", x, top - 18, 140 * Mathf.Clamp01(value01), 3, color);
        }
    }
}
