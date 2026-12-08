using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Map;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace EasternAutocracy
{
    public class PeacetimeWagerBattleBehavior : CampaignBehaviorBase
    {
        private const float CooldownDays = 10f;

        private readonly Dictionary<string, double> _cooldownUntilDayByHeroId = new Dictionary<string, double>();

        private int _selectedWagerAmount;
        private bool _lordAcceptsWager;

        private bool _pendingLaunchWagerBattle;
        private bool _wagerActive;
        private Hero _wagerLord;
        private MobileParty _wagerParty;
        private MapEvent _wagerMapEvent;
        private int _wagerAmount;
        private float _wagerSavedCrimeRating;

        private bool _postWagerCleanupActive;
        private Hero _postWagerLord;
        private MapEvent _postWagerMapEvent;
        private MobileParty _postWagerParty;
        private double _postWagerCleanupUntilDay;
        private int _postWagerRemainingTicks;
        private bool _hasPreBattleSnapshots;
        private readonly Dictionary<string, int> _preBattleItemCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _preBattlePrisonerCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _preBattleMemberCounts = new Dictionary<string, int>();

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.GameMenuOpened.AddNonSerializedListener(this, OnGameMenuOpened);
            CampaignEvents.OnPlayerBattleEndEvent.AddNonSerializedListener(this, OnPlayerBattleEnd);
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
            CampaignEvents.TickEvent.AddNonSerializedListener(this, OnTick);
        }

        public override void SyncData(IDataStore dataStore)
        {
            string serialized = SerializeCooldowns();
            dataStore.SyncData("_ed_wagerCooldowns", ref serialized);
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
                "ed_wager_challenge_start",
                "hero_main_options",
                "ed_wager_select_amount",
                "{=ed_wager_player_start}How about a wagered mock battle between our armies? Put your gold where your pride is.",
                CanChallengeLordToWager,
                null,
                120,
                null,
                null);

            starter.AddDialogLine(
                "ed_wager_lord_ask",
                "ed_wager_select_amount",
                "ed_wager_choose_bet",
                "{=ed_wager_lord_ask_amount}Bold words. How much gold are you willing to wager on this clash?",
                null,
                null,
                100,
                null);

            AddStakeOption(starter, "ed_wager_bet_5k", "{=ed_wager_bet_5k}Wager 5,000 denars.", 5000);
            AddStakeOption(starter, "ed_wager_bet_20k", "{=ed_wager_bet_20k}Wager 20,000 denars.", 20000);
            AddStakeOption(starter, "ed_wager_bet_50k", "{=ed_wager_bet_50k}Wager 50,000 denars.", 50000);
            AddStakeOption(starter, "ed_wager_bet_100k", "{=ed_wager_bet_100k}Wager 100,000 denars.", 100000);

            starter.AddPlayerLine(
                "ed_wager_cancel",
                "ed_wager_choose_bet",
                "lord_pretalk",
                "{=ed_wager_player_cancel}Never mind. Let us speak of other matters.",
                null,
                null,
                90,
                null,
                null);

            starter.AddDialogLine(
                "ed_wager_lord_accept_line",
                "ed_wager_lord_evaluate",
                "close_window",
                "{=ed_wager_lord_accept}Very well! {ED_WAGER_GOLD} denars it is. Form your ranks and let steel decide the winner!",
                () => _lordAcceptsWager,
                OnLordAcceptsWagerConsequence,
                100,
                null);

            starter.AddDialogLine(
                "ed_wager_lord_backdown_line",
                "ed_wager_lord_evaluate",
                "close_window",
                "{=ed_wager_lord_backdown}Hmph... There is no honor in throwing my troops away against you. Take these {ED_WAGER_GOLD} denars and leave us in peace.",
                () => !_lordAcceptsWager,
                OnLordBacksDownConsequence,
                100,
                null);
        }

        private void AddStakeOption(CampaignGameStarter starter, string id, string text, int amount)
        {
            starter.AddPlayerLine(
                id,
                "ed_wager_choose_bet",
                "ed_wager_lord_evaluate",
                text,
                null,
                () => OnStakeSelected(amount),
                100,
                (out TextObject explanation) => CheckPlayerHasGold(amount, out explanation),
                null);
        }

        private static bool CheckPlayerHasGold(int amount, out TextObject explanation)
        {
            if (Hero.MainHero != null && Hero.MainHero.Gold >= amount)
            {
                explanation = null;
                return true;
            }

            explanation = new TextObject("{=ed_wager_not_enough_gold}You do not have enough gold.");
            return false;
        }

        private bool CanChallengeLordToWager()
        {
            if (_wagerActive || _pendingLaunchWagerBattle)
            {
                return false;
            }

            Hero lord = Hero.OneToOneConversationHero;
            if (lord == null || lord == Hero.MainHero || !lord.IsLord || !lord.IsAlive || lord.IsPrisoner)
            {
                return false;
            }

            if (lord.MapFaction == null || Hero.MainHero?.MapFaction == null || lord.MapFaction == Hero.MainHero.MapFaction)
            {
                return false;
            }

            if (FactionManager.IsAtWarAgainstFaction(Hero.MainHero.MapFaction, lord.MapFaction))
            {
                return false;
            }

            if (PlayerEncounter.Current == null || PlayerEncounter.Battle != null)
            {
                return false;
            }

            MobileParty lordParty = MobileParty.ConversationParty;
            if (lordParty == null ||
                lordParty.LeaderHero != lord ||
                lordParty.CurrentSettlement != null ||
                lordParty.Army != null ||
                lordParty.MapEvent != null)
            {
                return false;
            }

            return !IsOnCooldown(lord);
        }

        private void OnStakeSelected(int betAmount)
        {
            _selectedWagerAmount = betAmount;
            Hero lord = Hero.OneToOneConversationHero;
            MobileParty lordParty = MobileParty.ConversationParty;
            _lordAcceptsWager = EvaluateLordAcceptsWager(lord, lordParty, betAmount);
            MBTextManager.SetTextVariable("ED_WAGER_GOLD", betAmount);
        }

        private static bool EvaluateLordAcceptsWager(Hero lord, MobileParty lordParty, int betAmount)
        {
            if (lord == null || lordParty == null || MobileParty.MainParty == null)
            {
                return true;
            }

            float playerStrength = Math.Max(1f, PartyBase.MainParty.EstimatedStrength);
            float lordStrength = Math.Max(1f, lordParty.Party.EstimatedStrength);
            float strengthRatio = lordStrength / playerStrength;

            // Strength balance is the primary driver (parity = 0, outnumbered = negative).
            float score = (strengthRatio - 0.85f) * 2.2f;

            // Player renown intimidates lower-renown lords.
            float playerRenown = Clan.PlayerClan?.Renown ?? 0f;
            float lordRenown = lord.Clan?.Renown ?? 0f;
            float renownDiff = playerRenown - lordRenown;
            score -= Math.Max(-0.8f, Math.Min(1.6f, renownDiff / 1800f));

            // Worse relation makes a lord easier to provoke into fighting.
            int relation = Hero.MainHero != null ? Hero.MainHero.GetRelation(lord) : 0;
            score -= Math.Max(-0.7f, Math.Min(0.7f, relation / 50f));

            // Personality traits: Valor encourages fighting, Calculating makes them avoid bad odds.
            int valor = lord.GetTraitLevel(DefaultTraits.Valor);
            int calculating = lord.GetTraitLevel(DefaultTraits.Calculating);
            score += valor * 0.45f;
            score -= calculating * 0.25f;

            // Heavy stake pressure relative to lord's personal wealth makes them hesitate.
            float stakePressure = betAmount / Math.Max(10000f, lord.Gold + 15000f);
            score -= Math.Min(1.2f, stakePressure * 0.45f);

            return score >= 0f;
        }

        private void OnLordAcceptsWagerConsequence()
        {
            Hero lord = Hero.OneToOneConversationHero;
            MobileParty lordParty = MobileParty.ConversationParty;
            if (lord == null || lordParty == null)
            {
                return;
            }

            SetCooldown(lord);

            _wagerActive = true;
            _wagerLord = lord;
            _wagerParty = lordParty;
            _wagerAmount = _selectedWagerAmount;
            _wagerSavedCrimeRating = lord.MapFaction?.MainHeroCrimeRating ?? 0f;
            _pendingLaunchWagerBattle = true;

            if (PlayerEncounter.Current != null)
            {
                PlayerEncounter.LeaveEncounter = false;
                if (PlayerEncounter.Battle == null)
                {
                    _wagerMapEvent = PlayerEncounter.StartBattle();
                }
                else
                {
                    _wagerMapEvent = PlayerEncounter.Battle;
                }
            }
        }

        private void OnLordBacksDownConsequence()
        {
            Hero lord = Hero.OneToOneConversationHero;
            if (lord == null || Hero.MainHero == null)
            {
                return;
            }

            SetCooldown(lord);

            int payout = _selectedWagerAmount;
            GiveGoldAction.ApplyBetweenCharacters(lord, Hero.MainHero, payout, false);
            ChangeRelationAction.ApplyPlayerRelation(lord, -5, false, true);

            if (PlayerEncounter.Current != null)
            {
                PlayerEncounter.LeaveEncounter = true;
            }

            TextObject msg = new TextObject("{=ed_wager_backdown_msg}[Wager Duel] {LORD} backed down and paid {GOLD} denars in compensation!");
            msg.SetTextVariable("LORD", lord.Name);
            msg.SetTextVariable("GOLD", payout);
            InformationManager.DisplayMessage(new InformationMessage(msg.ToString(), Color.FromUint(0xFFFBBF24)));
        }

        private void OnGameMenuOpened(MenuCallbackArgs args)
        {
            if (!_pendingLaunchWagerBattle)
            {
                return;
            }

            if (PlayerEncounter.Current == null)
            {
                _pendingLaunchWagerBattle = false;
                _wagerActive = false;
                return;
            }

            string menuId = args?.MenuContext?.GameMenu?.StringId;
            if (!string.Equals(menuId, "encounter", StringComparison.Ordinal) || CampaignMission.Current != null)
            {
                return;
            }

            TryLaunchPendingWagerBattle();
        }

        private void TryLaunchPendingWagerBattle()
        {
            if (!_pendingLaunchWagerBattle)
            {
                return;
            }

            _pendingLaunchWagerBattle = false;

            try
            {
                if (PlayerEncounter.Current == null || MobileParty.MainParty == null || Campaign.Current == null)
                {
                    _wagerActive = false;
                    return;
                }

                MapEvent mapEvent = MapEvent.PlayerMapEvent ?? PlayerEncounter.Battle;
                if (mapEvent == null)
                {
                    mapEvent = PlayerEncounter.StartBattle();
                }

                _wagerMapEvent = mapEvent;
                if (mapEvent == null)
                {
                    _wagerActive = false;
                    return;
                }

                CapturePreBattleSnapshots();

                bool isNaval = PlayerEncounter.IsNavalEncounter();
                MapPatchData mapPatch = Campaign.Current.MapSceneWrapper.GetMapPatchAtPosition(MobileParty.MainParty.Position);
                string battleScene = Campaign.Current.Models.SceneModel.GetBattleSceneForMapPatch(mapPatch, isNaval);

                Vec2 encounterDiff = mapEvent.AttackerSide.LeaderParty.Position.ToVec2() - mapEvent.DefenderSide.LeaderParty.Position.ToVec2();
                Vec2 encounterDir = encounterDiff.LengthSquared >= 1e-6f ? encounterDiff.Normalized() : new Vec2(1f, 0f);

                MissionInitializerRecord rec = new MissionInitializerRecord(battleScene)
                {
                    TerrainType = (int)Campaign.Current.MapSceneWrapper.GetFaceTerrainType(MobileParty.MainParty.CurrentNavigationFace),
                    DamageToFriendsMultiplier = Campaign.Current.Models.DifficultyModel.GetPlayerTroopsReceivedDamageMultiplier(),
                    DamageFromPlayerToFriendsMultiplier = Campaign.Current.Models.DifficultyModel.GetPlayerTroopsReceivedDamageMultiplier(),
                    NeedsRandomTerrain = false,
                    PlayingInCampaignMode = true,
                    RandomTerrainSeed = MBRandom.RandomInt(10000),
                    AtmosphereOnCampaign = Campaign.Current.Models.MapWeatherModel.GetAtmosphereModel(MobileParty.MainParty.Position),
                    SceneHasMapPatch = true,
                    DecalAtlasGroup = 2,
                    PatchCoordinates = mapPatch.normalizedCoordinates,
                    PatchEncounterDir = encounterDir
                };

                CampaignMission.OpenBattleMission(rec);
                PlayerEncounter.StartAttackMission();
                mapEvent.BeginWait();
            }
            catch (Exception ex)
            {
                _wagerActive = false;
                ClearPostWagerCleanup();
                InformationManager.DisplayMessage(
                    new InformationMessage($"[EasternAutocracy] Wager battle launch error: {ex.Message}", Colors.Red));
            }
        }

        private void OnPlayerBattleEnd(MapEvent mapEvent)
        {
            TrySettleWagerBattle(mapEvent);
        }

        private void OnMapEventEnded(MapEvent mapEvent)
        {
            TrySettleWagerBattle(mapEvent);
        }

        public bool IsPlayerInWagerBattleContext()
        {
            if (!_wagerActive && !_postWagerCleanupActive)
            {
                return false;
            }

            MapEvent playerMapEvent = MapEvent.PlayerMapEvent ?? PlayerEncounter.Battle;
            if (playerMapEvent == null)
            {
                return false;
            }

            return (_wagerMapEvent != null && playerMapEvent == _wagerMapEvent) ||
                   (_postWagerMapEvent != null && playerMapEvent == _postWagerMapEvent) ||
                   (_wagerParty != null && IsPartyInMapEvent(playerMapEvent, _wagerParty.Party)) ||
                   (_postWagerParty != null && IsPartyInMapEvent(playerMapEvent, _postWagerParty.Party));
        }

        public bool ShouldSuppressBattleRewards(
            MapEvent mapEvent,
            MBReadOnlyList<MapEventParty> parties,
            PartyBase singleParty)
        {
            if (!_wagerActive && !_postWagerCleanupActive)
            {
                return false;
            }

            if (mapEvent != null)
            {
                return (_wagerMapEvent != null && mapEvent == _wagerMapEvent) ||
                       (_postWagerMapEvent != null && mapEvent == _postWagerMapEvent) ||
                       (_wagerParty != null && IsPartyInMapEvent(mapEvent, _wagerParty.Party)) ||
                       (_postWagerParty != null && IsPartyInMapEvent(mapEvent, _postWagerParty.Party)) ||
                       mapEvent.IsPlayerMapEvent;
            }

            if (parties != null)
            {
                PartyBase wagerPartyBase = _wagerParty?.Party;
                PartyBase postWagerPartyBase = _postWagerParty?.Party;
                for (int i = 0; i < parties.Count; i++)
                {
                    PartyBase p = parties[i]?.Party;
                    if (p != null && (p == PartyBase.MainParty || p == wagerPartyBase || p == postWagerPartyBase))
                    {
                        return true;
                    }
                }

                return false;
            }

            if (singleParty != null)
            {
                return singleParty == PartyBase.MainParty ||
                       singleParty == _wagerParty?.Party ||
                       singleParty == _postWagerParty?.Party;
            }

            return IsPlayerInWagerBattleContext();
        }

        private void OnTick(float dt)
        {
            if (!_postWagerCleanupActive)
            {
                return;
            }

            if (CampaignMission.Current != null || PlayerEncounter.Current != null)
            {
                return;
            }

            bool mainWasPrisoner = Hero.MainHero != null && Hero.MainHero.IsPrisoner;
            EnforceNoLootOrCaptivity();

            if (mainWasPrisoner && Hero.MainHero != null && !Hero.MainHero.IsPrisoner)
            {
                try
                {
                    string activeMenuId = Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId;
                    if (!string.IsNullOrEmpty(activeMenuId) &&
                        (activeMenuId.StartsWith("taken_prisoner", StringComparison.Ordinal) ||
                         activeMenuId.StartsWith("menu_captivity", StringComparison.Ordinal)))
                    {
                        GameMenu.ExitToLast();
                    }
                }
                catch
                {
                    // Ignore transient menu exit errors after releasing captivity.
                }
            }

            _postWagerRemainingTicks--;
            if (_postWagerRemainingTicks <= 0 || CampaignTime.Now.ToDays >= _postWagerCleanupUntilDay)
            {
                ClearPostWagerCleanup();
            }
        }

        private void TrySettleWagerBattle(MapEvent mapEvent)
        {
            if (!_wagerActive || mapEvent == null)
            {
                return;
            }

            bool isSameEvent = _wagerMapEvent != null && mapEvent == _wagerMapEvent;
            bool involvesWagerParty = _wagerParty != null && IsPartyInMapEvent(mapEvent, _wagerParty.Party);
            if (!isSameEvent && !involvesWagerParty)
            {
                return;
            }

            _wagerActive = false;
            _pendingLaunchWagerBattle = false;

            Hero lord = _wagerLord;
            MobileParty wagerParty = _wagerParty;
            int amount = _wagerAmount;
            float savedCrime = _wagerSavedCrimeRating;

            _wagerMapEvent = null;
            _wagerParty = null;
            _wagerLord = null;
            _wagerAmount = 0;

            _postWagerCleanupActive = true;
            _postWagerLord = lord;
            _postWagerMapEvent = mapEvent;
            _postWagerParty = wagerParty;
            _postWagerRemainingTicks = 5;
            _postWagerCleanupUntilDay = CampaignTime.Now.ToDays + (1.0 / 24.0);

            try
            {
                if (mapEvent.HasWinner && lord != null && Hero.MainHero != null)
                {
                    if (mapEvent.WinningSide == mapEvent.PlayerSide)
                    {
                        GiveGoldAction.ApplyBetweenCharacters(lord, Hero.MainHero, amount, false);

                        TextObject winMsg = new TextObject("{=ed_wager_win_msg}[Wager Duel] Victory over {LORD}! You won the {GOLD} denars wager!");
                        winMsg.SetTextVariable("LORD", lord.Name);
                        winMsg.SetTextVariable("GOLD", amount);
                        InformationManager.DisplayMessage(new InformationMessage(winMsg.ToString(), Color.FromUint(0xFF22C55E)));
                    }
                    else if (mapEvent.WinningSide != BattleSideEnum.None)
                    {
                        int loss = Math.Min(amount, Math.Max(0, Hero.MainHero.Gold));
                        if (loss > 0)
                        {
                            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, lord, loss, false);
                        }

                        TextObject loseMsg = new TextObject("{=ed_wager_lose_msg}[Wager Duel] Defeated by {LORD}! Paid {GOLD} denars from the wager.");
                        loseMsg.SetTextVariable("LORD", lord.Name);
                        loseMsg.SetTextVariable("GOLD", loss);
                        InformationManager.DisplayMessage(new InformationMessage(loseMsg.ToString(), Color.FromUint(0xFFEF4444)));
                    }
                }

                if (lord?.MapFaction != null && Hero.MainHero?.MapFaction != null)
                {
                    if (lord.MapFaction.MainHeroCrimeRating > savedCrime + 0.01f)
                    {
                        ChangeCrimeRatingAction.Apply(lord.MapFaction, savedCrime - lord.MapFaction.MainHeroCrimeRating, false);
                    }

                    if (FactionManager.IsAtWarAgainstFaction(Hero.MainHero.MapFaction, lord.MapFaction))
                    {
                        MakePeaceAction.Apply(Hero.MainHero.MapFaction, lord.MapFaction);
                    }
                }
            }
            catch (Exception ex)
            {
                InformationManager.DisplayMessage(
                    new InformationMessage($"[EasternAutocracy] Wager settle error: {ex.Message}", Colors.Red));
            }
        }

        private void CapturePreBattleSnapshots()
        {
            _preBattleItemCounts.Clear();
            _preBattlePrisonerCounts.Clear();
            _preBattleMemberCounts.Clear();
            _hasPreBattleSnapshots = false;

            MobileParty mainParty = MobileParty.MainParty;
            if (mainParty == null)
            {
                return;
            }

            ItemRoster itemRoster = mainParty.ItemRoster;
            if (itemRoster != null)
            {
                for (int i = 0; i < itemRoster.Count; i++)
                {
                    ItemRosterElement elem = itemRoster.GetElementCopyAtIndex(i);
                    if (elem.Amount <= 0 || elem.EquipmentElement.Item == null)
                    {
                        continue;
                    }

                    string key = BuildItemKey(elem.EquipmentElement);
                    _preBattleItemCounts.TryGetValue(key, out int existing);
                    _preBattleItemCounts[key] = existing + elem.Amount;
                }
            }

            CaptureTroopRosterSnapshot(mainParty.PrisonRoster, _preBattlePrisonerCounts);
            CaptureTroopRosterSnapshot(mainParty.MemberRoster, _preBattleMemberCounts);
            _hasPreBattleSnapshots = true;
        }

        private static void CaptureTroopRosterSnapshot(TroopRoster roster, Dictionary<string, int> target)
        {
            if (roster == null)
            {
                return;
            }

            for (int i = 0; i < roster.Count; i++)
            {
                TroopRosterElement elem = roster.GetElementCopyAtIndex(i);
                if (elem.Character == null || elem.Number <= 0)
                {
                    continue;
                }

                string key = elem.Character.StringId ?? string.Empty;
                target.TryGetValue(key, out int existing);
                target[key] = existing + elem.Number;
            }
        }

        private void EnforceNoLootOrCaptivity()
        {
            try
            {
                if (Hero.MainHero != null && Hero.MainHero.IsPrisoner)
                {
                    EndCaptivityAction.ApplyByReleasedAfterBattle(Hero.MainHero);
                }

                if (_postWagerLord != null &&
                    _postWagerLord.IsPrisoner &&
                    _postWagerLord.PartyBelongedToAsPrisoner == PartyBase.MainParty)
                {
                    EndCaptivityAction.ApplyByReleasedAfterBattle(_postWagerLord);
                }

                if (!_hasPreBattleSnapshots || MobileParty.MainParty == null)
                {
                    return;
                }

                StripAddedItems(MobileParty.MainParty.ItemRoster);
                StripAddedPrisoners(MobileParty.MainParty.PrisonRoster);
                StripAddedMembers(MobileParty.MainParty.MemberRoster);
            }
            catch
            {
                // Keep post-wager cleanup resilient against transient teardown state.
            }
        }

        private void StripAddedItems(ItemRoster itemRoster)
        {
            if (itemRoster == null)
            {
                return;
            }

            var remainingAllowed = new Dictionary<string, int>(_preBattleItemCounts);
            for (int i = itemRoster.Count - 1; i >= 0; i--)
            {
                ItemRosterElement elem = itemRoster.GetElementCopyAtIndex(i);
                if (elem.Amount <= 0 || elem.EquipmentElement.Item == null)
                {
                    continue;
                }

                string key = BuildItemKey(elem.EquipmentElement);
                remainingAllowed.TryGetValue(key, out int allowed);
                if (elem.Amount > allowed)
                {
                    int excess = elem.Amount - allowed;
                    itemRoster.AddToCounts(elem.EquipmentElement, -excess);
                    remainingAllowed[key] = 0;
                }
                else
                {
                    remainingAllowed[key] = allowed - elem.Amount;
                }
            }
        }

        private void StripAddedPrisoners(TroopRoster prisonRoster)
        {
            if (prisonRoster == null)
            {
                return;
            }

            var remainingAllowed = new Dictionary<string, int>(_preBattlePrisonerCounts);
            for (int i = prisonRoster.Count - 1; i >= 0; i--)
            {
                TroopRosterElement elem = prisonRoster.GetElementCopyAtIndex(i);
                if (elem.Character == null || elem.Number <= 0)
                {
                    continue;
                }

                string key = elem.Character.StringId ?? string.Empty;
                remainingAllowed.TryGetValue(key, out int allowed);
                if (elem.Number > allowed)
                {
                    if (elem.Character.IsHero && elem.Character.HeroObject != null)
                    {
                        if (allowed <= 0)
                        {
                            EndCaptivityAction.ApplyByReleasedAfterBattle(elem.Character.HeroObject);
                        }
                        remainingAllowed[key] = 0;
                    }
                    else
                    {
                        int excess = elem.Number - allowed;
                        int newTotal = elem.Number - excess;
                        int woundedToRemove = elem.WoundedNumber > newTotal ? elem.WoundedNumber - newTotal : 0;
                        prisonRoster.AddToCounts(elem.Character, -excess, false, -woundedToRemove, 0, true, -1);
                        remainingAllowed[key] = 0;
                    }
                }
                else
                {
                    remainingAllowed[key] = allowed - elem.Number;
                }
            }
        }

        private void StripAddedMembers(TroopRoster memberRoster)
        {
            if (memberRoster == null)
            {
                return;
            }

            var remainingAllowed = new Dictionary<string, int>(_preBattleMemberCounts);
            for (int i = memberRoster.Count - 1; i >= 0; i--)
            {
                TroopRosterElement elem = memberRoster.GetElementCopyAtIndex(i);
                if (elem.Character == null || elem.Number <= 0 || elem.Character == Hero.MainHero?.CharacterObject)
                {
                    continue;
                }

                string key = elem.Character.StringId ?? string.Empty;
                remainingAllowed.TryGetValue(key, out int allowed);
                if (elem.Number > allowed)
                {
                    if (!elem.Character.IsHero)
                    {
                        int excess = elem.Number - allowed;
                        int newTotal = elem.Number - excess;
                        int woundedToRemove = elem.WoundedNumber > newTotal ? elem.WoundedNumber - newTotal : 0;
                        memberRoster.AddToCounts(elem.Character, -excess, false, -woundedToRemove, 0, true, -1);
                    }
                    remainingAllowed[key] = 0;
                }
                else
                {
                    remainingAllowed[key] = allowed - elem.Number;
                }
            }
        }

        private static string BuildItemKey(EquipmentElement element)
        {
            string itemId = element.Item?.StringId ?? string.Empty;
            string modId = element.ItemModifier?.StringId ?? string.Empty;
            return itemId + "|" + modId;
        }

        private void ClearPostWagerCleanup()
        {
            _postWagerCleanupActive = false;
            _postWagerLord = null;
            _postWagerMapEvent = null;
            _postWagerParty = null;
            _postWagerRemainingTicks = 0;
            _postWagerCleanupUntilDay = 0.0;
            _hasPreBattleSnapshots = false;
            _preBattleItemCounts.Clear();
            _preBattlePrisonerCounts.Clear();
            _preBattleMemberCounts.Clear();
        }

        private static bool IsPartyInMapEvent(MapEvent mapEvent, PartyBase party)
        {
            if (mapEvent == null || party == null)
            {
                return false;
            }

            foreach (PartyBase p in mapEvent.InvolvedParties)
            {
                if (p == party)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsOnCooldown(Hero lord)
        {
            if (lord == null || !_cooldownUntilDayByHeroId.TryGetValue(lord.StringId, out double untilDay))
            {
                return false;
            }

            if (CampaignTime.Now.ToDays < untilDay)
            {
                return true;
            }

            _cooldownUntilDayByHeroId.Remove(lord.StringId);
            return false;
        }

        private void SetCooldown(Hero lord)
        {
            if (lord == null || string.IsNullOrEmpty(lord.StringId))
            {
                return;
            }

            _cooldownUntilDayByHeroId[lord.StringId] = CampaignTime.Now.ToDays + CooldownDays;
        }

        private string SerializeCooldowns()
        {
            if (_cooldownUntilDayByHeroId.Count == 0)
            {
                return string.Empty;
            }

            double nowDays = CampaignTime.Now.ToDays;
            var sb = new StringBuilder();
            foreach (KeyValuePair<string, double> kv in _cooldownUntilDayByHeroId)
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
            _cooldownUntilDayByHeroId.Clear();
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
                    _cooldownUntilDayByHeroId[id] = untilDay;
                }
            }
        }
    }
}
