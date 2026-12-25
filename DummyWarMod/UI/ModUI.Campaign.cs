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

        public void OpenCampaign()
        {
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
            if (scroll != null && scroll.content != null) scroll.content.anchoredPosition = at;
        }

        private float BuildCampaignMenuContent(RectTransform content, float y)
        {
            SquadCampaignSystem campaign = SquadCampaignSystem.Instance;
            if (campaign == null) return y;
            SquadCampaignRoster r = campaign.Roster;

            if (r.Outcome == CampaignOutcome.NotStarted) return BuildCampaignIntro(content, y, campaign);

            MissionDirector md = MissionDirector.Instance;
            bool onMission = md != null && md.ActiveDef != null && md.ActiveDef.IsCampaign
                && (md.IsAwaitingStart || md.State.Status == MissionStatus.Active);

            y = BuildCampaignHeader(content, y, r);
            if (onMission) y = BuildCampaignOnMission(content, y, md);
            else if (r.Outcome == CampaignOutcome.Running) y = BuildCampaignChoices(content, y, campaign);
            else y = BuildCampaignEnding(content, y, campaign);

            y = BuildCampaignSquad(content, y, campaign, locked: onMission || r.Outcome != CampaignOutcome.Running);
            y = BuildCampaignHistory(content, y, r);
            if (!onMission && r.Outcome == CampaignOutcome.Running) y = BuildCampaignRestart(content, y, campaign);
            return y;
        }

        private float BuildCampaignIntro(RectTransform content, float y, SquadCampaignSystem campaign)
        {
            y = AddSection(content, y, "ОПЕРАЦИЯ «РУБЕЖ»");
            y = AddParagraph(content, y,
                $"{CampaignModel.Stages.Length} этапов и один отряд из {CampaignModel.SquadSize} бойцов. На задание идут до {CampaignModel.TeamSize}, остальные отдыхают.\n\n"
                + "Бойцы набирают опыт и стреляют точнее. Уставшие и подавленные воюют хуже. Раненые пропускают дни, погибшие не возвращаются.\n\n"
                + "Победа помогает в следующих боях, поражение и лишний день отдыха усиливают противника. "
                + "Бой кампании нельзя переиграть: выход с карты считается отступлением.", 172f);
            AddWideButton(content, y, "НАЧАТЬ ОПЕРАЦИЮ", TacticalButtonStyle.PrimaryOrange, () =>
            {
                campaign.StartNewCampaign();
                RebuildMenu();
            });
            return y - 56f;
        }

        private float BuildCampaignHeader(RectTransform content, float y, SquadCampaignRoster r)
        {
            int total = CampaignModel.Stages.Length;
            string stage = r.Outcome == CampaignOutcome.Won ? "ОПЕРАЦИЯ ЗАВЕРШЕНА" : $"ЭТАП {Mathf.Min(r.Stage + 1, total)} ИЗ {total}";
            y = AddSection(content, y, $"ОПЕРАЦИЯ «РУБЕЖ»  ·  ДЕНЬ {r.Day}  ·  {stage}");

            const float gap = 6f;
            float w = (PageWidth - gap * (total - 1)) / total;
            for (int i = 0; i < total; i++)
            {
                bool done = i < r.Stage, now = i == r.Stage && r.Outcome == CampaignOutcome.Running;
                Image box = TacticalTheme.CreatePanel(content, "Stage_" + i,
                    done ? TacticalTheme.AccentPosDim : (now ? TacticalTheme.BgSelected : TacticalTheme.BgCard),
                    now ? TacticalTheme.BorderFocus : TacticalTheme.BorderHairline, raycast: false);
                Place(box.rectTransform, new Vector2(0f, 1f), new Vector2(8f + i * (w + gap), y), new Vector2(w, 36f));
                Text t = TacticalTheme.CreateText(box.transform, CampaignModel.Stages[i].TitleRu, 10,
                    done ? TacticalTheme.AccentPositive : (now ? TacticalTheme.TextPrimary : TacticalTheme.TextMuted), TextAnchor.MiddleCenter, now, wrap: true);
                Place(t.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(w - 6f, 32f));
            }
            y -= 46f;
            return AddParagraph(content, y, $"Пополнение в резерве: {r.Reserves}   ·   Потери: {r.TotalLosses}   ·   {EnemyForecastRu(r)}", 20f);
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
            y = AddSection(content, y, stage.Options.Length > 1 ? "ВЫБЕРИТЕ ОДНО ЗАДАНИЕ" : "СЛЕДУЮЩЕЕ ЗАДАНИЕ");
            y = AddParagraph(content, y, stage.BriefRu, 22f);

            string problem = CampaignModel.WhyCannotFightRu(r);
            foreach (CampaignOption option in stage.Options)
            {
                CampaignOption chosen = option;
                MissionDefinition def = CampaignModel.BuildBattle(r, option);
                Image card = TacticalTheme.CreatePanel(content, "CampaignOption_" + option.MissionId, TacticalTheme.BgCard, TacticalTheme.BorderSubtle, raycast: false);
                Place(card.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(PageWidth, 98f));

                string waves = def.TotalWaves > 1 ? $", волн: {def.TotalWaves}" : "";
                AddCardText(card, def.ShortTitleRu, 15, TacticalTheme.TextPrimary, -8f, 22f, bold: true);
                AddCardText(card, $"{def.MapNameRu}  ·  {MissionCatalog.LightingLabelRu(def.RecommendedLighting)}  ·  {def.AllyCount} против {def.EnemyCount}{waves}", 11, TacticalTheme.AccentBrass, -31f, 18f);
                AddCardText(card, def.ObjectiveShortRu, 12, TacticalTheme.TextSecondary, -51f, 18f);
                AddCardText(card, "За победу: " + option.RewardRu, 12, TacticalTheme.AccentPositive, -72f, 18f);

                Button go = TacticalTheme.CreateButton(card.transform, "В БОЙ", problem == null ? TacticalButtonStyle.PrimaryOrange : TacticalButtonStyle.Secondary, () =>
                {
                    if (CampaignModel.WhyCannotFightRu(campaign.Roster) != null) return;
                    SetWindows(false, false);
                    campaign.Launch(chosen);
                }, 14, bold: true);
                go.interactable = problem == null;
                Place((RectTransform)go.transform, new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(112f, 42f));
                y -= 104f;
            }
            if (problem != null) y = AddParagraph(content, y, problem, 22f, TacticalTheme.AccentWarning);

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
            return y - 46f;
        }

        private float BuildCampaignOnMission(RectTransform content, float y, MissionDirector md)
        {
            y = AddSection(content, y, "ОТРЯД НА ЗАДАНИИ");
            y = AddParagraph(content, y, md.ActiveDef.ShortTitleRu + ". " + (md.IsAwaitingStart
                ? "Бой ещё не начат, задание можно отменить без последствий."
                : "При отступлении выжившие вернутся, но бой будет проигран."), 22f);
            AddWideButton(content, y, md.IsAwaitingStart ? "Отменить задание" : "Отступить", TacticalButtonStyle.Danger, () =>
            {
                if (md.IsAwaitingStart)
                {
                    MissionDirector.StopActiveMission();
                    RebuildMenu();
                }
                else
                {
                    SetWindows(false, false);
                    md.RetreatFromCampaign();
                }
            });
            return y - 56f;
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
                campaign.StartNewCampaign();
                RebuildMenu();
            });
            return y - 56f;
        }

        private float BuildCampaignSquad(RectTransform content, float y, SquadCampaignSystem campaign, bool locked)
        {
            SquadCampaignRoster r = campaign.Roster;
            if (r.Members.Count == 0) return y;
            y = AddSection(content, y, $"ОТРЯД  ·  В БОЙ ИДУТ {CampaignModel.DeployedCount(r)} ИЗ {CampaignModel.TeamSize}");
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
            Image row = TacticalTheme.CreatePanel(content, "Soldier_" + member.Id,
                member.Deployed ? TacticalTheme.BgSelected : TacticalTheme.BgCard,
                member.Deployed ? TacticalTheme.BorderFocus : TacticalTheme.BorderHairline, raycast: false);
            Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(PageWidth, 80f));

            AddRowText(row, $"{member.Callsign}  ·  {member.Role}", 15, TacticalTheme.TextPrimary, -8f, bold: true);
            int next = SquadCampaignModel.XpForNextLevel(member.VeteranLevel);
            string xp = next > 0 ? $"опыт {member.ExperienceXp} из {next}" : "высший уровень";
            AddRowText(row, $"{member.GetRankRu()}, уровень {member.VeteranLevel} ({xp})  ·  боёв {member.MissionsSurvived}, убил {member.Kills}", 11, TacticalTheme.AccentBrass, -30f);
            string character = BotPersonalityModel.ArchetypeNameRu(SquadCampaignSystem.CharacterOf(member).Archetype).ToLowerInvariant();
            AddRowText(row, $"Характер: {character}  ·  {CampaignModel.RolePerkRu(member.Role)}", 11, TacticalTheme.TextSecondary, -52f);

            AddGauge(row, 342f, -10f, "Мораль", member.Morale01, member.Morale01 < 0.4f ? TacticalTheme.AccentNegative : TacticalTheme.AccentPositive);
            AddGauge(row, 342f, -31f, "Усталость", member.Fatigue01, member.Fatigue01 > 0.6f ? TacticalTheme.AccentNegative : TacticalTheme.AccentBrass);
            float aim = 1f / CampaignModel.GetCombatEffect(r, member).AimErrorMult - 1f;
            Place(TacticalTheme.CreateText(row.transform, $"Меткость {Mathf.RoundToInt(aim * 100f):+0;-0;0}%", 11,
                aim < -0.005f ? TacticalTheme.AccentWarning : TacticalTheme.TextSecondary).rectTransform,
                new Vector2(0f, 1f), new Vector2(342f, -52f), new Vector2(180f, 18f));

            string state = member.CanFight ? (member.Deployed ? "ИДЁТ В БОЙ" : "ОТДЫХАЕТ") : $"РАНЕН, ДНЕЙ: {member.WoundedDays}";
            TacticalButtonStyle style = !member.CanFight ? TacticalButtonStyle.Danger : (member.Deployed ? TacticalButtonStyle.Selected : TacticalButtonStyle.Secondary);
            Button deploy = TacticalTheme.CreateButton(row.transform, state, style, () =>
            {
                if (!CampaignModel.ToggleDeployed(r, member)) return;
                campaign.Save();
                RefreshCampaignPage();
            }, 12, bold: true);
            deploy.interactable = !locked && member.CanFight && (member.Deployed || CampaignModel.DeployedCount(r) < CampaignModel.TeamSize);
            Place((RectTransform)deploy.transform, new Vector2(1f, 1f), new Vector2(-10f, -8f), new Vector2(152f, 30f));

            WeaponDef weapon = WeaponCatalog.Get(member.PreferredWeaponId);
            Button arm = TacticalTheme.CreateButton(row.transform, (weapon != null ? weapon.Name : member.PreferredWeaponId) + "  »", TacticalButtonStyle.Secondary, () =>
            {
                member.PreferredWeaponId = SquadCampaignModel.NextWeapon(member);
                campaign.Save();
                RefreshCampaignPage();
            }, 12);
            arm.interactable = !locked;
            Place((RectTransform)arm.transform, new Vector2(1f, 1f), new Vector2(-10f, -42f), new Vector2(152f, 30f));
            return y - 86f;
        }

        private float BuildCampaignHistory(RectTransform content, float y, SquadCampaignRoster r)
        {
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
            float height = 212f + report.Soldiers.Count * 26f + (report.Recruits.Count > 0 ? 26f : 0f);

            Image card = TacticalTheme.CreatePanel(root, "MissionResultCard", TacticalTheme.BgPanel, TacticalTheme.BorderSubtle, raycast: true);
            card.gameObject.AddComponent<TacticalCanvasFade>();
            Place(card.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(640f, height));
            missionResultObj = card.gameObject;

            void Line(string text, int size, Color col, float top, float h, TextAnchor align, bool bold = false)
                => Place(TacticalTheme.CreateText(card.transform, text, size, col, align, bold, wrap: true).rectTransform,
                    new Vector2(0.5f, 1f), new Vector2(0f, top), new Vector2(588f, h));

            Line(win ? "ЗАДАНИЕ ВЫПОЛНЕНО" : "ЗАДАНИЕ ПРОВАЛЕНО", 24, headerCol, -18f, 34f, TextAnchor.MiddleCenter, true);
            Line($"{def.ShortTitleRu}. {st.ResultReasonRu}", 13, TacticalTheme.TextSecondary, -54f, 36f, TextAnchor.UpperCenter);

            float y = -98f;
            foreach (SoldierReport s in report.Soldiers)
            {
                Line(s.Callsign, 14, TacticalTheme.TextPrimary, y, 24f, TextAnchor.MiddleLeft, true);
                Line(FateRu(s), 13, FateColor(s.Fate), y, 24f, TextAnchor.MiddleRight);
                y -= 26f;
            }
            if (report.Recruits.Count > 0)
            {
                Line("Пополнение: " + string.Join(", ", report.Recruits), 13, TacticalTheme.AccentSteel, y, 24f, TextAnchor.MiddleLeft);
                y -= 26f;
            }
            Line(report.ConsequenceRu, 13, TacticalTheme.AccentBrass, y - 4f, 36f, TextAnchor.UpperLeft);

            Button squad = TacticalTheme.CreateButton(card.transform, "К отряду", TacticalButtonStyle.PrimaryOrange, () =>
            {
                MissionDirector.Instance?.DismissResultCard();
                DestroyMissionResultCard();
                OpenCampaign();
            }, 14, bold: true);
            Place((RectTransform)squad.transform, new Vector2(0f, 0f), new Vector2(26f, 18f), new Vector2(288f, 42f));

            Button close = TacticalTheme.CreateButton(card.transform, "Остаться на поле боя", TacticalButtonStyle.Secondary, () =>
            {
                MissionDirector.Instance?.DismissResultCard();
                DestroyMissionResultCard();
                SyncCursor();
            }, 14);
            Place((RectTransform)close.transform, new Vector2(1f, 0f), new Vector2(-26f, 18f), new Vector2(288f, 42f));
            UIKit.ApplyFont(card.transform);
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

        private static float AddParagraph(RectTransform content, float y, string text, float height, Color? color = null)
        {
            Text t = TacticalTheme.CreateText(content, text, 12, color ?? TacticalTheme.TextSecondary, TextAnchor.UpperLeft, false, wrap: true);
            Place(t.rectTransform, new Vector2(0f, 1f), new Vector2(12f, y), new Vector2(PageWidth - 12f, height));
            return y - height - 4f;
        }

        private static void AddWideButton(RectTransform content, float y, string label, TacticalButtonStyle style, Action onClick, float height = 44f)
        {
            Button b = TacticalTheme.CreateButton(content, label, style, onClick, 14, bold: true);
            Place((RectTransform)b.transform, new Vector2(0f, 1f), new Vector2(8f, y), new Vector2(PageWidth, height));
        }

        private static void AddCardText(Image card, string text, int size, Color color, float top, float height, bool bold = false)
            => Place(TacticalTheme.CreateText(card.transform, text, size, color, TextAnchor.MiddleLeft, bold).rectTransform,
                new Vector2(0f, 1f), new Vector2(14f, top), new Vector2(540f, height));

        private static void AddRowText(Image row, string text, int size, Color color, float top, bool bold = false)
            => Place(TacticalTheme.CreateText(row.transform, text, size, color, TextAnchor.MiddleLeft, bold).rectTransform,
                new Vector2(0f, 1f), new Vector2(14f, top), new Vector2(320f, 20f));

        private static void AddGauge(Image row, float x, float top, string label, float value01, Color color)
        {
            Place(TacticalTheme.CreateText(row.transform, label, 11, TacticalTheme.TextSecondary).rectTransform,
                new Vector2(0f, 1f), new Vector2(x, top), new Vector2(66f, 18f));
            Image track = TacticalTheme.CreateHairline(row.transform, "Track", TacticalTheme.BarTrack);
            Place(track.rectTransform, new Vector2(0f, 1f), new Vector2(x + 70f, top - 6f), new Vector2(104f, 6f));
            Image fill = TacticalTheme.CreateHairline(track.transform, "Fill", color);
            Place(fill.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(104f * Mathf.Clamp01(value01), 6f));
        }
    }
}
