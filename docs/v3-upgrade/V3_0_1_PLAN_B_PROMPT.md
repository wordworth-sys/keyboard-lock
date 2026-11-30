# KeyboardLock v3.0.1 — 方案 B 视觉重塑 + 全量缺陷清零开发规范

> **目标仓库**：`E:\AgentWorkspace\projects\keyboard-lock`（严禁修改 `_shared` 副本）  
> **当前基线**：`v3.0.0`（`HEAD 6a9851f`）  
> **视觉目标参考图**：`docs\v3-upgrade\plan-b-reference.jpg`（必须作为最终视觉验收的唯一对照基准）

---

## 0. 工程红线与三权分立纪律

1. **C# 5 严格语法与零警告构建**：
   - 严禁任何 C# 6+ 语法（`$""`、`?.`、`?[]`、`nameof`、`out var`、成员 `=>`、局部函数、属性初始化器、值元组等）；
   - `build.ps1` 只引用 `System.dll`、`System.Drawing.dll`、`System.Windows.Forms.dll`（禁用 `System.Linq`）；
   - `powershell -ExecutionPolicy Bypass -File .\build.ps1` 与 `dotnet build .\KeyboardLock.csproj -c Release` 必须**均 0 警告 0 错误**。
2. **反漏改铁律**：
   - 上一轮终审报告声称已修 `OnLockStateChanged()` 调 `RefreshOsd()`，但实际提交 `746556e` 漏改未写入代码。
   - 本轮提交前，**必须亲眼检查完整 `git diff`** 并逐条核对以下 9 项缺陷 + 方案 B 全项设计已真实落盘，严禁凭记忆汇报「已修复」。
3. **不写注册表 / 热路径零堆分配 / 零 GDI+USER 泄漏**红线不变。

---

## 一、v3.0.1 必须清零的 9 项已检出缺陷（P0 / P1 / P2）

### 1. [P0] `WM_INPUT` 与 `WH_KEYBOARD_LL` 时钟源混用导致 `BuiltInOnly` 真机假锁
- **问题位置**：`src\KeyboardHook.cs`（L943-L993、L1021-L1036）、`src\RawDeviceManager.cs`（L484-L486）
- **根因**：`HandleRawInput` 把 `Environment.TickCount` 写入 `slot.TimestampMs`（`HookCallback` 排空队列时的用户态时间），而 `HookCallback` 传给 `ResolveKind` 的 `time` 是更早的内核态 `KBDLLHOOKSTRUCT.time`。只要前者比后者晚 ≥ 1ms，无符号减法 `unchecked(now - slot.TimestampMs)` 就会回绕成 ~`4294967291 > 40ms`，导致刚到达的 `WM_INPUT` 和 120ms 扫描码兜底全部被误判过期丢弃并回退 `Unknown`——最终在默认 `BuiltInOnly` 下内置键盘完全锁不住。
- **修复要求**：
  - `HandleRawInput` 与 `HookCallback -> ResolveKind` 统一使用同一时钟 `unchecked((uint)Environment.TickCount)`（`KeyFilter.Process` 仍可继续传 `KBDLLHOOKSTRUCT.time` 做 1.5s/5s 键间超时）；
  - `RawEventRing.TryFind` 与 `ResolveKind` 中 `lastKindTick` 的窗口判断改用有符号差值容忍双向偏移：
    ```csharp
    int diff = unchecked((int)(now - slot.TimestampMs));
    if (diff < -window || diff > window)
        continue;
    ```
    （同时保留 49.7 天回绕安全性）。

### 2. [P0] `KeyboardLockForm.OnLockStateChanged()` 漏调 `RefreshOsd()`
- **问题位置**：`src\KeyboardLock.cs`（L735-L757）
- **根因**：快捷键 `Ctrl+Alt+U`、盲打口令 `unlock`、点击圆盘、点击 OSD 按钮切换锁态全部经由 `OnLockStateChanged()`，但该方法末尾没有调用 `RefreshOsd()`，导致锁定/解锁时顶部胶囊既不滑出、也不刷新/隐藏。
- **修复要求**：在 `OnLockStateChanged()` 更新面板状态后调用 `RefreshOsd();`，并在 `git diff` 中逐一确认所有切锁路径（热键、口令、圆盘、托盘切换、OSD 按钮）都能正确驱动 `RefreshOsd()`。

### 3. [P1] `RawDeviceManager.ReadDeviceInfo()` Win32 结构体初始化与偏移错误
- **问题位置**：`src\RawDeviceManager.cs`（L340-L365）
- **根因**：Win32 `RID_DEVICE_INFO` 真实内存布局为 `cbSize @0`（固定传 `32`，与 `dwType @4` + union `24` 字节匹配）、`dwType @4`、`keyboard.dwType @8`、`keyboard.dwSubType @12`。现代码将 `cbSize` 清为 `0` 且读取 offset `4/8`，导致调用失败或字段错位。
- **修复要求**：写 `Marshal.WriteInt32(buffer, 0, 32);`（并把 `pcbSize` 传 `32` 或 `64`），调用成功后从 offset `8` 读 `keyboardType`、从 offset `12` 读 `keyboardSubType`。

### 4. [P1] `AluPanelView` 120fps 动画局部脏区退化 & 隐藏托盘未停动画通道
- **问题位置**：`src\AluPanelView.cs`（L279-L287、L313-L329）
- **问题**：
  1. `OnAnimatorFrame()` 直接调用无参 `Invalidate()`，导致全板重绘，局部裁剪形同虚设；
  2. `OnVisibleChanged(!Visible)` 只停了 `breathTimer` 和 `ChannelLedBreath`，未收敛/停止仍在跑的悬停/按压通道，导致藏入托盘后 `AluAnimator` 继续以 8ms 定时器空跑并延迟归还 `timeEndPeriod(1)`。
- **修复要求**：
  - `OnAnimatorFrame()` 只对当帧实际发生数值变化的区域分别 `Invalidate(dirtyRect)`（主圆盘区 / 范围拨钮区 / 窗口控制区）；
  - `OnVisibleChanged(!Visible)` 时立刻将所有活动动画通道 `SetImmediate` 到各自目标值并确保 `animator.IsAnimating == false`（即时 `timeEndPeriod(1)` 停表）。

### 5. [P1] `AluOsdForm` 已可见时重复触发不更新跨屏坐标与内容
- **问题位置**：`src\AluOsdForm.cs`（L190-L228）
- **根因**：当 `visible == true` 且胶囊形态（展开/迷你）未变时，`SetMode` 与 `EnsureVisible` 均直接 `return`，导致用户把鼠标移到另一块显示器（不同 DPI）后快速切锁时胶囊仍留在旧显示器旧位置；且 `ShowTransient` 在动画关闭时未补调一次 `ComposeAndUpdate()`。
- **修复要求**：在 `ShowTransient` 与 `ShowPersistentMini` 中**无条件调用 `UpdatePlacement()`** 并在最后调用 `ComposeAndUpdate()` 同步最新状态与目标显示器坐标。

### 6. [P2] 软件注入按键区分（`LLKHF_INJECTED`）
- **问题位置**：`src\KeyboardHook.cs`（L1035-L1036）
- **修复要求**：`if ((flags & 0x10) != 0)` 时直接归类为 `LockPolicy.RawKeyboardKind.Virtual`（不走 `DrainRawInput` 或 `120ms` 扫描码兜底），防止第三方 `SendInput` 模拟按键误记成物理内置键盘。（`VK_F24 + ProbeMagic` 已在此之前先行识别吞掉，互不干扰。）

### 7. [P2] 恢复任务管理器正常退出通道
- **问题位置**：`src\KeyboardLock.cs`（L796-L805）
- **修复要求**：恢复 `e.CloseReason == CloseReason.TaskManagerClosing` 允许正常退出并执行 `KeyboardHook.Stop()` 与全部资源清理（仅窗口 `×` 与 `UserClosing` 收进托盘）。

### 8. [P2] `HookIntegrationTests` 跳过状态诚实标识
- **问题位置**：`tests\HookIntegrationTests.cs`
- **修复要求**：若当前会话因无桌面/UIPI 导致 `SendInput` 无法注入，在控制台明确输出 `[SKIP] SendInput blocked in non-interactive session (headless/UIPI)`，避免在报告里混淆成已实测物理回环。

### 9. [P2] 彻底根除圆角外侧矩形高光溢出
- **修复要求**：在方案 B 全部 GDI+ 绘制中**禁止任何 `g.SetClip(RectangleF)` 或 `g.SetClip(GraphicsPath)` 裁剪圆角部件**，所有高光、反射、内阴影与同心圆光环全部沿抗锯齿矢量路径或预乘 Alpha 位图完成。

---

## 二、方案 B 视觉全面重构：「Mac Unibody 同心圆电源键魔方」

**请直接打开并逐像素对照 `docs\v3-upgrade\plan-b-reference.jpg` 执行开发与视觉验收！**

### 2.1 核心设计目标（零文字冗余 + 实体硬件感）
1. **窗口形态与比例**：
   - 设计坐标系由 `400 × 264` 重构为紧凑精密硬件方砖 **`288 × 308 dp`**（圆角 `16dp`，`KeyboardLockForm.ApplyWindowScale` 与 `AluMetrics.DesignWidth/DesignHeight` 同步修改，支持 100% / 125% / 150% / 200% Per-Monitor V2 DPI）。
   - 机身延续 CNC 水平拉丝阳极氧化铝合金质感（顶部柔和漫反射柔光 + 左右包边反光 + 1.5dp 顶部倒角白线 + 1dp 外轮廓）。
2. **标题栏（高 `36dp`）**：
   - 居中蚀刻金属字体 **`键盘锁`**（**永远不变**！绝不再拼接 `· 已锁定`，零复读！）；
   - 右上角嵌入式双键槽（`最小化 -` / `藏入托盘 ×`），风格保持精致圆润（120fps 悬停渐变）。
3. **唯一视觉主角：中央同心圆车削电源拨盘（圆心 `(144dp, 122dp)`）**：
   - **外圈 360° 凹槽光导环**（外凹槽直径 `142dp`，光导环中心直径 `126dp`，环宽 `~6.5dp`）：
     - 先画深邃圆形铣削凹槽（暗底 + 内凹顶阴影 + 底沿 1dp 反光亮弧）；
     - 凹槽内嵌入 360° 柔和导光环（内层高亮灯丝 + 中层饱满色环 + 向外柔和渗透光晕）：
       - **未锁定**：静谧祖母绿光导环（暗绿槽 `#063B28` + 翠绿导光环 `#10B981` + 内细亮弧 `#A7F3D0`）
       - **已锁定**：充满张力的**红宝石 360° 呼吸光导环**（暗红槽 `#450A0A` + 宝石红光环 `#EF4444` + 内亮弧 `#FECACA` + 2.4s 正弦呼吸外溢微光）
       - **钩子不可用**：琥珀色警示环（`#F59E0B`）
   - **内圈同心车削金属大圆键（直径 `114dp`）**：
     - 在 DPI 变化时**离屏预渲染并缓存**（32bpp `Format32bppPArgb` `LockBits` 程序化生成）：
       - **极坐标圆锥形金属反光（Conical Metallic Sheen）**：以圆心为中心，沿角度 `cos(2 * (theta - 45°))` 调制光泽（左上与右下呈现明亮银白镜面反光、右上与左下略沉稳冷银，还原真实车床切削圆盘金属感！）；
       - **同心圆 CD 纹微沟槽**：按距圆心半径 `r` 施以极其细腻的正弦/伪随机同心圆亮度微调（`±2.2%`），零锯齿边缘。
     - **未锁定状态**：
       - 圆键凸起，下方带柔和向下投影 + 顶部 1.5dp 白亮倒角边；
       - 中心居中绘制高精度矢量**开锁图标**（`#343C48`）+ 蚀刻字样 **`点击锁定`**（`13.5dp Bold`，`#38414E` + 1dp 白底蚀刻阴影）；
       - 支持 **120fps 悬停提亮**与**鼠标按压平滑下沉**反馈。
     - **已锁定状态**：
       - 圆键**物理下沉 `2.0dp`**，外围投影收紧，顶部内侧呈现微微凹陷感与一丝暖红边缘漫反射；
       - 中心绘制矢量**闭锁图标**（深酒红炭色 `#4B1416`，锁眼中心嵌入一颗微弱发光的**宝石红点 `#EF4444`**）+ 醒目 **`已锁定`**（`15dp Bold`，`#C8231A` + 柔白底阴影）。
       - 这是全界面**唯一一处**「已锁定」字样！
     - **不可用状态**：暗化圆键 + 居中 `不可用`。
   - **精确圆形命中测试**：`HitTest` 对电源圆盘严格使用圆心距离 `(x - cx)^2 + (y - cy)^2 <= radius^2` 判定，圆外四角透明区不误触！
4. **下方嵌入式三段药丸金属范围拨钮（`x = 20, y = 212, w = 248, h = 34 dp`，全圆角药丸 `radius = 17dp`）**：
   - 外壳为 CNC 铣削凹槽（暗顶边 + 顶部内阴影 + 底部 1.2dp 亮倒角）；
   - 内部均分三段交互区域：**`内置`** | **`全部`** | **`外接`**（对应 `AluHitTarget.ScopeBuiltIn`、`ScopeAll`、`ScopeExternal`）：
     - 高亮**当前实际生效的 `LockScope`**（当配置为 `Auto` 时，外接插上自动亮起 `内置`，拔掉自动亮起 `全部`）；
     - **选中段**：呈**物理下沉凹陷铝键**（略深冷银 `#C4CCD8 -> #E4E9F1` + 顶部与侧面细微内阴影），文字左侧配一颗 `6dp` 发光状态小圆点（未锁定翠绿 `#10B981` / 已锁定宝石红 `#EF4444`），深色粗体文字 `#1D232B`；
     - **未选中段**：呈**凸起缎面银铝键**（`#FCFDFF -> #E7ECF3 -> #D1D8E3`），悬停时柔和提亮，点击后立刻切换对应 `LockMode`（`BuiltInOnly` / `AllKeyboards` / `ExternalOnly`）、写入 `AppSettings`、更新 `KeyboardHook.SetScope` 并同步托盘菜单与 OSD（注：托盘菜单内继续保留「智能自动」选项，点三段拨钮时直接切为对应显式模式并持久化）。
5. **底部居中 MacBook 孤岛键帽（`y = 260, h = 34 dp`）**：
   - **`Ctrl` `+` `Alt` `+` `U`** 三颗精致凹槽键帽**整体水平居中**在面板底部；
   - **移除右侧「托盘后台常驻」等所有多余文字**，还原参考图极简净空的底栏呼吸感！

### 2.2 代码精简与架构清理
- 移除方案 B 不再使用的旧版绘制类（`AluSliderBayPainter.cs`、`AluMainButtonPainter.cs`、`AluStatusPainter.cs`），替换为职责清晰的新模块：
  - `src\alu\AluDialPainter.cs`（同心圆车削金属圆盘 + 360° 光导呼吸环 + 矢量锁芯）
  - `src\alu\AluScopeBarPainter.cs`（三段药丸范围拨钮 + 发光状态点）
- 保持并升级 `AluPanelRenderer` 的静态/动态缓存分离与 `HideToTray()` 缓存释放机制（含圆盘 `normal/locked/unavail` 缓存），托盘隐藏后工作集仍维持极低占用（目标 `< 1.5MB`）。

---

## 三、验证与交稿硬性门禁（全部通过方可提交）

1. **视觉多轮自审（对照 `docs\v3-upgrade\plan-b-reference.jpg`）**：
   - 运行 `.\tests\run-tests.ps1 -ExportPng tests\snapshots` 导出方案 B 的 100% / 150% DPI「未锁定」「已锁定」「悬停」「按下」「不可用」「OSD 展开与迷你胶囊」全套 PNG；
   - **亲自读图**与 `docs\v3-upgrade\plan-b-reference.jpg` 并排比对至少 **2 轮**：确认同心圆车削纹理、360° 光导环、物理下沉 2dp、三段药丸 `内置|全部|外接` 凹陷对比度、居中 `Ctrl+Alt+U` 键帽全部高度还原、零锯齿无瑕疵；
   - 同步更新 `assets\screenshot.png` 与 `assets\screenshot-locked.png` 为方案 B 实拍图（并清理临时 `tests\snapshots\`），同步更新 `README.md` 截图说明与 v3.0.1 说明。
2. **全量测试与回归补强**：
   - `RawDeviceManagerTests`：新增 `slot.TimestampMs > now`（1~20ms 正负时钟差）与 49.7 天回绕匹配测试、更新 `ReadDeviceInfo` 相关断言；
   - `KeyFilterTests`：保留全部 50 项 + 补充 `LLKHF_INJECTED` 归类校验；
   - `AluRenderTests`：重写适配 `288 × 308` 方案 B 几何校验（圆形命中边界内/外测试、三段药丸点击分区测试、圆盘/药丸圆角外零像素溢出、局部重绘 0 像素差异、隐藏立即停表 `IsAnimating == false`）；
   - `PerfBenchTests`、`ResourceLeakTests`、`StressSoakTests` 同步适配 `288 × 308` 尺寸。
3. **版本与连续双轮压测门禁**：
   - 更新 `src\AssemblyInfo.cs` 与 `src\app.manifest` 版本号至 **`3.0.1.0`**；
   - 跑通两套构建 0 警告：`.\build.ps1` + `dotnet build .\KeyboardLock.csproj -c Release`；
   - 跑通 `.\tests\run-tests.ps1` 全部 8 组测试；
   - 连续跑通 **2 轮** `.\tests\run-stress.ps1`（`--all`）：GDI/USER 净增长 `0/0`、堆 `< 2%`、私有内存 `< 5%`、`p95 <= 4.0ms`；
   - 更新 `docs\v3-upgrade\PROGRESS.md`，核对完整 `git diff` 确认 9 项缺陷 + 方案 B 全项落盘后提交最终 commit。
