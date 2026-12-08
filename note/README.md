# 骑马与砍杀2（Bannerlord）Mod 开发知识库（适配 `v1.5.7`）

本目录与 [实现原理详解.md](../实现原理详解.md) 同级，专门沉淀对游戏本体 DLL（`TaleWorlds.MountAndBlade.dll`、`SandBox.dll`、`TaleWorlds.InputSystem.dll` 等）和原生 XML 数据的反编译/实测结论。

**目标：让后续 AI 或开发者在修改或扩展 Mod 时，优先直接查阅本目录笔记，避免反复反编译游戏 DLL 浪费时间。**

---

## 给 AI 助手的查阅规范

1. **先查笔记再翻 DLL**：
   * 涉及输入监听、击倒/破防/落马、投射物/特效/音效、编译报错与 `v1.5.7` API 差异时，先按下方索引表定位对应文档。
   * 只有当文档未覆盖某个新系统（如攻城器械、对话、任务系统）时，再去反编译 `bin\Win64_Shipping_Client\TaleWorlds.*.dll` 或 `Modules\SandBox\bin\Win64_Shipping_Client\SandBox.dll`。
2. **注意版本锁定**：
   * 本知识库全部结论均基于游戏本体 **`v1.5.7`**（`TaleWorlds.MountAndBlade.dll`、`TaleWorlds.InputSystem.dll`、`SandBox.dll`）与本 Mod 实际验证结果。
   * 任何从旧版教程或新版本（如 v1.2.x+）记住的 API 名称，若与本笔记冲突，**以本笔记实测存在的签名与字段为准**。
3. **增量维护原则**：
   * 后续每次反编译发现新的类方法签名、枚举值、引擎坑位或生效方案时，按功能分类追加到对应笔记文件（或新增 `05_xxx.md` 并更新本 `README.md` 索引）。

---

## 按功能分类目录索引

| 笔记文件 | 涵盖主题 | 常见检索关键词 |
| :--- | :--- | :--- |
| [01_input_and_keybinding.md](./01_input_and_keybinding.md) | 键鼠直接监听与去动作化技能触发 | `TaleWorlds.InputSystem`, `IInputContext`, `Mission.Current.InputManager`, `Input`, `InputKey`, `IsKeyPressed`, `IsKeyDown`, `ActionCodeType` |
| [02_combat_knockdown_and_block.md](./02_combat_knockdown_and_block.md) | 近战碰撞、格挡/举盾、击倒与落马底层机制 | `MeleeHitCallback`, `OnAgentHitBlocked`, `ChargeDamageCallback`, `RegisterBlow`, `HandleBlow`, `BlowFlags`, `AgentAttackType`, `DecideAgentKnockedDownByBlow`, `SetActionChannel`, `act_strike_fall_back_heavy_back_rise` |
| [03_missiles_vfx_and_audio.md](./03_missiles_vfx_and_audio.md) | 自定义投射物、动态光源/粒子、天气与音效限流 | `AddCustomMissile`, `Light.CreatePointLight`, `GameEntity`, `MetaMesh`, `AddParticleSystemBurstByName`, `SoundEvent`, `PlaySoundW` |
| [04_build_and_engine_pitfalls.md](./04_build_and_engine_pitfalls.md) | `.csproj` 配置、DLL 编译部署与 `v1.5.7` 常见引擎坑 | `netstandard2.0`, `Private=false`, `build_dll.bat`, `IsMissionEnding`, `IsOrderMenuOpen`, `AnimFlags`, `CampaignVec2` |
| [05_couched_lance_and_polearm.md](./05_couched_lance_and_polearm.md) | 骑枪冲刺连穿、惊马免疫、刺击气劲与可冲刺配件坑 | `IsDoingPassiveAttack`, `MeleeCollisionReaction`, `DecidePassiveAttackCollisionReaction`, `DecideWeaponCollisionReaction`, `DecideMountRearedByBlow`, `ActionStage`, `TwoHandedPolearm_Couchable` |
| [06_gauntlet_ui_crosshair.md](./06_gauntlet_ui_crosshair.md) | GauntletUI 战场技能准星、`MissionView`、中心瞄准射线与纵向散布 | `GauntletLayer`, `GauntletMovieIdentifier`, `MissionView`, `MissionScreen`, `CombatCamera`, `RayCastForClosestAgent`, `RayCastForClosestEntityOrTerrain`, `BlankWhiteSquare_9`, `GUI/Prefabs` |
| [07_campaign_dialogs_wager_and_recruit.md](./07_campaign_dialogs_wager_and_recruit.md) | 战役对话、非宣战赌注比武、战后免俘虏防崩、单独招降与离婚 | `hero_main_options`, `PlayerEncounter.StartBattle`, `PlayerEncounter.Finish`, `DoApplyMapEventResults`, `DefaultBattleRewardModel`, `MissionInitializerRecord`, `Hero.Clan`, `Hero.Spouse`, `EndCaptivityAction`, `EstimatedStrength` |
