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
                campaignStarter.AddBehavior(new EasternAutocracyBehavior());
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
            }
        }
    }
}
