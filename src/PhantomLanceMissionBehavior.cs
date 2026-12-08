using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ObjectSystem;
using TaleWorlds.ScreenSystem;

namespace EasternAutocracy
{
    public class PhantomLanceMissionBehavior : MissionLogic
    {
        public const string PhantomLanceId = "ed_phantom_command_lance";
        public const string PhantomLanceMissileId = "ed_phantom_lance_missile";
        public const int MaxCouchedMaintainTargets = 5;

        private const int RequiredKillsForCharge = 3;
        private const float QiThrustExtensionLength = 5.0f;
        private const float QiThrustHitRadius = 0.95f;
        private const float QiThrustCooldownSeconds = 0.25f;
        private const int VolleyLanceCount = 14;
        private const float VolleyMinPitchDeg = -2.5f;
        private const float VolleyMaxPitchDeg = 3.5f;
        private const float VolleyMissileSpeed = 264f;
        private const float VolleyLanceStagger = 0.012f;
        private const float VfxLifetimeSeconds = 0.24f;
        private const int MaxConcurrentLights = 6;

        private sealed class LanceState
        {
            public int KillCount;
            public bool IsCharged;
            public int SingleJavelinAmmo;
            public bool WasCouched;
            public readonly HashSet<int> CouchedHitAgentIds = new HashSet<int>();
            public bool WasThrustReleasing;
            public float QiThrustCooldown;
        }

        private sealed class PendingVolleyLance
        {
            public Agent Shooter;
            public float DelayRemaining;
            public int Index;
        }

        private sealed class PendingBreakthroughBlow
        {
            public Agent Victim;
            public Agent Attacker;
            public BlowWeaponRecord WeaponRecord;
            public int WeaponSlot;
            public Vec3 PushDir;
            public int Damage;
            public bool IsMissile;
            public int TicksRemaining;
        }

        private sealed class ActiveVfx
        {
            public GameEntity Entity;
            public Light Light;
            public float BaseIntensity;
            public float RemainingTime;
        }

        private readonly Dictionary<int, LanceState> _statesByAgent = new Dictionary<int, LanceState>();
        private readonly Dictionary<int, float> _recentPhysicalHitMissionTime = new Dictionary<int, float>();
        private readonly HashSet<int> _volleyMissileIndices = new HashSet<int>();
        private readonly List<PendingVolleyLance> _pendingVolleyLances = new List<PendingVolleyLance>();
        private readonly List<PendingBreakthroughBlow> _pendingBreakthroughs = new List<PendingBreakthroughBlow>();
        private readonly List<ActiveVfx> _activeVfx = new List<ActiveVfx>();

        private GameEntity _chargedAuraEntity;
        private Light _chargedAuraLight;
        private float _auraPulseTime;
        private float _missionElapsed;
        private bool _isApplyingInternalBlow;

        public bool IsMainAgentSkillCharged()
        {
            Agent main = Agent.Main;
            return main != null &&
                   main.IsActive() &&
                   _statesByAgent.TryGetValue(main.Index, out LanceState state) &&
                   state.IsCharged;
        }

        public bool RegisterCouchedHitAndShouldMaintainStance(Agent attacker, Agent defender)
        {
            if (attacker == null || defender == null || !attacker.IsActive() || !attacker.IsHuman)
            {
                return false;
            }
            if (!attacker.IsDoingPassiveAttack || !IsWieldingPhantomLance(attacker))
            {
                return false;
            }

            LanceState state = GetOrCreateState(attacker.Index);
            bool newlyAdded = state.CouchedHitAgentIds.Add(defender.Index);
            int count = state.CouchedHitAgentIds.Count;

            if (newlyAdded && attacker.IsMainAgent && count <= MaxCouchedMaintainTargets)
            {
                TextObject msg = new TextObject("{=ed_lance_couched_pierce_msg}[Phantom Command Lance] Couched lance pierced ({COUNT}/{MAX}) - stance maintained!");
                msg.SetTextVariable("COUNT", count);
                msg.SetTextVariable("MAX", MaxCouchedMaintainTargets);
                InformationManager.DisplayMessage(new InformationMessage(msg.ToString(), Color.FromUint(0xFF38BDF8)));
            }

            return count <= MaxCouchedMaintainTargets;
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);

            if (Mission.Current == null)
            {
                return;
            }

            _missionElapsed += Math.Max(0f, dt);

            try
            {
                TickAgentStates(dt);
                TickPendingBreakthroughs();
                TickPendingVolleyLances(dt);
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
            _volleyMissileIndices.Remove(missileIndex);
        }

        protected override void OnEndMission()
        {
            CleanupChargedAura();
            CleanupAllVfx();
            _statesByAgent.Clear();
            _recentPhysicalHitMissionTime.Clear();
            _volleyMissileIndices.Clear();
            _pendingVolleyLances.Clear();
            _pendingBreakthroughs.Clear();
            _missionElapsed = 0f;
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
            if (!affectedAgent.IsEnemyOf(affectorAgent))
            {
                return;
            }

            bool isLanceMeleeKill = !blow.IsMissile &&
                (IsPhantomLanceBlow(blow) || IsWieldingPhantomLance(affectorAgent));
            bool isLanceMissileKill = blow.IsMissile && IsPhantomLanceMissileBlow(blow);

            if (!isLanceMeleeKill && !isLanceMissileKill)
            {
                return;
            }

            HealMountOnKill(affectorAgent);

            if (affectorAgent.IsActive() && affectorAgent.Health > 0f)
            {
                LanceState state = GetOrCreateState(affectorAgent.Index);
                if (!state.IsCharged)
                {
                    state.KillCount++;
                    if (state.KillCount >= RequiredKillsForCharge)
                    {
                        state.KillCount = RequiredKillsForCharge;
                        state.IsCharged = true;
                        if (affectorAgent.IsMainAgent)
                        {
                            var readyMsg = new TextObject("{=ed_lance_charge_ready_msg}[Phantom Command Lance] Charge full (3/3)! Hold Right Mouse + press E to unleash a 14-lance wedge volley!").ToString();
                            InformationManager.DisplayMessage(new InformationMessage(readyMsg, Color.FromUint(0xFF38BDF8)));
                        }
                    }
                    else if (affectorAgent.IsMainAgent)
                    {
                        TextObject progressMsg = new TextObject("{=ed_lance_charge_progress_msg}[Phantom Command Lance] Volley charge: {COUNT}/3");
                        progressMsg.SetTextVariable("COUNT", state.KillCount);
                        InformationManager.DisplayMessage(new InformationMessage(progressMsg.ToString(), Color.FromUint(0xFF7DD3FC)));
                    }
                }

                if (isLanceMeleeKill)
                {
                    state.SingleJavelinAmmo++;
                    if (affectorAgent.IsMainAgent)
                    {
                        TextObject ammoMsg = new TextObject("{=ed_lance_single_ammo_gain_msg}[Phantom Command Lance] +1 Javelin Ammo (Total: {AMMO}, hold Right Mouse + press C to fire)");
                        ammoMsg.SetTextVariable("AMMO", state.SingleJavelinAmmo);
                        InformationManager.DisplayMessage(new InformationMessage(ammoMsg.ToString(), Color.FromUint(0xFFFACC15)));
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

            bool isLanceMelee = !blow.WeaponRecord.IsMissile && IsWieldingPhantomLance(affectorAgent);
            bool isLanceMissile = blow.WeaponRecord.IsMissile &&
                (_volleyMissileIndices.Contains(collisionData.AffectorWeaponSlotOrMissileIndex) ||
                 (affectorAgent.IsMainAgent && attackerWeapon != null && attackerWeapon.WeaponClass == WeaponClass.Javelin));

            if (!isLanceMelee && !isLanceMissile)
            {
                return;
            }

            if (isLanceMelee)
            {
                _recentPhysicalHitMissionTime[affectedAgent.Index] = _missionElapsed;
            }

            if (!affectedAgent.IsActive() || affectedAgent.Health <= 0f || !affectedAgent.IsEnemyOf(affectorAgent))
            {
                return;
            }

            if (isBlocked)
            {
                try
                {
                    if (collisionData.AttackBlockedWithShield)
                    {
                        ShatterDefenderShield(affectedAgent);
                    }

                    Vec3 pushDir = ComputeHorizontalPushDir(affectorAgent, affectedAgent);
                    int breakthroughDmg = Math.Max(75, (int)Math.Round(blow.BaseMagnitude * 0.9f));
                    EnqueuePendingBreakthrough(
                        affectedAgent,
                        affectorAgent,
                        blow.WeaponRecord,
                        collisionData.AffectorWeaponSlotOrMissileIndex,
                        pushDir,
                        breakthroughDmg,
                        isLanceMissile);
                }
                catch
                {
                    // Prevent managed hit-handler exceptions from crashing the battle.
                }
            }
        }

        private void TickAgentStates(float dt)
        {
            Agent main = Agent.Main;
            if (main != null && main.IsActive() && main.IsHuman)
            {
                LanceState mainState = GetOrCreateState(main.Index);
                bool wielding = IsWieldingPhantomLance(main);
                UpdateAgentLanceLifecycle(main, mainState, wielding, dt);
                UpdateMainAgentChargedAura(main, mainState.IsCharged && wielding, dt);

                if (dt > 0f && !Mission.Current.IsMissionEnding && wielding)
                {
                    IInputContext input = Mission.Current.InputManager;
                    if (input != null &&
                        mainState.IsCharged &&
                        input.IsKeyDown(InputKey.RightMouseButton) &&
                        input.IsKeyPressed(InputKey.E))
                    {
                        mainState.IsCharged = false;
                        mainState.KillCount = 0;
                        SchedulePhantomLanceVolley(main);
                    }
                    else if (input != null &&
                        mainState.SingleJavelinAmmo > 0 &&
                        input.IsKeyDown(InputKey.RightMouseButton) &&
                        input.IsKeyPressed(InputKey.C))
                    {
                        mainState.SingleJavelinAmmo--;
                        FireSinglePrecisionLance(main, mainState.SingleJavelinAmmo);
                    }
                }
            }
            else
            {
                CleanupChargedAura();
            }

            foreach (KeyValuePair<int, LanceState> kv in _statesByAgent)
            {
                if (main != null && kv.Key == main.Index)
                {
                    continue;
                }

                Agent agent = FindAgentByIndex(kv.Key);
                if (agent == null || !agent.IsActive() || !agent.IsHuman)
                {
                    kv.Value.WasCouched = false;
                    kv.Value.WasThrustReleasing = false;
                    kv.Value.CouchedHitAgentIds.Clear();
                    continue;
                }

                UpdateAgentLanceLifecycle(agent, kv.Value, IsWieldingPhantomLance(agent), dt);
            }
        }

        private void UpdateAgentLanceLifecycle(Agent agent, LanceState state, bool wielding, float dt)
        {
            if (state.QiThrustCooldown > 0f)
            {
                state.QiThrustCooldown = Math.Max(0f, state.QiThrustCooldown - dt);
            }

            if (!wielding)
            {
                if (state.WasCouched)
                {
                    state.CouchedHitAgentIds.Clear();
                }
                state.WasCouched = false;
                state.WasThrustReleasing = false;
                return;
            }

            bool isCouched = agent.IsDoingPassiveAttack;
            if (!isCouched && state.WasCouched)
            {
                state.CouchedHitAgentIds.Clear();
            }
            state.WasCouched = isCouched;

            bool isThrustReleasing = !isCouched &&
                (agent.GetCurrentActionStage(1) == Agent.ActionStage.AttackRelease ||
                 agent.GetCurrentActionType(1) == Agent.ActionCodeType.ReleaseMelee);

            if (isThrustReleasing && !state.WasThrustReleasing && state.QiThrustCooldown <= 0f)
            {
                state.QiThrustCooldown = QiThrustCooldownSeconds;
                TriggerExtendedQiThrust(agent);
            }

            state.WasThrustReleasing = isThrustReleasing;
        }

        private void TriggerExtendedQiThrust(Agent attacker)
        {
            if (Mission.Current == null || attacker == null || !attacker.IsActive() || attacker.Team == null)
            {
                return;
            }

            Vec3 dir = attacker.LookDirection;
            if (dir.LengthSquared < 0.0001f)
            {
                dir = Vec3.Forward;
            }
            dir.Normalize();

            Vec3 start = attacker.GetEyeGlobalPosition() + dir * 2.2f + new Vec3(0f, 0f, -0.25f);
            Vec3 mid = start + dir * (QiThrustExtensionLength * 0.5f);

            SpawnQiThrustVfx(start, dir);

            var nearby = new MBList<Agent>();
            Mission.Current.GetNearbyEnemyAgents(
                mid.AsVec2,
                QiThrustExtensionLength * 0.5f + QiThrustHitRadius + 1.0f,
                attacker.Team,
                nearby);

            if (nearby.Count == 0)
            {
                return;
            }

            MissionWeapon wielded = attacker.WieldedWeapon;
            ItemObject lanceItem = wielded.Item;
            WeaponComponentData weaponComp = wielded.CurrentUsageItem;
            EquipmentIndex primarySlot = attacker.GetPrimaryWieldedItemIndex();
            int slotIdx = (primarySlot >= EquipmentIndex.Weapon0 && primarySlot <= EquipmentIndex.Weapon3)
                ? (int)primarySlot
                : -1;

            float speed = attacker.HasMount && attacker.MountAgent != null
                ? attacker.MountAgent.Velocity.Length
                : attacker.Velocity.Length;
            int dmg = Math.Min(165, Math.Max(95, (int)Math.Round(95f + speed * 5.0f)));

            for (int i = 0; i < nearby.Count; i++)
            {
                Agent enemy = nearby[i];
                if (enemy == null || !enemy.IsActive() || !enemy.IsHuman || enemy.Health <= 0f)
                {
                    continue;
                }
                if (_recentPhysicalHitMissionTime.TryGetValue(enemy.Index, out float lastHitTime) &&
                    (_missionElapsed - lastHitTime) < 0.22f)
                {
                    continue;
                }

                Vec3 enemyPos = enemy.GetChestGlobalPosition();
                float proj = Vec3.DotProduct(enemyPos - start, dir);
                if (proj < -0.3f || proj > QiThrustExtensionLength)
                {
                    continue;
                }

                float clampedProj = Math.Max(0f, Math.Min(QiThrustExtensionLength, proj));
                Vec3 closest = start + dir * clampedProj;
                if ((enemyPos - closest).LengthSquared > QiThrustHitRadius * QiThrustHitRadius)
                {
                    continue;
                }

                ShatterDefenderShield(enemy);
                ApplyQiThrustPierceBlow(attacker, enemy, lanceItem, weaponComp, slotIdx, closest, dir, dmg);
            }
        }

        private void ApplyQiThrustPierceBlow(
            Agent attacker,
            Agent enemy,
            ItemObject lanceItem,
            WeaponComponentData weaponComp,
            int slotIdx,
            Vec3 hitPos,
            Vec3 dir,
            int damage)
        {
            if (enemy == null || !enemy.IsActive() || enemy.Health <= 0f)
            {
                return;
            }

            _isApplyingInternalBlow = true;
            try
            {
                BlowFlags flags = BlowFlags.CrushThrough | BlowFlags.KnockBack;
                if (enemy.HasMount)
                {
                    flags |= BlowFlags.CanDismount;
                }

                Blow qiBlow = new Blow(attacker.Index)
                {
                    DamageType = DamageTypes.Pierce,
                    BaseMagnitude = damage,
                    InflictedDamage = Math.Max(1, damage),
                    SelfInflictedDamage = 0,
                    DamagedPercentage = 1f,
                    AbsorbedByArmor = 0f,
                    GlobalPosition = hitPos,
                    Direction = dir,
                    SwingDirection = dir,
                    VictimBodyPart = BoneBodyPartType.Chest,
                    BoneIndex = 0,
                    StrikeType = StrikeType.Thrust,
                    AttackType = AgentAttackType.Standard,
                    BlowFlag = flags,
                    DefenderStunPeriod = 0.6f,
                    AttackerStunPeriod = 0f,
                    NoIgnore = true,
                    DamageCalculated = true
                };

                if (lanceItem != null && weaponComp != null && slotIdx >= 0)
                {
                    qiBlow.WeaponRecord.FillAsMeleeBlow(lanceItem, weaponComp, slotIdx, 0);
                }
                else
                {
                    qiBlow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
                    slotIdx = -1;
                }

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
                    _thrustTipHit: true,
                    _missileGoneUnderWater: false,
                    _missileGoneOutOfBorder: false,
                    collisionResult: CombatCollisionResult.StrikeAgent,
                    affectorWeaponSlotOrMissileIndex: slotIdx,
                    StrikeType: (int)StrikeType.Thrust,
                    DamageType: (int)DamageTypes.Pierce,
                    CollisionBoneIndex: 0,
                    VictimHitBodyPart: BoneBodyPartType.Chest,
                    AttackBoneIndex: -1,
                    AttackDirection: Agent.UsageDirection.AttackDown,
                    PhysicsMaterialIndex: -1,
                    CollisionHitResultFlags: CombatHitResultFlags.NormalHit,
                    AttackProgress: 0.7f,
                    CollisionDistanceOnWeapon: 0f,
                    AttackerStunPeriod: 0f,
                    DefenderStunPeriod: 0.6f,
                    MissileTotalDamage: 0f,
                    MissileInitialSpeed: 0f,
                    ChargeVelocity: 0f,
                    FallSpeed: 0f,
                    WeaponRotUp: Vec3.Up,
                    _weaponBlowDir: dir,
                    CollisionGlobalPosition: hitPos,
                    MissileVelocity: Vec3.Zero,
                    MissileStartingPosition: Vec3.Zero,
                    VictimAgentCurVelocity: enemy.Velocity,
                    GroundNormal: Vec3.Up);

                enemy.RegisterBlow(qiBlow, in col);
            }
            finally
            {
                _isApplyingInternalBlow = false;
            }
        }

        private void SchedulePhantomLanceVolley(Agent shooter)
        {
            if (shooter == null || Mission.Current == null)
            {
                return;
            }

            for (int i = 0; i < VolleyLanceCount; i++)
            {
                _pendingVolleyLances.Add(new PendingVolleyLance
                {
                    Shooter = shooter,
                    DelayRemaining = i * VolleyLanceStagger,
                    Index = i
                });
            }

            if (shooter.IsMainAgent)
            {
                var msg = new TextObject("{=ed_lance_volley_fired_msg}[Phantom Command Lance] Vertical Lance Barrage! 14 phantom lances launched along the aiming line!").ToString();
                InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFF38BDF8)));
            }
        }

        private void TickPendingVolleyLances(float dt)
        {
            for (int i = _pendingVolleyLances.Count - 1; i >= 0; i--)
            {
                PendingVolleyLance lance = _pendingVolleyLances[i];
                lance.DelayRemaining -= dt;
                if (lance.DelayRemaining > 0f)
                {
                    continue;
                }

                _pendingVolleyLances.RemoveAt(i);
                FireSingleVolleyLance(lance);
            }
        }

        private void FireSingleVolleyLance(PendingVolleyLance lance)
        {
            if (Mission.Current == null || lance.Shooter == null || !lance.Shooter.IsActive())
            {
                return;
            }

            ItemObject missileItem = MBObjectManager.Instance?.GetObject<ItemObject>(PhantomLanceMissileId);
            if (missileItem == null)
            {
                return;
            }

            Agent shooter = lance.Shooter;
            Vec3 forward = shooter.LookDirection;
            if (forward.LengthSquared < 0.0001f)
            {
                forward = Vec3.Forward;
            }
            forward.Normalize();

            Vec3 right = Vec3.CrossProduct(forward, Vec3.Up);
            if (right.LengthSquared < 0.0001f)
            {
                right = new Vec3(forward.y, -forward.x, 0f);
            }
            if (right.LengthSquared < 0.0001f)
            {
                right = Vec3.Side;
            }
            right.Normalize();

            Vec3 up = Vec3.CrossProduct(right, forward);
            if (up.LengthSquared < 0.0001f)
            {
                up = Vec3.Up;
            }
            up.Normalize();

            float t = VolleyLanceCount > 1 ? (float)lance.Index / (VolleyLanceCount - 1) : 0.5f;
            float pitchDeg = VolleyMinPitchDeg + (VolleyMaxPitchDeg - VolleyMinPitchDeg) * t;
            float pitchRad = pitchDeg * ((float)Math.PI / 180f);
            Vec3 dir = forward * (float)Math.Cos(pitchRad) + up * (float)Math.Sin(pitchRad);
            dir.Normalize();

            float verticalOffset = -0.025f + 0.45f * t;
            Vec3 spawnPos = shooter.GetEyeGlobalPosition() + forward * 1.15f + up * verticalOffset;

            Mat3 orientation = Mat3.CreateMat3WithForward(in dir);
            MissionWeapon missileWeapon = new MissionWeapon(missileItem, null, null, 1);

            Mission.Missile missile = Mission.Current.AddCustomMissile(
                shooter,
                missileWeapon,
                spawnPos,
                dir,
                orientation,
                VolleyMissileSpeed,
                VolleyMissileSpeed,
                true,
                null,
                -1);

            if (missile != null)
            {
                _volleyMissileIndices.Add(missile.Index);
            }

            SpawnVolleyLaunchVfx(spawnPos, playSound: lance.Index == 0);
        }

        private void FireSinglePrecisionLance(Agent shooter, int remainingAmmo)
        {
            if (Mission.Current == null || shooter == null || !shooter.IsActive())
            {
                return;
            }

            ItemObject missileItem = MBObjectManager.Instance?.GetObject<ItemObject>(PhantomLanceMissileId);
            if (missileItem == null)
            {
                return;
            }

            ComputeScreenCenterAim(shooter, VolleyMissileSpeed, out Vec3 spawnPos, out Vec3 fireDir);
            Mat3 orientation = Mat3.CreateMat3WithForward(in fireDir);
            MissionWeapon missileWeapon = new MissionWeapon(missileItem, null, null, 1);

            Mission.Missile missile = Mission.Current.AddCustomMissile(
                shooter,
                missileWeapon,
                spawnPos,
                fireDir,
                orientation,
                VolleyMissileSpeed,
                VolleyMissileSpeed,
                true,
                null,
                -1);

            if (missile != null)
            {
                _volleyMissileIndices.Add(missile.Index);
            }

            SpawnVolleyLaunchVfx(spawnPos, playSound: true);

            if (shooter.IsMainAgent)
            {
                TextObject msg = new TextObject("{=ed_lance_single_fired_msg}[Phantom Command Lance] Fired 1 phantom javelin! (Remaining ammo: {AMMO})");
                msg.SetTextVariable("AMMO", remainingAmmo);
                InformationManager.DisplayMessage(new InformationMessage(msg.ToString(), Color.FromUint(0xFF38BDF8)));
            }
        }

        private static void ComputeScreenCenterAim(Agent shooter, float missileSpeed, out Vec3 spawnPos, out Vec3 fireDir)
        {
            Vec3 eyePos = shooter.GetEyeGlobalPosition();
            Vec3 fallbackDir = shooter.LookDirection;
            if (fallbackDir.LengthSquared < 0.0001f)
            {
                fallbackDir = Vec3.Forward;
            }
            fallbackDir.Normalize();

            spawnPos = eyePos + fallbackDir * 1.15f;
            fireDir = fallbackDir;

            if (!shooter.IsMainAgent ||
                Mission.Current == null ||
                !(ScreenManager.TopScreen is MissionScreen missionScreen) ||
                missionScreen.CombatCamera == null)
            {
                return;
            }

            Camera cam = missionScreen.CombatCamera;
            Vec3 camPos = cam.Position;
            Vec3 camDir = cam.Direction;
            if (camDir.LengthSquared < 0.0001f)
            {
                return;
            }
            camDir.Normalize();

            float eyeProj = Vec3.DotProduct(eyePos - camPos, camDir);
            float rayStartOffset = Math.Max(0.5f, eyeProj + 0.5f);
            Vec3 rayStart = camPos + camDir * rayStartOffset;
            Vec3 rayEnd = camPos + camDir * 300f;

            Agent hitAgent = Mission.Current.RayCastForClosestAgent(
                rayStart,
                rayEnd,
                shooter.Index,
                0.12f,
                out float rawAgentDist);

            if (hitAgent != null && hitAgent == shooter.MountAgent && rawAgentDist > 0f)
            {
                float advance = rawAgentDist + 0.8f;
                Vec3 retryStart = rayStart + camDir * advance;
                if (Vec3.DotProduct(rayEnd - retryStart, camDir) > 1f)
                {
                    hitAgent = Mission.Current.RayCastForClosestAgent(
                        retryStart,
                        rayEnd,
                        shooter.Index,
                        0.12f,
                        out float retryDist);
                    if (hitAgent == shooter.MountAgent || retryDist <= 0f)
                    {
                        hitAgent = null;
                        rawAgentDist = 0f;
                    }
                    else if (hitAgent != null)
                    {
                        rawAgentDist = advance + retryDist;
                    }
                }
                else
                {
                    hitAgent = null;
                    rawAgentDist = 0f;
                }
            }

            bool validAgentHit = hitAgent != null && hitAgent != shooter.MountAgent && rawAgentDist > 0f;
            float agentDist = validAgentHit ? rawAgentDist : float.MaxValue;

            float terrainDist = float.MaxValue;
            if (Mission.Current.Scene != null &&
                Mission.Current.Scene.RayCastForClosestEntityOrTerrain(
                    rayStart,
                    rayEnd,
                    out float rawTerrainDist,
                    0.01f,
                    BodyFlags.CommonCollisionExcludeFlagsForMissile) &&
                rawTerrainDist > 0f)
            {
                terrainDist = rawTerrainDist;
            }

            bool hasHit = false;
            Vec3 targetPoint;
            if (validAgentHit && agentDist <= terrainDist)
            {
                targetPoint = rayStart + camDir * agentDist;
                hasHit = true;
            }
            else if (terrainDist < float.MaxValue)
            {
                targetPoint = rayStart + camDir * terrainDist;
                hasHit = true;
            }
            else
            {
                targetPoint = camPos + camDir * 200f;
            }

            Vec3 candidateSpawn = eyePos + camDir * 1.15f;
            if (Vec3.DotProduct(targetPoint - candidateSpawn, camDir) < 0.8f)
            {
                candidateSpawn = eyePos + camDir * 0.4f;
            }

            Vec3 toTarget = targetPoint - candidateSpawn;
            if (Vec3.DotProduct(toTarget, camDir) > 0.25f && toTarget.LengthSquared > 0.01f)
            {
                if (hasHit && toTarget.Length <= 150f && missileSpeed > 1f)
                {
                    float flightTime = toTarget.Length / missileSpeed;
                    targetPoint.z += 0.5f * 9.81f * flightTime * flightTime;
                    toTarget = targetPoint - candidateSpawn;
                }

                if (toTarget.LengthSquared > 0.0001f)
                {
                    toTarget.Normalize();
                    spawnPos = candidateSpawn;
                    fireDir = toTarget;
                    return;
                }
            }

            spawnPos = candidateSpawn;
            fireDir = camDir;
        }

        private void EnqueuePendingBreakthrough(
            Agent victim,
            Agent attacker,
            BlowWeaponRecord weaponRecord,
            int weaponSlot,
            Vec3 pushDir,
            int damage,
            bool isMissile)
        {
            for (int i = 0; i < _pendingBreakthroughs.Count; i++)
            {
                PendingBreakthroughBlow existing = _pendingBreakthroughs[i];
                if (existing.Victim != null && existing.Victim.Index == victim.Index)
                {
                    existing.Attacker = attacker;
                    existing.WeaponRecord = weaponRecord;
                    existing.WeaponSlot = weaponSlot;
                    existing.PushDir = pushDir;
                    existing.TicksRemaining = 1;
                    if (damage > existing.Damage)
                    {
                        existing.Damage = damage;
                    }
                    return;
                }
            }

            _pendingBreakthroughs.Add(new PendingBreakthroughBlow
            {
                Victim = victim,
                Attacker = attacker,
                WeaponRecord = weaponRecord,
                WeaponSlot = weaponSlot,
                PushDir = pushDir,
                Damage = damage,
                IsMissile = isMissile,
                TicksRemaining = 1
            });
        }

        private void TickPendingBreakthroughs()
        {
            for (int i = _pendingBreakthroughs.Count - 1; i >= 0; i--)
            {
                PendingBreakthroughBlow pending = _pendingBreakthroughs[i];
                pending.TicksRemaining--;
                if (pending.TicksRemaining > 0)
                {
                    continue;
                }

                _pendingBreakthroughs.RemoveAt(i);
                ApplyBreakthroughBlow(pending);
            }
        }

        private void ApplyBreakthroughBlow(PendingBreakthroughBlow pending)
        {
            Agent victim = pending.Victim;
            if (victim == null || !victim.IsActive() || victim.Health <= 0f)
            {
                return;
            }

            int attackerIndex = pending.Attacker != null ? pending.Attacker.Index : -1;
            Vec3 hitPos = victim.Position + new Vec3(0f, 0f, 1.1f);
            int inflictedDamage = Math.Max(1, pending.Damage);

            _isApplyingInternalBlow = true;
            try
            {
                BlowFlags flags = BlowFlags.CrushThrough | BlowFlags.KnockBack;
                if (victim.HasMount)
                {
                    flags |= BlowFlags.CanDismount;
                }

                Blow breakBlow = new Blow(attackerIndex)
                {
                    WeaponRecord = pending.WeaponRecord,
                    DamageType = DamageTypes.Pierce,
                    BaseMagnitude = Math.Max(80f, inflictedDamage),
                    InflictedDamage = inflictedDamage,
                    SelfInflictedDamage = 0,
                    DamagedPercentage = 1f,
                    AbsorbedByArmor = 0f,
                    GlobalPosition = hitPos,
                    Direction = pending.PushDir,
                    SwingDirection = pending.PushDir,
                    VictimBodyPart = BoneBodyPartType.Chest,
                    BoneIndex = 0,
                    StrikeType = StrikeType.Thrust,
                    AttackType = AgentAttackType.Standard,
                    BlowFlag = flags,
                    DefenderStunPeriod = 0.6f,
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
                    _isMissile: pending.IsMissile,
                    _isMissileBlockedWithWeapon: false,
                    _missileHasPhysics: pending.IsMissile,
                    _entityExists: false,
                    _thrustTipHit: true,
                    _missileGoneUnderWater: false,
                    _missileGoneOutOfBorder: false,
                    collisionResult: CombatCollisionResult.StrikeAgent,
                    affectorWeaponSlotOrMissileIndex: pending.WeaponSlot,
                    StrikeType: (int)StrikeType.Thrust,
                    DamageType: (int)DamageTypes.Pierce,
                    CollisionBoneIndex: 0,
                    VictimHitBodyPart: BoneBodyPartType.Chest,
                    AttackBoneIndex: -1,
                    AttackDirection: Agent.UsageDirection.AttackDown,
                    PhysicsMaterialIndex: -1,
                    CollisionHitResultFlags: CombatHitResultFlags.NormalHit,
                    AttackProgress: 0.7f,
                    CollisionDistanceOnWeapon: 0f,
                    AttackerStunPeriod: 0f,
                    DefenderStunPeriod: 0.6f,
                    MissileTotalDamage: 0f,
                    MissileInitialSpeed: 0f,
                    ChargeVelocity: 0f,
                    FallSpeed: 0f,
                    WeaponRotUp: Vec3.Up,
                    _weaponBlowDir: pending.PushDir,
                    CollisionGlobalPosition: hitPos,
                    MissileVelocity: Vec3.Zero,
                    MissileStartingPosition: Vec3.Zero,
                    VictimAgentCurVelocity: victim.Velocity,
                    GroundNormal: Vec3.Up);

                victim.RegisterBlow(breakBlow, in col);
            }
            finally
            {
                _isApplyingInternalBlow = false;
            }
        }

        private void SpawnQiThrustVfx(Vec3 start, Vec3 dir)
        {
            Scene scene = Mission.Current?.Scene;
            if (scene == null)
            {
                return;
            }

            for (int step = 0; step < 4; step++)
            {
                float dist = (step + 1) * (QiThrustExtensionLength * 0.25f);
                MatrixFrame frame = MatrixFrame.Identity;
                frame.origin = start + dir * dist;
                try
                {
                    Mission.Current.AddParticleSystemBurstByName("prt_torch_fire_sparks", frame, true);
                }
                catch
                {
                    // Ignore missing particle preset.
                }
            }

            SpawnTransientPointLight(scene, start + dir * 2.5f, 4.5f, 180f, new Vec3(0.45f, 0.85f, 1.0f));
        }

        private void SpawnVolleyLaunchVfx(Vec3 spawnPos, bool playSound)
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

                SpawnTransientPointLight(scene, spawnPos, 6.0f, 260f, new Vec3(0.40f, 0.84f, 1.0f));
            }

            if (playSound)
            {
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
        }

        private void SpawnTransientPointLight(Scene scene, Vec3 pos, float radius, float intensity, Vec3 color)
        {
            if (scene == null || CountActiveLights() >= MaxConcurrentLights)
            {
                return;
            }

            try
            {
                GameEntity lightEntity = GameEntity.CreateEmpty(scene, true, false, false);
                if (lightEntity != null && lightEntity.Pointer != UIntPtr.Zero)
                {
                    MatrixFrame frame = MatrixFrame.Identity;
                    frame.origin = pos;
                    lightEntity.SetFrame(ref frame, true);

                    Light flash = Light.CreatePointLight(radius);
                    if (flash != null && flash.Pointer != UIntPtr.Zero)
                    {
                        flash.LightColor = color;
                        flash.Intensity = intensity;
                        flash.ShadowEnabled = false;
                        lightEntity.AddLight(flash);
                    }

                    _activeVfx.Add(new ActiveVfx
                    {
                        Entity = lightEntity,
                        Light = flash,
                        BaseIntensity = intensity,
                        RemainingTime = VfxLifetimeSeconds
                    });
                }
            }
            catch
            {
                // Ignore transient light errors.
            }
        }

        private int CountActiveLights()
        {
            int count = 0;
            for (int i = 0; i < _activeVfx.Count; i++)
            {
                if (_activeVfx[i].Light != null)
                {
                    count++;
                }
            }
            return count;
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
                        _chargedAuraLight = Light.CreatePointLight(3.5f);
                        if (_chargedAuraLight != null && _chargedAuraLight.Pointer != UIntPtr.Zero)
                        {
                            _chargedAuraLight.LightColor = new Vec3(0.45f, 0.86f, 1.0f);
                            _chargedAuraLight.Intensity = 55f;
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
                    _chargedAuraLight.Intensity = 50f + 22f * (float)Math.Sin(_auraPulseTime);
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

        private static void HealMountOnKill(Agent rider)
        {
            if (rider == null || !rider.HasMount)
            {
                return;
            }

            Agent mount = rider.MountAgent;
            if (mount == null || !mount.IsActive() || mount.Health <= 0f)
            {
                return;
            }

            float heal = Math.Max(30f, mount.HealthLimit * 0.20f);
            float before = mount.Health;
            float after = Math.Min(mount.HealthLimit, before + heal);
            float actualHealed = after - before;

            if (actualHealed > 0.01f)
            {
                mount.Health = after;
                if (rider.IsMainAgent)
                {
                    TextObject msg = new TextObject("{=ed_lance_mount_heal_msg}[Phantom Command Lance] Mount healed +{HEAL} (HP {HP}/{MAX_HP})");
                    msg.SetTextVariable("HEAL", (int)Math.Round(actualHealed));
                    msg.SetTextVariable("HP", (int)Math.Round(mount.Health));
                    msg.SetTextVariable("MAX_HP", (int)Math.Round(mount.HealthLimit));
                    InformationManager.DisplayMessage(new InformationMessage(msg.ToString(), Color.FromUint(0xFF22D3EE)));
                }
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

        private static Vec3 ComputeHorizontalPushDir(Agent attacker, Agent victim)
        {
            Vec3 pushDir = victim.Position - attacker.Position;
            pushDir.z = 0f;
            if (pushDir.LengthSquared < 0.0001f)
            {
                pushDir = attacker.LookDirection;
                pushDir.z = 0f;
            }
            if (pushDir.LengthSquared < 0.0001f)
            {
                pushDir = Vec3.Forward;
            }
            pushDir.Normalize();
            return pushDir;
        }

        private LanceState GetOrCreateState(int agentIndex)
        {
            if (!_statesByAgent.TryGetValue(agentIndex, out LanceState state))
            {
                state = new LanceState();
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

        private static bool IsPhantomLanceBlow(KillingBlow blow)
        {
            ItemObject item = ItemObject.GetItemFromWeaponKind(blow.WeaponItemKind);
            return item != null && item.StringId == PhantomLanceId;
        }

        private static bool IsPhantomLanceMissileBlow(KillingBlow blow)
        {
            ItemObject item = ItemObject.GetItemFromWeaponKind(blow.WeaponItemKind);
            return item != null && item.StringId == PhantomLanceMissileId;
        }

        public static bool IsWieldingPhantomLance(Agent agent)
        {
            if (agent == null || !agent.IsHuman || !agent.IsActive())
            {
                return false;
            }
            MissionWeapon wielded = agent.WieldedWeapon;
            return !wielded.IsEmpty && wielded.Item?.StringId == PhantomLanceId;
        }
    }
}
