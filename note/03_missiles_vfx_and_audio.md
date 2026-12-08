# 03 · 自定义投射物、动态 VFX 与音效限流（`v1.5.7`）

## 1. 物理投射物生成（`Mission.Current.AddCustomMissile`）

可用于召唤飞斧、火箭弹、投石车火罐等真实物理投射物：

```csharp
MissionWeapon missileWeapon = new MissionWeapon(itemObject, null, null, 1);
Mission.Missile missile = Mission.Current.AddCustomMissile(
    shooter,        // 发射者 Agent
    missileWeapon,  // 投射物武器实例
    spawnPos,       // 出生点（世界坐标）
    launchDir,      // 发射单位方向
    orientation,    // Mat3.CreateMat3WithForward(in launchDir)
    initialSpeed,   // 初始速度
    maxSpeed,       // 最大速度（一般与 initialSpeed 相同）
    hasRigidBody,   // true
    null,           // 忽略碰撞的 MissionObject
    -1              // forcedMissileIndex（自动分配）
);
```

### 避坑要点
* 若召唤友方投石罐（`pot`）等带 AOE 爆炸的物体，需在 `AgentApplyDamageModel.IsDamageIgnored` 中按 `missile.Index` 过滤友伤与自伤，否则会炸伤主角和友军。
* 从玩家背后头顶发射抛物线炮弹时，必须先用 `Scene.RayCastForClosestEntityOrTerrain(..., BodyFlags.CommonFocusRayCastExcludeFlags)` 检测后方墙壁与头顶天花板，防止炮弹生成在墙体/屋顶内部直接自爆。

---

## 2. 闪电/爆炸等高频 VFX 的性能与稳定性边界

当技能扩展到一次召唤几十甚至 **150 道** 天雷时，若每次落雷都创建点光源并播放高音量音效，会导致引擎显存/光源池压力暴涨或音频通道爆音：

1. **分批错峰调度（`PendingStrike` + 自适应间隔）**：
   * 少次数（如 `<= 8` 道）：固定 `0.12s` 间隔，每道雷都清晰可辨。
   * 大规模雷暴（如 `16 ~ 150` 道）：将总持续时间控制在约 `3.8s` 内（单发最小间隔下限 `0.025s`），既震撼又不至于拖垮十几秒的战斗节奏。
2. **并发点光源上限（`Light.CreatePointLight`）**：
   * 维护 `_activeVfx` 列表中带有 `Light != null` 的数量，设置上限（本 Mod 限制为 `12` 个并发动态光源），超限后仅生成网格/粒子而不继续堆点光源。
   * 清理实体前检查 `entity != null && entity.Pointer != UIntPtr.Zero`，再调用 `entity.Remove(0)`。
3. **音效节流（`MinThunderSoundInterval`）**：
   * 维护 `_soundCooldown`（如 `0.07s`），防止同帧或 `0.025s` 连续调用 `Mission.Current.MakeSound` 引发 FMOD 音频通道阻塞或爆音。
4. **原生粒子安全调用**：
   * `Mission.Current.AddParticleSystemBurstByName("prt_torch_fire_sparks", groundFrame, true)` 与 `"prt_hit_dust"` 需包在 `try/catch` 内，防止个别自定义场景缺失预设报错。

---

## 3. 自定义音效：`SoundEvent` 与 WinMM `.wav` 兜底

见 [BloodthirstyAxeMissionBehavior.cs](../src/BloodthirstyAxeMissionBehavior.cs)：
1. 优先尝试引擎事件：`SoundEvent.GetEventIdFromString(eventName)` → `SoundEvent.PlaySound2D(id)` 或 `Mission.Current.MakeSound(...)`。
2. 当自定义 `module_sounds.xml` / bank 未被打包加载时，可回退到 `winmm.dll` 的异步播放 `PlaySoundW(wavPath, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NO_DEFAULT)` 读取 `ModuleSounds\*.wav`，确保音效必响且不卡主线程。
