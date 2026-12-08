using System;
using SandBox.GameComponents;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace EasternAutocracy
{
    public class BloodthirstyAxeDamageModel : SandboxAgentApplyDamageModel
    {
        public override bool IsDamageIgnored(in AttackInformation attackInformation, in AttackCollisionData collisionData)
        {
            if (collisionData.IsMissile &&
                !attackInformation.AttackerWeapon.IsEmpty &&
                attackInformation.AttackerWeapon.Item?.StringId == EarthshakerHammerMissionBehavior.FirePotItemId)
            {
                EarthshakerHammerMissionBehavior hammerBehavior = Mission.Current?.GetMissionBehavior<EarthshakerHammerMissionBehavior>();
                if (hammerBehavior != null && hammerBehavior.IsSummonedFirePot(collisionData.AffectorWeaponSlotOrMissileIndex))
                {
                    if (attackInformation.IsFriendlyFire ||
                        attackInformation.IsVictimAgentSameWithAttackerAgent ||
                        attackInformation.IsVictimRiderAgentSameAsAttackerAgent)
                    {
                        return true;
                    }

                    Agent attacker = attackInformation.AttackerAgent;
                    Agent victim = attackInformation.VictimAgent;
                    if (attacker != null && victim != null && !victim.IsEnemyOf(attacker))
                    {
                        return true;
                    }
                }
            }

            return base.IsDamageIgnored(in attackInformation, in collisionData);
        }

        public override bool DecideCrushedThrough(
            Agent attackerAgent,
            Agent defenderAgent,
            float totalAttackEnergy,
            Agent.UsageDirection attackDirection,
            StrikeType strikeType,
            WeaponComponentData defendItem,
            bool isPassiveUsageHit)
        {
            if (!isPassiveUsageHit &&
                (IsWieldingBloodthirstyAxe(attackerAgent) ||
                 IsWieldingEarthshakerHammer(attackerAgent) ||
                 IsWieldingPhantomLance(attackerAgent)))
            {
                return true;
            }

            return base.DecideCrushedThrough(
                attackerAgent,
                defenderAgent,
                totalAttackEnergy,
                attackDirection,
                strikeType,
                defendItem,
                isPassiveUsageHit);
        }

        public override float CalculateShieldDamage(in AttackInformation attackInformation, float baseDamage)
        {
            if (!attackInformation.AttackerWeapon.IsEmpty)
            {
                string weaponId = attackInformation.AttackerWeapon.Item?.StringId;
                if (weaponId == BloodthirstyAxeMissionBehavior.BloodthirstyAxeId ||
                    weaponId == BloodthirstyAxeMissionBehavior.BloodthirstyThrowingAxeId ||
                    weaponId == EarthshakerHammerMissionBehavior.EarthshakerHammerId ||
                    weaponId == PhantomLanceMissionBehavior.PhantomLanceId ||
                    weaponId == PhantomLanceMissionBehavior.PhantomLanceMissileId)
                {
                    return baseDamage * 100f;
                }
            }

            return base.CalculateShieldDamage(in attackInformation, baseDamage);
        }

        public override bool CanWeaponKnockDown(
            Agent attackerAgent,
            Agent victimAgent,
            WeaponComponentData attackerWeapon,
            in Blow blow,
            in AttackCollisionData collisionData)
        {
            if (!collisionData.IsMissile &&
                attackerWeapon != null &&
                IsWieldingEarthshakerHammer(attackerAgent, attackerWeapon))
            {
                return true;
            }

            return base.CanWeaponKnockDown(attackerAgent, victimAgent, attackerWeapon, in blow, in collisionData);
        }

        public override float GetKnockDownPenetration(
            Agent attackerAgent,
            WeaponComponentData attackerWeapon,
            in Blow blow,
            in AttackCollisionData collisionData)
        {
            if (!collisionData.IsMissile &&
                attackerWeapon != null &&
                IsWieldingEarthshakerHammer(attackerAgent, attackerWeapon))
            {
                return 10f;
            }

            return base.GetKnockDownPenetration(attackerAgent, attackerWeapon, in blow, in collisionData);
        }

        public override bool DecideAgentKnockedDownByBlow(
            Agent attackerAgent,
            Agent victimAgent,
            in AttackCollisionData collisionData,
            WeaponComponentData attackerWeapon,
            in Blow blow)
        {
            if (!collisionData.IsMissile &&
                attackerWeapon != null &&
                IsWieldingEarthshakerHammer(attackerAgent, attackerWeapon) &&
                victimAgent != null &&
                victimAgent.IsHuman &&
                !victimAgent.HasMount)
            {
                return true;
            }

            return base.DecideAgentKnockedDownByBlow(attackerAgent, victimAgent, in collisionData, attackerWeapon, in blow);
        }

        public override bool CanWeaponDismount(
            Agent attackerAgent,
            WeaponComponentData attackerWeapon,
            in Blow blow,
            in AttackCollisionData collisionData)
        {
            if (!collisionData.IsMissile &&
                attackerWeapon != null &&
                (IsWieldingEarthshakerHammer(attackerAgent, attackerWeapon) ||
                 IsWieldingPhantomLance(attackerAgent, attackerWeapon)))
            {
                return true;
            }

            return base.CanWeaponDismount(attackerAgent, attackerWeapon, in blow, in collisionData);
        }

        public override bool DecideAgentDismountedByBlow(
            Agent attackerAgent,
            Agent victimAgent,
            in AttackCollisionData collisionData,
            WeaponComponentData attackerWeapon,
            in Blow blow)
        {
            if (!collisionData.IsMissile &&
                attackerWeapon != null &&
                (IsWieldingEarthshakerHammer(attackerAgent, attackerWeapon) ||
                 IsWieldingPhantomLance(attackerAgent, attackerWeapon)) &&
                victimAgent != null &&
                victimAgent.IsHuman &&
                victimAgent.HasMount)
            {
                return true;
            }

            return base.DecideAgentDismountedByBlow(attackerAgent, victimAgent, in collisionData, attackerWeapon, in blow);
        }

        public override bool DecideMountRearedByBlow(
            Agent attackerAgent,
            Agent victimAgent,
            in AttackCollisionData collisionData,
            WeaponComponentData attackerWeapon,
            in Blow blow)
        {
            if (victimAgent != null &&
                victimAgent.IsMount &&
                victimAgent.RiderAgent != null &&
                IsWieldingPhantomLance(victimAgent.RiderAgent))
            {
                return false;
            }

            return base.DecideMountRearedByBlow(attackerAgent, victimAgent, in collisionData, attackerWeapon, in blow);
        }

        public override MeleeCollisionReaction DecidePassiveAttackCollisionReaction(
            Agent attacker,
            Agent defender,
            bool isFatalHit)
        {
            if (attacker != null &&
                attacker.IsDoingPassiveAttack &&
                IsWieldingPhantomLance(attacker))
            {
                PhantomLanceMissionBehavior lanceBehavior = Mission.Current?.GetMissionBehavior<PhantomLanceMissionBehavior>();
                if (defender != null &&
                    lanceBehavior != null &&
                    lanceBehavior.RegisterCouchedHitAndShouldMaintainStance(attacker, defender))
                {
                    return MeleeCollisionReaction.SlicedThrough;
                }

                return MeleeCollisionReaction.Bounced;
            }

            return base.DecidePassiveAttackCollisionReaction(attacker, defender, isFatalHit);
        }

        public override void DecideWeaponCollisionReaction(
            in Blow registeredBlow,
            in AttackCollisionData collisionData,
            Agent attacker,
            Agent defender,
            in MissionWeapon attackerWeapon,
            bool isFatalHit,
            bool isShruggedOff,
            float momentumRemaining,
            out MeleeCollisionReaction colReaction)
        {
            base.DecideWeaponCollisionReaction(
                in registeredBlow,
                in collisionData,
                attacker,
                defender,
                in attackerWeapon,
                isFatalHit,
                isShruggedOff,
                momentumRemaining,
                out colReaction);

            if (attacker != null &&
                attacker.IsDoingPassiveAttack &&
                !collisionData.IsMissile &&
                IsWieldingPhantomLance(attacker) &&
                defender != null)
            {
                PhantomLanceMissionBehavior lanceBehavior = Mission.Current?.GetMissionBehavior<PhantomLanceMissionBehavior>();
                if (lanceBehavior != null &&
                    lanceBehavior.RegisterCouchedHitAndShouldMaintainStance(attacker, defender))
                {
                    colReaction = MeleeCollisionReaction.SlicedThrough;
                }
            }
        }

        public override float CalculateRemainingMomentum(
            float originalMomentum,
            in Blow b,
            in AttackCollisionData collisionData,
            Agent attacker,
            Agent victim,
            in MissionWeapon attackerWeapon,
            bool isCrushThrough)
        {
            if (attacker != null &&
                attacker.IsDoingPassiveAttack &&
                IsWieldingPhantomLance(attacker))
            {
                return Math.Max(originalMomentum, 1f);
            }

            return base.CalculateRemainingMomentum(
                originalMomentum,
                in b,
                in collisionData,
                attacker,
                victim,
                in attackerWeapon,
                isCrushThrough);
        }

        public override bool ShouldMissilePassThroughAfterShieldBreak(
            Agent attackerAgent,
            WeaponComponentData attackerWeapon)
        {
            if (attackerAgent != null &&
                attackerAgent.IsMainAgent &&
                attackerWeapon != null &&
                (attackerWeapon.WeaponClass == WeaponClass.ThrowingAxe ||
                 attackerWeapon.WeaponClass == WeaponClass.Javelin))
            {
                return true;
            }

            return base.ShouldMissilePassThroughAfterShieldBreak(attackerAgent, attackerWeapon);
        }

        public override float ApplyGeneralDamageModifiers(
            in AttackInformation attackInformation,
            in AttackCollisionData collisionData,
            float baseDamage)
        {
            float damage = base.ApplyGeneralDamageModifiers(in attackInformation, in collisionData, baseDamage);

            if (!collisionData.IsMissile &&
                !collisionData.AttackBlockedWithShield &&
                damage > 0f &&
                !attackInformation.AttackerWeapon.IsEmpty &&
                attackInformation.AttackerWeapon.Item?.StringId == ThunderJavelinMissionBehavior.ThunderJavelinId)
            {
                return Math.Max(damage * 1.45f, 115f);
            }

            return damage;
        }

        private static bool IsWieldingBloodthirstyAxe(Agent agent)
        {
            if (agent == null || !agent.IsHuman || !agent.IsActive())
            {
                return false;
            }

            MissionWeapon wielded = agent.WieldedWeapon;
            return !wielded.IsEmpty && wielded.Item?.StringId == BloodthirstyAxeMissionBehavior.BloodthirstyAxeId;
        }

        private static bool IsWieldingEarthshakerHammer(Agent agent, WeaponComponentData attackerWeapon = null)
        {
            if (agent == null || !agent.IsHuman || !agent.IsActive())
            {
                return false;
            }

            MissionWeapon wielded = agent.WieldedWeapon;
            if (!wielded.IsEmpty && wielded.Item?.StringId == EarthshakerHammerMissionBehavior.EarthshakerHammerId)
            {
                return true;
            }

            return attackerWeapon != null &&
                   attackerWeapon.WeaponClass == WeaponClass.TwoHandedMace &&
                   !wielded.IsEmpty &&
                   wielded.Item?.StringId == EarthshakerHammerMissionBehavior.EarthshakerHammerId;
        }

        private static bool IsWieldingPhantomLance(Agent agent, WeaponComponentData attackerWeapon = null)
        {
            if (agent == null || !agent.IsHuman || !agent.IsActive())
            {
                return false;
            }

            MissionWeapon wielded = agent.WieldedWeapon;
            if (!wielded.IsEmpty && wielded.Item?.StringId == PhantomLanceMissionBehavior.PhantomLanceId)
            {
                return true;
            }

            return attackerWeapon != null &&
                   attackerWeapon.WeaponClass == WeaponClass.TwoHandedPolearm &&
                   !wielded.IsEmpty &&
                   wielded.Item?.StringId == PhantomLanceMissionBehavior.PhantomLanceId;
        }
    }
}
