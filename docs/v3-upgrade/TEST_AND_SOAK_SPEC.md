# KeyboardLock v3.0 — 多轮暴力混沌测试与 7 天稳定性压测规范

> **目标**：在安全隔离的测试沙盒与离屏环境中，验证核心状态机、双层输入分流、UI 120fps 动画管线与长期驻留内存/句柄零泄漏。  
> **安全红线**：所有单元测试、暴力混沌测试与 7 天长稳压测**严禁向真实用户桌面发送全局真实按键流或阻塞真实桌面输入**！钩子与 Raw Input 逻辑必须在可控隔离测试替身或独立测试窗口句柄中完成验证。

---

## 1. 第一层：全量单元与渲染回归矩阵（`tests\run-tests.ps1`）

编译规则：必须使用 `csc.exe /nologo /target:exe /codepage:65001 /warn:4 /warnaserror+` 零警告通过。

### 1.1 `tests\KeyFilterTests.cs`（目标 ≥ 38 项）
- **保留原有 24 项基线测试**：一字不改全部通过（零破坏既有边缘行为）。
- **新增 Sprint 1 测试（≥ 8 项）**：
  1. 默认盲打口令 `unlock` 在锁定态下准确触发解锁，且全部字符 `KEYDOWN` + `KEYUP` 均被吞掉（0 泄漏）；
  2. 未锁定时输入 `unlock` 全部放行且**绝不误锁**；
  3. 口令输入中途超过 `1500ms` 间隔超时重置，即使续打剩余字符也不解锁；
  4. 按住口令某个键产生硬件自动重复（`unlock` 中连按 `nnn`）不推进/不误判口令，须正确容错或按设计语义处理；
  5. 重叠前缀连续尝试：如输入 `uunlock` 或在 `aaabb` 口令下输入 `aaabb`（前缀回退），最终完整口令依然能准确触发解锁；
  6. 错误打断后立即重输（如 `unxunlock`）成功解锁；
  7. 自定义口令热更新（含数字 `0-9` 与小键盘 `VK_NUMPAD0..9` 等价映射，`49.7 天` 时间戳回绕下口令间隔计算准确）；
  8. `VK_F24`（`0x87`）+ `ProbeMagic` 探针无论锁/未锁均被吞掉，且**完全不影响** `held`、`passed`、`swallowed` 与口令输入进度（例如打到 `unl` 时穿插一次 `VK_F24` 心跳，再打 `ock` 仍能无缝解锁！）。
- **新增 Sprint 2 双层混合分流测试（≥ 6 项）**：
  1. `BuiltInOnly` 模式：内置键盘全部吞掉，外接 USB/蓝牙键盘全部放行且无延迟；
  2. `ExternalOnly` 模式：外接键盘全部吞掉，内置键盘全部放行；
  3. `AllKeyboards` 模式：内置与外接均吞掉；
  4. **跨设备并发修饰键防卡键**：外接键盘按住 `LShift` 同时敲击内置键盘 `A`（被吞），随后松开外接 `LShift` 必须放行 `KEYUP`，`Shift` 状态绝不卡死；
  5. **跨设备快捷键保障**：无论处于 `BuiltInOnly` 还是 `ExternalOnly`，`Ctrl+Alt+U` 在任意键盘上都能安全切换锁态且成对放行/吞掉不卡键；
  6. 模式动态切换期间在途按键（切换前按下的键在切换后抬起）严格保持配对一致。

### 1.2 `tests\RawDeviceManagerTests.cs`（目标 ≥ 15 项）
直接针对纯函数 `RawDeviceManager.ClassifyDevice(...)` 与策略计算逻辑执行验证：
- PS/2 笔记本内置键盘：`\\?\ACPI#PNP0303#4&1a2b3c&0#{884b96c3-...}` -> `BuiltIn`
- `i8042prt` 驱动 / `PNP03xx` 变体 -> `BuiltIn`
- 现代笔记本内置 I2C/ACPI HID 键盘（如 `HID\MSFT0001`、`HID\INT33D5`、`HID\ITE8853`，祖先链含 `ACPI\PNP0C09` 且无 `USB\`）-> `BuiltIn`
- 标准 USB 外接机械键盘（路径含 `HID#VID_046D&PID_C332...`，祖先链含 `USB\VID_...` / `PCI\VEN_...`）-> `External`
- 复合多媒体 USB 键盘（带多接口 `MI_00` / `MI_01`）-> `External`
- 传统蓝牙外接键盘（祖先链含 `BTHENUM\...`）-> `External`
- 低功耗蓝牙 BLE 键盘（祖先链含 `BTHLEDEVICE\...`）-> `External`
- 远程桌面/虚拟键盘（`ROOT\RDP_KBD` 或 `VID_0000`）-> `Virtual`
- 未知回退安全策略测试（异常路径/空祖先链不崩溃，保守归类不锁死用户外接主键盘）；
- `Auto` 模式决策测试：
  - `BuiltIn=1, External=0` -> 有效范围为 `AllKeyboards`；
  - `BuiltIn=1, External=1` -> 有效范围为 **`BuiltInOnly`（仅锁内置）**；
  - `BuiltIn=0, External=1`（台式机）-> 有效范围为 `AllKeyboards`；
  - 模拟外接键盘热拔出后自动从 `BuiltInOnly` 平滑切换到 `AllKeyboards`；重新插入后平滑切回 `BuiltInOnly`。

### 1.3 `tests\AppSettingsTests.cs`（目标 ≥ 8 项）
- 默认值验证（`UnlockPassphrase="unlock"`, `LockMode=Auto`, `OsdMode=AutoHide`）；
- 原子保存与重读一致性（使用独立临时测试目录，不污染用户真实 `%LocalAppData%`）；
- 口令非法输入拦截（长度 `<4` 或 `>16`、含非法符号、空串安全回退 `"unlock"`）；
- 损坏/乱码/截断 INI 文件容错恢复；
- 便携模式同目录 `KeyboardLock.ini` 优先级覆盖逻辑。

### 1.4 `tests\AluRenderTests.cs`（含 `--export-png` 视觉审查导出）
- 更新后几何校验（确认无 `ALU-01` 残留像素、无英文状态副标残留、LED 灯珠居中且外环金属灯座完整、拉丝纹理像素方差处于合理金属光泽区间）；
- **圆角抗锯齿与零方角溢出测试**：采样 `MainSlot`、`WinSlot`、`SliderBay`、`Footer Keycap Well` 四个圆角外侧角点像素，验证其严格等于外层宿主背景色（彻底证明 `g.SetClip` 方角溢出现象已 100% 根除）；
- 局部重绘与全量重绘逐像素 **0 差异**；
- `100%` / `125%` / `150%` / `200%` DPI 渲染与命中测试正常；
- OSD 胶囊（`AutoHide` 展开态与 `PinnedWhileLocked` 迷你态）`Format32bppPArgb` 四角透明区域 `Alpha == 0` 且圆角边缘呈平滑半透明过渡（`0 < Alpha < 255`）；
- 动画插值曲线边界与单调性验证（`t=0`, `t=0.5`, `t=1.0` 收敛准确且静置时 `IsAnimating == false`）。

---

## 2. 第二层：多轮模拟用户暴力混沌测试（`tests\StressSoakTests.cs`）

1. **暴力按键风暴（Chaos Key Storm — 1,000,000 次事件）**：
   - 使用确定性伪随机种子驱动 **100 万次**模拟按键流：
     - 混合快速连击修饰键（`LCtrl`/`RCtrl`/`LAlt`/`RAlt`/`LShift`/`LWin`/`AltGr`）；
     - 模拟双设备同时狂敲（内置键盘高频乱按 + 外接键盘正常连续打字）；
     - 周期性注入 `49.7 天` (`uint.MaxValue`) 回绕时间跳跃、超过 5s 的 UAC 丢 `KEYUP` 场景、错误/半截盲打口令、`VK_F24` 心跳流、动态切换 4 种 `LockMode`；
   - **强制校验不变量**：
     - 每次测试轮结束松开全部按键或触发超时清理后，系统视角的修饰键计数（放行 `Down` 总数 vs 放行 `Up` 总数）**100% 匹配，0 卡键**；
     - 锁态下任何非法按键与盲打口令字符 **0 泄漏**给被锁定通道；
     - 100 万次事件总耗时与平均单次耗时输出报告（目标 `< 1μs/event`），GC Gen0/Gen1/Gen2 增长近零。
2. **UI 与 120fps 动画暴力折腾（UI & Animation Chaos）**：
   - 连续执行 **5,000 次**高速状态切换（`Unlocked <-> Locked <-> Unavailable`），穿插滑块拖拽中途松手/反向拉回、`PressMainButton` 高频按放；
   - 连续渲染 **10,000 帧** 120fps 动画（覆盖主面板静态缓存复用、动态叠层重绘、OSD 胶囊动态刷新）；
   - 连续执行 **500 次** `Hide()`（销毁大型离屏缓存）↔ `Show()`（重建静态层）与 `100% ↔ 125% ↔ 150% ↔ 200%` DPI 跳变。
   - 输出单帧平均耗时与 `p95` / `p99` 耗时报告，必须满足 `p95 <= 4.0ms`（在 `8.33ms` 120fps 帧预算内留足 50%+ 余量）。

---

## 3. 第三层：7 天（168 小时）等效加速长期运行稳定性压测（`--soak-7d`）

在真实世界中让一台机器连跑 7 天才交稿不现实，因此构建**时间加速 + 资源全真分配**的 7 天等效高强度驻留压测（`tests\StressSoakTests.cs --soak-7d`），将完整 **168 小时（604,800 秒）** 的高频后台驻留生命周期浓缩在数分钟真刀真枪的 Win32 资源循环中跑完：

### 3.1 7 天加速工作负载清单（按天分桶打印采样日志 Day 1 ~ Day 7）
模拟每天 24 小时高强度使用，累计 7 天至少包含：
- **20,160+ 次** `VK_F24` 自检探针构建、吞吐与心跳自愈模拟（含周期性模拟钩子被系统静默摘除 → 自动检测超时 → 触发恢复重建流程）；
- **1,400+ 次** 完整加锁/解锁状态机与 UI 切换周期；
- **1,400+ 次** 真实 `AluOsdPainter` 离屏 32bpp DIB 创建、`UpdateLayeredWindow` 等效 Win32 `CreateCompatibleDC` / `GetHbitmap` / `SelectObject` / `DeleteObject` / `DeleteDC` 全链路句柄操作（覆盖 `AutoHide` 展开/收起与 `PinnedWhileLocked` 呼吸帧）；
- **210+ 次** 模拟休眠唤醒、锁屏切换清理 `ResetHeld()` 与热插拔设备列表刷新；
- **210+ 次** 托盘隐身释放静态缓存（`DisposeCache`）+ 唤醒重建缓存循环；
- **100,000+ 帧** 间歇 120fps 滑块/按键/胶囊缓动绘制。

### 3.2 实时 Win32 资源探针采样（禁止手写估算，必须调真实系统 API）
在预热结束建立 Baseline，随后每完成模拟 1 天（Day 1 至 Day 7），先执行一次 `GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();`，然后采集真实进程指标：
- `GetGuiResources(Process.GetCurrentProcess().Handle, 0 /* GR_GDIOBJECTS */)` -> GDI 句柄数
- `GetGuiResources(Process.GetCurrentProcess().Handle, 1 /* GR_USEROBJECTS */)` -> USER 句柄数
- `Process.HandleCount` -> 内核句柄数
- `Process.PrivateMemorySize64` -> 私有提交内存（MB）
- `GC.GetTotalMemory(true)` -> 托管堆字节数（MB）

### 3.3 硬性定稿门禁（一票否决）
| 验收指标 | 硬性通过标准 | 说明 |
| :--- | :--- | :--- |
| **GDI 句柄净增长** (Baseline → Day 7) | **`== 0`** | 哪怕净增 1 个 GDI 对象立即判 FAIL |
| **USER 句柄净增长** (Baseline → Day 7) | **`== 0`** | 哪怕净增 1 个 USER 对象立即判 FAIL |
| **托管堆净增长** (Full GC 后 Day 1 → Day 7) | **`< 2.0%`**（且趋势平直） | 排查事件未注销/静态集合缓存膨胀 |
| **私有内存稳态漂移** (Day 1 → Day 7) | **`< 5.0%`** | 排查非托管内存/HGLOBAL 泄漏 |
| **120fps 帧绘制耗时 `p95`** | **`<= 4.0 ms`** | 保障 120Hz 高刷屏下绝不掉帧 |
| **托盘隐身常驻工作集实测** | **记录前后对比并压至最低** | 验证释放离线缓存后后台极低占用 |
| **连续全绿复验** | **连续 2 轮全绿** | 最终代码冻结后必须连跑 2 轮完整构建+单测+暴力+7天压测无任何失败或警告 |
