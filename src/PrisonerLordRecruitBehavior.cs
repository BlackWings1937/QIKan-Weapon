using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace EasternAutocracy
{
    public class PrisonerLordRecruitBehavior : CampaignBehaviorBase
    {
        private const float RejectCooldownDays = 3f;

        private enum EvalStatus
        {
            Cooldown,
            HardRefuse,
            Willing
        }

        private readonly Dictionary<string, double> _rejectCooldownUntilDay = new Dictionary<string, double>();

        private EvalStatus _evalStatus;
        private int _currentBribeCost;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        public override void SyncData(IDataStore dataStore)
        {
            string serialized = SerializeCooldowns();
            dataStore.SyncData("_ed_recruitCooldowns", ref serialized);
            if (dataStore.IsLoading)
            {
                DeserializeCooldowns(serialized);
            }
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            if (starter == null)
            {
                return;
            }

            AddDialogs(starter);
        }

        private void AddDialogs(CampaignGameStarter starter)
        {
            starter.AddPlayerLine(
                "ed_recruit_prisoner_start",
                "hero_main_options",
                "ed_recruit_lord_eval",
                "{=ed_recruit_player_start}Why waste away in chains? Abandon your old banner and serve in my clan instead.",
                CanOfferIndividualRecruit,
                EvaluatePrisonerRecruit,
                120,
                null,
                null);

            starter.AddDialogLine(
                "ed_recruit_lord_cooldown_line",
                "ed_recruit_lord_eval",
                "hero_main_options",
                "{=ed_recruit_lord_cooldown}I already gave you my answer. Do not ask me again for a few days.",
                () => _evalStatus == EvalStatus.Cooldown,
                null,
                100,
                null);

            starter.AddDialogLine(
                "ed_recruit_lord_hard_refuse_line",
                "ed_recruit_lord_eval",
                "hero_main_options",
                "{=ed_recruit_lord_refuse_hard}Never! My honor is not for sale—I would rather rot in your dungeon than betray my oath!",
                () => _evalStatus == EvalStatus.HardRefuse,
                OnHardRefuseConsequence,
                100,
                null);

            starter.AddDialogLine(
                "ed_recruit_lord_price_line",
                "ed_recruit_lord_eval",
                "ed_recruit_player_confirm",
                "{=ed_recruit_lord_price}Captivity leaves few choices... If you pay {ED_RECRUIT_COST} denars to settle my affairs, I will sever my old ties and join your clan.",
                () => _evalStatus == EvalStatus.Willing,
                null,
                100,
                null);

            starter.AddPlayerLine(
                "ed_recruit_player_pay_line",
                "ed_recruit_player_confirm",
                "ed_recruit_lord_accepted",
                "{=ed_recruit_player_pay}Agreed. Here are {ED_RECRUIT_COST} denars—welcome to my clan.",
                null,
                ExecuteIndividualRecruit,
                100,
                CheckPlayerGoldForRecruit,
                null);

            starter.AddPlayerLine(
                "ed_recruit_player_cancel_line",
                "ed_recruit_player_confirm",
                "hero_main_options",
                "{=ed_recruit_player_cancel}That price is too steep for now. Stay in chains a while longer.",
                null,
                null,
                90,
                null,
                null);

            starter.AddDialogLine(
                "ed_recruit_lord_sworn_line",
                "ed_recruit_lord_accepted",
                "close_window",
                "{=ed_recruit_lord_sworn}My sword and loyalty belong to your clan from this day forward!",
                null,
                null,
                100,
                null);
        }

        private static bool CanOfferIndividualRecruit()
        {
            Hero prisoner = Hero.OneToOneConversationHero;
            if (prisoner == null || prisoner == Hero.MainHero || !prisoner.IsLord || !prisoner.IsAlive || !prisoner.IsPrisoner)
            {
                return false;
            }

            PartyBase captorParty = prisoner.PartyBelongedToAsPrisoner;
            bool heldByPlayer = captorParty == PartyBase.MainParty ||
                                (captorParty != null &&
                                 captorParty.IsSettlement &&
                                 captorParty.Settlement.OwnerClan == Clan.PlayerClan);
            if (!heldByPlayer)
            {
                return false;
            }

            // Strictly disallow faction rulers (kings/emperors) and clan leaders.
            if (prisoner.IsFactionLeader ||
                prisoner.Clan == null ||
                prisoner.Clan == Clan.PlayerClan ||
                prisoner.Clan.Leader == prisoner)
            {
                return false;
            }

            if (prisoner.MapFaction == null || Hero.MainHero?.MapFaction == null)
            {
                return false;
            }

            return FactionManager.IsAtWarAgainstFaction(Hero.MainHero.MapFaction, prisoner.MapFaction);
        }

        private void EvaluatePrisonerRecruit()
        {
            Hero prisoner = Hero.OneToOneConversationHero;
            if (prisoner == null || Hero.MainHero == null)
            {
                _evalStatus = EvalStatus.HardRefuse;
                return;
            }

            if (IsOnCooldown(prisoner))
            {
                _evalStatus = EvalStatus.Cooldown;
                return;
            }

            int relation = Hero.MainHero.GetRelation(prisoner);
            int honor = prisoner.GetTraitLevel(DefaultTraits.Honor);
            int charm = Hero.MainHero.GetSkillValue(DefaultSkills.Charm);
            float renown = Clan.PlayerClan?.Renown ?? 0f;

            if ((honor >= 2 && relation < -20 && charm < 150 && renown < 2000f) ||
                (relation <= -60 && honor >= 1))
            {
                _evalStatus = EvalStatus.HardRefuse;
                return;
            }

            int rawCost = 30000
                        + prisoner.Level * 1500
                        + honor * 15000
                        - relation * 400
                        - charm * 45
                        - Math.Min(25000, (int)(renown * 5f));

            int roundedCost = (int)(Math.Round(rawCost / 500.0) * 500);
            _currentBribeCost = Math.Max(10000, Math.Min(200000, roundedCost));
            _evalStatus = EvalStatus.Willing;

            MBTextManager.SetTextVariable("ED_RECRUIT_COST", _currentBribeCost);
        }

        private void OnHardRefuseConsequence()
        {
            Hero prisoner = Hero.OneToOneConversationHero;
            if (prisoner != null && !string.IsNullOrEmpty(prisoner.StringId))
            {
                _rejectCooldownUntilDay[prisoner.StringId] = CampaignTime.Now.ToDays + RejectCooldownDays;
            }
        }

        private bool CheckPlayerGoldForRecruit(out TextObject explanation)
        {
            if (Hero.MainHero != null && Hero.MainHero.Gold >= _currentBribeCost)
            {
                explanation = null;
                return true;
            }

            explanation = new TextObject("{=ed_recruit_not_enough_gold}You do not have enough gold.");
            return false;
        }

        private void ExecuteIndividualRecruit()
        {
            Hero prisoner = Hero.OneToOneConversationHero;
            if (prisoner == null || Hero.MainHero == null || Clan.PlayerClan == null)
            {
                return;
            }

            try
            {
                GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, prisoner, _currentBribeCost, false);

                Clan oldClan = prisoner.Clan;

                if (prisoner.GovernorOf != null)
                {
                    ChangeGovernorAction.RemoveGovernorOf(prisoner);
                }

                // Default divorce: only recruit this hero so enemy spouses do not cause cross-clan conflicts.
                if (prisoner.Spouse != null)
                {
                    prisoner.Spouse = null;
                }

                EndCaptivityAction.ApplyByReleasedByChoice(prisoner, Hero.MainHero);

                prisoner.Clan = Clan.PlayerClan;

                if (prisoner.HeroState != Hero.CharacterStates.Active)
                {
                    prisoner.ChangeState(Hero.CharacterStates.Active);
                }

                if (MobileParty.MainParty != null)
                {
                    AddHeroToPartyAction.Apply(prisoner, MobileParty.MainParty, true);
                }

                ChangeRelationAction.ApplyPlayerRelation(prisoner, 15, false, true);

                if (oldClan?.Leader != null && oldClan.Leader.IsAlive && oldClan.Leader != prisoner)
                {
                    ChangeRelationAction.ApplyPlayerRelation(oldClan.Leader, -15, false, true);
                }

                TextObject msg = new TextObject("{=ed_recruit_success_msg}[Prisoner Recruitment] {HERO} has defected to your clan and joined your party!");
                msg.SetTextVariable("HERO", prisoner.Name);
                InformationManager.DisplayMessage(new InformationMessage(msg.ToString(), Color.FromUint(0xFF22C55E)));
            }
            catch (Exception ex)
            {
                InformationManager.DisplayMessage(
                    new InformationMessage($"[EasternAutocracy] Prisoner recruit error: {ex.Message}", Colors.Red));
            }
        }

        private bool IsOnCooldown(Hero hero)
        {
            if (hero == null || !_rejectCooldownUntilDay.TryGetValue(hero.StringId, out double untilDay))
            {
                return false;
            }

            if (CampaignTime.Now.ToDays < untilDay)
            {
                return true;
            }

            _rejectCooldownUntilDay.Remove(hero.StringId);
            return false;
        }

        private string SerializeCooldowns()
        {
            if (_rejectCooldownUntilDay.Count == 0)
            {
                return string.Empty;
            }

            double nowDays = CampaignTime.Now.ToDays;
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, double> kv in _rejectCooldownUntilDay)
            {
                if (kv.Value <= nowDays || string.IsNullOrEmpty(kv.Key))
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.Append(';');
                }
                sb.Append(kv.Key);
                sb.Append('=');
                sb.Append(kv.Value.ToString("R", CultureInfo.InvariantCulture));
            }

            return sb.ToString();
        }

        private void DeserializeCooldowns(string raw)
        {
            _rejectCooldownUntilDay.Clear();
            if (string.IsNullOrEmpty(raw))
            {
                return;
            }

            string[] entries = raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < entries.Length; i++)
            {
                int eq = entries[i].IndexOf('=');
                if (eq <= 0 || eq >= entries[i].Length - 1)
                {
                    continue;
                }

                string id = entries[i].Substring(0, eq);
                string valStr = entries[i].Substring(eq + 1);
                if (double.TryParse(valStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double untilDay))
                {
                    _rejectCooldownUntilDay[id] = untilDay;
                }
            }
        }
    }
}
