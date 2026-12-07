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
    public class ThunderJavelinMissionBehavior : MissionLogic
    {
        public const string ThunderJavelinId = "ed_thunder_javelin";

        private const int RequiredKillsForCharge = 1;
        private const int LightningStrikeCount = 5;
        private const float LightningRadius = 12f;
        private const float LightningStaggerInterval = 0.12f;
        private const float VfxLifetimeSeconds = 0.48f;
        private const float StormHoldAfterLastStrikeSeconds = 0.60f;
        private const float PrimaryLightningLightRadius = 16f;
        private const float PrimaryLightningLightIntensity = 1500f;
        private const float SecondaryLightningLightRadius = 10f;
        private const float SecondaryLightningLightIntensity = 900f;

        // ed_lightning_bolt_01 had visibility/rendering issues in game; use verified ed_lightning_bolt_02
        // (add more verified bolt asset names here to alternate automatically).
        private static readonly string[] BoltAssetNames =
        {
            "ed_lightning_bolt_01",
            "ed_lightning_bolt_02",
            "ed_lightning_bolt_03",
        };

        private const string ImpactRingAssetName = "ed_lightning_impact_ring";

        private sealed class TrackedMissile
        {
            public Agent Shooter;
            public Team Team;
            public ItemObject JavelinItem;
            public EquipmentIndex WeaponSlot;
            public Vec3 LastPosition;
        }

        private sealed class PendingStrike
        {
            public float DelayRemaining;
            public Agent Shooter;
            public Team Team;
            public ItemObject JavelinItem;
            public EquipmentIndex WeaponSlot;
            public Agent Target;
            public Vec3 ImpactCenter;
            public Vec3 FallbackPosition;
            public int StrikeOrder;
        }

        private sealed class ActiveVfx
        {
            public GameEntity Entity;
            public Light Light;
            public float BaseIntensity;
            public float RemainingTime;
        }

        private readonly Dictionary<int, int> _killChargeByAgent = new Dictionary<int, int>();
        private readonly HashSet<int> _chargedAgents = new HashSet<int>();
        private readonly Dictionary<int, TrackedMissile> _trackedMissiles = new Dictionary<int, TrackedMissile>();
        private readonly List<PendingStrike> _pendingStrikes = new List<PendingStrike>();
        private readonly List<ActiveVfx> _activeVfx = new List<ActiveVfx>();
        private readonly ThunderStormSkyController _stormSky = new ThunderStormSkyController();
        private readonly Random _rng = new Random();

        private bool _isApplyingLightning;

        public override void OnAgentRemoved(
            Agent affectedAgent,
            Agent affectorAgent,
            AgentState agentState,
            KillingBlow blow)
        {
            base.OnAgentRemoved(affectedAgent, affectorAgent, agentState, blow);

            if (_isApplyingLightning || affectedAgent == null || affectorAgent == null)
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

            if (!blow.IsMissile &&
                affectorAgent.IsActive() &&
                affectorAgent.Health > 0f &&
                IsWieldingThunderJavelin(affectorAgent))
            {
                AddChargeForAgent(affectorAgent);
            }
        }

        public override void OnAgentShootMissile(
            Agent shooterAgent,
            EquipmentIndex weaponIndex,
            Vec3 position,
            Vec3 velocity,
            Mat3 orientation,
            bool hasRigidBody,
            int forcedMissileIndex)
        {
            base.OnAgentShootMissile(
                shooterAgent,
                weaponIndex,
                position,
                velocity,
                orientation,
                hasRigidBody,
                forcedMissileIndex);

            if (shooterAgent == null || weaponIndex == EquipmentIndex.None || Mission.Current == null)
            {
                return;
            }

            MissionWeapon slotWeapon = shooterAgent.Equipment[weaponIndex];
            if (slotWeapon.IsEmpty || slotWeapon.Item?.StringId != ThunderJavelinId)
            {
                return;
            }

            // Keep the god-tier javelin stocked so the wielder never runs out mid-battle.
            if (slotWeapon.Amount <= 1)
            {
                shooterAgent.SetWeaponAmountInSlot(weaponIndex, 5, false);
            }

            if (!_chargedAgents.Remove(shooterAgent.Index))
            {
                return;
            }

            int missileIdx = ResolveLaunchedMissileIndex(shooterAgent, forcedMissileIndex);
            if (missileIdx < 0)
            {
                return;
            }

            _trackedMissiles[missileIdx] = new TrackedMissile
            {
                Shooter = shooterAgent,
                Team = shooterAgent.Team,
                JavelinItem = slotWeapon.Item,
                WeaponSlot = weaponIndex,
                LastPosition = position
            };

            if (shooterAgent.IsMainAgent)
            {
                _stormSky.BeginPreStrikeDarkening(Mission.Current?.Scene);
                var msg = new TextObject("{=ed_javelin_thrown_msg}[Thunder God Javelin] Charged javelin thrown! Lightning descends!").ToString();
                InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFF38BDF8)));
            }
        }

        public override void OnMissileHit(
            Agent attacker,
            Agent victim,
            bool isCanceled,
            AttackCollisionData collisionData)
        {
            base.OnMissileHit(attacker, victim, isCanceled, collisionData);

            int missileIdx = collisionData.AffectorWeaponSlotOrMissileIndex;
            if (_trackedMissiles.TryGetValue(missileIdx, out TrackedMissile tracked))
            {
                _trackedMissiles.Remove(missileIdx);
                Vec3 impactPos = collisionData.CollisionGlobalPosition;
                if (impactPos.LengthSquared < 0.001f)
                {
                    impactPos = tracked.LastPosition;
                }
                ScheduleLightningStorm(tracked, impactPos);
            }
        }

        public override void OnMissileRemoved(int missileIndex)
        {
            base.OnMissileRemoved(missileIndex);

            if (_trackedMissiles.TryGetValue(missileIndex, out TrackedMissile tracked))
            {
                _trackedMissiles.Remove(missileIndex);
                ScheduleLightningStorm(tracked, tracked.LastPosition);
            }
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);

            if (Mission.Current == null)
            {
                return;
            }

            if (_trackedMissiles.Count > 0)
            {
                var missiles = Mission.Current.MissilesList;
                if (missiles != null)
                {
                    for (int i = 0; i < missiles.Count; i++)
                    {
                        Mission.Missile m = missiles[i];
                        if (_trackedMissiles.TryGetValue(m.Index, out TrackedMissile tracked))
                        {
                            tracked.LastPosition = m.GetPosition();
                        }
                    }
                }
            }

            for (int i = _pendingStrikes.Count - 1; i >= 0; i--)
            {
                PendingStrike strike = _pendingStrikes[i];
                strike.DelayRemaining -= dt;
                if (strike.DelayRemaining <= 0f)
                {
                    _pendingStrikes.RemoveAt(i);
                    ExecuteSingleStrike(strike);
                }
            }

            for (int i = _activeVfx.Count - 1; i >= 0; i--)
            {
                ActiveVfx vfx = _activeVfx[i];
                vfx.RemainingTime -= dt;
                if (vfx.RemainingTime <= 0f)
                {
                    RemoveVfxEntity(vfx.Entity);
                    _activeVfx.RemoveAt(i);
                }
                else if (vfx.Light != null)
                {
                    float t = Math.Max(0f, vfx.RemainingTime / VfxLifetimeSeconds);
                    vfx.Light.Intensity = vfx.BaseIntensity * (t * t);
                }
            }

            _stormSky.Tick(Mission.Current?.Scene, dt);
        }

        protected override void OnEndMission()
        {
            _stormSky.ForceRestore(Mission.Current?.Scene);
            CleanupAllVfx();
            _pendingStrikes.Clear();
            _trackedMissiles.Clear();
            _killChargeByAgent.Clear();
            _chargedAgents.Clear();
            base.OnEndMission();
        }

        private void AddChargeForAgent(Agent agent)
        {
            int idx = agent.Index;
            if (_chargedAgents.Contains(idx))
            {
                return;
            }

            _killChargeByAgent.TryGetValue(idx, out int count);
            count++;

            if (count >= RequiredKillsForCharge)
            {
                _killChargeByAgent[idx] = 0;
                _chargedAgents.Add(idx);

                if (agent.IsMainAgent)
                {
                    var readyMsg = new TextObject("{=ed_javelin_charge_ready_msg}[Thunder God Javelin] Charge ready (1/1)! Next throw calls 5 lightning strikes!").ToString();
                    InformationManager.DisplayMessage(new InformationMessage(readyMsg, Color.FromUint(0xFF38BDF8)));
                }
            }
            else
            {
                _killChargeByAgent[idx] = count;

                if (agent.IsMainAgent)
                {
                    TextObject progressMsg = new TextObject("{=ed_javelin_charge_progress_msg}[Thunder God Javelin] Lightning charge: {COUNT}/1");
                    progressMsg.SetTextVariable("COUNT", count);
                    InformationManager.DisplayMessage(new InformationMessage(progressMsg.ToString(), Color.FromUint(0xFF7DD3FC)));
                }
            }
        }

        private int ResolveLaunchedMissileIndex(Agent shooterAgent, int forcedMissileIndex)
        {
            if (forcedMissileIndex >= 0)
            {
                return forcedMissileIndex;
            }

            var missiles = Mission.Current?.MissilesList;
            if (missiles == null)
            {
                return -1;
            }

            int bestIndex = -1;
            for (int i = missiles.Count - 1; i >= 0; i--)
            {
                Mission.Missile m = missiles[i];
                if (m.ShooterAgent == shooterAgent &&
                    !m.Weapon.IsEmpty &&
                    m.Weapon.Item?.StringId == ThunderJavelinId &&
                    !_trackedMissiles.ContainsKey(m.Index))
                {
                    bestIndex = m.Index;
                    break;
                }
            }

            return bestIndex;
        }

        private void ScheduleLightningStorm(TrackedMissile tracked, Vec3 impactPos)
        {
            try
            {
                if (Mission.Current == null)
                {
                    return;
                }

                List<Agent> enemies = FindSortedNearbyEnemies(impactPos, LightningRadius, tracked.Team);
                int uniqueTargets = Math.Min(LightningStrikeCount, enemies.Count);

                for (int i = 0; i < LightningStrikeCount; i++)
                {
                    Agent target = enemies.Count > 0 ? enemies[i % enemies.Count] : null;
                    float angle = (float)(i * (2.0 * Math.PI / LightningStrikeCount) + _rng.NextDouble() * 0.45);
                    float dist = 2.0f + (float)_rng.NextDouble() * 4.5f;
                    Vec3 fallbackPos = target != null
                        ? target.Position
                        : impactPos + new Vec3((float)Math.Cos(angle) * dist, (float)Math.Sin(angle) * dist, 0f);

                    _pendingStrikes.Add(new PendingStrike
                    {
                        DelayRemaining = i * LightningStaggerInterval,
                        Shooter = tracked.Shooter,
                        Team = tracked.Team,
                        JavelinItem = tracked.JavelinItem,
                        WeaponSlot = tracked.WeaponSlot,
                        Target = target,
                        ImpactCenter = impactPos,
                        FallbackPosition = fallbackPos,
                        StrikeOrder = i
                    });
                }

                if (tracked.Shooter != null && tracked.Shooter.IsMainAgent)
                {
                    float stormHoldSeconds = Math.Max(0f, (LightningStrikeCount - 1) * LightningStaggerInterval) + StormHoldAfterLastStrikeSeconds;
                    _stormSky.ExtendStormHold(Mission.Current?.Scene, stormHoldSeconds);

                    TextObject stormMsg = new TextObject("{=ed_javelin_storm_msg}[Thunder God Javelin] Fivefold thunderbolt! 5 lightning strikes unleashed ({HITS} enemies hit)!");
                    stormMsg.SetTextVariable("HITS", uniqueTargets);
                    InformationManager.DisplayMessage(new InformationMessage(stormMsg.ToString(), Color.FromUint(0xFF38BDF8)));
                }
            }
            catch (Exception ex)
            {
                InformationManager.DisplayMessage(
                    new InformationMessage($"[ThunderJavelin] Schedule error: {ex.Message}", Colors.Red));
            }
        }

        private static List<Agent> FindSortedNearbyEnemies(Vec3 center, float radius, Team shooterTeam)
        {
            var result = new List<Agent>();
            if (Mission.Current == null || shooterTeam == null)
            {
                return result;
            }

            var nearby = new MBList<Agent>();
            Mission.Current.GetNearbyEnemyAgents(center.AsVec2, radius, shooterTeam, nearby);

            for (int i = 0; i < nearby.Count; i++)
            {
                Agent a = nearby[i];
                if (a != null && a.IsActive() && a.IsHuman && a.Health > 0f)
                {
                    result.Add(a);
                }
            }

            result.Sort((a, b) =>
                a.Position.DistanceSquared(center).CompareTo(b.Position.DistanceSquared(center)));

            return result;
        }

        private void ExecuteSingleStrike(PendingStrike strike)
        {
            try
            {
                if (Mission.Current == null)
                {
                    return;
                }

                Agent target = strike.Target;
                if (target != null && (!target.IsActive() || target.Health <= 0f))
                {
                    List<Agent> replacements = FindSortedNearbyEnemies(strike.ImpactCenter, LightningRadius, strike.Team);
                    target = replacements.Count > 0 ? replacements[0] : null;
                }

                Vec3 strikePos = target != null ? target.Position : strike.FallbackPosition;
                float groundZ = strikePos.z;
                if (Mission.Current.Scene != null)
                {
                    try
                    {
                        float sampledZ = Mission.Current.Scene.GetGroundHeightAtPosition(
                            strikePos + new Vec3(0f, 0f, 1.5f),
                            BodyFlags.CommonCollisionExcludeFlags);
                        if (!float.IsNaN(sampledZ) && Math.Abs(sampledZ - strikePos.z) < 6f)
                        {
                            groundZ = sampledZ;
                        }
                    }
                    catch
                    {
                        // Fallback to impact Z if scene ground query fails.
                    }
                }

                Vec3 groundPos = new Vec3(strikePos.x, strikePos.y, groundZ);
                if (strike.Shooter != null && strike.Shooter.IsMainAgent)
                {
                    _stormSky.TriggerStrikeFlash();
                }
                SpawnLightningVfxAndAudio(groundPos, strike.StrikeOrder);

                if (target != null && target.IsActive() && target.Health > 0f && strike.Shooter != null)
                {
                    ApplyLightningDamage(target, strike.Shooter, strike.JavelinItem, strike.WeaponSlot);
                }
            }
            catch (Exception ex)
            {
                InformationManager.DisplayMessage(
                    new InformationMessage($"[ThunderJavelin] Strike error: {ex.Message}", Colors.Red));
            }
        }

        private void SpawnLightningVfxAndAudio(Vec3 groundPos, int strikeOrder)
        {
            Scene scene = Mission.Current?.Scene;
            if (scene != null)
            {
                float yaw = (float)(_rng.NextDouble() * Math.PI * 2.0);
                Mat3 rot = Mat3.Identity;
                rot.RotateAboutUp(yaw);
                MatrixFrame groundFrame = new MatrixFrame(rot, groundPos);

                // Optional custom Modding Kit meshes (auto-active once TPAC is imported; safely ignored before import).
                string boltAsset = BoltAssetNames[strikeOrder % BoltAssetNames.Length];
                TrySpawnCustomMeshEntity(scene, boltAsset, groundFrame);
                if (strikeOrder == 0)
                {
                    TrySpawnCustomMeshEntity(scene, ImpactRingAssetName, groundFrame);
                }

                // Dynamic electric cyan flash light (always active even before Modding Kit import).
                try
                {
                    GameEntity lightEntity = GameEntity.CreateEmpty(scene, true, false, false);
                    if (lightEntity != null)
                    {
                        MatrixFrame lightFrame = new MatrixFrame(Mat3.Identity, groundPos + new Vec3(0f, 0f, 2.5f));
                        lightEntity.SetFrame(ref lightFrame, true);

                        float lightRadius = strikeOrder == 0 ? PrimaryLightningLightRadius : SecondaryLightningLightRadius;
                        float lightIntensity = strikeOrder == 0 ? PrimaryLightningLightIntensity : SecondaryLightningLightIntensity;

                        Light flash = Light.CreatePointLight(lightRadius);
                        if (flash != null)
                        {
                            flash.LightColor = new Vec3(0.32f, 0.78f, 1.0f);
                            flash.Intensity = lightIntensity;
                            flash.ShadowEnabled = false;
                            lightEntity.AddLight(flash);
                        }

                        _activeVfx.Add(new ActiveVfx
                        {
                            Entity = lightEntity,
                            Light = flash,
                            BaseIntensity = lightIntensity,
                            RemainingTime = VfxLifetimeSeconds
                        });
                    }
                }
                catch
                {
                    // Ignore transient engine light errors.
                }

                // Native particle bursts for instant spark + shockwave dust feedback.
                try
                {
                    Mission.Current.AddParticleSystemBurstByName("prt_torch_fire_sparks", groundFrame, true);
                    Mission.Current.AddParticleSystemBurstByName("prt_hit_dust", groundFrame, true);
                }
                catch
                {
                    // Ignore if a particle preset is unavailable in a custom scene.
                }
            }

            try
            {
                Mission.Current.MakeSound(
                    CombatSoundContainer.SoundCodeMissionCombatBoulderHigh,
                    groundPos + new Vec3(0f, 0f, 1.0f),
                    false,
                    true,
                    -1,
                    -1);
            }
            catch
            {
                // Ignore sound errors on headless/muted runs.
            }
        }

        private void TrySpawnCustomMeshEntity(Scene scene, string assetName, MatrixFrame frame)
        {
            try
            {
                GameEntity entity = GameEntity.Instantiate(scene, assetName, frame, false);
                if (entity == null)
                {
                    MetaMesh meta = MetaMesh.GetCopy(assetName, false, true);
                    if (meta != null)
                    {
                        entity = GameEntity.CreateEmpty(scene, true, false, false);
                        if (entity != null)
                        {
                            entity.SetFrame(ref frame, true);
                            entity.AddMultiMesh(meta, true);
                        }
                    }
                }

                if (entity != null)
                {
                    _activeVfx.Add(new ActiveVfx
                    {
                        Entity = entity,
                        Light = null,
                        BaseIntensity = 0f,
                        RemainingTime = VfxLifetimeSeconds
                    });
                }
            }
            catch
            {
                // Custom TPAC assets may not be imported yet; fall back cleanly.
            }
        }

        private void ApplyLightningDamage(Agent target, Agent shooter, ItemObject javelinItem, EquipmentIndex weaponSlot)
        {
            int damage = _rng.Next(140, 186);
            Vec3 hitPos = target.Position + new Vec3(0f, 0f, 1.2f);
            Vec3 downDir = new Vec3(0f, 0f, -1f);

            _isApplyingLightning = true;
            try
            {
                Blow lightningBlow = new Blow(shooter.Index)
                {
                    DamageType = DamageTypes.Pierce,
                    BaseMagnitude = damage,
                    InflictedDamage = damage,
                    SelfInflictedDamage = 0,
                    DamagedPercentage = 1f,
                    AbsorbedByArmor = 0f,
                    GlobalPosition = hitPos,
                    Direction = downDir,
                    SwingDirection = downDir,
                    VictimBodyPart = BoneBodyPartType.Chest,
                    BoneIndex = 0,
                    StrikeType = StrikeType.Thrust,
                    AttackType = AgentAttackType.Standard,
                    BlowFlag = BlowFlags.CrushThrough | BlowFlags.KnockBack,
                    DefenderStunPeriod = 0.8f,
                    AttackerStunPeriod = 0f,
                    NoIgnore = true,
                    DamageCalculated = true
                };

                WeaponComponentData meleeWeapon = (javelinItem?.Weapons != null && javelinItem.Weapons.Count > 1)
                    ? javelinItem.Weapons[1]
                    : javelinItem?.PrimaryWeapon;

                int slotIdx = (weaponSlot >= EquipmentIndex.Weapon0 && weaponSlot <= EquipmentIndex.Weapon3)
                    ? (int)weaponSlot
                    : -1;

                if (javelinItem != null && meleeWeapon != null && slotIdx >= 0)
                {
                    lightningBlow.WeaponRecord.FillAsMeleeBlow(javelinItem, meleeWeapon, slotIdx, 0);
                }
                else
                {
                    lightningBlow.WeaponRecord.FillAsMeleeBlow(null, null, -1, -1);
                    slotIdx = -1;
                }

                AttackCollisionData collision = AttackCollisionData.GetAttackCollisionDataForDebugPurpose(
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
                    affectorWeaponSlotOrMissileIndex: slotIdx,
                    StrikeType: (int)StrikeType.Thrust,
                    DamageType: (int)DamageTypes.Pierce,
                    CollisionBoneIndex: 0,
                    VictimHitBodyPart: BoneBodyPartType.Chest,
                    AttackBoneIndex: -1,
                    AttackDirection: Agent.UsageDirection.AttackDown,
                    PhysicsMaterialIndex: -1,
                    CollisionHitResultFlags: CombatHitResultFlags.NormalHit,
                    AttackProgress: 1f,
                    CollisionDistanceOnWeapon: 0f,
                    AttackerStunPeriod: 0f,
                    DefenderStunPeriod: 0.8f,
                    MissileTotalDamage: 0f,
                    MissileInitialSpeed: 0f,
                    ChargeVelocity: 0f,
                    FallSpeed: 0f,
                    WeaponRotUp: Vec3.Up,
                    _weaponBlowDir: downDir,
                    CollisionGlobalPosition: hitPos,
                    MissileVelocity: Vec3.Zero,
                    MissileStartingPosition: Vec3.Zero,
                    VictimAgentCurVelocity: target.Velocity,
                    GroundNormal: Vec3.Up);

                target.RegisterBlow(lightningBlow, in collision);
            }
            finally
            {
                _isApplyingLightning = false;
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
                entity.Remove(0);
            }
            catch
            {
                // Ignore if already removed by mission teardown.
            }
        }

        private static bool IsWieldingThunderJavelin(Agent agent)
        {
            if (agent == null)
            {
                return false;
            }
            MissionWeapon wielded = agent.WieldedWeapon;
            return !wielded.IsEmpty && wielded.Item?.StringId == ThunderJavelinId;
        }
    }
}
