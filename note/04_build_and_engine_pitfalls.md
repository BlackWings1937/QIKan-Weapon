# 04 · 编译配置与 `v1.5.7` 引擎 API 踩坑汇总

## 1. `.csproj` 与构建部署规范

* **目标框架与平台**：`netstandard2.0`、`x64`、`LangVersion 9.0`。
* **绝不复制官方 DLL**：所有 `TaleWorlds.*.dll` 与 `SandBox.dll` 的 `<Reference>` 必须带 `<Private>false</Private>`，并且 `<CopyLocalLockFileAssemblies>false</CopyLocalLockFileAssemblies>`，否则会在 Mod 的 `bin` 目录生成重复系统程序集引发版本冲突。
* **构建与部署命令**（游戏根目录执行）：
  ```cmd
  Modules\EasternAutocracy\build_dll.bat --nopause
  ```
  或直接：
  ```powershell
  dotnet build "Modules\EasternAutocracy\src\EasternAutocracy.csproj" -c Release
  ```
* **文件占用提醒**：若 `Bannerlord.exe` 或 `BannerlordLauncher.exe` 正在运行，Windows 会锁定 `Modules\EasternAutocracy\bin\Win64_Shipping_Client\EasternAutocracy.dll`，需要先关闭游戏再编译部署。

---

## 2. `v1.5.7` 实测容易写错的 API 细节

| 常见误区 / 旧版写法 | `v1.5.7` 实测真相 |
| :--- | :--- |
| 调用 `Mission.Current.IsOrderMenuOpen` | **`Mission` 上不存在此属性**，编译会报 CS1061。请改用 `Mission.Current.IsMissionEnding` + `dt > 0f` + `Mission.Current.InputManager != null`。 |
| 调用 `agent.SetActionChannel(0, ref cache, false, AnimFlags.None, ...)` | 1）第 2 个参数是 `in ActionIndexCache`（而非 `ref`）；<br>2）`AnimFlags` **没有 `None` 成员**（底层默认值为 `0`）。正确写法：`agent.SetActionChannel(0, in cache, ignorePriority: true);`。 |
| `Blow.InflictedDamage = 0` 只打控制效果 | `Agent.HandleBlow` 检查 `InflictedDamage <= 0` 时直接 `return`，跳过 `HandleBlowAux`，**不会击倒也不会击退**。务必传 `>= 1`（若不想重复播受击声可加 `BlowFlags.NoSound`）。 |
| 在 `OnScoreHit(isBlocked: true)` 同帧直接 `RegisterBlow` 施加 `KnockDown` | 会被 C++ `OnAgentHitBlocked` 返回后的盾牌/武器格挡硬直动画覆盖。正确做法是推迟 1 Tick 在 `OnMissionTick` 用 `AgentAttackType.Collision` 补发。 |
| 构造 `LordPartyComponent.CreateLordParty` 传 `Vec2` | `v1.5.7` 的 `Settlement.GatePosition` 与 `CreateLordParty` 均使用 `CampaignVec2`。 |
| 位移计算 `1 << (kills - 1)` 不加边界保护 | C# 中 `int` 左移会对移位位数取模 `& 0x1F`（`kills >= 33` 会回绕变小）。必须先判定 `if (kills >= 9) return MaxLightningStrikes;`。 |
| 把 `EasternAutocracy.dll` 改了源码却忘记运行 `build_dll.bat` | `.csproj` 输出路径虽然指向 `..\bin\Win64_Shipping_Client\`，但 `build_dll.bat` 还会检查游戏进程占用并同步 `.dll` / `.pdb`，建议始终以 `build_dll.bat --nopause` 为准。 |
