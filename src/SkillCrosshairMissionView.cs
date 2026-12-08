using System;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;

namespace EasternAutocracy
{
    public class SkillCrosshairMissionView : MissionLogic
    {
        private const string PrefabName = "EasternAutocracySkillCrosshair";

        private GauntletLayer _layer;
        private GauntletMovieIdentifier _movie;
        private SkillCrosshairVM _dataSource;
        private MissionScreen _attachedScreen;
        private bool _initFailed;

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);

            if (Mission == null ||
                Mission.Mode == MissionMode.Conversation ||
                Mission.Mode == MissionMode.CutScene)
            {
                if (_dataSource != null)
                {
                    _dataSource.IsAxeCrosshairVisible = false;
                    _dataSource.IsLanceCrosshairVisible = false;
                    _dataSource.IsLanceIdleCrosshairVisible = false;
                }
                return;
            }

            if (_layer == null && !_initFailed)
            {
                if (ScreenManager.TopScreen is MissionScreen screen)
                {
                    try
                    {
                        _attachedScreen = screen;
                        _dataSource = new SkillCrosshairVM();
                        _layer = new GauntletLayer("EasternAutocracySkillCrosshair", 2, false);
                        _movie = _layer.LoadMovie(PrefabName, _dataSource);
                        _attachedScreen.AddLayer(_layer);
                    }
                    catch (Exception ex)
                    {
                        _initFailed = true;
                        InformationManager.DisplayMessage(
                            new InformationMessage($"[EasternAutocracy] Crosshair UI init failed: {ex.Message}", Colors.Red));
                        CleanupLayer();
                    }
                }
            }

            if (_dataSource == null)
            {
                return;
            }

            bool showAxe = false;
            bool showLance = false;
            bool showLanceIdle = false;

            if (dt > 0f &&
                !Mission.IsMissionEnding &&
                _attachedScreen != null &&
                ScreenManager.TopScreen == _attachedScreen &&
                !_attachedScreen.IsPhotoModeEnabled &&
                !_attachedScreen.IsViewingCharacter())
            {
                Agent main = Agent.Main;
                IInputContext input = Mission.InputManager;
                bool rightMouseDown = (input != null && input.IsKeyDown(InputKey.RightMouseButton)) ||
                                      Input.IsKeyDown(InputKey.RightMouseButton);

                if (main != null && main.IsActive() && main.IsHuman)
                {
                    if (BloodthirstyAxeMissionBehavior.IsWieldingBloodthirstyAxe(main))
                    {
                        if (rightMouseDown)
                        {
                            BloodthirstyAxeMissionBehavior axeBehavior = Mission.GetMissionBehavior<BloodthirstyAxeMissionBehavior>();
                            if (axeBehavior != null && axeBehavior.IsMainAgentSkillCharged())
                            {
                                showAxe = true;
                            }
                        }
                    }
                    else if (PhantomLanceMissionBehavior.IsWieldingPhantomLance(main))
                    {
                        PhantomLanceMissionBehavior lanceBehavior = Mission.GetMissionBehavior<PhantomLanceMissionBehavior>();
                        bool lanceCharged = lanceBehavior != null && lanceBehavior.IsMainAgentSkillCharged();
                        if (lanceCharged && rightMouseDown)
                        {
                            showLance = true;
                        }
                        else
                        {
                            showLanceIdle = true;
                        }
                    }
                }
            }

            _dataSource.IsAxeCrosshairVisible = showAxe;
            _dataSource.IsLanceCrosshairVisible = showLance;
            _dataSource.IsLanceIdleCrosshairVisible = showLanceIdle;
        }

        protected override void OnEndMission()
        {
            CleanupLayer();
            _initFailed = false;
            base.OnEndMission();
        }

        private void CleanupLayer()
        {
            if (_layer != null)
            {
                try
                {
                    if (_movie != null)
                    {
                        _layer.ReleaseMovie(_movie);
                    }
                }
                catch
                {
                    // Ignore movie release errors during mission teardown.
                }

                try
                {
                    _attachedScreen?.RemoveLayer(_layer);
                }
                catch
                {
                    // Ignore layer removal errors during screen teardown.
                }
            }

            try
            {
                _dataSource?.OnFinalize();
            }
            catch
            {
                // Ignore ViewModel finalize errors.
            }

            _movie = null;
            _layer = null;
            _dataSource = null;
            _attachedScreen = null;
        }
    }
}
