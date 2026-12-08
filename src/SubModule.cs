using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace EasternAutocracy
{
    public class SubModule : MBSubModuleBase
    {
        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);

            if (game.GameType is Campaign && gameStarterObject is CampaignGameStarter campaignStarter)
            {
                campaignStarter.AddModel(new BloodthirstyAxeDamageModel());
                campaignStarter.AddModel(new PeacetimeWagerBattleRewardModel());
                campaignStarter.AddBehavior(new EasternAutocracyBehavior());
                campaignStarter.AddBehavior(new PeacetimeWagerBattleBehavior());
                campaignStarter.AddBehavior(new PrisonerLordRecruitBehavior());
            }
        }

        public override void OnMissionBehaviorInitialize(Mission mission)
        {
            base.OnMissionBehaviorInitialize(mission);

            if (mission != null)
            {
                mission.AddMissionBehavior(new BloodthirstyAxeMissionBehavior());
                mission.AddMissionBehavior(new ThunderJavelinMissionBehavior());
                mission.AddMissionBehavior(new EarthshakerHammerMissionBehavior());
                mission.AddMissionBehavior(new PhantomLanceMissionBehavior());
                mission.AddMissionBehavior(new SkillCrosshairMissionView());
            }
        }
    }
}
