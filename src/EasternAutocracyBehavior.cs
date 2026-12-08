using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Party.PartyComponents;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;

namespace EasternAutocracy
{
    public class EasternAutocracyBehavior : CampaignBehaviorBase
    {
        private bool _initialized;
        private bool _announcementShown;
        private bool _playerStarterGrantedV2;
        private bool _playerThunderJavelinGranted;
        private bool _playerEarthshakerHammerGranted;
        private bool _playerPhantomLanceGranted;

        public override void RegisterEvents()
        {
            CampaignEvents.OnNewGameCreatedPartialFollowUpEndEvent.AddNonSerializedListener(this, OnNewGameCreatedEnd);
            CampaignEvents.OnCharacterCreationIsOverEvent.AddNonSerializedListener(this, OnCharacterCreationOver);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_ed_initialized", ref _initialized);
            dataStore.SyncData("_ed_announcementShown", ref _announcementShown);
            dataStore.SyncData("_ed_playerStarterGrantedV2", ref _playerStarterGrantedV2);
            dataStore.SyncData("_ed_playerThunderJavelinGranted", ref _playerThunderJavelinGranted);
            dataStore.SyncData("_ed_playerEarthshakerHammerGranted", ref _playerEarthshakerHammerGranted);
            dataStore.SyncData("_ed_playerPhantomLanceGranted", ref _playerPhantomLanceGranted);
        }

        private void OnNewGameCreatedEnd(CampaignGameStarter starter)
        {
            if (_initialized)
            {
                return;
            }

            try
            {
                SetupEasternAutocracy();
                _initialized = true;
            }
            catch (Exception ex)
            {
                InformationManager.DisplayMessage(
                    new InformationMessage($"[EasternAutocracy] Setup error: {ex.Message}", Colors.Red));
            }
        }

        private void OnCharacterCreationOver(int _)
        {
            if (!_playerStarterGrantedV2)
            {
                TryGrantPlayerStarterLoadout(showMessage: true);
            }
            if (!_playerThunderJavelinGranted)
            {
                TryGrantThunderJavelin(showMessage: true);
            }
            if (!_playerEarthshakerHammerGranted)
            {
                TryGrantEarthshakerHammer(showMessage: true);
            }
            if (!_playerPhantomLanceGranted)
            {
                TryGrantPhantomLance(showMessage: true);
            }
        }

        private void OnHourlyTick()
        {
            if (!_playerStarterGrantedV2)
            {
                TryGrantPlayerStarterLoadout(showMessage: true);
            }
            if (!_playerThunderJavelinGranted)
            {
                TryGrantThunderJavelin(showMessage: true);
            }
            if (!_playerEarthshakerHammerGranted)
            {
                TryGrantEarthshakerHammer(showMessage: true);
            }
            if (!_playerPhantomLanceGranted)
            {
                TryGrantPhantomLance(showMessage: true);
            }

            if (!_initialized || _announcementShown)
            {
                return;
            }

            _announcementShown = true;

            var title = new TextObject("{=ed_inquiry_title}Eastern Alert: The Eastern Autocracy Rises!").ToString();
            var body = new TextObject("{=ed_inquiry_body}Storm clouds gather in the far east! The Eastern Autocratic League—led by Zhongnanhai Core (Xi Jinping) and Mount Paektu Command (Kim Jong-un)—has seized Odokh, Ortongard, Simira Castle, and Khimli Castle, and declared war on the Khuzait Khanate!").ToString();
            var ok = new TextObject("{=ed_inquiry_ok}Understood").ToString();

            InformationManager.ShowInquiry(
                new InquiryData(title, body, true, false, ok, string.Empty, null, null),
                true);

            var bannerMsg = new TextObject("{=ed_banner_msg}[Eastern Autocracy] An eastern superpower has risen in Odokh & Ortongard and declared war on the Khuzaits!").ToString();
            InformationManager.DisplayMessage(new InformationMessage(bannerMsg, Color.FromUint(0xFFDC2626)));
        }

        private bool TryGrantPlayerStarterLoadout(bool showMessage)
        {
            try
            {
                Hero mainHero = Hero.MainHero;
                if (mainHero == null)
                {
                    return false;
                }

                EnsureMinAttribute(mainHero, DefaultCharacterAttributes.Vigor, 10);
                EnsureMinAttribute(mainHero, DefaultCharacterAttributes.Endurance, 10);
                EnsureMinAttribute(mainHero, DefaultCharacterAttributes.Intelligence, 10);

                MaxPlayerSkill(mainHero, DefaultSkills.Riding, 330, 5);
                MaxPlayerSkill(mainHero, DefaultSkills.TwoHanded, 330, 5);
                MaxPlayerSkill(mainHero, DefaultSkills.Polearm, 330, 5);
                MaxPlayerSkill(mainHero, DefaultSkills.Medicine, 330, 5);

                EquipBloodthirstyGreataxe(mainHero);

                _playerStarterGrantedV2 = true;
                if (showMessage)
                {
                    DisplayPlayerStarterMessage();
                }
                return true;
            }
            catch (Exception ex)
            {
                InformationManager.DisplayMessage(
                    new InformationMessage($"[EasternAutocracy] Player loadout error: {ex.Message}", Colors.Red));
                return false;
            }
        }

        private static void EnsureMinAttribute(Hero hero, CharacterAttribute attribute, int minValue)
        {
            if (hero?.HeroDeveloper == null || attribute == null)
            {
                return;
            }
            int current = hero.GetAttributeValue(attribute);
            if (current < minValue)
            {
                hero.HeroDeveloper.AddAttribute(attribute, minValue - current, checkUnspentPoints: false);
            }
        }

        private static void MaxPlayerSkill(Hero hero, SkillObject skill, int targetLevel, int minFocus)
        {
            if (hero?.HeroDeveloper == null || skill == null)
            {
                return;
            }

            int currentFocus = hero.HeroDeveloper.GetFocus(skill);
            if (currentFocus < minFocus)
            {
                hero.HeroDeveloper.AddFocus(skill, minFocus - currentFocus, checkUnspentFocusPoints: false);
            }

            int currentSkill = hero.GetSkillValue(skill);
            if (currentSkill < targetLevel)
            {
                hero.HeroDeveloper.ChangeSkillLevel(skill, targetLevel - currentSkill, shouldNotify: false);
            }

            if (hero.GetSkillValue(skill) < targetLevel)
            {
                hero.HeroDeveloper.SetInitialSkillLevel(skill, targetLevel);
                hero.SetSkillValue(skill, targetLevel);
            }
        }

        private static void EquipBloodthirstyGreataxe(Hero mainHero)
        {
            ItemObject axe = MBObjectManager.Instance?.GetObject<ItemObject>(BloodthirstyAxeMissionBehavior.BloodthirstyAxeId);
            if (axe == null || mainHero.BattleEquipment == null)
            {
                return;
            }

            EquipmentIndex[] weaponSlots =
            {
                EquipmentIndex.Weapon0,
                EquipmentIndex.Weapon1,
                EquipmentIndex.Weapon2,
                EquipmentIndex.Weapon3
            };

            foreach (EquipmentIndex slot in weaponSlots)
            {
                EquipmentElement existing = mainHero.BattleEquipment[slot];
                if (!existing.IsEmpty && existing.Item?.StringId == BloodthirstyAxeMissionBehavior.BloodthirstyAxeId)
                {
                    return;
                }
            }

            if (MobileParty.MainParty?.ItemRoster != null &&
                MobileParty.MainParty.ItemRoster.GetItemNumber(axe) > 0)
            {
                return;
            }

            EquipmentIndex targetSlot = EquipmentIndex.None;
            foreach (EquipmentIndex slot in weaponSlots)
            {
                if (mainHero.BattleEquipment[slot].IsEmpty)
                {
                    targetSlot = slot;
                    break;
                }
            }

            if (targetSlot == EquipmentIndex.None)
            {
                targetSlot = EquipmentIndex.Weapon0;
                EquipmentElement displaced = mainHero.BattleEquipment[targetSlot];
                if (!displaced.IsEmpty && MobileParty.MainParty?.ItemRoster != null)
                {
                    MobileParty.MainParty.ItemRoster.AddToCounts(displaced, 1);
                }
            }

            mainHero.BattleEquipment.AddEquipmentToSlotWithoutAgent(targetSlot, new EquipmentElement(axe));
        }

        private static void DisplayPlayerStarterMessage()
        {
            var msg = new TextObject("{=ed_player_buff_msg}[Eastern Autocracy] Player starter buffs active: Riding/Two-Handed/Polearm/Medicine maxed (330), equipped [Bloodthirsty Greataxe] (life steal on kill + shield breaker)!").ToString();
            InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFFF59E0B)));
        }

        private bool TryGrantThunderJavelin(bool showMessage)
        {
            try
            {
                Hero mainHero = Hero.MainHero;
                if (mainHero == null)
                {
                    return false;
                }

                EnsureMinAttribute(mainHero, DefaultCharacterAttributes.Control, 10);
                MaxPlayerSkill(mainHero, DefaultSkills.Throwing, 330, 5);
                EquipThunderJavelin(mainHero);

                _playerThunderJavelinGranted = true;
                if (showMessage)
                {
                    var msg = new TextObject("{=ed_javelin_granted_msg}[Eastern Autocracy] Equipped [Thunder God Javelin] (Throwing 330; 5 melee kills charge a 5-bolt lightning strike)!").ToString();
                    InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFF38BDF8)));
                }
                return true;
            }
            catch (Exception ex)
            {
                InformationManager.DisplayMessage(
                    new InformationMessage($"[EasternAutocracy] Thunder javelin grant error: {ex.Message}", Colors.Red));
                return false;
            }
        }

        private static void EquipThunderJavelin(Hero mainHero)
        {
            ItemObject javelin = MBObjectManager.Instance?.GetObject<ItemObject>(ThunderJavelinMissionBehavior.ThunderJavelinId);
            if (javelin == null || mainHero.BattleEquipment == null)
            {
                return;
            }

            EquipmentIndex[] weaponSlots =
            {
                EquipmentIndex.Weapon0,
                EquipmentIndex.Weapon1,
                EquipmentIndex.Weapon2,
                EquipmentIndex.Weapon3
            };

            foreach (EquipmentIndex slot in weaponSlots)
            {
                EquipmentElement existing = mainHero.BattleEquipment[slot];
                if (!existing.IsEmpty && existing.Item?.StringId == ThunderJavelinMissionBehavior.ThunderJavelinId)
                {
                    return;
                }
            }

            if (MobileParty.MainParty?.ItemRoster != null &&
                MobileParty.MainParty.ItemRoster.GetItemNumber(javelin) > 0)
            {
                return;
            }

            EquipmentIndex targetSlot = EquipmentIndex.None;
            foreach (EquipmentIndex slot in weaponSlots)
            {
                if (mainHero.BattleEquipment[slot].IsEmpty)
                {
                    targetSlot = slot;
                    break;
                }
            }

            if (targetSlot == EquipmentIndex.None)
            {
                targetSlot = EquipmentIndex.Weapon1;
                EquipmentElement displaced = mainHero.BattleEquipment[targetSlot];
                if (!displaced.IsEmpty && MobileParty.MainParty?.ItemRoster != null)
                {
                    MobileParty.MainParty.ItemRoster.AddToCounts(displaced, 1);
                }
            }

            mainHero.BattleEquipment.AddEquipmentToSlotWithoutAgent(targetSlot, new EquipmentElement(javelin));
        }

        private bool TryGrantEarthshakerHammer(bool showMessage)
        {
            try
            {
                Hero mainHero = Hero.MainHero;
                if (mainHero == null || MobileParty.MainParty?.ItemRoster == null)
                {
                    return false;
                }

                ItemObject hammer = MBObjectManager.Instance?.GetObject<ItemObject>(EarthshakerHammerMissionBehavior.EarthshakerHammerId);
                if (hammer == null)
                {
                    return false;
                }

                bool alreadyOwned = MobileParty.MainParty.ItemRoster.GetItemNumber(hammer) > 0;
                if (!alreadyOwned && mainHero.BattleEquipment != null)
                {
                    EquipmentIndex[] weaponSlots =
                    {
                        EquipmentIndex.Weapon0,
                        EquipmentIndex.Weapon1,
                        EquipmentIndex.Weapon2,
                        EquipmentIndex.Weapon3
                    };

                    foreach (EquipmentIndex slot in weaponSlots)
                    {
                        EquipmentElement existing = mainHero.BattleEquipment[slot];
                        if (!existing.IsEmpty && existing.Item?.StringId == EarthshakerHammerMissionBehavior.EarthshakerHammerId)
                        {
                            alreadyOwned = true;
                            break;
                        }
                    }
                }

                if (!alreadyOwned)
                {
                    MobileParty.MainParty.ItemRoster.AddToCounts(hammer, 1);
                }

                _playerEarthshakerHammerGranted = true;
                if (showMessage)
                {
                    var msg = new TextObject("{=ed_hammer_granted_msg}[Eastern Autocracy] Added [Earthshaker Great Hammer] to player inventory (100% guard-crush & knockdown; after 3 kills, weapon bash rains 5 fire catapult shells 1-3m ahead)!").ToString();
                    InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFFF97316)));
                }
                return true;
            }
            catch (Exception ex)
            {
                InformationManager.DisplayMessage(
                    new InformationMessage($"[EasternAutocracy] Earthshaker hammer grant error: {ex.Message}", Colors.Red));
                return false;
            }
        }

        private bool TryGrantPhantomLance(bool showMessage)
        {
            try
            {
                Hero mainHero = Hero.MainHero;
                if (mainHero == null || MobileParty.MainParty?.ItemRoster == null)
                {
                    return false;
                }

                ItemObject lance = MBObjectManager.Instance?.GetObject<ItemObject>(PhantomLanceMissionBehavior.PhantomLanceId);
                if (lance == null)
                {
                    return false;
                }

                bool alreadyOwned = MobileParty.MainParty.ItemRoster.GetItemNumber(lance) > 0;
                if (!alreadyOwned && mainHero.BattleEquipment != null)
                {
                    EquipmentIndex[] weaponSlots =
                    {
                        EquipmentIndex.Weapon0,
                        EquipmentIndex.Weapon1,
                        EquipmentIndex.Weapon2,
                        EquipmentIndex.Weapon3
                    };

                    foreach (EquipmentIndex slot in weaponSlots)
                    {
                        EquipmentElement existing = mainHero.BattleEquipment[slot];
                        if (!existing.IsEmpty && existing.Item?.StringId == PhantomLanceMissionBehavior.PhantomLanceId)
                        {
                            alreadyOwned = true;
                            break;
                        }
                    }
                }

                if (!alreadyOwned)
                {
                    MobileParty.MainParty.ItemRoster.AddToCounts(lance, 1);
                }

                _playerPhantomLanceGranted = true;
                if (showMessage)
                {
                    var msg = new TextObject("{=ed_lance_granted_msg}[Eastern Autocracy] Added [Phantom Command Lance] to player inventory (5m qi-thrust + mount rear immunity + mount heal on kill + 5-target couched pierce + 3-kill 14-lance wedge volley)!").ToString();
                    InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFF38BDF8)));
                }
                return true;
            }
            catch (Exception ex)
            {
                InformationManager.DisplayMessage(
                    new InformationMessage($"[EasternAutocracy] Phantom lance grant error: {ex.Message}", Colors.Red));
                return false;
            }
        }

        private static void SetupEasternAutocracy()
        {
            Kingdom easternKingdom = Kingdom.All.FirstOrDefault(k => k.StringId == "eastern_autocracy");
            if (easternKingdom == null)
            {
                return;
            }

            Clan beijingClan = Clan.All.FirstOrDefault(c => c.StringId == "clan_ed_beijing");
            Clan pyongyangClan = Clan.All.FirstOrDefault(c => c.StringId == "clan_ed_pyongyang");

            if (beijingClan == null || pyongyangClan == null)
            {
                return;
            }

            if (beijingClan.Kingdom != easternKingdom)
            {
                ChangeKingdomAction.ApplyByJoinToKingdom(beijingClan, easternKingdom, default, false);
            }
            if (pyongyangClan.Kingdom != easternKingdom)
            {
                ChangeKingdomAction.ApplyByJoinToKingdom(pyongyangClan, easternKingdom, default, false);
            }

            easternKingdom.RulingClan = beijingClan;

            EnactAuthoritarianPolicies(easternKingdom);

            Settlement odokh = Settlement.Find("town_K6");
            Settlement simira = Settlement.Find("castle_K7");
            Settlement ortongard = Settlement.Find("town_K4");
            Settlement khimli = Settlement.Find("castle_K5");

            TransferAndFortify(odokh, beijingClan, isMajorTown: true);
            TransferAndFortify(simira, beijingClan, isMajorTown: false);
            TransferAndFortify(ortongard, pyongyangClan, isMajorTown: true);
            TransferAndFortify(khimli, pyongyangClan, isMajorTown: false);

            if (odokh != null)
            {
                beijingClan.SetInitialHomeSettlement(odokh);
            }
            beijingClan.ConsiderAndUpdateHomeSettlement();

            if (ortongard != null)
            {
                pyongyangClan.SetInitialHomeSettlement(ortongard);
            }
            pyongyangClan.ConsiderAndUpdateHomeSettlement();

            easternKingdom.CalculateMidSettlement();

            BoostClanResources(beijingClan);
            BoostClanResources(pyongyangClan);

            ConfigureHeroStats();

            SpawnOrReinforceParty(Hero.Find("lord_ed_xi"), odokh, infantry: 85, horseArchers: 75, cataphracts: 60);
            SpawnOrReinforceParty(Hero.Find("lord_ed_li"), simira ?? odokh, infantry: 60, horseArchers: 50, cataphracts: 40);
            SpawnOrReinforceParty(Hero.Find("lord_ed_kim"), ortongard, infantry: 75, horseArchers: 95, cataphracts: 50);
            SpawnOrReinforceParty(Hero.Find("lord_ed_kim_yj"), khimli ?? ortongard, infantry: 50, horseArchers: 65, cataphracts: 35);
            SpawnOrReinforceParty(Hero.Find("lord_ed_pak"), ortongard, infantry: 55, horseArchers: 55, cataphracts: 50);

            Kingdom khuzait = Kingdom.All.FirstOrDefault(k => k.StringId == "khuzait");
            if (khuzait != null && !easternKingdom.IsAtWarWith(khuzait))
            {
                DeclareWarAction.ApplyByDefault(easternKingdom, khuzait);
            }
        }

        private static void EnactAuthoritarianPolicies(Kingdom kingdom)
        {
            PolicyObject[] policies =
            {
                DefaultPolicies.SacredMajesty,
                DefaultPolicies.RoyalGuard,
                DefaultPolicies.StateMonopolies,
                DefaultPolicies.RoyalPrivilege,
                DefaultPolicies.CrownDuty,
                DefaultPolicies.WarTax
            };

            foreach (PolicyObject policy in policies)
            {
                if (policy != null && !kingdom.HasPolicy(policy))
                {
                    kingdom.AddPolicy(policy);
                }
            }
        }

        private static void TransferAndFortify(Settlement settlement, Clan targetClan, bool isMajorTown)
        {
            if (settlement == null || targetClan?.Leader == null)
            {
                return;
            }

            if (settlement.OwnerClan != targetClan)
            {
                ChangeOwnerOfSettlementAction.ApplyByDefault(targetClan.Leader, settlement);
            }

            if (settlement.Town == null)
            {
                return;
            }

            float minProsperity = isMajorTown ? 6500f : 2500f;
            if (settlement.Town.Prosperity < minProsperity)
            {
                settlement.Town.Prosperity = minProsperity;
            }
            settlement.Town.Loyalty = 90f;
            settlement.Town.Security = 90f;
            settlement.Town.FoodStocks = 200f;

            MobileParty garrison = settlement.Town.GarrisonParty;
            if (garrison != null)
            {
                AddEliteTroops(
                    garrison,
                    infantry: isMajorTown ? 100 : 60,
                    horseArchers: isMajorTown ? 80 : 50,
                    cataphracts: isMajorTown ? 70 : 40);
            }
        }

        private static void BoostClanResources(Clan clan)
        {
            if (clan?.Leader != null)
            {
                GiveGoldAction.ApplyBetweenCharacters(null, clan.Leader, 500000, true);
            }
            clan.Influence = 2500f;
            clan.AddRenown(6000f, false);
        }

        private static void ConfigureHeroStats()
        {
            SetHeroSkills("lord_ed_xi", new Dictionary<SkillObject, int>
            {
                { DefaultSkills.Leadership, 300 },
                { DefaultSkills.Steward, 300 },
                { DefaultSkills.Tactics, 280 },
                { DefaultSkills.Charm, 260 },
                { DefaultSkills.Engineering, 240 },
                { DefaultSkills.OneHanded, 220 },
                { DefaultSkills.Polearm, 220 },
                { DefaultSkills.Riding, 220 }
            });

            SetHeroSkills("lord_ed_peng", new Dictionary<SkillObject, int>
            {
                { DefaultSkills.Charm, 260 },
                { DefaultSkills.Steward, 220 },
                { DefaultSkills.Leadership, 180 },
                { DefaultSkills.Medicine, 180 },
                { DefaultSkills.Riding, 160 }
            });

            SetHeroSkills("lord_ed_li", new Dictionary<SkillObject, int>
            {
                { DefaultSkills.Steward, 280 },
                { DefaultSkills.Trade, 260 },
                { DefaultSkills.Leadership, 250 },
                { DefaultSkills.Tactics, 240 },
                { DefaultSkills.Engineering, 220 },
                { DefaultSkills.OneHanded, 190 },
                { DefaultSkills.Riding, 200 }
            });

            SetHeroSkills("lord_ed_kim", new Dictionary<SkillObject, int>
            {
                { DefaultSkills.Engineering, 300 },
                { DefaultSkills.Leadership, 290 },
                { DefaultSkills.Tactics, 270 },
                { DefaultSkills.Bow, 260 },
                { DefaultSkills.Throwing, 260 },
                { DefaultSkills.Steward, 250 },
                { DefaultSkills.OneHanded, 230 },
                { DefaultSkills.Riding, 220 }
            });

            SetHeroSkills("lord_ed_kim_yj", new Dictionary<SkillObject, int>
            {
                { DefaultSkills.Tactics, 260 },
                { DefaultSkills.Roguery, 250 },
                { DefaultSkills.Leadership, 240 },
                { DefaultSkills.Charm, 230 },
                { DefaultSkills.Bow, 210 },
                { DefaultSkills.Riding, 220 },
                { DefaultSkills.OneHanded, 190 }
            });

            SetHeroSkills("lord_ed_pak", new Dictionary<SkillObject, int>
            {
                { DefaultSkills.Tactics, 270 },
                { DefaultSkills.Leadership, 260 },
                { DefaultSkills.Polearm, 250 },
                { DefaultSkills.OneHanded, 240 },
                { DefaultSkills.Riding, 250 },
                { DefaultSkills.Engineering, 220 }
            });
        }

        private static void SetHeroSkills(string heroId, Dictionary<SkillObject, int> skills)
        {
            Hero hero = Hero.Find(heroId);
            if (hero == null)
            {
                return;
            }

            if (hero.HeroState != Hero.CharacterStates.Active)
            {
                hero.ChangeState(Hero.CharacterStates.Active);
            }

            foreach (KeyValuePair<SkillObject, int> kv in skills)
            {
                if (kv.Key != null)
                {
                    hero.SetSkillValue(kv.Key, kv.Value);
                }
            }
        }

        private static void SpawnOrReinforceParty(Hero hero, Settlement home, int infantry, int horseArchers, int cataphracts)
        {
            if (hero == null || home == null)
            {
                return;
            }

            if (hero.HeroState != Hero.CharacterStates.Active)
            {
                hero.ChangeState(Hero.CharacterStates.Active);
            }

            MobileParty party = hero.PartyBelongedTo;
            if (party == null)
            {
                party = LordPartyComponent.CreateLordParty(
                    hero.StringId + "_party_1",
                    hero,
                    home.GatePosition,
                    3f,
                    home,
                    hero);
            }

            if (party != null)
            {
                AddEliteTroops(party, infantry, horseArchers, cataphracts);
            }
        }

        private static void AddEliteTroops(MobileParty party, int infantry, int horseArchers, int cataphracts)
        {
            CharacterObject guardInf = CharacterObject.Find("ed_crimson_guard_infantry");
            CharacterObject rocketArcher = CharacterObject.Find("ed_rocket_horse_archer");
            CharacterObject heavyCav = CharacterObject.Find("ed_supreme_heavy_cataphract");

            if (guardInf != null && infantry > 0)
            {
                party.MemberRoster.AddToCounts(guardInf, infantry);
            }
            if (rocketArcher != null && horseArchers > 0)
            {
                party.MemberRoster.AddToCounts(rocketArcher, horseArchers);
            }
            if (heavyCav != null && cataphracts > 0)
            {
                party.MemberRoster.AddToCounts(heavyCav, cataphracts);
            }
        }
    }
}
