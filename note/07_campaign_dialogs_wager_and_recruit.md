# 07 · 战役对话注入、非宣战赌注比武与俘虏单独招降（`v1.5.7`）

本笔记记录在 `TaleWorlds.CampaignSystem.dll` 与 `SandBox.dll` 中核实的大地图对话节点、非宣战开战以及修改将领所属家族/解除婚姻的底层要点。

---

## 1. 对话注入通用节点：`hero_main_options`

在 `LordConversationsCampaignBehavior` 中：
* 无论是大地图遭遇敌对/中立领主，还是在玩家部队/地牢里对话俘虏将领，主选项菜单都共享输入节点 **`"hero_main_options"`**。
* 返回领主主对话菜单可指向 `"lord_pretalk"` 或 `"hero_main_options"`，结束对话指向 `"close_window"`。
* 可使用 `MBTextManager.SetTextVariable("VAR_NAME", value)` 在条件/结果回调中注入对话文本变量。

---

## 2. 非宣战状态触发野战（赌注比武）

### 2.1 为什么不能直接调用 `MenuHelper.EncounterAttackConsequence`？
反汇编 `MenuHelper.EncounterAttackConsequence` 可知，其开头会直接调用：
`BeHostileAction.ApplyEncounterHostileAction(PartyBase.MainParty, enemyLeaderParty)`，进而触发宣战或增加犯罪值。

### 2.2 干净开打两军野战的标准做法
1. **在对话 `Consequence` 中**：
   * `PlayerEncounter.LeaveEncounter = false;`
   * `PlayerEncounter.StartBattle()`（内部会调用 `FieldBattleEventComponent.CreateFieldBattleEvent`，**不会自动宣战**）。
   * 标记当前处于定制比武状态（记录对手 `Hero`、赌注金额、原 `MainHeroCrimeRating`、`MapEvent` 引用）。
2. **在 `GameMenuOpened`（`"encounter"` 菜单）回调中加载战场**：
   * 等待 `encounter_meeting` 自然切换到 `"encounter"` 且 `CampaignMission.Current == null` 时再开启战场（**不要**在 `ConversationEnded` 中调用 `OpenBattleMission`）。
   * 绕过 `BeHostileAction`，复刻 `MenuHelper.EncounterAttackConsequence` 的场景构造逻辑：
     * `MapPatchData mapPatch = Campaign.Current.MapSceneWrapper.GetMapPatchAtPosition(MobileParty.MainParty.Position);`
     * `string battleScene = Campaign.Current.Models.SceneModel.GetBattleSceneForMapPatch(mapPatch, PlayerEncounter.IsNavalEncounter());`
     * 构造 `MissionInitializerRecord(battleScene)`（`TaleWorlds.Core.MissionInitializerRecord`），并对 `PatchEncounterDir` 做零向量保护（长度平方 `< 1e-6f` 时回退 `new Vec2(1f, 0f)`）。
     * 调用 `CampaignMission.OpenBattleMission(rec)` → `PlayerEncounter.StartAttackMission()` → `mapEvent.BeginWait()`。
3. **战后结算（`OnPlayerBattleEndEvent` + `MapEventEnded`）**：
   * 用状态标志确保只结算一次。
   * 根据 `mapEvent.HasWinner` 与 `mapEvent.WinningSide == mapEvent.PlayerSide` 使用 `GiveGoldAction.ApplyBetweenCharacters` 结算赌注。
   * 若和平状态下对方领主在战后被俘，调用 `EndCaptivityAction.ApplyByReleasedAfterBattle(lord)` 放行。
   * 兜底恢复 `ChangeCrimeRatingAction.Apply(...)` 并校验 `MakePeaceAction.Apply(...)`，确保不产生意外宣战。

### 2.3 容易踩坑的生命周期与属性（`v1.5.7`）
* **严禁在 `ConversationEnded` 里直接调用 `CampaignMission.OpenBattleMission`**：
  * 反汇编 `ConversationManager.EndConversation()` 可知，`CampaignEvents.ConversationEnded` 在 `Handler.OnConversationUninstall()` → `MapConversationView.DestroyConversationMission()` → `MapConversationMission.OnFinalize()` **之前**触发。
  * 如果在 `ConversationEnded` 中立刻创建战场任务，随后的 `MapConversationMission.OnFinalize()` 会把全局 `CampaignMission.Current` 置为 `null`，导致战场加载到 `Mission.AfterStart()` 时，`HeroKnownInformationCampaignBehavior.OnAfterMissionStarted` 访问 `CampaignMission.Current.Location` 直接抛出 `NullReferenceException` 崩溃。
  * 正确做法是在对话结束时保持 `PlayerEncounter.LeaveEncounter = false`，让原生 `encounter_meeting` 菜单完成 `MapConversationMission` 清理并切到 `"encounter"` 菜单后，在 `GameMenuOpened`（`menuId == "encounter"` 且 `CampaignMission.Current == null`）里再开启战场。
* `PartyBase` 上**没有 `TotalStrength`**，应使用 **`PartyBase.EstimatedStrength`**。
* `MissionInitializerRecord` 位于 **`TaleWorlds.Core`**（而非 `TaleWorlds.MountAndBlade`）。

---

## 3. 单独招降俘虏将领（非国王/非族长）与默认离婚

### 3.1 `Hero.set_Clan` 与 `Hero.set_Spouse(null)` 底层 IL 核实
1. **`hero.Clan = Clan.PlayerClan`**：
   * 原生 setter 会自动清空 `Hero._homeSettlement`、调用 `oldClan.OnLordRemoved(hero)`、调用 `Clan.PlayerClan.OnLordAdded(hero)`，并派发 `CampaignEventDispatcher.Instance.OnHeroChangedClan`。
2. **`hero.Spouse = null`**：
   * 原生 setter 会自动把旧配偶写入双方的 `Hero._exSpouses` 列表，并递归将原配偶的 `Spouse` 同步置空，**不会留下单向悬挂婚姻引用**。

### 3.2 安全执行顺序与防崩边界
1. **严格过滤**：
   * 仅允许 `prisoner.IsPrisoner` 且关押在 `PartyBase.MainParty` 或玩家家族所属城镇/城堡；
   * 必须满足 `!prisoner.IsFactionLeader && prisoner.Clan != null && prisoner.Clan != Clan.PlayerClan && prisoner.Clan.Leader != prisoner`（严禁挖走国王与家族族长，防止原家族变为无领袖空壳）；
   * 必须处于交战状态（`FactionManager.IsAtWarAgainstFaction`）。
2. **招降切换顺序**：
   ```csharp
   if (prisoner.GovernorOf != null)
       ChangeGovernorAction.RemoveGovernorOf(prisoner);
   if (prisoner.Spouse != null)
       prisoner.Spouse = null;
   EndCaptivityAction.ApplyByReleasedByChoice(prisoner, Hero.MainHero);
   prisoner.Clan = Clan.PlayerClan;
   if (prisoner.HeroState != Hero.CharacterStates.Active)
       prisoner.ChangeState(Hero.CharacterStates.Active);
   AddHeroToPartyAction.Apply(prisoner, MobileParty.MainParty, true);
   ```

---

## 4. `SyncData` 持久化字典的简便写法
* 如果没有定义自定义 `SaveableTypeDefiner`，直接传 `Dictionary<string, double>` 给 `IDataStore.SyncData` 会在读档/存档时报错。
* 最稳妥的方式是序列化成简单字符串（如 `"heroId=day;..."`）通过 `dataStore.SyncData("_ed_key", ref serialized)` 读写。
