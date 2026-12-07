using System;
using TaleWorlds.Engine;
using TaleWorlds.MountAndBlade;

namespace EasternAutocracy
{
    /// <summary>
    /// Ultra-lightweight thunderstorm atmosphere controller using environment multiplier
    /// and safe PostFX parameters (no ColorGrade LUT swaps, cubemap rebuilds, or rain
    /// pipeline toggles) so outdoor daytime battles darken smoothly without black
    /// screens or framerate drops.
    /// </summary>
    internal sealed class ThunderStormSkyController
    {
        private enum StormState
        {
            Idle,
            Darkening,
            Holding,
            Clearing
        }

        private const float DarkenDuration = 0.32f;
        private const float ClearDuration = 1.20f;
        private const float MaxFlightHoldTimeout = 3.5f;
        private const float FlashDecayDuration = 0.085f;

        private const float StormEnvMultiplier = 0.16f;
        private const float FlashEnvKick = 0.44f;

        private const float DefaultBloomStrength = 0.90f;
        private const float StormBloomStrength = 1.50f;
        private const float FlashBloomKick = 0.50f;
        private const float DefaultBrightpassThreshold = 0.90f;
        private const float StormBrightpassThreshold = 0.50f;
        private const float StormVignetteAlpha = 0.28f;

        private const float ChangeEpsilon = 0.004f;

        private StormState _state = StormState.Idle;
        private float _stormFactor;
        private float _holdRemaining;
        private float _flashRemaining;

        private bool _hasBaseline;
        private float _lastAppliedStorm = -1f;
        private float _lastAppliedFlash = -1f;

        public void BeginPreStrikeDarkening(Scene scene)
        {
            if (!CanApplyStormSky(scene))
            {
                return;
            }

            if (_state == StormState.Idle)
            {
                _hasBaseline = true;
                _lastAppliedStorm = -1f;
                _lastAppliedFlash = -1f;
            }

            _state = StormState.Darkening;
            _holdRemaining = Math.Max(_holdRemaining, MaxFlightHoldTimeout);
        }

        public void ExtendStormHold(Scene scene, float holdSeconds)
        {
            if (_state == StormState.Idle)
            {
                if (!CanApplyStormSky(scene))
                {
                    return;
                }

                _hasBaseline = true;
                _lastAppliedStorm = -1f;
                _lastAppliedFlash = -1f;
            }

            _holdRemaining = Math.Max(holdSeconds, 0.2f);
            _state = _stormFactor < 0.99f ? StormState.Darkening : StormState.Holding;
        }

        public void TriggerStrikeFlash()
        {
            if (_state != StormState.Idle)
            {
                _flashRemaining = FlashDecayDuration;
            }
        }

        public void Tick(Scene scene, float dt)
        {
            if (_state == StormState.Idle || scene == null || dt <= 0f)
            {
                return;
            }

            _flashRemaining = Math.Max(0f, _flashRemaining - dt);
            float flashNorm = FlashDecayDuration > 0f ? _flashRemaining / FlashDecayDuration : 0f;
            float flash = _flashRemaining > 0f ? (flashNorm * flashNorm) : 0f;

            switch (_state)
            {
                case StormState.Darkening:
                    _stormFactor = Math.Min(1f, _stormFactor + dt / DarkenDuration);
                    _holdRemaining -= dt;
                    if (_holdRemaining <= 0f)
                    {
                        _state = StormState.Clearing;
                    }
                    else if (_stormFactor >= 1f)
                    {
                        _state = StormState.Holding;
                    }
                    break;

                case StormState.Holding:
                    _holdRemaining -= dt;
                    if (_holdRemaining <= 0f)
                    {
                        _state = StormState.Clearing;
                    }
                    break;

                case StormState.Clearing:
                    _stormFactor = Math.Max(0f, _stormFactor - dt / ClearDuration);
                    if (_stormFactor <= 0f)
                    {
                        RestoreScene(scene);
                        _state = StormState.Idle;
                        _hasBaseline = false;
                        _flashRemaining = 0f;
                        _lastAppliedStorm = -1f;
                        _lastAppliedFlash = -1f;
                        return;
                    }
                    break;
            }

            float eased = SmoothStep(_stormFactor);
            if (Math.Abs(eased - _lastAppliedStorm) < ChangeEpsilon &&
                Math.Abs(flash - _lastAppliedFlash) < ChangeEpsilon)
            {
                return;
            }

            _lastAppliedStorm = eased;
            _lastAppliedFlash = flash;
            ApplyStormParameters(scene, eased, flash);
        }

        public void ForceRestore(Scene scene)
        {
            if (_state != StormState.Idle || _hasBaseline)
            {
                RestoreScene(scene);
            }

            _state = StormState.Idle;
            _stormFactor = 0f;
            _holdRemaining = 0f;
            _flashRemaining = 0f;
            _hasBaseline = false;
            _lastAppliedStorm = -1f;
            _lastAppliedFlash = -1f;
        }

        private static bool CanApplyStormSky(Scene scene)
        {
            if (scene == null || Mission.Current == null)
            {
                return false;
            }

            if (scene.IsAtmosphereIndoor || !scene.IsDayTime)
            {
                return false;
            }

            float tod = scene.TimeOfDay;
            if (tod > 0.01f && (tod < 5.5f || tod > 19.5f))
            {
                return false;
            }

            return true;
        }

        private static void ApplyStormParameters(Scene scene, float storm, float flash)
        {
            try
            {
                float envMult = Clamp(Lerp(1.0f, StormEnvMultiplier, storm) + FlashEnvKick * flash, 0.12f, 1.25f);
                scene.SetEnvironmentMultiplier(true, envMult);

                scene.SetSunShaftStrength(Lerp(1.0f, 0.0f, storm));
                scene.SetBloomStrength(Lerp(DefaultBloomStrength, StormBloomStrength, storm) + FlashBloomKick * flash);
                scene.SetBrightpassThreshold(Lerp(DefaultBrightpassThreshold, StormBrightpassThreshold, storm));
                scene.SetHexagonVignetteAlpha(StormVignetteAlpha * storm * (1.0f - 0.6f * flash));
            }
            catch
            {
                // Ignore transient engine postfx errors on custom scenes.
            }
        }

        private static void RestoreScene(Scene scene)
        {
            if (scene == null)
            {
                return;
            }

            try
            {
                scene.SetEnvironmentMultiplier(false, 1.0f);
                scene.SetSunShaftStrength(1.0f);
                scene.SetBloomStrength(DefaultBloomStrength);
                scene.SetBrightpassThreshold(DefaultBrightpassThreshold);
                scene.SetHexagonVignetteAlpha(0.0f);
            }
            catch
            {
                // Ignore errors during mission teardown.
            }
        }

        private static float SmoothStep(float t)
        {
            float x = Clamp(t, 0f, 1f);
            return x * x * (3f - 2f * x);
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
