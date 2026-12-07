using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ObjectSystem;

namespace EasternAutocracy
{
    public class BloodthirstyAxeMissionBehavior : MissionLogic
    {
        public const string BloodthirstyAxeId = "ed_bloodthirsty_greataxe";
        public const string BloodthirstyThrowingAxeId = "ed_bloodthirsty_throwing_axe";

        private const string ShotgunEjectSoundEventName = "ed/axe/shotgun_eject";
        private const string ShotgunFireSoundEventName = "ed/axe/shotgun_fire";
        private const string ShotgunEjectWavFileName = "ed_shotgun_eject.wav";
        private const string ShotgunFireWavFileName = "ed_shotgun_fire.wav";

        private const uint SndAsync = 0x0001;
        private const uint SndNoDefault = 0x0002;
        private const uint SndFilename = 0x00020000;

        [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool PlaySoundW(string pszSound, IntPtr hmod, uint fdwSound);

        private static string _moduleSoundsDir;
        private static bool _moduleSoundsDirResolved;

        private int _killChargeCount;
        private bool _chargePendingConfirm;
        private bool _volleyReady;
        private bool _wasDefending;
        private bool _wasBashing;
        private float _volleyCooldown;
        private bool _isApplyingBreakThrough;
        private int _ejectSoundId = int.MinValue;
        private int _fireSoundId = int.MinValue;

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);

            if (_volleyCooldown > 0f)
            {
                _volleyCooldown -= dt;
            }

            Agent main = Agent.Main;
            if (main == null || !main.IsActive() || !main.IsHuman || !IsWieldingBloodthirstyAxe(main))
            {
                _wasDefending = false;
                _wasBashing = false;
                return;
            }

            bool isDefending = IsDefending(main);
            bool isBashing = IsWeaponBashing(main);

            if (isBashing && !_wasBashing && _volleyReady && _volleyCooldown <= 0f)
            {
                _volleyReady = false;
                _volleyCooldown = 0.25f;
                LaunchThrowingAxeVolley(main);
            }
            else if (isDefending && !_wasDefending && _chargePendingConfirm)
            {
                _chargePendingConfirm = false;
                _volleyReady = true;
                PlayShotgunSound(
                    ShotgunEjectSoundEventName,
                    ref _ejectSoundId,
                    ShotgunEjectWavFileName,
                    main.Position);
                var readyMsg = new TextObject("{=ed_axe_charge_ready_msg}[Bloodthirsty Greataxe] Charge complete & racked! Weapon bash (E while blocking) to unleash 10 throwing axes!").ToString();
                InformationManager.DisplayMessage(new InformationMessage(readyMsg, Color.FromUint(0xFFF59E0B)));
            }

            _wasDefending = isDefending;
            _wasBashing = isBashing;
        }

        private static bool IsWeaponBashing(Agent agent)
        {
            return agent.GetCurrentActionType(0) == Agent.ActionCodeType.WeaponBash ||
                   agent.GetCurrentActionType(1) == Agent.ActionCodeType.WeaponBash;
        }

        private static bool IsDefending(Agent agent)
        {
            Agent.ActionCodeType upperAction = agent.GetCurrentActionType(1);
            bool inDefendAction = upperAction >= Agent.ActionCodeType.DefendAllBegin &&
                                  upperAction <= Agent.ActionCodeType.DefendAllEnd;
            bool holdingDefendInput = (agent.MovementFlags & Agent.MovementControlFlag.DefendMask) != 0;
            return inDefendAction || holdingDefendInput;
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

            if (blow.IsMissile && IsBloodthirstyThrowingAxeBlow(blow))
            {
                if (affectorAgent.IsMainAgent)
                {
                    AddVolleyCharge();
                }
                return;
            }

            if (!blow.IsMissile &&
                affectorAgent.IsActive() &&
                affectorAgent.Health > 0f &&
                IsWieldingBloodthirstyAxe(affectorAgent))
            {
                HealAgentOnKill(affectorAgent);

                if (affectorAgent.IsMainAgent)
                {
                    AddVolleyCharge();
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

            if (_isApplyingBreakThrough || isSiegeEngineHit || !isBlocked)
            {
                return;
            }
            if (affectedAgent == null || affectorAgent == null || !affectedAgent.IsHuman || !affectorAgent.IsHuman || !affectedAgent.IsActive())
            {
                return;
            }

            if (blow.WeaponRecord.IsMissile &&
                affectorAgent.IsMainAgent &&
                attackerWeapon != null &&
                attackerWeapon.WeaponClass == WeaponClass.ThrowingAxe &&
                collisionData.AttackBlockedWithShield)
            {
                ShatterDefenderShield(affectedAgent, affectorAgent);
                int missilePierceDmg = Math.Max(75, (int)Math.Round(blow.BaseMagnitude));
                ApplyBlockBreakBlow(affectedAgent, affectorAgent, in blow, in collisionData, missilePierceDmg, showMsg: false, isMissile: true);
                return;
            }

            if (!IsWieldingBloodthirstyAxe(affectorAgent))
            {
                return;
            }

            if (collisionData.AttackBlockedWithShield)
            {
                ShatterDefenderShield(affectedAgent, affectorAgent);
                int shieldCrushDmg = Math.Max(55, (int)Math.Round(blow.BaseMagnitude * 0.70f));
                ApplyBlockBreakBlow(affectedAgent, affectorAgent, in blow, in collisionData, shieldCrushDmg, showMsg: false, isMissile: false);
                return;
            }

            int parryBreakDmg = Math.Max(65, (int)Math.Round(blow.BaseMagnitude * 0.85f));
            ApplyBlockBreakBlow(affectedAgent, affectorAgent, in blow, in collisionData, parryBreakDmg, showMsg: true, isMissile: false);
        }

        private static void HealAgentOnKill(Agent agent)
        {
            float heal = Math.Max(25f, agent.HealthLimit * 0.20f);
            float before = agent.Health;
            float after = Math.Min(agent.HealthLimit, before + heal);
            float actualHealed = after - before;

            if (actualHealed > 0.01f)
            {
                agent.Health = after;
            }

            if (agent.IsMainAgent)
            {
                TextObject msg = new TextObject("{=ed_axe_heal_msg}[Bloodthirsty Greataxe] Life steal +{HEAL} (HP {HP}/{MAX_HP})");
                msg.SetTextVariable("HEAL", (int)Math.Round(actualHealed > 0.01f ? actualHealed : heal));
                msg.SetTextVariable("HP", (int)Math.Round(agent.Health));
                msg.SetTextVariable("MAX_HP", (int)Math.Round(agent.HealthLimit));
                InformationManager.DisplayMessage(new InformationMessage(msg.ToString(), Color.FromUint(0xFFEF4444)));
            }
        }

        private void AddVolleyCharge()
        {
            if (_volleyReady || _chargePendingConfirm)
            {
                return;
            }

            _killChargeCount++;
            if (_killChargeCount >= 3)
            {
                _killChargeCount = 0;
                _chargePendingConfirm = true;
                var pendingMsg = new TextObject("{=ed_axe_charge_pending_msg}[Bloodthirsty Greataxe] Kills full (3/3)! Press Block to rack & complete charge!").ToString();
                InformationManager.DisplayMessage(new InformationMessage(pendingMsg, Color.FromUint(0xFFFBBF24)));
            }
            else
            {
                TextObject progressMsg = new TextObject("{=ed_axe_charge_progress_msg}[Bloodthirsty Greataxe] Throwing axe charge: {COUNT}/3");
                progressMsg.SetTextVariable("COUNT", _killChargeCount);
                InformationManager.DisplayMessage(new InformationMessage(progressMsg.ToString(), Color.FromUint(0xFFFBBF24)));
            }
        }

        private void LaunchThrowingAxeVolley(Agent shooter)
        {
            if (Mission.Current == null)
            {
                return;
            }

            ItemObject axeItem = MBObjectManager.Instance?.GetObject<ItemObject>(BloodthirstyThrowingAxeId);
            if (axeItem == null)
            {
                return;
            }

            Vec3 baseDir = shooter.LookDirection;
            baseDir.z += 0.03f;
            baseDir.Normalize();

            Vec3 origin = shooter.GetEyeGlobalPosition() + baseDir * 0.95f + new Vec3(0f, 0f, -0.15f);
            const int axeCount = 10;
            const float minAngleDeg = -16f;
            const float maxAngleDeg = 16f;

            for (int i = 0; i < axeCount; i++)
            {
                float angleDeg = minAngleDeg + (maxAngleDeg - minAngleDeg) * i / (axeCount - 1);
                float rad = angleDeg * ((float)Math.PI / 180f);
                float cos = (float)Math.Cos(rad);
                float sin = (float)Math.Sin(rad);

                Vec3 dir = new Vec3(
                    baseDir.x * cos - baseDir.y * sin,
                    baseDir.x * sin + baseDir.y * cos,
                    baseDir.z);
                dir.Normalize();

                Mat3 orientation = Mat3.CreateMat3WithForward(in dir);
                Vec3 spawnPos = origin + dir * 0.25f;
                MissionWeapon missileWeapon = new MissionWeapon(axeItem, null, null, 1);

                Mission.Current.AddCustomMissile(
                    shooter,
                    missileWeapon,
                    spawnPos,
                    dir,
                    orientation,
                    34f,
                    34f,
                    true,
                    null,
                    -1);
            }

            PlayShotgunSound(
                ShotgunFireSoundEventName,
                ref _fireSoundId,
                ShotgunFireWavFileName,
                origin);

            var firedMsg = new TextObject("{=ed_axe_volley_fired_msg}[Bloodthirsty Greataxe] Bloodlust unleashed! 10 throwing axes fired!").ToString();
            InformationManager.DisplayMessage(new InformationMessage(firedMsg, Color.FromUint(0xFFDC2626)));
        }

        private static void PlayShotgunSound(
            string eventName,
            ref int cachedEventId,
            string fallbackWavFileName,
            Vec3 worldPos)
        {
            try
            {
                if (cachedEventId == int.MinValue)
                {
                    cachedEventId = SoundEvent.GetEventIdFromString(eventName);
                }

                if (cachedEventId >= 0)
                {
                    if (SoundEvent.PlaySound2D(cachedEventId))
                    {
                        return;
                    }

                    Mission.Current?.MakeSound(cachedEventId, worldPos, false, true, -1, -1);
                    return;
                }

                string soundsDir = ResolveModuleSoundsDir();
                if (!string.IsNullOrEmpty(soundsDir))
                {
                    string wavPath = System.IO.Path.Combine(soundsDir, fallbackWavFileName);
                    if (File.Exists(wavPath))
                    {
                        PlaySoundW(wavPath, IntPtr.Zero, SndFilename | SndAsync | SndNoDefault);
                    }
                }
            }
            catch
            {
                // Ignore audio playback errors so combat behavior is never interrupted.
            }
        }

        private static string ResolveModuleSoundsDir()
        {
            if (_moduleSoundsDirResolved)
            {
                return _moduleSoundsDir;
            }

            _moduleSoundsDirResolved = true;
            try
            {
                string dllPath = Assembly.GetExecutingAssembly().Location;
                string dllDir = string.IsNullOrEmpty(dllPath) ? null : System.IO.Path.GetDirectoryName(dllPath);
                if (!string.IsNullOrEmpty(dllDir))
                {
                    _moduleSoundsDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(dllDir, "..", "..", "ModuleSounds"));
                }
            }
            catch
            {
                _moduleSoundsDir = null;
            }

            return _moduleSoundsDir;
        }

        private static void ShatterDefenderShield(Agent affectedAgent, Agent affectorAgent)
        {
            EquipmentIndex offhandSlot = affectedAgent.GetOffhandWieldedItemIndex();
            if (offhandSlot == EquipmentIndex.None)
            {
                return;
            }

            MissionWeapon shield = affectedAgent.Equipment[offhandSlot];
            if (!shield.IsEmpty && shield.CurrentUsageItem != null && shield.CurrentUsageItem.IsShield && shield.HitPoints > 0)
            {
                affectedAgent.ChangeWeaponHitPoints(offhandSlot, 0);

                if (affectorAgent.IsMainAgent)
                {
                    var msg = new TextObject("{=ed_axe_break_shield_msg}[Bloodthirsty Greataxe] Shield shattered!").ToString();
                    InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFFF59E0B)));
                }
            }
        }

        private void ApplyBlockBreakBlow(
            Agent affectedAgent,
            Agent affectorAgent,
            in Blow sourceBlow,
            in AttackCollisionData sourceCollision,
            int damage,
            bool showMsg,
            bool isMissile)
        {
            if (affectedAgent.Health <= 0f || !affectedAgent.IsActive())
            {
                return;
            }

            _isApplyingBreakThrough = true;
            try
            {
                Blow breakBlow = new Blow(affectorAgent.Index)
                {
                    WeaponRecord = sourceBlow.WeaponRecord,
                    DamageType = DamageTypes.Cut,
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
                    BlowFlag = BlowFlags.CrushThrough | BlowFlags.KnockBack,
                    DefenderStunPeriod = 0.6f,
                    AttackerStunPeriod = 0f,
                    NoIgnore = true,
                    DamageCalculated = true
                };

                AttackCollisionData strikeCollision = AttackCollisionData.GetAttackCollisionDataForDebugPurpose(
                    _attackBlockedWithShield: false,
                    _correctSideShieldBlock: false,
                    _isAlternativeAttack: false,
                    _isColliderAgent: true,
                    _collidedWithShieldOnBack: false,
                    _isMissile: isMissile,
                    _isMissileBlockedWithWeapon: false,
                    _missileHasPhysics: isMissile,
                    _entityExists: false,
                    _thrustTipHit: false,
                    _missileGoneUnderWater: false,
                    _missileGoneOutOfBorder: false,
                    collisionResult: CombatCollisionResult.StrikeAgent,
                    affectorWeaponSlotOrMissileIndex: sourceCollision.AffectorWeaponSlotOrMissileIndex,
                    StrikeType: (int)sourceBlow.StrikeType,
                    DamageType: (int)DamageTypes.Cut,
                    CollisionBoneIndex: sourceBlow.BoneIndex,
                    VictimHitBodyPart: sourceBlow.VictimBodyPart,
                    AttackBoneIndex: -1,
                    AttackDirection: affectorAgent.AttackDirection,
                    PhysicsMaterialIndex: -1,
                    CollisionHitResultFlags: CombatHitResultFlags.NormalHit,
                    AttackProgress: 0.5f,
                    CollisionDistanceOnWeapon: sourceCollision.CollisionDistanceOnWeapon,
                    AttackerStunPeriod: 0f,
                    DefenderStunPeriod: 0.6f,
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

                affectedAgent.RegisterBlow(breakBlow, in strikeCollision);

                if (showMsg && affectorAgent.IsMainAgent)
                {
                    TextObject msg = new TextObject("{=ed_axe_crush_block_msg}[Bloodthirsty Greataxe] Absolute break! Guard crushed ({DMG} dmg)!");
                    msg.SetTextVariable("DMG", damage);
                    InformationManager.DisplayMessage(new InformationMessage(msg.ToString(), Color.FromUint(0xFFF59E0B)));
                }
            }
            finally
            {
                _isApplyingBreakThrough = false;
            }
        }

        private static bool IsBloodthirstyThrowingAxeBlow(KillingBlow blow)
        {
            ItemObject item = ItemObject.GetItemFromWeaponKind(blow.WeaponItemKind);
            return item != null && item.StringId == BloodthirstyThrowingAxeId;
        }

        private static bool IsWieldingBloodthirstyAxe(Agent agent)
        {
            if (agent == null || !agent.IsHuman || !agent.IsActive())
            {
                return false;
            }
            MissionWeapon wielded = agent.WieldedWeapon;
            return !wielded.IsEmpty && wielded.Item?.StringId == BloodthirstyAxeId;
        }
    }
}
