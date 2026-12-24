namespace DummyWarMod.Simulation
{
    public enum MissionStage { Approach, Contact, Secure, Regroup, Extract }
    public enum MissionResponse { None, Reinforce, Intercept, Counterattack, GuardLastTarget, CutOff, RetakeSector }

    // The first committed route fixes a reserve order, not a mandatory waypoint.
    // Objective events may skip contact entirely (e.g. a remote HVT kill).
    public static class MissionTactics
    {
        public static string ApproachRu(int number)
        {
            switch (number)
            {
                case 1: return "К штабу: двор или боковой вход";
                case 2: return "Держите этаж или встречайте у ворот";
                case 3: return "Заходите прямо или сбоку; берегите заложников";
                case 4: return "К караулке: по шоссе или вдоль края";
                case 5: return "Обойдите отель или атакуйте с площади";
                case 6: return "На высоту напрямую или по краю окопов";
                case 7: return "Начните с любого склада";
                case 8: return "Прикройте раненых или перехватите засаду";
                case 9: return "Удерживайте док или идите к ангару";
                case 10: return "Займите холм или передовые окопы";
                case 11: return "К узлу под дымом или в обход шоссе";
                case 12: return "К редуту через проход или в обход";
                case 13: return "Первым отключите любой из двух узлов";
                case 14: return "Укрепите центр или перекройте проспект";
                case 15: return "К маяку: по центру или по северному и южному коридорам";
                default: return null;
            }
        }

        public static void Advance(MissionDefinition def, ref MissionRuntimeState st, in MissionTickInput input)
        {
            bool defense = def.ObjectiveKind == MissionObjectiveKind.WaveDefense;
            bool perimeter = defense || def.ObjectiveKind == MissionObjectiveKind.AmbushCasevac;
            if (defense && st.NextWaveCountdownSec > 0f)
            {
                st.Stage = MissionStage.Regroup;
                st.Response = MissionResponse.None;
                return;
            }

            if (st.Stage == MissionStage.Approach || st.Stage == MissionStage.Regroup)
            {
                bool committed = perimeter ? st.ElapsedSec >= 5f : input.ApproachReached || input.AlliesInPrimaryZone > 0;
                if (committed)
                {
                    st.Stage = MissionStage.Contact;
                    st.TookFlank = input.Flanking;
                    st.Response = st.TookFlank ? MissionResponse.Intercept : MissionResponse.Reinforce;
                }
            }

            switch (def.ObjectiveKind)
            {
                case MissionObjectiveKind.AssaultAndHold:
                    if (st.HoldProgressSec >= def.HoldTargetSec * 0.45f)
                        Secure(ref st, MissionResponse.Counterattack);
                    break;
                case MissionObjectiveKind.WaveDefense:
                    if (st.EnemyHoldSec >= 3f) Secure(ref st, MissionResponse.Counterattack);
                    break;
                case MissionObjectiveKind.HostageRescue:
                    if (st.PrimaryComplete) Secure(ref st, MissionResponse.None);
                    else if (input.AliveEnemies <= def.EnemyCount / 2) Secure(ref st, MissionResponse.Counterattack);
                    break;
                case MissionObjectiveKind.HvtElimination:
                case MissionObjectiveKind.DemolitionRaid:
                    if (st.PrimaryComplete)
                    {
                        st.Stage = MissionStage.Extract;
                        st.Response = MissionResponse.CutOff;
                    }
                    else if (input.TargetsDestroyed > 0) Secure(ref st, MissionResponse.GuardLastTarget);
                    break;
                case MissionObjectiveKind.AmbushCasevac:
                    if (input.StabilizedVips > 0 || st.HoldProgressSec >= def.HoldTargetSec * 0.5f)
                        Secure(ref st, MissionResponse.Counterattack);
                    break;
                case MissionObjectiveKind.ThreeZoneDomination:
                    if (st.AlphaScore >= def.DominationScoreTarget * 0.5f ||
                        (input.Zone1Owner == 0 && (input.Zone0Owner == 0 || input.Zone2Owner == 0)))
                        Secure(ref st, MissionResponse.RetakeSector);
                    break;
            }

            if (st.Stage == MissionStage.Approach && st.ElapsedSec <= 6f)
            {
                string hint = ApproachRu(def.Number);
                if (hint != null) st.StatusBannerRu = def.TitleRu + "  |  " + hint;
            }
        }

        private static void Secure(ref MissionRuntimeState st, MissionResponse response)
        {
            st.Stage = MissionStage.Secure;
            st.Response = response;
        }
    }
}
