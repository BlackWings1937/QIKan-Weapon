# 01 · 键鼠直接监听与去动作化技能触发（`v1.5.7`）

## 1. 为什么不能只靠监听角色动作（`Agent.GetCurrentActionType`）

早期技能通过检查 `ActionCodeType.WeaponBash` 或 `DefendAllBegin..DefendAllEnd` 触发，存在明显缺陷：
* 骑马、挥砍前后摇、受击硬直、收/拔武器期间，引擎不会把角色动作切到 `WeaponBash`，导致玩家按了键却吞技能。
* 如果改为直接监听键鼠输入，只要玩家按下指定按键（即使人物正在挥砍、骑马冲锋或处于硬直），技能都能立刻响应；同时引擎原版的动作（如举盾、踢腿/推撞）照常播放，互不干扰。

---

## 2. 程序集与命名空间

在 `.csproj` 中引用游戏根目录下的 `TaleWorlds.InputSystem.dll`（必须设置 `<Private>false</Private>`）：

```xml
<Reference Include="TaleWorlds.InputSystem">
  <HintPath>..\..\..\bin\Win64_Shipping_Client\TaleWorlds.InputSystem.dll</HintPath>
  <Private>false</Private>
</Reference>
```

C# 命名空间：
```csharp
using TaleWorlds.InputSystem;
```

---

## 3. 战场输入入口与常用方法签名

### 3.1 `Mission.Current.InputManager`（`IInputContext`，推荐在 `MissionLogic` 中使用）

已核实 `TaleWorlds.MountAndBlade.Mission` 暴露属性：
```csharp
public IInputContext InputManager { get; set; }
```

`TaleWorlds.InputSystem.IInputContext` 常用方法（实测反射签名）：
* `bool IsKeyDown(InputKey key)` — 当前帧持续按住（适合修饰键，如按住右键）
* `bool IsKeyPressed(InputKey key)` — 本帧刚按下（上升沿，适合触发键，如按下 `E` 或按下右键）
* `bool IsKeyReleased(InputKey key)` — 本帧刚松开
* `bool IsControlDown()` / `bool IsShiftDown()` / `bool IsAltDown()`
* `bool IsGameKeyDown(int gameKey)` / `IsGameKeyPressed(int gameKey)` / `IsGameKeyReleased(int gameKey)`
* `bool IsHotKeyDown(string gameKey)` / `IsHotKeyPressed(string gameKey)` / `IsHotKeyReleased(string gameKey)`
* `float GetMouseMoveX()` / `float GetMouseMoveY()` / `float GetDeltaMouseScroll()`

### 3.2 全局静态类 `TaleWorlds.InputSystem.Input`

如果需要在非 `Mission` 场景或绕过 `InputManager` 上下文做全局按键检测，可用静态类 `Input`：
* `Input.IsKeyDown(InputKey key)`
* `Input.IsKeyDownImmediate(InputKey key)`
* `Input.IsKeyPressed(InputKey key)`
* `Input.IsKeyReleased(InputKey key)`
* `Input.IsDown(InputKey key)` / `Input.IsPressed(InputKey key)` / `Input.IsReleased(InputKey key)`

---

## 4. 常用 `InputKey` 枚举值（已核实存在）

* 鼠标：`LeftMouseButton`、`RightMouseButton`、`MiddleMouseButton`、`X1MouseButton`、`X2MouseButton`、`MouseScrollUp`、`MouseScrollDown`
* 常用功能/技能字母键：`E`、`F`、`Q`、`R`、`G`、`X`、`C`、`V`
* 修饰与控制键：`LeftShift`、`RightShift`、`LeftControl`、`RightControl`、`LeftAlt`、`RightAlt`、`Space`、`Enter`、`Escape`

---

## 5. 标准组合键触发模式（含暂停与顺序防误触）

以本 Mod 中 `按住鼠标右键 + 按 E` 为例（同时支持嗜血斧的“先按右键上膛 → 再按住右键+E发射”两段式）：

```csharp
if (dt <= 0f || Mission.Current == null || Mission.Current.IsMissionEnding)
{
    return;
}

IInputContext input = Mission.Current.InputManager;
if (input == null)
{
    return;
}

// 注意：先判定“按住右键 + 按 E 发射”，再判定“按下右键上膛”。
// 这样同一帧刚按下右键完成上膛时，不会和之前残余状态冲突；下一帧按 E 即可发射。
if (_volleyReady &&
    _volleyCooldown <= 0f &&
    input.IsKeyDown(InputKey.RightMouseButton) &&
    input.IsKeyPressed(InputKey.E))
{
    _volleyReady = false;
    _volleyCooldown = 0.25f;
    // 释放技能
}
else if (_chargePendingConfirm && input.IsKeyPressed(InputKey.RightMouseButton))
{
    _chargePendingConfirm = false;
    _volleyReady = true;
    // 上膛提示与音效
}
```

### 注意事项
1. **`dt <= 0f` 检查不可省略**：游戏暂停或打开菜单导致逻辑暂停时，`dt == 0`，避免此时按键误触发技能。
2. **`Mission.IsOrderMenuOpen` 在 `v1.5.7` 不存在**：不要直接写 `Mission.Current.IsOrderMenuOpen`，会编译报错；应使用 `Mission.Current.IsMissionEnding` + `dt > 0f` + `Mission.Current.InputManager != null`。
3. **只对主角生效**：输入监听只服务于 `Agent.Main`，AI 伙伴/NPC 若需释放技能仍保留独立的 `UpdateAgentWeaponAndBashState` 分支。
