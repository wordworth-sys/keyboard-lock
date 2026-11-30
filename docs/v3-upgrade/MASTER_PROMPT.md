# KeyboardLock v3.0 — Zcode + Flash 高并发全自动开发总控指令书

> **适用引擎**：Zcode（Flash 模型，高并发多 Agent 协同，不计 Token 成本，追求代码质量、视觉质感与稳定性极致）  
> **目标仓库**：`e:\AgentWorkspace\projects\keyboard-lock`  
> **基线版本**：`v2.1.3`（`.NET Framework 4.8` / 纯 GDI+ 自绘 / 零外部运行时依赖单文件 EXE / 零注册表写入承诺）

---

## 0. 不可违背的工程红线与仓库基线

### 0.1 仓库现有核心结构
在动手前必须熟悉以下真实文件路径与职责：
- **构建与工程文件**：
  - `build.ps1`：`csc.exe /nologo /target:winexe /platform:x64 /codepage:65001 /optimize+ /warn:4 /warnaserror+`，**仅引用 `/r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll`**。
  - `KeyboardLock.csproj`：`net48`、`<LangVersion>5</LangVersion>`、`<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`。
  - `src\app.manifest`、`src\AssemblyInfo.cs`、`.gitignore`。
- **核心逻辑与窗体**：
  - `src\KeyFilter.cs`：纯托管按键状态机（热路径零堆分配，配对放行/吞掉状态机）。
  - `src\KeyboardHook.cs`：独立高优先级专用后台线程 `WH_KEYBOARD_LL` 全局低层键盘钩子。
  - `src\KeyboardLock.cs`：`KeyboardLockForm` 主窗体、系统托盘 `NotifyIcon`、`SystemEvents` 监听、`Program.Main` 单实例互斥锁。
  - `src\AutoStart.cs`：启动文件夹 `.lnk` 快捷方式自启与自愈（严守不写注册表原则）。
- **GDI+ 自绘面板体系**：
  - `src\AluPanelView.cs`、`src\AluPanelRenderer.cs`
  - `src\alu\AluPanelState.cs`、`AluMetrics.cs`、`AluPalette.cs`、`AluFonts.cs`、`AluSurface.cs`、`AluText.cs`
  - `src\alu\AluChassisPainter.cs`、`AluTitleBarPainter.cs`、`AluSliderBayPainter.cs`、`AluStatusPainter.cs`、`AluMainButtonPainter.cs`、`AluFooterPainter.cs`
- **现有测试体系**：
  - `tests\run-tests.ps1`、`tests\KeyFilterTests.cs`（24 项状态机测试）、`tests\AluRenderTests.cs`（4 项离屏渲染回归测试）。

### 0.2 C# 5 严格语法黑名单（Flash 最易踩坑红线）
`csc.exe`（.NET 4.x 内置编译器）与 `KeyboardLock.csproj` 均锁定 **C# 5** 且开启 **`/warn:4 /warnaserror+`**。**严禁**使用任何 C# 6+ 语法特性，违者必编译失败：
1. 禁止字符串插值 `$""` —— 一律使用 `string.Concat`、`+` 或 `string.Format`。
2. 禁止空条件运算符 `?.` 与 `?[]` —— 一律显式判空 `if (obj != null)`。
3. 禁止 `nameof(...)` —— 一律使用字符串常量。
4. 禁止 `out var x` / `out int x` 内联声明 —— 一律在调用前独立声明 `int x;`。
5. 禁止成员表达式体 `=>`（属性/方法/构造/析构/索引器均禁用 `=>`，仅 Lambda `x => ...` 或匿名方法 `delegate` 允许）。
6. 禁止自动属性初始化器 `public int X { get; set; } = 1;` 与只读自动属性 `{ get; }` —— 一律使用 `private readonly` 字段或构造函数赋值。
7. 禁止局部函数（方法体内嵌套 `void Helper() {}`）、`using static`、值元组 `(int a, int b)`、模式匹配 `is Type x`、`switch` 表达式、目标类型 `new()`、文件作用域命名空间 `namespace Foo;`、`init`/`record`/`required`。
8. **程序集引用约束**：为了保持 `build.ps1` 零额外依赖编译通过，主代码避免引入未在 `build.ps1` 引用的 `System.Core.dll`（即避免 `using System.Linq;`），全部核心逻辑只使用 `System`、`System.Collections.Generic`、`System.Drawing`、`System.Windows.Forms`、`System.IO`、`System.Threading`、`System.Diagnostics`、`System.Runtime.InteropServices`。
9. **唯一构建验收标准**：每次代码修改后，以下两条构建命令必须**全部 0 警告 0 错误通过**：
   - `powershell -ExecutionPolicy Bypass -File .\build.ps1`
   - `dotnet build .\KeyboardLock.csproj -c Release`

### 0.3 反偷懒与零作弊铁律
- **禁止占位符**：严禁出现 `// TODO`、`// placeholder`、`NotImplementedException`、空实现或跳过测试。
- **禁止篡改既有红线**：严禁写注册表；严禁引入 WebView2 或任何第三方 NuGet 运行时依赖；严禁在钩子热路径 `HookCallback` / `KeyFilter.Process` 中产生堆内存分配或阻塞 UI。
- **禁止放水测试**：严禁删除或弱化已有 24+4 项测试断言；若测试失败必须定位并修复根因。
- **证据先于结论**：未在当前修改后亲眼运行编译与测试并核对完整标准输出，严禁声称「通过」「完成」「零警告」。

---

## 1. Phase 0 — Zcode 插件与 Skill 探查安装（开工第一步）

在修改任何源码之前，必须先完成本阶段环境增强：
1. 检查当前 Zcode 运行环境已加载的工具、Plugins 与 Skills，以及可安装插件/Skill 目录。
2. 重点搜寻并优先安装/激活以下类别的插件或 Skill（若 Zcode 环境提供）：
   - **UI / 前端设计审美与视觉评审类**（如 `frontend-design` 或同类设计指南 Skill）；
   - **C# / .NET 代码审查、静态分析或性能诊断类**；
   - **系统化调试、TDD 与完成前校验类**（如 `systematic-debugging`、`test-driven-development`、`verification-before-completion`）；
   - **图像读取 / 截图视觉评审能力**（用于 Sprint 3 & 4 离屏截图自审）。
3. 将已安装/已启用的插件与 Skill 名称如实登记到 `docs/v3-upgrade/PROGRESS.md` 的「Phase 0 插件与 Skill 清单」中。
4. **防卡死兜底**：若当前 Zcode 运行权限受限、无插件市场网络、或需要人工交互确认安装而无法自动完成，**不要死等**：立即在 `PROGRESS.md` 如实记录原因，直接基于仓库内详尽的自包含规范文件 `docs/v3-upgrade/UI_DESIGN_SPEC.md` 与 `docs/v3-upgrade/TEST_AND_SOAK_SPEC.md` 进入 Sprint 1。

---

## 2. 高并发三权分立协同协议（Flash 多 Agent 流水线）

充分利用 Flash 高并发能力与充足 Token 预算，**每个 Sprint 严格执行「开发 → 独立红队审查 → 独立测试/视觉验收」三权分立**：

1. **并发开发 Agent（Builder Pool）**：
   - 将互不重叠的文件拆分给多个并发 Builder Agent 同步编写（例如：配置模块 `AppSettings.cs`、设备识别 `RawDeviceManager.cs`、单元测试文件并行开发）。
   - 严禁两个 Agent 同时修改同一个 `.cs` 文件，由主控协调统一接线。
2. **独立红队审查 Agent（Red-Team Auditor）**：
   - 使用独立上下文阅读 Builder 产出的源码，重点核查：
     - C# 5 语法违规项与 `/warn:4` 潜在告警；
     - Win32 P/Invoke 结构体 x64 内存布局、非托管内存释放、GDI/USER 句柄配对释放；
     - 跨线程竞态（Hook 线程 ↔ UI 线程 ↔ 探针/热插拔事件）；
     - 异常逃逸防护（回调线程任何异常不得穿透至 OS 导致进程崩溃）；
     - 反偷懒核查（是否存在未接线功能、伪实现或硬编码绕过）。
3. **测试与视觉验收 Agent（QA & Visual Critic）**：
   - 运行 `.\build.ps1`、`dotnet build .\KeyboardLock.csproj -c Release` 与 `.\tests\run-tests.ps1`。
   - 在 Sprint 3/4 中导出全状态离屏 PNG 快照，**亲自读图逐项对照 `UI_DESIGN_SPEC.md` 挑刺，至少驱动 2~3 轮精修**直至光影、圆角、键帽与排版无可挑剔。
4. **强制 Checkpoint 机制（防中断丢进度）**：
   - 每完成一个 Sprint 且所有门禁全绿，立刻更新 `docs/v3-upgrade/PROGRESS.md`（记录实测数据、耗时、内存、句柄数、测试通过数）并执行一次语义清晰的 `git commit`（注意：`.gitignore` 或清理临时 `tests\snapshots\` PNG，不把垃圾临时文件提交进主干）。

---

## 3. 持久化便携配置体系（`src\AppSettings.cs`）

为支撑用户自定义盲打口令、自定义键盘锁定模式、以及 OSD 锁定驻留模式，同时**严格恪守「绝不写注册表」承诺**，新增 `src\AppSettings.cs`：

1. **存储路径优先级**：
   - 便携模式：若 `KeyboardLock.exe` 同目录下已存在 `KeyboardLock.ini`，则读写同目录 `KeyboardLock.ini`；
   - 默认模式：读写 `%LocalAppData%\KeyboardLock\config.ini`。
2. **原子写入与容错解析**：
   - 使用简洁清晰的 UTF-8 `key=value` 格式（无需引入 `System.Web.Extensions` 或 JSON 解析器）。
   - 写入时先写 `.tmp` 临时文件再替换覆盖，防止掉电/强杀损坏配置；文件不存在或格式损坏时安全回退默认值，不弹崩溃框。
3. **配置项清单**：
   - `UnlockPassphrase`：默认 `"unlock"`。校验规则：仅允许 `4~16` 位 ASCII 字母或数字（`A-Z`/`a-z`/`0-9`），保存前自动转小写；非法值回退 `"unlock"`。
   - `LockMode`：枚举 `Auto` | `BuiltInOnly` | `AllKeyboards` | `ExternalOnly`，默认 **`Auto`**。
     - 当 `LockMode == Auto` 时：**只要检测到同时存在内置键盘与外接键盘，实际生效锁范围自动选择 `BuiltInOnly`（「仅锁内置键盘」）**；若未检测到内置键盘（如纯外接键盘台式机），自动回退为 `AllKeyboards`（「锁定全部键盘」）。
     - 用户可在托盘菜单随时显式覆盖为「只锁内置键盘」「锁定全部键盘」「只锁外接键盘」或恢复「智能自动」。
   - `OsdMode`：枚举 `AutoHide` | `PinnedWhileLocked`，默认 **`AutoHide`**。
     - `AutoHide`：加锁/解锁/自愈/切模式时屏幕顶部滑出提示 2.2s 后自动收回，锁定期间鼠标移至屏幕顶部居中热区可唤醒点击解锁；
     - `PinnedWhileLocked`：锁定期间屏幕顶部优雅常驻迷你拟物胶囊，随时一键点击解锁，解锁后滑出消失。
4. **UI 交互入口**：
   - 托盘右键菜单新增：
     - `锁定范围` 子菜单（`智能自动 (默认：有外接时仅锁内置)` / `仅锁内置键盘` / `锁定全部键盘` / `仅锁外接键盘`，外加底部一行不可点击的只读状态项实时显示设备识别结果，如 `设备：内置 1 · 外接 1`）；
     - `顶部悬浮胶囊` 子菜单（`自动收起 (2.2秒)` / `锁定时常驻顶部`）；
     - `设置紧急盲打口令...`（弹出干净的原生输入对话框，提示当前口令与规则 `4~16 位英文或数字`，确认后立即校验、保存并热更新到 `KeyFilter`，无需重启）。

---

## 4. 六个 Sprint 详细开发与验收规范

### Sprint 1：核心防护加固与无鼠标应急
**目标**：解决钩子被 Windows 静默摘除后“假锁”隐患，并提供不依赖快捷键和鼠标的纯盲打应急解锁。

1. **`VK_F24` 闭环心跳自检（`src\KeyboardHook.cs`）**：
   - 在专用的 `KeyboardHook` 线程或受控守护定时器上，周期性向自身钩子发送闭环探针：
     - 频率：锁定时每 **15 秒**一次，未锁定时每 **60 秒**一次；并在 `PowerModes.Resume` 恢复及 `SessionUnlock` 后立即触发一次。
     - 实现：调用 Win32 `SendInput` 发送虚拟键 `VK_F24`（`0x87`），附加专属 `dwExtraInfo` 魔数标记（例如 `new IntPtr(unchecked((int)0x4B4C5F50))` 即 `"KL_P"`；注意 x64 下 `INPUT` 联合体必须完整包含 `MOUSEINPUT`、`KEYBDINPUT`、`HARDWAREINPUT`，确保 `Marshal.SizeOf(typeof(INPUT)) == 40` 在 x64 与 `28` 在 x86 完全正确）。发送一对或单次 `KEYDOWN`+`KEYUP` 探针。
     - `HookCallback` 识别到 `vk == 0x87` 且 `dwExtraInfo == ProbeMagic` 时：**立即刷新原子时间戳 `lastProbeAckTick` 并返回 `(IntPtr)1` 彻底吞掉**（无论当前是否锁定，绝对不泄漏给任何前台软件或破坏 `KeyFilter` 状态）。
     - 若发送探针后超过 **300ms** 未收到闭环回执（且系统不处于安全桌面/锁屏拦截窗口），判定系统已静默摘除低层钩子：自动触发 `Reinstall` 自愈恢复钩子，记录自愈计数，并通知主窗体刷新状态与 OSD 提示（若自愈失败，立即清除锁定标志防止假锁死）。
2. **`KeyFilter` 可配置盲打口令解锁（`src\KeyFilter.cs`）**：
   - 新增线程安全（`Volatile` 发布不可变 `byte[]` VK 序列）的口令配置接口 `SetPassphrase(string passphrase)`。
   - **触发铁律**：
     - 仅在 `locked == true` 时启用盲打口令检测（未锁定时正常打字包含 `unlock` 绝不触发误锁！）；
     - 仅响应物理键首次 `KEYDOWN`（`isUp == false` 且非自动重复 `Get(held, slot)`）；
     - 连续两键之间间隔超过 **1500ms**（用 `unchecked(time - lastPassTime) > 1500u` 防 49.7 天回绕），进度自动归零并重新以当前键尝试首字符匹配；
     - 支持**前缀重叠回退**（例如口令为 `unlock`，用户多按了一次首字母打出 `uunlock` 时，第二个 `u` 不能浪费，应精确保持进度在 `1` 而非 `0`，通用 KMP/回退前缀匹配保证任意自定义口令如 `aabb` 打出 `aaabb` 也能正确解锁！）；
     - 支持常见虚拟键映射：`A-Z` -> `0x41..0x5A`，`0-9` -> `0x30..0x39`（同时兼容主键盘数字键 `0x30..0x39` 与小键盘 `VK_NUMPAD0..9` `0x60..0x69` 映射为对应数字，方便笔记本无/有小键盘盲打！）；
     - 匹配到口令最后一个字符时：将当前键记入 `swallowed`，进度清零，返回 `ToggleLock`（`Unlock`），确保口令最后一个键的 `KEYUP` 也完全被吞掉，**绝不泄漏任何字符给前台**；
     - `ResetHeld()` 或解锁完成时清空口令输入进度。
3. **Sprint 1 验收门禁**：
   - 更新 `tests\KeyFilterTests.cs`：保留全部 **24 项旧测试**，新增 **≥10 项测试**（默认 `unlock` 盲打解锁、未锁定时打 `unlock` 不误锁、超时 `>1500ms` 重置、自动重复不推进口令、前缀重叠 `uunlock` / `aaabb`、小键盘数字口令、错误按键精确回退、动态热更新自定义口令、`VK_F24` 探针不干扰状态机与按键对等）。
   - `.\build.ps1`、`dotnet build`、`.\tests\run-tests.ps1` 全绿 0 警告。

---

### Sprint 2：双层输入混合分流（核心杀手级特性）
**目标**：解决 `WH_KEYBOARD_LL` 无法区分物理键盘硬件来源的 Win32 限制，精准实现「**自动/只锁内置/全锁/只锁外接**」四种策略。

1. **步骤 1（并发 Builder）：编写 `src\RawDeviceManager.cs`（设备枚举、祖先树分类与热插拔追踪）**
   - 使用 `GetRawInputDeviceList` + `GetRawInputDeviceInfoW`（`RIDI_DEVICENAME`、`RIDI_DEVICEINFO`）枚举所有 `RIM_TYPEKEYBOARD` 设备。
   - 通过 `CfgMgr32.dll`（`CM_Locate_DevNodeW`、`CM_Get_Parent`、`CM_Get_Device_IDW`）从设备接口路径提取 Device Instance ID 并向上追溯祖先节点，识别真实总线类型：
     - **内置键盘（`BuiltIn`）判定规则**：
       - PS/2 传统笔记本键盘：Instance ID 或路径含 `ACPI\PNP03`、`PNP0303`、`i8042prt`；
       - 内置 I2C / ACPI / Intel / Surface / 厂商内置 HID 键盘：设备路径或祖先链包含 `ACPI\`、`HID\MSFT0001`、`HID\INT`、`HID\ITE`、`HID\SYNA`、`HID\ELAN`，且祖先链中**不含** `USB\`、`BTHENUM`、`BTHLEDEVICE`、`BTH\`、`ROOT\RDP_KBD`；
       - 特殊兜底：部分现代轻薄本自带键盘走内部固定 USB 接口或无法解析父节点时，提供清晰、安全的分类日志与托盘手动切换全锁/只锁内/只锁外能力。
     - **外接键盘（`External`）判定规则**：
       - 祖先链或路径包含 `USB\`、`HID\VID_`（挂载于 USB 集线器之下）、`BTHENUM`、`BTHLEDEVICE`、`BTH\` 等蓝牙/USB 外设标识；
       - 虚拟/远程桌面键盘（`ROOT\RDP_KBD`、`VID_0000` 等）单独标记为 `Virtual`（默认与外接同等待遇或受 `AllKeyboards` 控制，不可当作笔记本内置键盘）。
   - **可单元测试纯函数**：将路径与祖先树分类逻辑抽离为公开内部纯函数：
     `internal static RawKeyboardKind ClassifyDevice(string rawDeviceName, string[] ancestorDeviceIds, int keyboardType, int keyboardSubType)`
     便于在无物理外接设备的情况下完成全面单元测试！
   - 维护当前设备拓扑快照：`BuiltInCount`、`ExternalCount`、`HasBuiltIn`、`HasExternal`、线程安全只读映射（`hDevice IntPtr` -> `RawKeyboardKind`），支持增量热插拔刷新与变更事件。

2. **步骤 2（独立红队审查）：核查分类逻辑、x64 P/Invoke 与 C# 5 规范**
   - 重点审计：`GetRawInputDeviceInfo` 字符串长度计算（Unicode 字符数 vs 字节数！）、`CM_Locate_DevNodeW` 路径标准化（`\\?\HID#...#{guid}` 转 `HID\...`）、`Marshal.AllocHGlobal` 严格在 `finally` 释放、零 C# 6+ 语法、零警告。

3. **步骤 3（集成接力）：将 `WM_INPUT` 接入 `KeyboardHook` 专用后台线程并接线托盘/主界面**
   - **专用线程内联消息窗**：在 `KeyboardHook.cs` 专用高优先级后台线程启动时，注册轻量化窗口类并创建 `HWND_MESSAGE`（`CreateWindowEx` parent=`new IntPtr(-3)`）纯消息隐藏窗体（窗口过程委托用静态字段持有防止 GC 回收），调用 `RegisterRawInputDevices` 注册键盘 Raw Input（`usUsagePage = 0x01`, `usUsage = 0x06`, `dwFlags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY`, `hwndTarget = rawHwnd`）。线程退出前严格注销设备并 `DestroyWindow` + `UnregisterClass`。
   - **热路径零分配关联（`HookCallback` + `WM_INPUT` 环形队列）**：
     - 预分配固定 `byte[128]` 缓存区（仅在线程初始化时分配一次）与容量为 32 的固定 struct 环形队列 `RawEventSlot[]`（包含 `VKey`、`MakeCode`、`IsUp`、`Kind`、`TimestampMs`）。
     - 每次进入 `HookCallback` 时，先检查 `LLKHF_INJECTED`（软件模拟按键，若带 `ProbeMagic` 则是自我心跳；其余注入键按策略处理），同时用非阻塞 `PeekMessage(out msg, rawHwnd, WM_INPUT, WM_INPUT, PM_REMOVE)` 排空已入队到消息窗体的 `WM_INPUT` 包并写入环形队列（绝对不阻塞、0 堆分配！）；收到 `WM_INPUT_DEVICE_CHANGE`（`0x00FE`）则在消息循环或非阻塞标记下触发设备表刷新。
     - 从环形队列最近匹配窗口（如 40ms 内）查找匹配 `(MakeCode/VKey, IsUp)` 的记录得到 `RawKeyboardKind`。
   - **混合分流与防卡键保护**：
     - 根据当前生效 `LockScope`（`BuiltInOnly` / `AllKeyboards` / `ExternalOnly`）判断本次按键是否属于「被锁目标设备」；
     - **无论当前锁定范围是哪一种，`Ctrl+Alt+U` 快捷键在任意物理键盘上均有效**（防止用户只锁内置或只锁外接时意外把快捷键自己屏蔽了）；
     - 盲打口令在当前处于锁定态的键盘上生效；
     - **跨设备混合按键不卡键保护**：按 `KeyFilter` 的每键 `passed` / `swallowed` 追踪表，若用户在外接键盘（放行）按着 `Shift` 同时误触内置键盘（吞掉），内置键盘吞掉的键绝不影响外接键盘 `Shift` 的配对 `KEYUP`；若用户在锁定中途切换锁定范围，已经 `passed` 的键其 `KEYUP` 依然保证配对放行。
   - **自动模式与 UI 同步**：
     - 当配置为 `Auto` 且检测到 `HasBuiltIn && HasExternal` 时，自动进入 `BuiltInOnly`；若拔掉全部外接键盘，自动平滑切换为 `AllKeyboards` 并通过 OSD 胶囊简短提示。
     - 主窗体与托盘菜单实时反映当前模式（例如托盘悬停文本与 OSD 标签显示「已锁定 · 仅锁内置」或「已锁定 · 全部键盘」）。

4. **Sprint 2 验收门禁**：
   - 新增 `tests\RawDeviceManagerTests.cs`（≥15 项设备树分类与热插拔拓扑策略测试）；
   - 扩展 `tests\KeyFilterTests.cs`（双键盘交叉按键、跨设备修饰键无残留、`BuiltInOnly` / `ExternalOnly` / `AllKeyboards` 分流切换、注入键区分测试）；
   - 集成到 `tests\run-tests.ps1`，全绿 0 警告。

---

### Sprint 3：纯自绘 GDI+ 拟物浮动胶囊 HUD（OSD）
**目标**：提供优雅、不抢焦点、自适应多屏高 DPI、支持双模式切换的屏幕顶部拟物指示胶囊。

1. **DPI 感知升级（`src\app.manifest`）**：
   - 升级清单加入 `<dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>` 并保留旧版 `<dpiAware>true/pm</dpiAware>` 兼容性。
2. **零焦点分层窗口（`src\AluOsdForm.cs` + `src\alu\AluOsdPainter.cs`）**：
   - 继承 `Form`，设置 `FormBorderStyle = FormBorderStyle.None`、`ShowInTaskbar = false`、`StartPosition = FormStartPosition.Manual`、`ShowWithoutActivation => true`。
   - `CreateParams` 强制包含 `WS_EX_LAYERED (0x00080000)`、`WS_EX_NOACTIVATE (0x08000000)`、`WS_EX_TOPMOST (0x00000008)`、`WS_EX_TOOLWINDOW (0x00000080)`。
   - `WndProc` 拦截 `WM_MOUSEACTIVATE (0x0021)` 返回 `(IntPtr)3 (MA_NOACTIVATE)`；任何显示/更新使用 `SetWindowPos(..., SWP_NOACTIVATE)`，**100% 绝对不抢占前台窗口焦点**（即使用户正在全屏游戏、记事本或 IDE 打字，OSD 出现和点击均不让前台失焦或弹出任务栏图标）。
   - 使用 `UpdateLayeredWindow` + 32bpp 预乘 Alpha DIB（`PixelFormat.Format32bppPArgb`，创建兼容 DC + `GetHbitmap(Color.FromArgb(0))` + `SelectObject` + 严格 `try/finally` `DeleteObject`/`DeleteDC`/`ReleaseDC`），实现真正丝滑的抗锯齿圆角、半透明外阴影与早年苹果金属高光玻璃胶囊。
3. **支持两种锁定期间显示模式**：
   - **模式 A：`AutoHide`（默认，自动收起模式）**：
     - 加锁 / 解锁 / 锁定模式切换 / 钩子自愈时，从**当前鼠标所在显示器**（`Screen.FromPoint(Cursor.Position)` + `GetDpiForMonitor` 分屏 DPI 换算）顶部工作区居中以物理阻尼缓动优雅滑出；
     - 默认停留 **2.2 秒**后优雅平滑收起；
     - 鼠标悬停在胶囊上时自动暂停倒计时，移开后继续；
     - 点击胶囊上的拟物解锁/切换按钮，直接触发解锁/切换锁定状态；
     - **顶部边缘热区唤出**：当处于锁定状态且胶囊已收起时，使用低开销仅在锁定时激活的轻量级指针监测（如低频/仅鼠标移动靠近顶部热区检测，静止时不唤醒 CPU），当光标移入当前屏幕顶部居中热区（如距顶边 ≤ 4px、水平居中胶囊宽度范围内）时，立即优雅滑出胶囊供鼠标一键点击解锁。
   - **模式 B：`PinnedWhileLocked`（锁定时常驻顶部模式）**：
     - 锁定期间，胶囊变为更紧凑低遮挡的迷你金属胶囊，优雅常驻停靠在屏幕顶部居中位置（带微弱呼吸宝石红 LED + 精炼中文状态如 `已锁定 · 仅锁内置` + 一键解锁按钮）；
     - 一旦解锁（无论是热键、口令、托盘、主窗还是点击胶囊本身），显示简短解锁反馈或平滑上滑收起。
4. **Sprint 3 验收门禁**：
   - 新增 OSD 渲染与每像素 Alpha 边界透明度回归测试至 `tests\AluRenderTests.cs`；
   - 验证多屏异构 DPI 坐标计算纯函数与 0 GDI/USER 句柄泄漏；全绿 0 警告。

---

### Sprint 4：苹果早期 iOS 拟物风 × CNC 铝合金主界面深度重塑
**必须完整读取并严格执行 `docs/v3-upgrade/UI_DESIGN_SPEC.md` 中的每一项设计规范与 Token！**

核心改造要求：
1. **界面去噪与文案精简**：
   - **彻底删除 `ALU-01` 铭牌**；
   - **彻底删除** 状态窗内冗余的 `UNLOCKED` / `LOCKED` / `HOOK FAILED` 英文副标，改为居中醒目、克制精致的中文主态 +（仅在双层分流或特殊状态时）简洁清晰的副说明（如 `仅锁内置` / `仅锁外接` / `请检查安全软件`）；
   - 标题栏只保留居中蚀刻金属字体 `键盘锁` 与右上角精致的苹果早期硬件凹槽双键（最小化 / 藏入托盘）。
2. **光影与抗锯齿渲染管线彻底重写（根除所有方角外溢与锯齿）**：
   - 重构 `src\alu\AluSurface.cs`：淘汰基于 `g.SetClip(GraphicsPath)`（GDI+ 区域裁剪无抗锯齿）叠矩形画内阴影与压边的粗糙做法；改用**32bpp 预乘 Alpha 离屏遮罩合成（或精确矢量路径内缩描边与渐变画刷）**，确保每一个圆角（主按钮槽、状态窗、滑块、窗口按钮、页脚键帽）**100% 抗锯齿圆润，绝无方角溢出或毛边**。
   - 植入**程序化 CNC 阳极氧化拉丝铝微纹理**（水平方向微弱随机扫描线拉丝，按 DPI 生成并缓存），叠加苹果早期 iOS 6 / Unibody MacBook Pro 经典冷银金属漫反射高光。
   - 重构**深邃玻璃状态窗 + 宝石级 LED**：将生硬直切的反光替换为自然柔和的斜向玻璃镀膜反光与精密车削金属灯座、三层通透径向玻璃灯珠、柔和呼吸光晕。
   - 重构**物理机械滑块（点击 + 拖拽真交互）**：在 `AluPanelView.cs` 与 `AluSliderBayPainter.cs` 中实现鼠标按下拖动滑块实时跟随、释放过半阈值吸附切换、未过半回弹，以及点击后 120fps 阻尼滑行。
   - 重构**页脚 MacBook 孤岛键帽（`Ctrl` + `Alt` + `U`）**：彻底重写 `AluFooterPainter.cs`，重建柔和键槽内阴影、清晰圆润的两段式键帽斜面、`+` 号与文字视觉基线对齐，同时在旁边优雅展示当前生效模式或精炼提示（保留 `关闭窗口后仍在托盘运行` 或简洁状态提示，绝不拥挤碰撞）。
3. **多轮离屏截图自我批评与打磨闭环**：
   - 扩展 `tests\AluRenderTests.cs --export-png`，一键渲染导出：
     - `100% DPI` 与 `150% DPI` 的「未锁定」「已锁定（红键）」「仅锁内置」「不可用」「主按钮悬停」「主按钮按下」「滑块中间动画帧」「OSD 自动收起胶囊」「OSD 常驻迷你胶囊」全套 PNG；
   - 由视觉验收 Agent **亲自查看生成的 PNG 图片**，对照 `UI_DESIGN_SPEC.md` 的 12 项审美清单挑刺，**强制完成至少 2~3 轮实质性视觉精修迭代**，直到截图中找不到任何一处毛边、锯齿、不自然光影或生硬色块。

---

### Sprint 5：顶级代码质量、极低内存占用与 120fps 丝滑动画审计
1. **120fps 高精度自适应动画引擎（`src\alu\AluAnimator.cs`）**：
   - 基于 `System.Diagnostics.Stopwatch` 时间戳的帧时间无关插值（Cubic Ease-Out + 轻阻尼过冲，滑块/按钮按压/悬停淡入淡出/OSD 滑出与淡入淡出/呼吸 LED）。
   - **120fps 精确节拍**：支持 **120fps（~8.33ms 帧间隔）**，并尊重 `SystemInformation.ClientAreaAnimation`；**仅在动画处于活动状态时**通过 `winmm.dll` `timeBeginPeriod(1)` 申请 1ms 系统时钟精度（或在当前支持更高刷新率时平滑匹配），**动画一停止立刻调用 `timeEndPeriod(1)` 并停止 Timer——静止待机时 0% CPU 占用！**
2. **分层离屏缓存渲染架构（`AluPanelRenderer.cs`）**：
   - **Static Cache Layer**：拉丝铝合金机身 + 标题栏底板 + 凹槽外框 + 主键槽 + 页脚静态部分按当前 DPI 预渲染为一张 `Bitmap` 缓存（仅在 DPI / 尺寸改变时生成一次）。
   - **Dynamic Overlay Layer**：120fps 动画帧仅从缓存 `DrawImageUnscaled` 拷贝底图并重绘动态区域（滑块、LED 光晕、主键状态、悬停按钮），单帧绘制时间控制在 **< 1.5ms**，几乎零临时 GDI 对象与堆内存分配。
3. **托盘常驻极低内存瘦身策略**：
   - 当主窗口隐藏入托盘（`Hide()` / 关闭到托盘）时：
     - 立即释放主面板的大型离屏静态缓存 `Bitmap` 与临时动画缓冲区，停止所有 UI 动画计时器；
     - 在非高频场景下（如藏入托盘 500ms 后）温和调用一次 `SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1))` 交还闲置物理内存页，并确保下一次 `ShowFromTray()` 毫秒级无感重建缓存与首帧绘制。
   - **严禁损害功能与延迟**：绝不释放 `KeyboardHook`、`RawDeviceManager` 缓存或托盘图标资源。
4. **全仓库顶级代码质量审查**：
   - 核查所有类/方法的单一职责与可读性，清理任何冗余代码；
   - 核查全部 `IDisposable` 与 Win32 非托管资源（`HHOOK`、`HWND`、`HBITMAP`、`HDC`、`HRGN`、`Font`、`Brush`、`Pen`、`GraphicsPath`、`Icon`）是否 100% 确定性释放；
   - 核查 `HookCallback` / `WM_INPUT` 解析 / 动画帧绘制是否真正做到热路径零/极微堆分配。

---

### Sprint 6：多轮暴力测试、7 天长期稳定性等效压测与最终定稿
**必须完整读取并严格执行 `docs/v3-upgrade/TEST_AND_SOAK_SPEC.md`！**

1. **构建并运行暴力混沌测试与 7 天等效加速长稳压测（`tests\StressSoakTests.cs`）**：
   - 严禁触碰真实桌面键盘流或阻塞真实用户环境——全部在受控隔离状态机、独立测试线程、离屏 GDI+ 位图与可验证内存窗口句柄中执行。
   - 运行 **100 万次**随机键码/双设备交叉/时间戳回绕/UAC 丢包/盲打口令混沌压测；
   - 运行 **5,000 次**高频锁/解切换、滑块中途打断、120fps 连续动画帧压测与多 DPI 跳变测试；
   - 运行 **7 天（168 小时）加速长稳测试**（模拟 ≥20,160 次 `VK_F24` 探针、≥1,400 次锁/解与 OSD 分层窗口生命周期、≥200 次睡眠唤醒/热插拔/托盘内存修剪循环）。
2. **硬性定稿门禁（全部满足方可通过）**：
   - Day 1 → Day 7 **GDI 对象净增长 = 0**；
   - Day 1 → Day 7 **USER 对象净增长 = 0**；
   - Day 1 → Day 7 托管堆（Full GC 后）净增长 **< 2%**；
   - `PrivateMemorySize64` 稳定期漂移 **< 5%**；
   - 120fps 动画渲染 p95 耗时 **≤ 4.0ms**（远低于 8.33ms 预算）；
   - 修复任何暴露出的瑕疵后，必须**连续通过至少 2 轮完整全量回归 + 暴力测试 + 7 天长稳测试**。
3. **版本收口与发布校验**：
   - 更新 `src\AssemblyInfo.cs` 与 `src\app.manifest` 版本号至 `3.0.0.0`；
   - 更新 `README.md` 反映 v3.0 全新特性（双层外接放行、盲打口令与自定义配置、VK_F24 自检、双模式悬浮胶囊、早年苹果拟物铝合金界面与 120fps 动画）；
   - 清理临时测试 PNG 快照文件，保留干净源码与 `tests/` 自动化测试集；
   - 最终跑通 `.\build.ps1`、`dotnet build -c Release`、`.\tests\run-tests.ps1` 并确认 `dist\KeyboardLock.exe` 成功产出且 `git status` 干净整洁，记录最终数据到 `docs/v3-upgrade/PROGRESS.md` 并完成最终提交。
