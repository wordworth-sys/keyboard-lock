# KeyboardLock v3.1.0 — 路线 A（双后端内核真分流 + 绿色全锁兜底）与悬浮胶囊修复开发规范

> **目标仓库**：`E:\AgentWorkspace\projects\keyboard-lock`（开发全程严禁修改 `E:\AgentWorkspace\_shared`，仅在全部门禁通过收尾后才同步最终 `dist\KeyboardLock.exe`）  
> **开发基线**：`v3.0.1`（`HEAD` 已清理 `README.md` 对外介绍）  
> **核心目标**：彻底解决 Windows 下「内置锁定还能打字、外接锁定反而打不了字」的底层输入管线缺陷（路线 A），并修复顶部悬浮胶囊「键盘输入已放行」文字溢出、锁定/未锁定胶囊宽度不统一问题。

---

## 0. 工程红线与断线恢复纪律

1. **C# 5 严格语法与双构建零警告**：
   - 严禁任何 C# 6+ 语法（`$""`、`?.`、`?[]`、`nameof`、`out var`、成员 `=>`、局部函数、属性初始化器、值元组等）。
   - `build.ps1` 与 `tests\run-tests.ps1` 只引用 `System.dll`、`System.Drawing.dll`、`System.Windows.Forms.dll`（禁用 `System.Linq`），固定 `/platform:x64 /warn:4 /warnaserror+`。
   - **重要联动提醒**：新增 `src\InterceptionBackend.cs` 后，务必同步将其加入 `tests\run-tests.ps1` 中引用了 `KeyboardHook.cs` 的测试编译命令行（如 `ProbeWatchdogTests`、`HookIntegrationTests` 等）以及 `tests\run-stress.ps1`（如需要），避免 `csc.exe` 报错缺符号；`build.ps1` 与 `KeyboardLock.csproj` 会自动收集 `src\*.cs`。
   - `powershell -ExecutionPolicy Bypass -File .\build.ps1` 与 `dotnet build .\KeyboardLock.csproj -c Release` 必须**均 0 警告 0 错误**。
2. **既有工程铁律**：
   - 绝不写注册表（便携配置读写 `KeyboardLock.ini` 或 `%LocalAppData%\KeyboardLock\config.ini`，自启仅维护「启动」文件夹 `.lnk`）。
   - 热路径（按键决策回调、120fps 重绘帧）**零堆分配、零无界容器增长**。
   - 零 GDI / USER 句柄泄漏；**严禁对圆角部件使用 `g.SetClip(...)`**。
   - 严禁绕过 UAC/驱动签名/系统权限；所有驱动安装均通过用户主动运行辅助脚本或官方已签名发行包完成。
3. **README 对外视角保护**：
   - `README.md` 已重写为面向外部用户的产品说明，**严禁再写回任何内部开发黑话**（如 `方案A/B/C`、`Sprint`、`红队`、`门禁`、`Zcode`、`补间收敛`）。
   - v3.1.0 收尾时仅更新 `README.md` 的版本号、驱动启用说明（诚实说明免驱动与 Interception 双后端区别）、必要截图，以及新增一条面向用户的 `v3.1.0` 更新日志。
4. **反漏改与断点恢复**：
   - 每个里程碑完成后更新 `docs\v3-upgrade\PROGRESS.md` 并独立 commit；会话中断恢复时先读 `docs\v3-upgrade\PROGRESS.md` + `git status -sb` + `git log -n 5` 精确续跑。
   - 终审提交前必须检查完整 `git diff`，逐条核对本规范每一项已真实落盘并实测通过。

---

## 一、故障根因回顾（为什么 v3.0.1 内置/外接表现相反）

1. **Windows 输入管线顺序不可逆**：
   - 物理按键进入系统后，Windows **先同步回调 `WH_KEYBOARD_LL`** 低级键盘钩子，**只有钩子放行之后**才会投递 `WM_INPUT` 原始设备消息到窗口队列（钩子返回 `1` 时系统根本不生成 `WM_INPUT`）。
   - 实机已验证：`RawDeviceManager` 对本机双键盘识别完全正常（自带键盘 `ACPI\HPQ8002\4&263F72BB&0` → `BuiltIn`；外接蓝牙键盘 `HID\{00001812-0000-1000-8000-00805F9B34FB}_...` → `External`），界面三段药丸映射也无误。
   - 但 `HookCallback` 调用 `DrainRawInput()` 时新按键的 `WM_INPUT` 尚未投递（加上修饰键 `RAWKEYBOARD.VKey` 通用码与钩子左右码不一致），导致正常打字几乎全部落回 `RawKeyboardKind.Unknown`。
2. **`Unknown` 回退造成对称反转**：
   - `LockPolicy.ShouldBlock` 把 `Unknown` 视作 `External`（`isExternal = true`）：
     - 选「内置（`BuiltInOnly`）」→ `!isExternal == false` → 内置键盘直接**放行**；
     - 选「外接（`ExternalOnly`）」→ `isExternal == true` → 连笔记本内置键盘都被当外接**拦死**。
3. **本机设备管理器热禁用不可行**：
   - 实测本机两块键盘 `CM_Get_DevNode_Status` 均返回 `DN_DISABLEABLE=False`，不能通过 SetupAPI 免重启热禁用设备。
   - 因此 **路线 A（Interception 内核过滤驱动真分流 + 无驱动自动降级「全部键盘」并如实提示）** 是唯一兼顾单文件绿色运行与真硬件分流的可靠方案。

---

## 二、路线 A 开发规范：双后端输入架构

### 2.1 清理失效的 `WM_INPUT` 按键时序匹配代码
- **`src\RawDeviceManager.cs`**：
  - 删除 `RawEventRing` 类（它在 `WH_KEYBOARD_LL` 之前无法匹配按键，属于已证伪路径）。
  - 保留并加固硬件枚举与分类能力（`Refresh()`、`EnumerateKeyboards()`、`NormalizeDevicePath()`、`ClassifyDevice()`、`GetSnapshot()`、计数属性与 `TopologyChanged` 事件）。
  - 在 `ClassifyDevice` 中补充蓝牙 LE GATT HID 服务前缀匹配（以防无祖先或浅祖先链场景）：
    - `HID\{00001812-` 直接归类为 `LockPolicy.RawKeyboardKind.External`。
  - **新增纯函数 `ClassifyHardwareId(string hardwareId, DeviceInfo[] snapshot)`**：
    1. 将 `interception_get_hardware_id` 返回的字符串做规范化（`NormalizeDevicePath` + 去尾部空白）。
    2. 若 `snapshot != null`，优先在快照中匹配：
       - 若 `info.InstanceId` 以规范化后的 `hardwareId` 为前缀（忽略大小写），或两者同为 BLE `{00001812-` 且含同一 `VID_xxxx&PID_xxxx`（或同设备地址段），或含同一 `VID_xxxx&PID_xxxx` 且存在明确对应关系（注意区分内置 `HID\MSFT` / `HID\INT` / `HID\ITE` / `HID\SYNA` / `HID\ELAN` / `HID\ALPS`），直接复用 `info.Kind`（继承完整的 `CfgMgr32` 祖先链判断）。
    3. 未在快照中直接命中前缀时，回退调用 `ClassifyDevice(hardwareId, null, 0, 0)`：
       - 对 PS/2 笔记本键盘（如 `ACPI\HPQ8002`、`ACPI\PNP0303`、`i8042prt`）和内置 I2C 键盘（`HID\MSFT...`、`HID\ELAN...` 等）可直接命中 `BuiltIn`；
       - 对 USB / 蓝牙外接键盘（`USB\...`、`BTH...`、`HID\VID_xxxx...`、`HID\{00001812-...`）可直接命中 `External`。
- **`src\KeyboardHook.cs`**：
  - 删除 `rawRing`、`DrainRawInput`、`HandleRawInput`、`ResolveKind`、`ResolveEventKind`、`lastKindByScan`、`lastKindTick`、`lastKindSeen` 以及测试桩 `SeedScanFallbackForTest` / `ClearScanFallbackForTest`。
  - 消息窗仅用于接收热插拔设备变更通知（注册 `RIDEV_DEVNOTIFY`，不注册后台 `RIDEV_INPUTSINK` 键盘数据包，或收到任何无关消息一律交还 `DefWindowProcW`）。在无驱动模式下，`WH_KEYBOARD_LL` 只做 **全部键盘** 锁定（与 `VK_F24` 闭环心跳自检），不再对单个事件猜测设备来源。

### 2.2 新增 `src\InterceptionBackend.cs`（动态加载 + 内核分流主循环）
1. **动态加载 `interception.dll`（绝不用静态 `[DllImport("interception.dll")]`）**：
   - 若使用静态 `[DllImport("interception.dll")]` 虽延迟加载但在无驱动机器上容易因误调或工具链依赖影响绿色单文件体验；请使用 `kernel32.dll` 的 `LoadLibraryW`、`FreeLibrary`、`GetProcAddress` 动态探测并绑定 `CallingConvention.Cdecl` 委托。
   - **查找顺序**：
     1. `Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "interception.dll")`
     2. `Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyboardLock", "interception.dll")`
     3. `"interception.dll"`（允许从系统路径/PATH 加载，仅当已存在于环境变量路径）
   - 若 DLL 不存在、加载失败、`IntPtr.Size != 8`（本程序构建为 `/platform:x64`，仅加载 x64 `interception.dll`）、或任一必需符号缺失、或 `interception_create_context()` 返回 `IntPtr.Zero`（内核驱动尚未安装/尚未重启生效），则**干净释放并返回 `false`**，由上层无缝退回免驱动 `WH_KEYBOARD_LL`。
2. **严格 x64 C ABI 结构体与函数签名**：
   ```csharp
   // interception.h 键盘按键包：8 字节
   [StructLayout(LayoutKind.Sequential)]
   internal struct InterceptionKeyStroke
   {
       public ushort Code;       // Scan code (MakeCode)
       public ushort State;      // Flags: UP=0x01, E0=0x02, E1=0x04
       public uint Information;  // ExtraInformation
   }

   // interception.h 鼠标包：20 字节（union 占位保持与原生 ABI 严格一致）
   [StructLayout(LayoutKind.Sequential)]
   internal struct InterceptionMouseStroke
   {
       public ushort State;
       public ushort Flags;
       public short Rolling;
       public int X;
       public int Y;
       public uint Information;
   }

   [StructLayout(LayoutKind.Explicit)]
   internal struct InterceptionStroke
   {
       [FieldOffset(0)] public InterceptionKeyStroke Key;
       [FieldOffset(0)] public InterceptionMouseStroke Mouse;
   }
   ```
   - 常量：
     - `INTERCEPTION_MAX_KEYBOARD = 10`（设备 ID `1..10` 为键盘，`11..20` 为鼠标）
     - `INTERCEPTION_FILTER_KEY_ALL = 0xFFFF`
     - `INTERCEPTION_KEY_UP = 0x01`
     - `INTERCEPTION_KEY_E0 = 0x02`
     - `INTERCEPTION_KEY_E1 = 0x04`
   - 必需原生函数（全部 `CallingConvention.Cdecl`）：
     - `IntPtr interception_create_context()`
     - `void interception_destroy_context(IntPtr context)`
     - `void interception_set_filter(IntPtr context, IntPtr predicate, ushort filter)`
     - `int interception_wait_with_timeout(IntPtr context, uint milliseconds)`（签名 `InterceptionDevice interception_wait_with_timeout(InterceptionContext, unsigned long)`，x64 Windows 上 C `unsigned long` 为 32 位 `uint`！）
     - `int interception_receive(IntPtr context, int device, ref InterceptionStroke stroke, uint nstroke)`
     - `int interception_send(IntPtr context, int device, ref InterceptionStroke stroke, uint nstroke)`
     - `uint interception_get_hardware_id(IntPtr context, int device, IntPtr hardwareIdBuffer, uint bufferSizeBytes)`
   - **关键细节**：
     - 断言 `Marshal.SizeOf(typeof(InterceptionStroke)) == 20` 与 `Marshal.SizeOf(typeof(InterceptionKeyStroke)) == 8`。
     - 谓词委托 `[UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int PredicateProc(int device);` 存入静态只读字段防止 GC，`device >= 1 && device <= 10 ? 1 : 0`（**绝不过滤鼠标 `11..20`**）。
     - `interception_get_hardware_id` 的第 4 参数单位为**字节数**！在钩子线程启动时一次性 `Marshal.AllocHGlobal(1024)` 预分配缓冲区（`finally` 中释放），循环热路径零堆分配；按返回值字节数截断并在首个 `\0` 处转为 `string`。
3. **专用高优后台线程 & 无卡死退出 & 异常保底**：
   - 使用 `ThreadPriority.Highest`、`IsBackground = true` 的专用线程运行：
     - `interception_wait_with_timeout(context, 50)` 等待按键（50ms 超时轮询 `stopRequested`），使得 `Stop()` / 退出 / 睡眠重装时**≤50ms 即可退出并调用 `interception_destroy_context(context)`**，绝不阻塞窗口退出。
   - **设备类别缓存**：维护固定长度数组 `LockPolicy.RawKeyboardKind[11]`（索引 `1..10`）和 `bool[11] cached`；线程启动与 `NotifyTopologyChanged()` 时清标志延迟刷新，热路径首次见到某设备 ID 查一次 `interception_get_hardware_id` + `RawDeviceManager.ClassifyHardwareId(hwId, snapshot)` 并缓存，之后直接 O(1) 数组索引。
4. **扫描码 → 虚拟键映射与安全直通规则**：
   - **新增公开可单测纯函数 `MapScanToVk(ushort code, ushort state, Func<uint, IntPtr, uint> mapVsc)`（或默认调用 `MapVirtualKeyExW(vsc, MAPVK_VSC_TO_VK_EX, GetKeyboardLayout(0))`）**：
     - 若 `(state & INTERCEPTION_KEY_E1) != 0`：Pause/Break 系列不误判成 Ctrl（`0x1D` 不映射为 `VK_LCONTROL`）。
     - 若 `(state & INTERCEPTION_KEY_E0) != 0`：
       - `0x1D` → `VK_RCONTROL` (`0xA3`)
       - `0x38` → `VK_RMENU` (`0xA5`)
       - `0x5B` → `VK_LWIN` (`0x5B`)
       - `0x5C` → `VK_RWIN` (`0x5C`)
       - `0x5D` → `VK_APPS` (`0x5D`)
       - `0x53` → `VK_DELETE` (`0x2E`)
       - `0x1C` → `VK_RETURN` (`0x0D`)
       - `0x35` → `VK_DIVIDE` (`0x6F`)
       - 其余扩展键尝试 `mapVsc((uint)(0xE000u | code))`（方向键/Home/End/PgUp/PgDn/Ins 等）。
     - 常规键（无 `E0/E1`）：
       - `0x1D` → `VK_LCONTROL` (`0xA2`)
       - `0x38` → `VK_LMENU` (`0xA4`)
       - `0x2A` → `VK_LSHIFT` (`0xA0`)
       - `0x36` → `VK_RSHIFT` (`0xA1`)
       - 其余走 `mapVsc(code)`（正确区分 A-Z / 0-9 / U / 小键盘数字 `0x60..0x69` 等，`Ctrl+Alt+U` 与盲打口令 `unlock` 在 Interception 模式下同样生效）。
   - **安全铁律 1 — `Ctrl+Alt+Del` 强制放行**：
     - Interception 运行在内核键盘层、位于 Winlogon SAS 之前，若锁住全部/某块键盘后把 `Del` 也吞掉，用户将无法按 `Ctrl+Alt+Del`！
     - 因此提供纯函数判定并在主循环里强制执行：当 `Ctrl` 与 `Alt` 按住且本次按键为 `Delete`（`E0 + 0x53` 或小键盘 `0x53`）或任意带 `Ctrl+Alt+Delete` 组合时，**必须直接调用 `interception_send` 放行，绝不吞掉**！
   - **安全铁律 2 — 决策异常兜底放行**：
     - 收到 stroke 后，把 `(filter + send)` 包在 `try / catch` 中；若决策逻辑抛出任何意外异常，立即调用 `interception_send(context, device, ref stroke, 1)` 放行，绝不因为异常导致按键卡死。
   - **与 `KeyFilter` 对接**：
     - `isUp = (stroke.Key.State & INTERCEPTION_KEY_UP) != 0`
     - `int scanForFilter = stroke.Key.Code | ((stroke.Key.State & INTERCEPTION_KEY_E0) != 0 ? 0x100 : 0)`
     - 调用 `filter.Process(vk, scanForFilter, isUp, unchecked((uint)Environment.TickCount), IsLocked, kind, CurrentScope)`：
       - `KeyFilter.Pass` → 调用 `interception_send` 放行；
       - `KeyFilter.Block` → 不调用 `interception_send`（内核包直接消费吞掉，系统与任何 UWP/游戏/RawInput 进程均完全收不到此键）；
       - `KeyFilter.ToggleLock` → 调 `Toggle()`、`RaiseHotkeyToggled()`，且不调用 `interception_send`。

### 2.3 双后端协调器 (`src\KeyboardHook.cs`)
- 新增枚举：
  ```csharp
  internal enum InputBackendKind
  {
      None = 0,
      LowLevelHook = 1,
      Interception = 2
  }
  ```
- 公开只读状态属性：
  - `public static InputBackendKind ActiveBackend { get; }`
  - `public static bool IsPerDeviceRoutingAvailable { get { return ActiveBackend == InputBackendKind.Interception; } }`
- 启动顺序 `KeyboardHook.Start(out int win32Error)`：
  1. 先尝试 `InterceptionBackend.TryStart(...)`：若成功（内核驱动 + x64 `interception.dll` 就绪），设 `ActiveBackend = InputBackendKind.Interception`，**不再额外叠加 `WH_KEYBOARD_LL` 和 `VK_F24` 定时器**（Interception 由自己专职内核循环阻塞接收，不受 `LowLevelHooksTimeout` 静默摘除影响；仍保留线程 `IsAlive` 看护）。
  2. 若 `InterceptionBackend.TryStart` 返回 `false`，透明回退启动原有 `WH_KEYBOARD_LL`（保留 `VK_F24` 闭环探针与自愈重装），`ActiveBackend = InputBackendKind.LowLevelHook`。
  3. 仅在两者都启动失败时返回 `false`。
- `Stop()` / `Reinstall()` / `ResetHeldState()` / `SetPassphrase()` / `SetLocked()` 统一对当前激活后端生效：
  - `Stop()` 必须先置 `lockedFlag = 0` 并干净停止对应后端线程（若正在用 Interception 则销毁 context；若正在用 `WH_KEYBOARD_LL` 则 `UnhookWindowsHookEx`）。
  - `OnDeviceListChanged()` 通知 `InterceptionBackend.InvalidateDeviceKinds()` 以便下次按键/刷新即时重载硬件分类缓存。

### 2.4 诚实的 UI 分流态、托盘提示与驱动引导（杜绝一切假锁）
1. **`KeyboardLockForm.ApplyScope()` (`src\KeyboardLock.cs`)**：
   - 若 `!KeyboardHook.IsPerDeviceRoutingAvailable`（当前为无驱动 `WH_KEYBOARD_LL` 模式）：
     - **无论配置中保存的 `AppSettings.LockMode` 是什么，实际传给 `KeyboardHook.SetScope(...)` 必须强制为 `LockPolicy.LockScope.AllKeyboards`**！（但不要覆盖用户在 INI 里保存的偏好 `AppSettings.LockMode`，等装完驱动重启后可自动生效。）
   - 若 `KeyboardHook.IsPerDeviceRoutingAvailable` 为 `true`：按 `RawDeviceManager.ResolveEffectiveScope(AppSettings.LockMode)` 发布真实范围。
2. **三段药丸禁用态与引导弹窗 (`AluMetrics` / `AluPalette` / `AluScopeBarPainter` / `AluPanelRenderer` / `AluPanelView` / `KeyboardLock.cs`)**：
   - 在 `AluPanelView` 与 `AluPanelRenderer` 新增 `bool PerDeviceSupported`（渲染器默认 `true` 以便现有 288×308 UI 测试继续覆盖三段激活态；窗体绑定时赋值 `panelView.PerDeviceSupported = KeyboardHook.IsPerDeviceRoutingAvailable`）。
   - 当 `PerDeviceSupported == false` 时：
     - 实际作用域为 `AllKeyboards`，中段「**全部**」呈正常选中下沉态 + 绿/红发光状态点；
     - 左段「**内置**」与右段「**外接**」改为明显的**弱化不可分流外观**（柔和磨砂灰调 + 较低对比度文字色 `#8A93A0`，悬停时仅微弱提示不可直选、不再显示高对比度可切换悬浮反馈）；
     - 用户点击「内置」或「外接」时：**不改变 `Scope`**，改为触发 `PerDeviceGuideRequested` 事件，在 `KeyboardLockForm` 弹出清晰对话框（不崩溃、不抢锁）：
       - 清楚告知：当前为**免驱动绿色模式**，因 Windows 低级钩子本身不区分物理键盘来源，仅支持锁定全部键盘；若需要「只锁笔记本自带键盘 / 只锁外接键盘」，需安装开源签名内核过滤驱动 **Interception** 并将 64 位 `interception.dll` 放到程序同目录（或 `%LocalAppData%\KeyboardLock\`），安装后需重启电脑一次生效。
       - 提供按钮：可一键打开官方 Release 页面（`https://github.com/oblitum/Interception/releases`）或关闭弹窗。
3. **托盘菜单 (`KeyboardLock.cs`)**：
   - `BuildDeviceStatus()`：
     - `!hookAvailable` → `"模式：键盘保护不可用"`
     - `!KeyboardHook.IsPerDeviceRoutingAvailable` → `"模式：免驱动单文件（仅支持全部键盘）"`
     - 驱动就绪时 → `"驱动分流就绪 · 内置 " + ... + " · 外接 " + ... + " → " + LockPolicy.ScopeLabel(...)`
   - 无驱动时，托盘「锁定范围」子菜单中 `智能自动 / 仅锁内置键盘 / 仅锁外接键盘` 均标明 `（需安装 Interception 驱动）`（点击即弹出上述引导提示，不制造"已勾选仅锁内置却实际锁全部"的假象）；`锁定全部键盘` 正常勾选生效。
4. **驱动安装辅助脚本 `scripts\install-interception.ps1`**：
   - 新建实用管理员辅助脚本，支持 `-DriverZipDir`（或从常见下载目录/指定目录寻找解压后的 `Interception`）、`-Uninstall`、` -TargetExeDir`（默认 `dist\` 或当前目录）：
     - 检测管理员权限，未提权时给出清晰中文提示命令；
     - 查找 `command line installer\install-interception.exe` 并执行 `/install`（或 `/uninstall`）；
     - 将 `library\x64\interception.dll` 复制到目标 `KeyboardLock.exe` 同目录；
     - 提醒用户**重启电脑一次**让驱动加载完成。

---

## 三、修复顶部悬浮胶囊文字溢出与双态宽度不统一（`src\alu\AluOsdPainter.cs`）

### 3.1 截图实锤的问题根因
对比未锁定与已锁定胶囊（见 `src\alu\AluOsdPainter.cs` L66-74、L249-299）：
1. **绿色文字溢出灰色标签药丸**：`ExpandedWidth` 为 `272f`，未锁定时 `tag = "键盘输入已放行"`（7 个字，约 72dp）加上 `24dp` 左右内边距后总宽 ~96dp，超出 `available` 后 `tagWidth` 被硬夹紧到约 `79dp`；随后 `tagTextRect` 又再减 `24f * scale` 内边距，只剩 ~55dp 却搭配 `AluTextAlign.Left` 与 `StringFormatFlags.NoClip`，导致绿色文字**右冲出灰色标签框并逼近右侧按钮**。
2. **未锁定 / 已锁定内部状态徽章宽度不一致**：`tagWidth` 完全按文本测量动态伸长，导致「已锁定 `[仅锁内置]`」（4 字）很短、「未锁定 `[键盘输入已放行]`」（7 字）很长，每次锁/解切换时内部药丸条宽度剧烈跳变，破坏视觉秩序。

### 3.2 修复规格（`src\alu\AluOsdPainter.cs`）
1. **统一外胶囊展开尺寸**：
   - `ExpandedWidth = 296f`、`ExpandedHeight = 44f`（未锁定、已锁定、钩子异常三种状态展开后外尺寸严格相同）。
2. **统一「未锁定 / 已锁定」主标题槽位 + 固定宽度的状态小药丸（完全对称）**：
   - `mainSlotWidth = Math.Max(AluText.MeasureWidth(g, "未锁定", fonts.Main, 0f), AluText.MeasureWidth(g, "已锁定", fonts.Main, 0f)) + 2f * scale`
   - `tagLeft = textLeft + mainSlotWidth + 7f * scale`（未锁定与已锁定状态下的小药丸起点 `X` **像素级对齐一致**）
   - 固定状态小药丸宽度 `FixedTagWidth = 88f * scale`、`tagHeight = 18f * scale`：
     - **未锁定**文案由 `"键盘输入已放行"`（7 字）精炼为 **`"键盘已放行"`**（5 字），与 `"仅锁内置"` / `"全部键盘"` / `"仅锁外接"`（4 字）节奏统一。
     - `tagRect = new RectangleF(tagLeft, capsule.Top + (capsule.Height - tagHeight) / 2f, FixedTagWidth, tagHeight)`。
     - 小药丸内文字使用 `AluTextAlign.Center` 在整块 `tagRect` 内水平垂直居中绘制（**不再额外减去 `24f * scale` 后强行 `NoClip` 左对齐溢出**）。
     - 在 10px 字体下，「键盘已放行」实测宽约 52~56dp，放进 88dp 固定药丸内左右各有 ≥16dp 舒展留白；四字标签约 42~45dp，左右各有 ≥21dp 留白；药丸右边缘与右侧按钮（「点击解锁」/「重新锁定」，左边缘在 `296 - 90 = 206dp`）之间仍有 ≥20dp 干净间距！
   - **异常态（`!model.HookAvailable`）**：主文 `"钩子异常"`、标签 `"检查安全软件"`（此时右侧按钮不绘制，`available` 有 240+dp），`tagWidth` 取 `Math.Min(textLeft + available - tagLeft, Math.Max(FixedTagWidth, AluText.MeasureWidth(g, tag, fonts.Tag, 0f) + 24f * scale))` 并同样居中绘制，确保不超胶囊边界。
3. **导出几何测量辅助函数（供自动化门禁断言）**：
   - 新增纯函数 `internal static RectangleF ComputeTagBounds(Graphics g, AluOsdModel model, float scale, AluOsdFonts fonts)`（或内部共享布局计算结构），让 `AluRenderTests` 能直接校验任何状态和 DPI 下文字都不会越出 `tagRect`。

---

## 四、测试、视觉验收、压测与同步收口（全部通过方可定稿）

1. **新增 / 更新测试**：
   - `tests\RawDeviceManagerTests.cs`：
     - 保留 R1–R16 分类与策略测试，新增对 `HID\{00001812-` 裸路径以及 `ClassifyHardwareId`（包含真机样本 `ACPI\HPQ8002`、复合 USB 继承快照、`HID\{00001812-...}` BLE 继承与回退）测试，移除已废弃的 `RawEventRing` 时序队列用例。
   - 新增或合并 `InterceptionBackend` 纯逻辑单元测试（写入独立 `tests\InterceptionTests.cs` 并接入 `tests\run-tests.ps1`，或纳入测试套件）：
     - 验证 `InterceptionKeyStroke` (`8 B`) / `InterceptionMouseStroke` (`20 B`) / `InterceptionStroke` (`20 B`) x64 ABI 结构体尺寸与字段偏移；
     - 验证 `MapScanToVk`（`LControl`/`RControl`/`LAlt`/`RAlt`/`LWin`/`RWin`/`Delete`/`E1`/A-Z/0-9/`U`）；
     - 验证 `Ctrl+Alt+Del` 强制直通判定（即使全锁或外接锁定时也返回放行）；
     - 验证无驱动时加载返回 `false`、强制回退 `LockScope.AllKeyboards`。
   - `tests\AluRenderTests.cs`（同时在 100% 和 150% DPI 验证）：
     - 校验 **未锁定 vs 已锁定** 的 `BitmapSize`、`CapsuleBounds` 和 `ComputeTagBounds` 严格相等（位置与宽度完全一致）；
     - 校验所有状态（未锁定、已锁定-仅锁内置/全部键盘/仅锁外接、钩子异常）的 `AluText.MeasureWidth(g, tag, fonts.Tag, 0f) + 12f * scale <= tagRect.Width`（绝对不溢出）；
     - 校验 `tagRect.Right + 6f * scale <= ButtonBounds(false, scale).Left`（不碰按钮）；
     - 新增 `PerDeviceSupported = false` 时药丸「内置/外接」显式禁用态像素与点击/非激活逻辑校验。
2. **强制真看图视觉验收**：
   - 运行 `.\tests\run-tests.ps1 -ExportPng tests\snapshots` 导出 100%/150% 主面板（含 `PerDeviceSupported=true/false`）及 `osd-auto-unlocked-light.png`、`osd-auto-locked-light.png`、`osd-auto-locked-dark.png`、`osd-mini-locked-dark.png` 等全套 PNG。
   - **必须使用视觉读图工具亲自看图**确认：
     - 绿色 `"键盘已放行"` 完全居于灰色标签框内部且左右留白宽松；
     - 未锁定胶囊与已锁定胶囊外宽完全一致、内部状态小药丸宽度与横坐标完全一致；
     - 无驱动模式下「内置 / 外接」禁用态一眼可辨且「全部」清晰突出。
   - 更新 `assets\screenshot.png` 与 `assets\screenshot-locked.png`（确认清理临时 `tests\snapshots\`，不要提交临时快照）。
3. **版本升级、构建与连续压测**：
   - 将 `src\AssemblyInfo.cs` 与 `src\app.manifest` 版本号升至 **`3.1.0.0`**。
   - `powershell -ExecutionPolicy Bypass -File .\build.ps1` → **0 警告 0 错误**。
   - `dotnet build .\KeyboardLock.csproj -c Release` → **0 警告 0 错误**。
   - `powershell -ExecutionPolicy Bypass -File .\tests\run-tests.ps1` → **全部测试组全绿**。
   - 连续 **2 轮** `powershell -ExecutionPolicy Bypass -File .\tests\run-stress.ps1 --all` → GDI/USER `0/0`、堆/私有内存无泄漏、动画 p95 `<= 4.0ms`。
4. **文档、桌面同步与提交**：
   - 更新 `docs\v3-upgrade\PROGRESS.md` 记录 v3.1.0 全部实测证据；
   - 按规则温和更新 `README.md` 版本号、Interception 驱动可选说明与 `v3.1.0` 更新日志（保持纯正对外语言，零内部黑话）；
   - 停止旧桌面进程后同步 `dist\KeyboardLock.exe` 到 `E:\AgentWorkspace\_shared\tools\keyboardlock\KeyboardLock.exe`，核对文件版本 `3.1.0.0` 与 SHA256 一致；
   - 核对完整 `git diff` 确认全部要点无遗漏后提交 `git commit`。
