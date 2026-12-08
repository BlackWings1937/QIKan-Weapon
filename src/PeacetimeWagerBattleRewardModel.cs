using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace EasternAutocracy
{
    public class PeacetimeWagerBattleRewardModel : DefaultBattleRewardModel
    {
        private static PeacetimeWagerBattleBehavior GetWagerBehavior()
        {
            return Campaign.Current?.GetCampaignBehavior<PeacetimeWagerBattleBehavior>();
        }

        private static bool ShouldSuppress(MapEvent mapEvent, MBReadOnlyList<MapEventParty> parties, PartyBase singleParty)
        {
            PeacetimeWagerBattleBehavior behavior = GetWagerBehavior();
            return behavior != null && behavior.ShouldSuppressBattleRewards(mapEvent, parties, singleParty);
        }

        public override void GetCaptureMemberChancesForWinnerParties(
            MapEvent endedMapEvent,
            MBReadOnlyList<MapEventParty> winnerParties,
            out MBList<KeyValuePair<MapEventParty, float>> woundedMemberChances,
            out MBList<KeyValuePair<MapEventParty, float>> healthyMemberChances)
        {
            if (ShouldSuppress(endedMapEvent, winnerParties, null))
            {
                woundedMemberChances = new MBList<KeyValuePair<MapEventParty, float>>();
                healthyMemberChances = new MBList<KeyValuePair<MapEventParty, float>>();
                return;
            }

            base.GetCaptureMemberChancesForWinnerParties(
                endedMapEvent,
                winnerParties,
                out woundedMemberChances,
                out healthyMemberChances);
        }

        public override MBReadOnlyList<KeyValuePair<MapEventParty, float>> GetLootPrisonerChances(
            MBReadOnlyList<MapEventParty> winnerParties,
            TroopRosterElement prisonerElement)
        {
            if (ShouldSuppress(null, winnerParties, null))
            {
                return new MBList<KeyValuePair<MapEventParty, float>>();
            }

            return base.GetLootPrisonerChances(winnerParties, prisonerElement);
        }

        public override MBList<KeyValuePair<MapEventParty, float>> GetLootItemChancesForWinnerParties(
            MBReadOnlyList<MapEventParty> winnerParties,
            PartyBase defeatedParty)
        {
            if (ShouldSuppress(null, winnerParties, defeatedParty))
            {
                return new MBList<KeyValuePair<MapEventParty, float>>();
            }

            return base.GetLootItemChancesForWinnerParties(winnerParties, defeatedParty);
        }

        public override MBReadOnlyList<KeyValuePair<MapEventParty, float>> GetLootCasualtyChances(
            MBReadOnlyList<MapEventParty> winnerParties,
            PartyBase defeatedParty)
        {
            if (ShouldSuppress(null, winnerParties, defeatedParty))
            {
                return new MBList<KeyValuePair<MapEventParty, float>>();
            }

            return base.GetLootCasualtyChances(winnerParties, defeatedParty);
        }

        public override MBReadOnlyList<KeyValuePair<MapEventParty, float>> GetLootGoldChances(
            MBReadOnlyList<MapEventParty> winnerParties)
        {
            if (ShouldSuppress(null, winnerParties, null))
            {
                return new MBList<KeyValuePair<MapEventParty, float>>();
            }

            return base.GetLootGoldChances(winnerParties);
        }

        public override int CalculatePlunderedGoldAmountFromDefeatedParty(PartyBase defeatedParty)
        {
            if (ShouldSuppress(null, null, defeatedParty))
            {
                return 0;
            }

            return base.CalculatePlunderedGoldAmountFromDefeatedParty(defeatedParty);
        }

        public override int CalculateGoldLossAfterDefeat(Hero partyLeaderHero)
        {
            if (partyLeaderHero == Hero.MainHero && ShouldSuppress(null, null, PartyBase.MainParty))
            {
                return 0;
            }

            return base.CalculateGoldLossAfterDefeat(partyLeaderHero);
        }

        public override bool CanTroopBeTakenPrisoner(CharacterObject troop)
        {
            PeacetimeWagerBattleBehavior behavior = GetWagerBehavior();
            if (behavior != null && behavior.IsPlayerInWagerBattleContext())
            {
                return false;
            }

            return base.CanTroopBeTakenPrisoner(troop);
        }

        public override float GetBannerLootChanceFromDefeatedHero(Hero defeatedHero)
        {
            if (defeatedHero != null && ShouldSuppress(null, null, defeatedHero.PartyBelongedTo?.Party))
            {
                return 0f;
            }

            return base.GetBannerLootChanceFromDefeatedHero(defeatedHero);
        }

        public override ItemObject GetBannerRewardForWinningMapEvent(MapEvent mapEvent)
        {
            if (ShouldSuppress(mapEvent, null, null))
            {
                return null;
            }

            return base.GetBannerRewardForWinningMapEvent(mapEvent);
        }

        public override Figurehead GetFigureheadLoot(
            MBReadOnlyList<MapEventParty> defeatedParties,
            PartyBase defeatedSideLeaderParty)
        {
            if (ShouldSuppress(null, defeatedParties, defeatedSideLeaderParty))
            {
                return null;
            }

            return base.GetFigureheadLoot(defeatedParties, defeatedSideLeaderParty);
        }

        public override MBReadOnlyList<KeyValuePair<Ship, MapEventParty>> DistributeDefeatedPartyShipsAmongWinners(
            MapEvent mapEvent,
            MBReadOnlyList<Ship> shipsToLoot,
            MBReadOnlyList<MapEventParty> winnerParties)
        {
            if (ShouldSuppress(mapEvent, winnerParties, null))
            {
                return new MBList<KeyValuePair<Ship, MapEventParty>>();
            }

            return base.DistributeDefeatedPartyShipsAmongWinners(mapEvent, shipsToLoot, winnerParties);
        }
    }
}
