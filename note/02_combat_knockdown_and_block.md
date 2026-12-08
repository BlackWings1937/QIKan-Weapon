# 02 · 近战碰撞、格挡、击倒与落马底层机制（`v1.5.7`）

本笔记总结自对 `TaleWorlds.MountAndBlade.dll` 与 `SandBox.dll` 的 IL 反汇编结果，完整还原了骑砍2的击倒判定链路与“无视举盾/格挡强制击倒”的实现原理。

---

## 1. 核心枚举与数据结构（已核实数值）

### 1.1 `BlowFlags`（`TaleWorlds.MountAndBlade.BlowFlags`）
* `None = 0`
* `KnockBack = 16`
* `KnockDown = 32`
* `NoSound = 64`
* `CrushThrough = 128`
* `ShrugOff = 256`
* `MakesRear = 512`
* `NonTipThrust = 1024`
* `CanDismount = 2048`

### 1.2 `AgentAttackType`（`TaleWorlds.Core.AgentAttackType`）
* `Standard = 0`（常规武器攻击）
* `Kick = 1`
* `Bash = 2`
* `Collision = 3`（马匹冲撞 / 碰撞攻击）

### 1.3 `CombatCollisionResult`（`TaleWorlds.MountAndBlade.CombatCollisionResult`）
* `None = 0`
* `StrikeAgent = 1`
* `HitWorld = 2`
* `Blocked = 3`
* `Parried = 4`
* `ChamberBlocked = 5`

---

## 2. 原版两条击倒路径对比

### 2.1 普通近战攻击路径（`Mission.MeleeHitCallback` → `Mission.CreateMeleeBlow` → `Mission.RegisterBlow`）
1. 在 `MeleeHitCallback` 中：
   * 若 `CollisionResult` 为 `Blocked (3)` / `Parried (4)` / `ChamberBlocked (5)`，近战伤害会被置零，并且**不会**调用 `Mission.RegisterBlow`（走另一条路 `Mission.OnAgentHitBlocked` 通知 `OnScoreHit`）。
   * 即使强行调用 `Mission.RegisterBlow`，其首行代码就会判断 `if (collisionData.AttackBlockedWithShield) return;`，直接丢弃。
2. 在 `Mission.CreateMeleeBlow` 中：
   * 若受击者未骑马（`victim.MountAgent == null`）：调用 `AgentApplyDamageModel.DecideAgentKnockedDownByBlow`，返回 `true` 则写入 `BlowFlags.KnockDown (32)`。
   * 若受击者**骑马**（`victim.MountAgent != null`）：走 `DecideAgentDismountedByBlow` 写入 `BlowFlags.CanDismount (2048)`，把骑兵打落马下。
3. 在 `SandboxAgentApplyDamageModel.DecideAgentKnockedDownByBlow` → `MissionCombatMechanicsHelper.DecideWeaponKnockDown` 中：
   * 先检查 `CanWeaponKnockDown`（`TwoHandedMace = 20` 或 `TwoHandedPolearm` 等，或带 `WeaponFlags.CanKnockDown`）。
   * 再用 `DecideCombatEffect` 比较：
     $$\text{InflictedDamage} \ge \text{HealthLimit} \times \max\big(0,\ \text{KnockDownResistance} - \text{KnockDownPenetration}\big)$$

### 2.2 马匹冲撞路径（`Mission.ChargeDamageCallback`）
**为什么步兵举盾被马撞也能直接倒地？**
1. 马匹冲撞在 C++ 物理碰撞层直接触发 `Mission.ChargeDamageCallback`，**完全绕过盾牌与武器格挡碰撞判定**（`AttackBlockedWithShield = false`）。
2. `Blow.AttackType` 为 `AgentAttackType.Collision (3)`。
3. 通过 `DecideAgentKnockedDownByBlow`（`collisionData.IsHorseCharge` 分支）打上 `BlowFlags.KnockBack | BlowFlags.KnockDown`，然后送入 `Mission.RegisterBlow` → `Agent.RegisterBlow` → `Agent.HandleBlow` → `IMBAgent.HandleBlowAux`。

---

## 3. 最容易踩的 3 个关键底层坑（IL 实测确认）

### 坑 1：`Agent.HandleBlow` 在 `InflictedDamage <= 0` 时直接 `return`
反汇编 `Agent.HandleBlow`（`IL_0151` - `IL_015A`）：
```text
ldarg.1 -> ldfld Blow.InflictedDamage -> ldc.i4.0 -> bgt.s -> ret
```
**结论**：如果只是想补发一个“纯控制/纯击倒”的 `Blow` 而把 `InflictedDamage` 设为 `0`，`HandleBlow` 会**直接 return**，根本不会执行后面的 `HandleBlowAux`，也就不会触发任何击倒、击退或落马！因此补发的 `Blow` 必须保证 `InflictedDamage >= 1`。

### 坑 2：在 `OnScoreHit(isBlocked: true)` 同帧直接 `RegisterBlow` 会被 C++ 格挡硬直覆盖
`OnScoreHit(isBlocked: true)` 是在 `Mission.OnAgentHitBlocked` 的同步回调链里调用的。如果在这一帧里面直接调用 `victim.RegisterBlow(...)` 施加 `KnockDown`，函数返回 C++ 层后，引擎紧接着执行该次格挡/破盾的硬直动画切换，把同帧的倒地状态覆盖掉，表现为“敌人只后仰/碎盾，没有倒地”。

### 坑 3：`DamageModel` 中误加 `!collisionData.AttackBlockedWithShield`
在自定义 `AgentApplyDamageModel`（如 `BloodthirstyAxeDamageModel`）里如果写了 `!collisionData.AttackBlockedWithShield`，会在源头阻止举盾目标通过击倒/落马判定。

---

## 4. 百分百稳定“无视举盾/格挡击倒 & 落马”标准方案

本 Mod 在 [EarthshakerHammerMissionBehavior.cs](../src/EarthshakerHammerMissionBehavior.cs) 中采用的方案：

1. **`DamageModel` 放行**：
   * `DecideCrushedThrough` 对指定武器返回 `true`。
   * `CanWeaponKnockDown`、`CanWeaponDismount` 返回 `true`，`GetKnockDownPenetration` 返回高穿透（如 `10f`）。
   * `DecideAgentKnockedDownByBlow` 与 `DecideAgentDismountedByBlow` 对指定武器无条件返回 `true`（不排除 `AttackBlockedWithShield`）。
2. **`OnScoreHit` 捕获并延迟 1 Tick**：
   * 若 `isBlocked && collisionData.AttackBlockedWithShield`，先用 `affectedAgent.ChangeWeaponHitPoints(offhandSlot, 0)` 立即碎盾。
   * 计算攻击者指向受击者的水平单位方向 `pushDir`（避免盾牌碰撞法线歪斜导致击飞方向错误）。
   * 将目标压入待处理队列（`TicksRemaining = 1`），`isBlocked` 传破防伤害（如 `Math.Max(70, ...)`），未格挡仅作兜底补判时传 `1` 点伤害（配合 `BlowFlags.NoSound`）。
3. **下一帧 `OnMissionTick` 发出“仿马匹冲撞” `Blow`**：
   * **步兵（`!victim.HasMount`）**：
     * `AttackType = AgentAttackType.Collision`
     * `StrikeType = StrikeType.Invalid`
     * `DamageType = DamageTypes.Blunt`
     * `BlowFlag = BlowFlags.KnockBack | BlowFlags.KnockDown`（兜底时再加 `BlowFlags.NoSound`）
     * `AttackBlockedWithShield = false`，`collisionResult = CombatCollisionResult.StrikeAgent`，`ChargeVelocity = 12f`
     * 直接调用 `victim.RegisterBlow(knockdownBlow, in col)`。
   * **骑兵（`victim.HasMount`）**：
     * `AttackType = AgentAttackType.Standard`
     * `StrikeType = StrikeType.Swing`
     * `BlowFlag = BlowFlags.CrushThrough | BlowFlags.KnockBack | BlowFlags.CanDismount`
     * 直接调用 `victim.RegisterBlow(dismountBlow, in col)` 将其打落马下。
4. **再隔 1 Tick 动画兜底（极端状态保险）**：
   * 若目标仍存活且未骑马，检查 `victim.GetCurrentActionType(0)` 是否已在 `Fall` / `FallAllBegin..FallAllEnd`；若仍未倒地（例如处于高优先级爬梯/特殊动作），调用：
     ```csharp
     private static readonly ActionIndexCache KnockDownFallbackAction =
         ActionIndexCache.Create("act_strike_fall_back_heavy_back_rise");

     victim.SetActionChannel(0, in KnockDownFallbackAction, ignorePriority: true);
     ```

---

## 5. 原生 `action_types.xml` / `action_sets.xml` 可用倒地动作参考

已在 `Modules\Native\ModuleData\action_types.xml` 与 `action_sets.xml` 核实存在以下倒地动作：
* `act_strike_fall_back_heavy_back_rise`（重击向后倒地并起身，推荐作为兜底）
* `act_strike_fall_front_heavy_back_rise`
* `act_strike_fall_back_back_rise`
* `act_strike_fall_front_back_rise`
* `act_stand_up_to_front` / `act_stand_up_to_back` / `act_stand_up_to_left` / `act_stand_up_to_right`
