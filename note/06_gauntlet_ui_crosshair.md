# 06 · GauntletUI 自定义战场准星与 `MissionView`（`v1.5.7`）

本笔记记录如何在骑砍2 `v1.5.7` 中为近战武器技能（如嗜血巨斧、号令天枪）动态绘制战场瞄准准星，且不修改原版 XML、不阻塞键鼠操作。

---

## 1. 为什么不用原版 `MissionGauntletCrosshair`？

反编译 `TaleWorlds.MountAndBlade.GauntletUI.dll` 中的 `MissionGauntletCrosshair.GetShouldCrosshairBeVisible()` 可知：
```csharp
return GetShouldArrowsBeVisible()
    && BannerlordConfig.DisplayTargetingReticule
    && !wieldedWeapon.IsEmpty
    && wieldedWeapon.CurrentUsageItem.IsRangedWeapon;
```
原版准星严格要求当前手持武器为 `IsRangedWeapon == true`，因此近战武器（巨斧、骑枪）在按住右键时原生逻辑不会显示准星，也不会有“横向扇形 / 纵向散布刻度”提示。

---

## 2. 所需程序集引用（`.csproj`）

全部使用 `<Private>false</Private>`：
* `..\..\..\bin\Win64_Shipping_Client\TaleWorlds.Engine.GauntletUI.dll`（`GauntletLayer`、`GauntletMovieIdentifier`）
* `..\..\..\bin\Win64_Shipping_Client\TaleWorlds.ScreenSystem.dll`（`ScreenBase.AddLayer / RemoveLayer`）
* `..\..\Native\bin\Win64_Shipping_Client\TaleWorlds.MountAndBlade.View.dll`（`MissionView`、`MissionScreen`）

---

## 3. Prefab XML 自动发现与零外部贴图方案

1. **存放路径**：`Modules\<ModName>\GUI\Prefabs\<PrefabName>.xml`
   * 引擎启动时 `UIResourceManager` 会自动扫描所有启用模块的 `GUI\Prefabs\` 目录，**无需在 `SubModule.xml` 额外声明**。
2. **输入穿透**：根节点 `<Widget WidthSizePolicy="StretchToParent" HeightSizePolicy="StretchToParent" IsDisabled="true">` 必须带 `IsDisabled="true"`，否则 UI 层可能拦截鼠标或视角输入。
3. **纯原生内置 Sprite**：使用 `Sprite="BlankWhiteSquare_9"` 配合 `SuggestedWidth`、`SuggestedHeight`、`PositionXOffset`、`PositionYOffset` 和 `Color="#RRGGBBAA"`，即可画出高清晰度准星与散布刻度，不依赖任何自定义 `.png` 贴图或 `Brush`。

---

## 4. `v1.5.7` `GauntletLayer` 与挂载生命周期（关键大坑！）

### 4.1 为什么不能把 `MissionView` 直接写进 `SubModule.OnMissionBehaviorInitialize`？
反编译 `MissionScreen.AddMissionView` 与 `Mission.Initialize` 可知：
* `MissionView` 只有通过 `MissionScreen.AddMissionView(...)`（它会调用 `MissionScreen.RegisterView` 并触发 `OnMissionScreenInitialize()`）才会被屏幕每帧调用 `OnMissionScreenTick`。
* 如果在 `MBSubModuleBase.OnMissionBehaviorInitialize` 里用 `mission.AddMissionBehavior(new MyMissionView())`，**`MissionScreen` 根本不知道这个 View 的存在**，因此 `OnMissionScreenInitialize()` 和 `OnMissionScreenTick()` **永远不会被调用**！

### 4.2 正确做法：`MissionLogic` + 在 `OnMissionTick` 懒挂载到 `ScreenManager.TopScreen`
继承 `MissionLogic`（保证 `OnMissionTick` 与 `OnEndMission` 100% 被调度），当 `ScreenManager.TopScreen is MissionScreen screen` 就绪时再创建并挂载 `GauntletLayer`：

* **构造函数**（注意参数顺序与新版不同！）：
  ```csharp
  _layer = new GauntletLayer("EasternAutocracySkillCrosshair", 2, false);
  // 签名：GauntletLayer(string name, int localOrder, bool shouldClear)
  ```
* **加载与卸载**：
  ```csharp
  _attachedScreen = screen;
  _dataSource = new SkillCrosshairVM(); // 继承 TaleWorlds.Library.ViewModel
  _movie = _layer.LoadMovie("EasternAutocracySkillCrosshair", _dataSource);
  _attachedScreen.AddLayer(_layer);
  ```
* **退出战斗必须清理**（重写 `OnEndMission()`）：
  ```csharp
  _layer.ReleaseMovie(_movie);
  _attachedScreen?.RemoveLayer(_layer);
  _dataSource?.OnFinalize();
  ```
* **显示隐藏安全门禁**：
  * 跳过 `Mission.Mode == MissionMode.Conversation || Mission.Mode == MissionMode.CutScene`
  * 在 `OnMissionTick` 中额外检查 `dt > 0f && !Mission.IsMissionEnding && ScreenManager.TopScreen == _attachedScreen && !_attachedScreen.IsPhotoModeEnabled && !_attachedScreen.IsViewingCharacter()`
  * 兼容读取 `Mission.InputManager.IsKeyDown(InputKey.RightMouseButton) || Input.IsKeyDown(InputKey.RightMouseButton)`。
* **ViewModel 通知**：属性 setter 调用 `OnPropertyChangedWithValue(value, nameof(PropName));` 并加 `[DataSourceProperty]`。

---

## 5. 纵向散布弹道映射（以号令天枪为例）

为了让准星纵向刻度线与实际弹着分布一致：
* 使用角色正交基准向量 `forward`、`right = Cross(forward, Up)`、`up = Cross(right, forward)`。
* 第 `i` 杆枪按归一化比例 $t = i / (N - 1) \in [0, 1]$ 在俯仰角区间 $[\theta_{\min}, \theta_{\max}]$（如 `[-5°, +7°]`）内线性插值：
  ```csharp
  Vec3 dir = forward * (float)Math.Cos(pitchRad) + up * (float)Math.Sin(pitchRad);
  ```
* `dir` 完全处于准星纵轴平面内（无左右横向偏移），再叠加上下出生偏移即可在准星纵向区间内均匀覆盖整条纵线。

---

## 6. 屏幕中心准星精准瞄准：为什么不能直接用 `Agent.LookDirection`（第三人称视角偏差坑）

### 6.1 现象与原因
* GauntletUI 准星以 `HorizontalAlignment="Center"`、`VerticalAlignment="Center"` 绘制在**屏幕正中心**，即对应 `MissionScreen.CombatCamera` 的中心光轴（`cam.Position` + `cam.Direction`）。
* 如果直接从 `shooter.GetEyeGlobalPosition()` 沿 `shooter.LookDirection` 发射投射物：
  1. 第三人称战斗相机位于角色后上方且俯仰角通常略低于角色骨骼朝向，导致 `Agent.LookDirection` 投影到屏幕时**落在中心点上方**（接近多发纵向准星的最上沿），近距离尤甚；
  2. 相机中心光轴与人物枪口/眼睛发射点存在**第三人称视差**（斜向偏差）。

### 6.2 `v1.5.7` 实测可用 API 与标准做法（见 [PhantomLanceMissionBehavior.cs](../src/PhantomLanceMissionBehavior.cs)）
1. **获取屏幕中心相机射线**：
   ```csharp
   MissionScreen missionScreen = ScreenManager.TopScreen as MissionScreen;
   Camera cam = missionScreen?.CombatCamera; // TaleWorlds.Engine.Camera
   Vec3 camPos = cam.Position;
   Vec3 camDir = cam.Direction; // 底层即 -cam.Frame.rotation.u，已验证为屏幕正中心前向
   ```
   * 射线起点从眼睛前推 `Math.Max(0.5f, Vec3.DotProduct(eyePos - camPos, camDir) + 0.5f)`，避开相机后方遮挡物与自身碰撞。
2. **先测敌人再测地形（且过滤自身坐骑）**：
   * `Mission.Current.RayCastForClosestAgent(rayStart, rayEnd, shooter.Index, 0.12f, out float rawAgentDist)`
     * 注意 `excludedAgentIndex` 只能排除骑手自身；若向下瞄准经过马头，可能命中 `shooter.MountAgent`。需判断 `hitAgent == shooter.MountAgent` 时沿 `camDir` 前推 `rawAgentDist + 0.8f` 重测一次。
   * `Mission.Current.Scene.RayCastForClosestEntityOrTerrain(rayStart, rayEnd, out float rawTerrainDist, 0.01f, BodyFlags.CommonCollisionExcludeFlagsForMissile)`
   * 取更近的命中点 `targetPoint`；若未命中任何实体/地形，回退 `camPos + camDir * 200f`。
3. **枪口到目标点汇聚 + 重力下坠补偿**：
   * 由 `spawnPos`（正常 `eyePos + camDir * 1.15f`，贴脸距离 `< 0.8f` 时缩为 `0.4f`）指向 `targetPoint` 求向量 `toTarget`。
   * 若存在实测命中点且距离在 `150m` 内，按飞行时间 `t = toTarget.Length / missileSpeed` 抬高目标点高度：
     ```csharp
     targetPoint.z += 0.5f * 9.81f * t * t;
     ```
   * 归一化后作为 `AddCustomMissile` 的发射方向，即可指哪打哪命中中心点。
