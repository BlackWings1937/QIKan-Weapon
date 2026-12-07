using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace EasternAutocracy
{
    public class EarthshakerHammerMissionBehavior : MissionLogic
    {
        public const string EarthshakerHammerId = "ed_earthshaker_hammer";
        public const string FirePotItemId = "pot";

        private const int RequiredKillsForCharge = 3;
        private const int BarrageShotCount = 5;
        private const float BarrageShotInterval = 0.3f;
        private const float BarrageFanMaxDistance = 3.0f;
        private const float BarrageFanMinDistance = 1.0f;
        private const float BarrageFanHalfAngleDeg = 42.0f;
        private const float SpawnBehindDistance = 2.2f;
        private const float OverheadSpawnHeight = 4.5f;
        private const float Gravity = 9.81f;
        private const float VfxLifetimeSeconds = 0.28f;

        private sealed class HammerState
        {
            public int KillCount;
            public bool IsCharged;
            public bool WasBashing;
        }

        private sealed class PendingBarrageShot
        {
            public Agent Shooter;
            public float DelayRemaining;
            public int ShotIndex;
            public float NormalizedAngle;
            public float TargetDistance;
        }

        private sealed class ActiveVfx
        {
            public GameEntity Entity;
            public Light Light;
            public float BaseIntensity;
            public float RemainingTime;
        }

        private readonly Dictionary<int, HammerState> _statesByAgent = new Dictionary<int, HammerState>();
        private readonly List<PendingBarrageShot> _pendingShots = new List<PendingBarrageShot>();
        private readonly List<ActiveVfx> _activeVfx = new List<ActiveVfx>();
        private readonly HashSet<int> _summonedFirePotIndices = new HashSet<int>();
        private readonly Random _rng = new Random();

        private GameEntity _chargedAuraEntity;
        private Light _chargedAuraLight;
        private float _auraPulseTime;
        private bool _isApplyingInternalBlow;

        public bool IsSummonedFirePot(int missileIndex)
        {
            return missileIndex >= 0 && _summonedFirePotIndices.Contains(missileIndex);
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);

            if (Mission.Current == null)
            {
                return;
            }

            try
            {
                TickStateTransitions(dt);
                TickPendingBarrageShots(dt);
                TickActiveVfx(dt);
            }
            catch
            {
                // Keep mission loop safe from transient engine teardown.
            }
        }

        public override void OnMissileRemoved(int missileIndex)
        {
            base.OnMissileRemoved(missileIndex);
            _summonedFirePotIndices.Remove(missileIndex);
        }

        protected override void OnEndMission()
        {
            CleanupChargedAura();
            CleanupAllVfx();
            _statesByAgent.Clear();
            _pendingShots.Clear();
            _summonedFirePotIndices.Clear();
            base.OnEndMission();
        }

        public override void OnAgentRemoved(
            Agent affectedAgent,
            Agent affectorAgent,
            AgentState agentState,
            KillingBlow blow)
        {
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, blow);

            if (affectedAgent == null || affectorAgent == null)
            {
                return;
            }
            if (!affectedAgent.IsHuman || !affectorAgent.IsHuman)
            {
                return;
            }
            if (agentState != AgentState.Killed && agentState != AgentState.Unconscious)
            {
                return;
            }
            if (!affectedAgent.IsEnemyOf(affectorAgent) || blow.IsMissile)
            {
                return;
            }

            if (IsEarthshakerHammerBlow(blow) || IsWieldingEarthshakerHammer(affectorAgent))
            {
                HammerState state = GetOrCreateState(affectorAgent.Index);
                if (!state.IsCharged)
                {
                    state.KillCount++;
                    if (state.KillCount >= RequiredKillsForCharge)
                    {
                        state.KillCount = RequiredKillsForCharge;
                        state.IsCharged = true;
                        NotifyChargeReady(affectorAgent);
                    }
                    else
                    {
                        NotifyKillProgress(affectorAgent, state.KillCount);
                    }
                }
            }
        }

        public override void OnScoreHit(
            Agent affectedAgent,
            Agent affectorAgent,
            WeaponComponentData attackerWeapon,
            bool isBlocked,
            bool isSiegeEngineHit,
            in Blow blow,
            in AttackCollisionData collisionData,
            float damagedHp,
            float hitDistance,
            float shotDifficulty)
        {
            base.OnScoreHit(
                affectedAgent,
                affectorAgent,
                attackerWeapon,
                isBlocked,
                isSiegeEngineHit,
                in blow,
                in collisionData,
                damagedHp,
                hitDistance,
                shotDifficulty);

            if (_isApplyingInternalBlow || isSiegeEngineHit)
            {
                return;
            }
            if (affectedAgent == null || affectorAgent == null || !affectedAgent.IsHuman || !affectorAgent.IsHuman)
            {
                return;
            }

            try
            {
                // Attacker wielding Earthshaker Hammer (melee): 100% guard/shield crush + knockdown.
                if (blow.WeaponRecord.IsMissile || !IsWieldingEarthshakerHammer(affectorAgent))
                {
                    return;
                }

                if (isBlocked)
                {
                    if (collisionData.AttackBlockedWithShield)
                    {
                        ShatterDefenderShield(affectedAgent);
                    }

                    int crushDamage = Math.Max(70, (int)Math.Round(blow.BaseMagnitude * 0.85f));
                    ApplyCrushThroughBlow(affectedAgent, affectorAgent, in blow, in collisionData, crushDamage);
                }
            }
            catch
            {
                // Prevent managed hit-handler exceptions from crashing the battle.
            }
        }

        private void TickStateTransitions(float dt)
        {
            Agent main = Agent.Main;
            if (main != null && main.IsActive() && main.IsHuman)
            {
                HammerState mainState = GetOrCreateState(main.Index);
                UpdateAgentWeaponAndBashState(main, mainState);
                UpdateMainAgentChargedAura(main, mainState.IsCharged && IsWieldingEarthshakerHammer(main), dt);
            }
            else
            {
                CleanupChargedAura();
            }

            foreach (KeyValuePair<int, HammerState> kv in _statesByAgent)
            {
                if (main != null && kv.Key == main.Index)
                {
                    continue;
                }

                Agent agent = FindAgentByIndex(kv.Key);
                if (agent == null || !agent.IsActive() || !agent.IsHuman)
                {
                    kv.Value.KillCount = 0;
                    kv.Value.IsCharged = false;
                    kv.Value.WasBashing = false;
                    continue;
                }

                UpdateAgentWeaponAndBashState(agent, kv.Value);
            }
        }

        private void UpdateAgentWeaponAndBashState(Agent agent, HammerState state)
        {
            // Keep charge intact even if the wielder switches weapons or gets hit.
            if (!IsWieldingEarthshakerHammer(agent))
            {
                state.WasBashing = false;
                return;
            }

            bool isBashing = agent.GetCurrentActionType(0) == Agent.ActionCodeType.WeaponBash ||
                             agent.GetCurrentActionType(1) == Agent.ActionCodeType.WeaponBash;

            if (isBashing && !state.WasBashing && state.IsCharged)
            {
                ConsumeCharge(state);
                ScheduleFirePotBarrage(agent);
            }

            state.WasBashing = isBashing;
        }

        private void ScheduleFirePotBarrage(Agent shooter)
        {
            if (shooter == null || Mission.Current == null)
            {
                return;
            }

            // Sweep across the forward 1-3m fan with slight organic variation per shell.
            for (int i = 0; i < BarrageShotCount; i++)
            {
                float t = BarrageShotCount > 1 ? (float)i / (BarrageShotCount - 1) : 0.5f;
                float normAngle = -1f + 2f * t + (float)(_rng.NextDouble() * 0.16 - 0.08);
                normAngle = Math.Max(-1f, Math.Min(1f, normAngle));

                // Alternate near/far bands inside 1m..3m so the close forward fan gets saturated.
                float band = (i % 2 == 0) ? 0.35f : 0.78f;
                float dist = BarrageFanMinDistance + (BarrageFanMaxDistance - BarrageFanMinDistance) *
                             Math.Max(0f, Math.Min(1f, band + (float)(_rng.NextDouble() * 0.24 - 0.12)));

                _pendingShots.Add(new PendingBarrageShot
                {
                    Shooter = shooter,
                    DelayRemaining = i * BarrageShotInterval,
                    ShotIndex = i,
                    NormalizedAngle = normAngle,
                    TargetDistance = dist
                });
            }

            if (shooter.IsMainAgent)
            {
                var msg = new TextObject("{=ed_hammer_barrage_msg}[Earthshaker Great Hammer] Firestorm unleashed! 5 fire catapult shells raining 1-3m ahead!").ToString();
                InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFFF97316)));
            }
        }

        private void TickPendingBarrageShots(float dt)
        {
            for (int i = _pendingShots.Count - 1; i >= 0; i--)
            {
                PendingBarrageShot shot = _pendingShots[i];
                shot.DelayRemaining -= dt;
                if (shot.DelayRemaining > 0f)
                {
                    continue;
                }

                _pendingShots.RemoveAt(i);
                FireSingleFirePot(shot);
            }
        }

        private void FireSingleFirePot(PendingBarrageShot shot)
        {
            if (Mission.Current == null || shot.Shooter == null || !shot.Shooter.IsActive())
            {
                return;
            }

            ItemObject firePotItem = MBObjectManager.Instance?.GetObject<ItemObject>(FirePotItemId);
            if (firePotItem == null)
            {
                return;
            }

            Agent shooter = shot.Shooter;
            Scene scene = Mission.Current.Scene;

            Vec3 forward = shooter.LookDirection;
            forward.z = 0f;
            if (forward.LengthSquared < 0.0001f)
            {
                forward = Vec3.Forward;
            }
            forward.Normalize();

            // Rotate forward by fan angle in [-42°, +42°].
            float angleRad = shot.NormalizedAngle * BarrageFanHalfAngleDeg * ((float)Math.PI / 180f);
            float cos = (float)Math.Cos(angleRad);
            float sin = (float)Math.Sin(angleRad);
            Vec3 fanDir = new Vec3(
                forward.x * cos - forward.y * sin,
                forward.x * sin + forward.y * cos,
                0f);
            fanDir.Normalize();

            // Compute safe spawn position behind and above shooter's head (respecting walls & ceilings).
            Vec3 eyePos = shooter.GetEyeGlobalPosition();
            Vec3 right = new Vec3(forward.y, -forward.x, 0f);
            float behindDist = SpawnBehindDistance;
            if (scene != null && scene.RayCastForClosestEntityOrTerrain(
                    eyePos,
                    eyePos - forward * SpawnBehindDistance,
                    out float backHitDist,
                    out Vec3 _,
                    0.25f,
                    BodyFlags.CommonFocusRayCastExcludeFlags))
            {
                behindDist = Math.Max(0.2f, backHitDist - 0.4f);
            }

            Vec3 behindBase = shooter.Position - forward * behindDist + right * (shot.NormalizedAngle * 0.65f);
            float spawnOffsetZ = OverheadSpawnHeight;
            if (scene != null && scene.RayCastForClosestEntityOrTerrain(
                    behindBase + new Vec3(0f, 0f, 1.5f),
                    behindBase + new Vec3(0f, 0f, OverheadSpawnHeight + 0.5f),
                    out float ceilHitDist,
                    out Vec3 _,
                    0.25f,
                    BodyFlags.CommonFocusRayCastExcludeFlags))
            {
                spawnOffsetZ = Math.Max(1.8f, ceilHitDist + 1.5f - 0.5f);
            }

            Vec3 spawnPos = new Vec3(behindBase.x, behindBase.y, shooter.Position.z + spawnOffsetZ);

            // Compute target ground point within 1-3m fan ahead of shooter.
            Vec3 targetXY = shooter.Position + fanDir * shot.TargetDistance;
            float groundZ = shooter.Position.z;
            if (scene != null)
            {
                float sampledZ = scene.GetGroundHeightAtPosition(
                    new Vec3(targetXY.x, targetXY.y, shooter.Position.z + 6.0f),
                    BodyFlags.CommonFocusRayCastExcludeFlags);
                if (!float.IsNaN(sampledZ) && !float.IsInfinity(sampledZ))
                {
                    groundZ = sampledZ;
                }
            }
            Vec3 targetPos = new Vec3(targetXY.x, targetXY.y, groundZ);

            // Solve exact ballistic launch velocity for a crisp arc over the player's head.
            Vec3 delta = targetPos - spawnPos;
            float flightTime = 0.58f + (shot.TargetDistance / BarrageFanMaxDistance) * 0.12f;
            Vec3 launchVel = new Vec3(
                delta.x / flightTime,
                delta.y / flightTime,
                (delta.z + 0.5f * Gravity * flightTime * flightTime) / flightTime);

            float speed = launchVel.Length;
            if (speed < 0.1f)
            {
                return;
            }
            Vec3 launchDir = launchVel / speed;
            Mat3 orientation = Mat3.CreateMat3WithForward(in launchDir);

            MissionWeapon potWeapon = new MissionWeapon(firePotItem, null, null, 1);
            Mission.Missile missile = Mission.Current.AddCustomMissile(
                shooter,
                potWeapon,
                spawnPos,
                launchDir,
                orientation,
                speed,
                speed,
                true,
                null,
                -1);

            if (missile != null)
            {
                _summonedFirePotIndices.Add(missile.Index);
            }

            SpawnOverheadConjureVfx(spawnPos);
        }

        private void SpawnOverheadConjureVfx(Vec3 spawnPos)
        {
            Scene scene = Mission.Current?.Scene;
            if (scene != null)
            {
                MatrixFrame frame = MatrixFrame.Identity;
                frame.origin = spawnPos;

                try
                {
                    Mission.Current.AddParticleSystemBurstByName("prt_torch_fire_sparks", frame, true);
                }
                catch
                {
                    // Ignore missing particle preset.
                }

                try
                {
                    GameEntity lightEntity = GameEntity.CreateEmpty(scene, true, false, false);
                    if (lightEntity != null && lightEntity.Pointer != UIntPtr.Zero)
                    {
                        lightEntity.SetFrame(ref frame, true);
                        Light flash = Light.CreatePointLight(7.5f);
                        if (flash != null && flash.Pointer != UIntPtr.Zero)
                        {
                            flash.LightColor = new Vec3(1.0f, 0.45f, 0.08f);
                            flash.Intensity = 420f;
                            flash.ShadowEnabled = false;
                            lightEntity.AddLight(flash);
                        }

                        _activeVfx.Add(new ActiveVfx
                        {
                            Entity = lightEntity,
                            Light = flash,
                            BaseIntensity = 420f,
                            RemainingTime = VfxLifetimeSeconds
                        });
                    }
                }
                catch
                {
                    // Ignore transient light errors.
                }
            }

            try
            {
                Mission.Current?.MakeSound(
                    CombatSoundContainer.SoundCodeMissionCombatBoulderHigh,
                    spawnPos,
                    false,
                    true,
                    -1,
                    -1);
            }
            catch
            {
                // Ignore sound errors.
            }
        }

        private void ApplyCrushThroughBlow(
            Agent affectedAgent,
            Agent affectorAgent,
            in Blow sourceBlow,
            in AttackCollisionData sourceCollision,
            int damage)
        {
            if (affectedAgent == null || affectedAgent.Health <= 0f || !affectedAgent.IsActive())
            {
                return;
            }

            _isApplyingInternalBlow = true;
            try
            {
                BlowFlags flags = BlowFlags.CrushThrough | BlowFlags.KnockBack;
                flags |= affectedAgent.HasMount ? BlowFlags.CanDismount : BlowFlags.KnockDown;

                Blow crushBlow = new Blow(affectorAgent.Index)
                {
                    WeaponRecord = sourceBlow.WeaponRecord,
                    DamageType = DamageTypes.Blunt,
                    BaseMagnitude = damage,
                    InflictedDamage = damage,
                    SelfInflictedDamage = 0,
                    DamagedPercentage = 1f,
                    AbsorbedByArmor = 0f,
                    GlobalPosition = sourceBlow.GlobalPosition,
                    Direction = sourceBlow.Direction,
                    SwingDirection = sourceBlow.SwingDirection,
                    VictimBodyPart = sourceBlow.VictimBodyPart,
                    BoneIndex = sourceBlow.BoneIndex,
                    StrikeType = sourceBlow.StrikeType,
                    AttackType = AgentAttackType.Standard,
                    BlowFlag = flags,
                    DefenderStunPeriod = 0.8f,
                    AttackerStunPeriod = 0f,
                    NoIgnore = true,
                    DamageCalculated = true
                };

                AttackCollisionData col = AttackCollisionData.GetAttackCollisionDataForDebugPurpose(
                    _attackBlockedWithShield: false,
                    _correctSideShieldBlock: false,
                    _isAlternativeAttack: false,
                    _isColliderAgent: true,
                    _collidedWithShieldOnBack: false,
                    _isMissile: false,
                    _isMissileBlockedWithWeapon: false,
                    _missileHasPhysics: false,
                    _entityExists: false,
                    _thrustTipHit: false,
                    _missileGoneUnderWater: false,
                    _missileGoneOutOfBorder: false,
                    collisionResult: CombatCollisionResult.StrikeAgent,
                    affectorWeaponSlotOrMissileIndex: sourceCollision.AffectorWeaponSlotOrMissileIndex,
                    StrikeType: (int)StrikeType.Swing,
                    DamageType: (int)DamageTypes.Blunt,
                    CollisionBoneIndex: sourceCollision.CollisionBoneIndex,
                    VictimHitBodyPart: sourceCollision.VictimHitBodyPart,
                    AttackBoneIndex: -1,
                    AttackDirection: affectorAgent.AttackDirection,
                    PhysicsMaterialIndex: -1,
                    CollisionHitResultFlags: CombatHitResultFlags.NormalHit,
                    AttackProgress: 0.7f,
                    CollisionDistanceOnWeapon: sourceCollision.CollisionDistanceOnWeapon,
                    AttackerStunPeriod: 0f,
                    DefenderStunPeriod: 0.8f,
                    MissileTotalDamage: 0f,
                    MissileInitialSpeed: 0f,
                    ChargeVelocity: 0f,
                    FallSpeed: 0f,
                    WeaponRotUp: sourceCollision.WeaponRotUp,
                    _weaponBlowDir: sourceCollision.WeaponBlowDir,
                    CollisionGlobalPosition: sourceBlow.GlobalPosition,
                    MissileVelocity: Vec3.Zero,
                    MissileStartingPosition: Vec3.Zero,
                    VictimAgentCurVelocity: sourceCollision.VictimAgentCurVelocity,
                    GroundNormal: Vec3.Up);

                affectedAgent.RegisterBlow(crushBlow, in col);

                if (affectorAgent.IsMainAgent)
                {
                    TextObject msg = new TextObject("{=ed_hammer_crush_msg}[Earthshaker Great Hammer] Guard crushed! ({DMG} dmg)");
                    msg.SetTextVariable("DMG", damage);
                    InformationManager.DisplayMessage(new InformationMessage(msg.ToString(), Color.FromUint(0xFFF59E0B)));
                }
            }
            finally
            {
                _isApplyingInternalBlow = false;
            }
        }

        private static void ShatterDefenderShield(Agent defender)
        {
            EquipmentIndex offhandSlot = defender.GetOffhandWieldedItemIndex();
            if (offhandSlot == EquipmentIndex.None)
            {
                return;
            }

            MissionWeapon shield = defender.Equipment[offhandSlot];
            if (!shield.IsEmpty && shield.CurrentUsageItem != null && shield.CurrentUsageItem.IsShield && shield.HitPoints > 0)
            {
                defender.ChangeWeaponHitPoints(offhandSlot, 0);
            }
        }

        private void UpdateMainAgentChargedAura(Agent main, bool isCharged, float dt)
        {
            if (!isCharged)
            {
                CleanupChargedAura();
                return;
            }

            Scene scene = Mission.Current?.Scene;
            if (scene == null)
            {
                return;
            }

            _auraPulseTime += dt * 5.0f;
            if (_chargedAuraEntity == null || _chargedAuraEntity.Pointer == UIntPtr.Zero)
            {
                CleanupChargedAura();
                try
                {
                    _chargedAuraEntity = GameEntity.CreateEmpty(scene, true, false, false);
                    if (_chargedAuraEntity != null && _chargedAuraEntity.Pointer != UIntPtr.Zero)
                    {
                        _chargedAuraLight = Light.CreatePointLight(3.8f);
                        if (_chargedAuraLight != null && _chargedAuraLight.Pointer != UIntPtr.Zero)
                        {
                            _chargedAuraLight.LightColor = new Vec3(1.0f, 0.52f, 0.10f);
                            _chargedAuraLight.Intensity = 65f;
                            _chargedAuraLight.ShadowEnabled = false;
                            _chargedAuraEntity.AddLight(_chargedAuraLight);
                        }
                    }
                }
                catch
                {
                    CleanupChargedAura();
                    return;
                }
            }

            if (_chargedAuraEntity != null && _chargedAuraEntity.Pointer != UIntPtr.Zero)
            {
                MatrixFrame f = MatrixFrame.Identity;
                f.origin = main.GetChestGlobalPosition() + main.LookDirection * 0.45f + new Vec3(0f, 0f, 0.35f);
                _chargedAuraEntity.SetFrame(ref f, true);
                if (_chargedAuraLight != null && _chargedAuraLight.Pointer != UIntPtr.Zero)
                {
                    _chargedAuraLight.Intensity = 55f + 25f * (float)Math.Sin(_auraPulseTime);
                }
            }
        }

        private void CleanupChargedAura()
        {
            if (_chargedAuraEntity != null)
            {
                RemoveVfxEntity(_chargedAuraEntity);
                _chargedAuraEntity = null;
                _chargedAuraLight = null;
            }
        }

        private void TickActiveVfx(float dt)
        {
            for (int i = _activeVfx.Count - 1; i >= 0; i--)
            {
                ActiveVfx vfx = _activeVfx[i];
                vfx.RemainingTime -= dt;
                if (vfx.RemainingTime <= 0f || vfx.Entity == null || vfx.Entity.Pointer == UIntPtr.Zero)
                {
                    RemoveVfxEntity(vfx.Entity);
                    _activeVfx.RemoveAt(i);
                }
                else if (vfx.Light != null && vfx.Light.Pointer != UIntPtr.Zero)
                {
                    float t = Math.Max(0f, vfx.RemainingTime / VfxLifetimeSeconds);
                    vfx.Light.Intensity = vfx.BaseIntensity * (t * t);
                }
            }
        }

        private void CleanupAllVfx()
        {
            for (int i = _activeVfx.Count - 1; i >= 0; i--)
            {
                RemoveVfxEntity(_activeVfx[i].Entity);
            }
            _activeVfx.Clear();
        }

        private static void RemoveVfxEntity(GameEntity entity)
        {
            if (entity == null)
            {
                return;
            }
            try
            {
                if (entity.Pointer != UIntPtr.Zero)
                {
                    entity.Remove(0);
                }
            }
            catch
            {
                // Ignore if already removed.
            }
        }

        private HammerState GetOrCreateState(int agentIndex)
        {
            if (!_statesByAgent.TryGetValue(agentIndex, out HammerState state))
            {
                state = new HammerState();
                _statesByAgent[agentIndex] = state;
            }
            return state;
        }

        private static Agent FindAgentByIndex(int agentIndex)
        {
            var agents = Mission.Current?.Agents;
            if (agents == null)
            {
                return null;
            }
            for (int i = 0; i < agents.Count; i++)
            {
                Agent a = agents[i];
                if (a != null && a.Index == agentIndex)
                {
                    return a;
                }
            }
            return null;
        }

        private static void ConsumeCharge(HammerState state)
        {
            state.IsCharged = false;
            state.KillCount = 0;
        }

        private static void NotifyKillProgress(Agent agent, int count)
        {
            if (agent != null && agent.IsMainAgent)
            {
                TextObject msg = new TextObject("{=ed_hammer_kill_progress_msg}[Earthshaker Great Hammer] Kill charge: {COUNT}/3");
                msg.SetTextVariable("COUNT", count);
                InformationManager.DisplayMessage(new InformationMessage(msg.ToString(), Color.FromUint(0xFFFBBF24)));
            }
        }

        private static void NotifyChargeReady(Agent agent)
        {
            if (agent != null && agent.IsMainAgent)
            {
                var msg = new TextObject("{=ed_hammer_block_ready_msg}[Earthshaker Great Hammer] Earthshaker charged (3/3)! Weapon bash (E while blocking) to rain 5 fire catapult shells 1-3m ahead!").ToString();
                InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFFF97316)));
            }
        }

        private static bool IsEarthshakerHammerBlow(KillingBlow blow)
        {
            ItemObject item = ItemObject.GetItemFromWeaponKind(blow.WeaponItemKind);
            return item != null && item.StringId == EarthshakerHammerId;
        }

        private static bool IsWieldingEarthshakerHammer(Agent agent)
        {
            if (agent == null || !agent.IsHuman || !agent.IsActive())
            {
                return false;
            }
            MissionWeapon wielded = agent.WieldedWeapon;
            return !wielded.IsEmpty && wielded.Item?.StringId == EarthshakerHammerId;
        }
    }
}
