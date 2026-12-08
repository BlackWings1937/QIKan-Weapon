# 05 · 骑枪冲刺（Couched Lance）、惊马免疫与长杆气劲（`v1.5.7`）

本笔记总结自对 `TaleWorlds.MountAndBlade.dll`、`SandBox.dll` 及 `Native\ModuleData` XML 的反编译与实测结论，对应 [PhantomLanceMissionBehavior.cs](../src/PhantomLanceMissionBehavior.cs) 与 [BloodthirstyAxeDamageModel.cs](../src/BloodthirstyAxeDamageModel.cs) 的实现。

---

## 1. 骑枪冲刺姿态（Couched Lance）连穿不中断机制

### 1.1 核心判断与枚举值
* **角色是否处于骑枪冲刺状态**：`agent.IsDoingPassiveAttack`（`bool`）。
* **`MeleeCollisionReaction` 枚举**（`TaleWorlds.MountAndBlade.MeleeCollisionReaction`）：
  * `SlicedThrough = 0`（穿透继续保持姿态）
  * `ContinueChecking = 1`
  * `Stuck = 2`
  * `Bounced = 3`（弹开并退出骑枪冲刺）
  * `Staggered = 4`
  * `Invalid = -1`

### 1.2 为什么原版冲刺戳中 1 人（或被格挡）就结束姿态？
1. 在 `SandboxAgentApplyDamageModel.DecidePassiveAttackCollisionReaction(Agent attacker, Agent defender, bool isFatalHit)` 中，默认初始值为 `MeleeCollisionReaction.Bounced (3)`，只有致死击杀才按概率（基础 `5%` + 长杆专精 *串刺* `Polearm.Skewer`）返回 `SlicedThrough (0)`。
2. 在 `MissionCombatMechanicsHelper.DecideWeaponCollisionReaction` 中：
   * 若 `AttackBlockedWithShield` 或 `CollidedWithShieldOnBack` 为 `true` 且当前 `colReaction == SlicedThrough (0)`，引擎会将其强制改回 `Bounced (3)`。
   * 只有重写的 `AgentApplyDamageModel.DecideWeaponCollisionReaction` 在调用 `base` 之后把 `colReaction` 重新设为 `MeleeCollisionReaction.SlicedThrough`，才能连被格挡/举盾目标一并保持冲刺姿态穿过。
3. 同时建议重写 `CalculateRemainingMomentum` 在 `attacker.IsDoingPassiveAttack` 时返回 `Math.Max(originalMomentum, 1f)`，保证后续穿刺不会因动量归零提前停止。

### 1.3 “刺中 5 个目标保持姿态，第 6 个结束”防重入设计
* `DecideWeaponCollisionReaction` 内部会调用 `DecidePassiveAttackCollisionReaction`，因此同一目标在同一次冲刺碰撞中可能触发两次判定。
* 解决方法：在 `MissionLogic` 中为每位持枪者维护 `HashSet<int> CouchedHitAgentIds`：
  * 每次判定调用 `RegisterCouchedHitAndShouldMaintainStance(attacker, defender)` 时用 `HashSet.Add(defender.Index)` 去重。
  * 只要去重计数 `<= 5`，返回 `SlicedThrough`；超过 `5` 返回 `Bounced`。
  * 在 `OnMissionTick` 中监听 `!agent.IsDoingPassiveAttack && state.WasCouched`，一旦退出冲刺姿态立即清空 `CouchedHitAgentIds`。

---

## 2. 坐骑免疫惊马（Mount Rear Immunity）

在 `SandboxAgentApplyDamageModel` 中重写：
```csharp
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
```
返回 `false` 后，即使长矛架矛戳中坐骑（`BlowFlags.MakesRear = 512` 不会被附加），坐骑也不会触发惊马硬直停下。

---

## 3. 普通刺击“释放瞬间”检测（用于延长枪芒 / 气劲）

实测 `TaleWorlds.MountAndBlade.Agent` 上可用的攻击阶段与动作枚举：
* `agent.GetCurrentActionStage(1)` 返回 `Agent.ActionStage`：
  * `AttackReady = 0`、`AttackQuickReady = 1`、`AttackRelease = 2`、`None = -1`
* `agent.GetCurrentActionType(1)` 返回 `Agent.ActionCodeType`：
  * `ReadyMelee`、`ReleaseMelee`、`PassiveUsage`（平端冲刺）等

检测普通刺击释放上升沿（排除平端冲刺）：
```csharp
bool isThrustReleasing = !agent.IsDoingPassiveAttack &&
    (agent.GetCurrentActionStage(1) == Agent.ActionStage.AttackRelease ||
     agent.GetCurrentActionType(1) == Agent.ActionCodeType.ReleaseMelee);
```
配合 `0.25s` 冷却与 `_recentPhysicalHitMissionTime`（`0.22s` 窗口避免对物理已经刺中的同一目标重复打气劲伤害），即可沿 `agent.LookDirection` 前方拉出 `5m` 直线气劲判定。

---

## 4. `TwoHandedPolearm_Couchable` XML 配件陷阱

在 `Modules\Native\ModuleData\weapon_descriptions.xml` 中，并非所有长杆手柄都支持平端冲刺（`TwoHandedPolearm_Couchable`）：
* **可用作冲刺骑枪的长杆手柄**：`spear_handle_13`、`spear_handle_17`、`spear_handle_19`（Tier 5 硬化梣木杆）、`spear_handle_20`、`spear_handle_23` 等。
* **不可冲刺的常见长杆手柄**：**`spear_handle_24`（桃花心木长枪杆）不在 `TwoHandedPolearm_Couchable` 的 `<AvailablePieces>` 中**！若用 `spear_handle_24` 配 `CraftedItem`，进游戏后无法按 `X` 平端骑枪冲刺。
* **可用旗帜/枪头/配重示例**：`spear_blade_5`（Tier 5 骑士骑枪头）、`spear_banner_17`（红马尾穗）、`spear_pommel_12`（Tier 5 尖刺圆配重）均已核实存在于 `TwoHandedPolearm_Couchable`。
