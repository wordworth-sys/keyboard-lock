# KeyboardLock v3.0 — 升级执行状态账本（Checkpoint Ledger）

> **用途**：记录每个阶段的真实完成态、Git Commit 哈希与实测证据。若 Zcode 会话中断或上下文被压缩，恢复后第一时间读取本文件 + `git status` + `git log -n 5`，从精确断点继续推进，禁止重复已完成工作或凭空编造指标。

---

## 基线状态（Baseline）
- **基准版本**：`v2.1.3`
- **基准 Commit**：`608f739`
- **基准构建**：`.\build.ps1` & `dotnet build`（0 警告）
- **基准测试**：`KeyFilterTests` 24/24 通过；`AluRenderTests` 4/4 通过

---

## Phase 0：Zcode 插件与 Skill 探查日志
- [x] 已检查当前环境已安装插件/Skill 与市场目录
- **已安装 / 启用的插件与 Skill**：
  - `frontend-design`、`interface-design`、`impeccable`：Sprint 4 视觉审美与拟物质感评审依据。
  - `systematic-debugging`、`test-driven-development`、`verification-before-completion`：缺陷定位、测试先行与完成前证据核验。
  - `magpie-vision`（MCP `analyze_image`）：Sprint 3/4 离屏 PNG 亲自看图挑刺。
  - `minimal-prose-discipline`：汇报纪律。
  - C# 静态分析：`csc.exe /warn:4 /warnaserror+` + `dotnet build -c Release`（TreatWarningsAsErrors）已构成零警告硬门禁；另以 `rg` 扫描 C# 6+ 语法与 TODO 占位作为补充门禁。
- **未安装 / 跳过原因（如有）**：
  - 无专门的 C#/.NET 代码审查 Skill 可安装；`dotnet format` 10.0.404 可用，但其内置 CA 分析器面向现代目标框架，对 net48/C# 5 会产生大量与本工程红线无关的规则噪音，且 `TreatWarningsAsErrors` 下易误伤，故不纳入门禁；改用编译器零警告 + 独立红队人工审查 + 语法黑名单扫描。
  - `plugin:image-search:image_search` MCP 连接失败（服务端返回授权错误），但 `magpie-vision` 视觉读图端点独立可用，不阻塞视觉验收。
- **基线实测（2026-11-30）**：`build.ps1` 0 警告 0 错误；`dotnet build -c Release` 0 警告 0 错误；24/24 KeyFilter + 4/4 AluRender 全绿。

---

## Sprint 检查点追踪表

| 阶段 | 状态 | 核心交付物 | 实测通过情况（编译 / 测试 / 审查） | Git Commit |
| :--- | :--- | :--- | :--- | :--- |
| **Phase 0** | `[x] 完成` | 插件与 Skill 安装确认 | 环境与门禁已登记；`magpie-vision` 读图可用 | `ddcc649` |
| **Config** | `[x] 完成` | `src\AppSettings.cs` + `src\LockPolicy.cs` + `tests\AppSettingsTests.cs` | 12/12 测试通过；便携优先/原子写入/损坏回退全部实测；两套构建 0 警告 | `6752793` |
| **Sprint 1** | `[x] 完成（含红队返工）` | `VK_F24` 自检 + 可配置盲打口令解锁 | 红队 P0「线程计时器 ID 用错导致心跳从不运行」已修复；ProbeWatchdog 11/11；真实钩子集成测试 4 项通过（Start→注入 F24→钩子回执→Reinstall→Stop） | `a27367d` |
| **Sprint 2** | `[x] 完成` | `RawDeviceManager.cs` + `WM_INPUT` 混合分流 + 4 种模式 | RawDevice 23/23、KeyFilter 50/50（含双设备同键独立配对、跨设备修饰键、热键、在途切换）；真机枚举 `内置 1（ACPI\HPQ8002）· 外接 1（BLE）→ Auto 仅锁内置` | `a27367d` |
| **Sprint 3** | `[x] 完成` | `AluOsdForm.cs` + `AluOsdPainter.cs`（自动收起 / 常驻双模式） | 分层窗口逐像素 Alpha、`MA_NOACTIVATE`、顶部热区唤出、2.4s 呼吸 LED；OSD O1–O4（含负坐标副屏/150% DPI 坐标纯函数）通过；看图修复标签挤压/灯座发黑；滑出方向修正为 `-16px → +12px`（最终于 `fce38c8`） | `8876a75` |
| **Sprint 4** | `[x] 完成` | 早年苹果拟物 CNC 铝合金 UI 重构 + 视觉多轮精修 | 渲染测试 13/13（含 OSD/DPI）；`--export-png` 导出 20 张全状态图；4 轮看图修复 CJK 度量、LED 灯座、键帽贴纸感、滑块投影与 LOCK 组居中 | `8876a75` |
| **Sprint 5** | `[x] 完成` | `AluAnimator.cs` 120fps 引擎 + 静态缓存 + 托盘低内存审计 | 面板 p95 2.18ms / OSD p95 1.58ms（600×396 / 444×102）；静态缓存重建 19.46ms；隐藏后 WS 0.57~0.95MB、待机 CPU 0%；480 次渲染循环 GDI 18→18、USER 14→14 | `7d89981` |
| **Sprint 6** | `[x] 完成` | 暴力混沌测试 + 7 天等效压测（2 轮全绿）+ `v3.0.0` 收口 | 100 万按键 44.8/43.2ns、0 残留；7 天等效 2 轮全绿：GDI/USER 0 增长、heap 0.03%/-0.01%、private -0.09%/-0.53%、p95 1.089/1.098ms；dist v3.0.0.0 | `746556e` |
| **v3.0.1** | `[x] 完成` | 9 项缺陷清零 + 方案 B 288×308 同心圆电源键重构 + 2 轮全量压测 | 50/12/12/25/19 门禁全绿（Hook 集成全绿；无交互桌面/UIPI 下明确 `SKIPPED`）+ Perf + GDI/USER；2 轮压测 GDI/USER 0/0、heap 0.03%/0.07%、p95 2.719/2.641ms；dist 333,312B / 3.0.1.0 | `0b1343a` |

---

## 红队审查与返工记录（Sprint 1/2）
- **P0（已修）**：`SetTimer(hWnd=NULL, nIDEvent=1/2)` 传入不存在的固定 ID 会被系统忽略并另生成 ID，`WM_TIMER.wParam` 永远不等于 1/2——心跳探针与 300ms 回执检查实际从未运行，且每次发送都会泄漏一个计时器。改为 `nIDEvent=0` 保存系统返回 ID、按 ID 分发与销毁；新增真实钩子集成测试，注入 F24 后确认回执计数递增。
- **P1（已修）**：`SendInput` 受 UIPI 拦截返回 0 时不再计为在途探针，避免提权窗口前台时周期性误自愈。
- **P1（已修）**：钩子回调 `Toggle → RequestProbe` 不再获取 `startStopLock`，消除「UI 持锁 Join ↔ 钩子线程等锁」的死锁窗口；`Reinstall/Stop` 增加钩子线程自 Join 防护。
- **P1（已修）**：探针失联/线程死亡后由主窗体 2s 看护定时器按 10s 退避重装，不再一次失败即永久放弃。
- **P1（已修）**：`KeyFilter` 增加 4 条设备通道，两块键盘同按同一键时 `held/passed/swallowed` 独立配对；锁定状态切换立即作废旧口令前缀；`Swallow` 不再清除已放行记录的 `passed`，修复 UAC 丢 KEYUP 后的逻辑卡键。
- **P2（已修）**：回执计时器提前触发时补装短计时器；`HookCallback` 全路径 try/catch；`SetTimer/KillTimer` 改为 `UINT_PTR` 兼容的 `IntPtr`；`AppSettings` 改为 `Flush(true)` + `MoveFileEx(WRITE_THROUGH)`。
- **未处理（有意）**：口令仍按设计稿的 `A-Z → VK 0x41..0x5A` 映射（非键盘布局字符映射）；探针魔数按规格固定，不带序号。两者均受 `MASTER_PROMPT` 明确约束。

---

## 最终红队复审（Sprint 2–6）与返工
- **P1（已修）**：`OnLockStateChanged` 未调用 `RefreshOsd`，正常锁/解路径 OSD 胶囊从未创建。现在状态变更末尾统一刷新 OSD。（注：Sprint 6 实为漏改，已于 v3.0.1 补齐）
- **P1（已修）**：`ReinstallHook` 成功分支未重算拓扑与范围；睡眠/坞站变化后 Auto 可能停留在旧 `BuiltInOnly`，Raw Input 重装失败时会把 Unknown 全部放行形成假锁。现在重装后 `RefreshTopology + ApplyScope`。
- **P2（已修）**：`RawDeviceManager` 的 `external` 物理计数与 `externalCount`（含虚拟）比较错误导致有虚拟键盘时每次刷新误报变更；改为合并值比较。
- **P2（已修）**：OSD 呼吸值被 `ComposeAndUpdate` 的线性相位覆盖；删除覆盖，`OnBreathTick` 成为唯一驱动，并在每次显示时重置相位。
- **P2（已修）**：压测自愈/UI 覆盖不足；新增 504 次模拟失联断言、1400 次锁切换同步面板重绘、OSD 迷你/展开表面交替重建。
- **P2（已修）**：`SetTimer` 返回 0 时 `watchdog.pending` 永久悬挂；ack 计时器创建失败立即取消在途，probe 计时器失败不触发重装风暴。
- **P2（已修）**：OSD 三个定时器与口令对话框字体未显式释放；新增 `ReleaseResources` 与字体 `Dispose`。

---

## v3.0.1 定点清零（基线 `6a9851f` / v3.0.0）

| # | 级别 | 缺陷 | 修复位置 | 回归验证 |
| :--- | :--- | :--- | :--- | :--- |
| 1 | P0 | `WM_INPUT` 用 `Environment.TickCount`、钩子用 `KBDLLHOOKSTRUCT.time`，负偏移导致 Raw 匹配几乎全丢，`BuiltInOnly` 假锁 | `src/KeyboardHook.cs:979`（ResolveKind 统一 TickCount）、`:990-996`（120ms 兜底 ±120ms）、`:1036`（flags/isUp）、`:1052`；`src/RawDeviceManager.cs:490`（Raw 匹配 ±40ms） | RawDevice R24/R25：ts 比 now 晚 1/5/20/41ms、49.7 天回绕正负边界 |
| 2 | P0 | `OnLockStateChanged()` 漏调 `RefreshOsd()`，锁/解不弹胶囊 | `src/KeyboardLock.cs:761` | 代码链路复核；锁/解/热键/口令/OSD 按钮均汇入该方法 |
| 3 | P1 | `RID_DEVICE_INFO` 未写 `cbSize` 且 Type/SubType 偏移错（4/8 → 8/12） | `src/RawDeviceManager.cs:348-362` | 真机枚举回归 + 编译零警告 |
| 4 | P1 | 动画整板失效、隐藏后残余动画空跑、拖拽松手两次反向调度 | `src/AluPanelView.cs:225-250`（按通道失效）、`:279-285`（SnapToTargets）；`src/alu/AluAnimator.cs:143` | E4：SnapToTargets 收敛终值、`IsClockRunning=false` |
| 5 | P1 | OSD 已可见时重复触发不刷新跨屏坐标/内容 | `src/AluOsdForm.cs:187/206/209-213` | O4 多屏/150% 坐标纯函数；OSD 导出回归 |
| 6 | P2 | 滑块 `EaseOutBack` 过冲被 `[0,1]` 截断产生空帧 | `src/AluPanelView.cs:66`（方案 B 圆盘下沉统一 `EaseOutCubic`，旧滑块已删除） | 渲染/性能门禁 + 压测 |
| 7 | P2 | 主键顶部高光矩形裁剪在圆角外溢出 | 旧主键绘制已删除；方案 B 全部高光/光晕/内阴影均沿矢量路径或预渲染位图，`src` 内不再有圆角部件 `SetClip` | T7：100%/150% 左右圆角外侧 G<180 |
| 8 | P2 | 软件注入键被物理扫描码兜底误判为内置 | `src/KeyboardHook.cs:1003-1008`（`LLKHF_INJECTED` → Virtual） | H12：注入 DOWN/UP 均 Virtual，未注入保持 Unknown |
| 9 | P2 | 任务管理器关闭不退进程 | `src/KeyboardLock.cs:800-803` 恢复 `TaskManagerClosing` | 代码复核；`UserClosing` 仍收托盘 |

**v3.0.1 九项缺陷清零阶段（Plan B 前）**
- 9 项缺陷已在 `b3483d8` 清零；随后完成方案 B 视觉重构，最终指标见下。
- 收口补充：`AluAnimator` 目标值未变时短路免启定时器；隐藏态切换锁态直接收敛；`OnFormClosed` 保证静默模式正常退出。

### 方案 B 视觉重构（v3.0.1 追加）
- **几何**：窗口 288×308、圆角 16dp；标题栏恒定「键盘锁」；圆盘圆心 (144,122)、外凹槽 142dp、光导环 126dp、车削圆键 114dp；药丸 `20,212,248×34`；页脚 `260` 居中 Ctrl+Alt+U。
- **新增模块**：`src/alu/AluDialPainter.cs`（车削金属圆键 normal/locked/unavailable 缓存 + 极坐标圆锥反光 + CD 纹 + 360° 光导环 + 呼吸光晕缓存 + 矢量锁芯）、`src/alu/AluScopeBarPainter.cs`（三段药丸基础态缓存 + 悬停/呼吸点动态叠加）；删除旧 `AluSliderBayPainter` / `AluMainButtonPainter` / `AluStatusPainter`。
- **视觉自审 4 轮（对照 `plan-b-reference.jpg`）**：
  1. 初版：圆盘偏白、光导环外圈像黑色轮胎、药丸缝隙过大 → 加深金属渐变/CD 纹、加宽深色槽、缩小段间距。
  2. 复查：红环仍偏细偏暗、圆盘下半部过亮 → 实色饱和光导条 + 更强外溢光晕 + 圆盘圆锥明暗/暗角。
  3. 复查：光晕逐帧 10 层描边导致 p95 5.35ms → 光晕改为最大亮度缓存 + 每帧 Alpha 合成，p95 回落 3.1ms。
  4. 终审：100%/150% 未锁/锁定/不可用/悬停/按下/药丸悬停 + OSD 全量导出对照，圆盘圆锥高光、CD 纹、红/绿/琥珀环、下沉与药丸对比度均确认。
- **导出**：`tests/snapshots` 生成 100%/150% 全套 PNG；`assets/screenshot.png` / `screenshot-locked.png` 已替换为方案 B 100% 实拍图（临时目录随后清理）。

### v3.0.1 + 方案 B 最终实测
- `build.ps1` / `dotnet build -c Release`：0 警告 0 错误
- 门禁：KeyFilter 50 / AppSettings 12 / ProbeWatchdog 12 / RawDevice 25 / Hook 4 / Render 19 全绿 + Perf + GDI/USER
- 性能：面板 432×462 动态 p95 `3.110ms`；OSD p95 `1.879ms`；静态缓存重建 `46.83ms`
- 压测第 1 轮：1M 按键 `43.3ns/event`；帧 p95 `2.719ms`；GDI/USER `0/0`；heap `+0.03%`；private `+0.11%`；`199.7s`
- 压测第 2 轮：1M 按键 `43.9ns/event`；帧 p95 `2.641ms`；GDI/USER `0/0`；heap `+0.07%`；private `+0.12%`；`187.9s`
- 两轮均 20,160 探针 / 504 模拟失联 / 1,400 锁切换 / 100,000 帧
- 托盘隐藏工作集（释放静态缓存 + 500ms 修剪）：`0.94 MB`（目标 `< 1.5MB`）
- `dist/KeyboardLock.exe`：`333,312 B` / `3.0.1.0`

---

## Sprint 4 视觉自审迭代记录（至少 2~3 轮）
| 轮次 | 审查重点（对照 `UI_DESIGN_SPEC.md` 12 项清单） | 发现的缺陷 | 修复结果 |
| :--- | :--- | :--- | :--- |
| Round 1 | 全状态 100%/150% 与 OSD 浅/深底导出，对照 12 项清单逐项看 | OSD 标签 CJK 文字被挤压；LED 灯座发黑成团；键帽顶面像贴纸；滑块投影过重；拉丝纹不可见 | `AluText` 改整串 GenericDefault 度量；光晕改在灯座下再被灯座覆盖；键帽改微凹暗带；投影减淡；拉丝 Alpha 提高 |
| Round 2 | 重点复查 OSD 标签、灯座、键帽字距、导轨条纹 | 标签内边距仍紧；Ctrl/Alt 等宽字距过散；导轨竖纹像塑料肋条；LED 外发光偏弱 | 标签加宽并左对齐；键帽字体改 Segoe UI；条纹降低对比；外发光 spread 1.5 |
| Round 3 | 150% 全状态与 OSD 迷你态放大 4x | 滑块 LOCK 与三条防滑槽分居两端、中间过空 | 将 LOCK + 三条刻槽作为整体在滑块内居中；复测通过 |
| Round 4 | 性能重构后复导出（静态重建 111→20ms / 动态 p95 7.7→2.2ms） | 新顶部径向高光在宽面板上过曝、上半部发白 | 改为 0~56% 高度的顶部线性柔光；重新导出 100%/150% 与 OSD 确认曝光正常 |

---

## Sprint 5 性能与内存基准对比（实测）
- **隐藏入托盘前 Working Set / Private Commit**：`53.44 MB / 30.42 MB`
- **隐藏入托盘后 Working Set / Private Commit（释放静态缓存 + 500ms 内存修剪）**：`0.57~0.95 MB / 30.40 MB`
- **120fps 主面板动态单帧平均 / p95**：`1.49 ms / 2.18 ms`（600×396，门禁 `p95 <= 4.0ms`）
- **OSD 动态单帧平均 / p95**：`1.02 ms / 1.58 ms`（444×102）
- **静态缓存重建（机身+拉丝+全部静态部件）**：`19.46 ms`
- **动画通道推进 p95**：`0.0001 ms`（3 通道 10,000 次）
- **待机静止 CPU 占用**：`0%`（隐藏入托盘后动画定时器全部停止）
- **句柄稳定性**：240 次面板渲染 + 240 次真实 `UpdateLayeredWindow` 全链路，`GDI 18→18`、`USER 14→14`
- **热路径分配审计**：`WM_INPUT` 解析改用 `Marshal.PtrToStructure<T>` 消除结构体装箱；钩子回调仅逐字段读取 + 位运算，无堆分配；滑块/主键/窗口键改为预渲染位图，动画帧只做拷贝、叠色与文字绘制。

---

## Sprint 6 7 天等效加速稳定性压测记录（实测）
> 门禁要求：`Delta(GDI) == 0`、`Delta(USER) == 0`、`Delta(Heap) < 2%`、`Delta(PrivateMem) < 5%`，且必须完成 **2 轮** 连续全绿运行。

### 第 1 轮全量压测记录
| 采样点 | GDI 对象数 | USER 对象数 | 句柄总数 | 托管堆 (MB) | 私有内存 (MB) | 异常 / 失败数 |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| Baseline (Warmup) | 19 | 14 | — | — | — | 0 |
| Day 1 (24h) | 19 | 14 | 289 | 1.68 | 36.73 | 0 |
| Day 3 (72h) | 19 | 14 | 289 | 1.68 | 36.73 | 0 |
| Day 5 (120h) | 19 | 14 | 290 | 1.68 | 36.70 | 0 |
| Day 7 (168h) | 19 | 14 | 290 | 1.69 | 36.70 | 0 |

### 第 1 轮其它门禁
- **100 万次按键风暴**：`44.8 ns/event`，残留 `held/passed/swallowed = 0/0/0`，托管堆增长 `0 KB`
- **7 天压测帧 p95 / p99**：`1.089 ms / 1.428 ms`
- **探针 / 模拟失联 / 锁切换 / 帧数**：`20,160 / 504 / 1,400 / 100,000`，累计耗时 `82.2s`
- **门禁**：`gdi_delta=0`、`user_delta=0`、`heap_growth=0.03%`、`private_drift=-0.09%`

### 第 2 轮全量复验记录（独立进程重跑）
- **复验结论**：全绿。修复最终红队 P1/P2 后重跑两轮，7 天等效压测 + 100 万按键 + UI 折腾全部通过。
- **GDI / USER 净增长**：`0 / 0`（Day 7 仍为 19 / 14）
- **托管堆 Day1→Day7**：`1.68 → 1.69 MB（+0.03%）`
- **私有内存 Day1→Day7**：`36.56 → 36.36 MB（-0.53%）`
- **120fps 压测帧 p95 / p99**：`1.098 ms / 1.455 ms`
- **100 万次按键风暴耗时与卡键数**：`43.2 ns/event，残留 held/passed/swallowed = 0/0/0`
- **探针 / 锁切换 / 帧数**：`20,160 / 1,400 / 100,000`
- **最终产出 `dist\KeyboardLock.exe` 大小与版本**：`325,632 B / 3.0.0.0`

---

## v3.1.0 路线 A（双后端内核分流）+ 顶部胶囊修复

### 阶段 A：内核分流与免驱动诚实回退
- **新增 `src\InterceptionBackend.cs`**：`LoadLibraryW/GetProcAddress` 动态探测 x64 `interception.dll`（同目录 → `%LocalAppData%\KeyboardLock` → 仅 PATH 搜索，避免当前目录 DLL 劫持）；严格 8/20/20 字节 ABI；`CallingConvention.Cdecl` 委托；50ms 超时轮询的 Highest 后台线程；设备类别 `[11]` 缓存 + 拓扑失效；硬件 ID 缓冲启动时一次分配。
- **扫描码映射**：E0/E1 前缀单独判定（右 Ctrl/Alt、Win/Apps、Delete、Enter、小键盘除号、Pause），其余交给 `MapVirtualKeyExW(MAPVK_VSC_TO_VK_EX)`；`Ctrl+Alt+Delete` 无条件直通，Ctrl/Alt 本身始终送达系统以保证 SAS 前置条件；安全桌面（登录/UAC/锁屏）期间全放行，避免密码框被锁。
- **`src\KeyboardHook.cs`**：新增 `InputBackendKind` / `ActiveBackend` / `IsPerDeviceRoutingAvailable`；启动先试 Interception，失败无缝回退 `WH_KEYBOARD_LL`；免驱动模式不再解析 `WM_INPUT`，消息窗只注册 `RIDEV_DEVNOTIFY`；删除 `RawEventRing`、`DrainRawInput`、`ResolveKind`、测试桩。
- **`src\RawDeviceManager.cs`**：删除 `RawEventRing`；补 `HID\{00001812-` BLE GATT 裸路径；新增 `ClassifyHardwareId`（快照前缀继承 / BLE 服务 + VID/PID / VID/PID + MI，内置厂商前缀不跨类继承）。
- **诚实 UI**：`LockPolicy.ResolveEffectiveScope(..., perDeviceRoutingAvailable)` 在免驱动时强制 `AllKeyboards`；面板 `PerDeviceSupported=false` 时「内置/外接」磨砂下沉 + ⊘ 标记、文字 `#8A93A0`、悬停 6% 白；点击弹驱动引导（可打开官方 Release）；托盘三项标注「需安装 Interception 驱动」且只有「全部」勾选；新增 `scripts\install-interception.ps1`（管理员检查、安装/卸载、复制 x64 DLL、提示重启）。

### 阶段 B：顶部胶囊溢出与双态对称
- `ExpandedWidth` 272 → **296dp**，高 44dp；主标题槽位取「未锁定/已锁定」较宽者；状态药丸固定 **88×18dp**、文字整块居中；未锁定文案精炼为「键盘已放行」；异常态「检查安全软件」按可用宽度自适应。
- 导出 `ComputeTagBounds` / `MainText` / `TagText` 供测试断言。
- **实拍看图修正**：10px 下「置」被网格拟合压成实心块，Tag 字体升至 **11px**（实测 5 字标签宽 ~54px，88dp 药丸左右留白 ≥17px）。

### 阶段 C：测试与门禁
- `RawDeviceManagerTests` 23 项（R1–R23）：移除环形队列用例，新增真机 `ACPI\HPQ8002` 前缀继承、复合 USB、BLE GATT、内置厂商保护、后端感知范围。
- 新增 `InterceptionTests` 10 项（X1–X10）：ABI 尺寸/偏移、扩展键映射、Pause 不误判 Ctrl、A-Z/0-9/U、强制 SAS、Modifier 安全、无驱动干净失败、免驱动全锁、引导判定。
- `AluRenderTests` 23 项：新增 O5 双态严格对称（100%/150%）、O6 全状态文字不溢出/不碰按钮、P1 免驱动禁用态像素、P2 点击转引导。
- `ProbeWatchdogTests` 移除已废弃的 H12（不再猜测注入设备来源）。
- `tests\run-tests.ps1` 全部测试编译固定 `/platform:x64 /warn:4 /warnaserror+`，与驱动 ABI 及发行构建一致。
- 实测：`build.ps1` 0 警告 0 错误；`dotnet build -c Release` 0 警告 0 错误；单测 **50 + 12 + 11 + 23 + Hook + 23 + Perf + Leak + 10** 全绿。
- 视觉：OSD 展开位图 **320×68**；未锁定/已锁定药丸文字 ink 中心 147 / 146.5 px（≤0.5px 偏差）；免驱动面板「全部」绿点 + 左右 ⊘ 灰字；150% 同样清晰。

### 收口结果
- 连续 2 轮 `run-stress.ps1 --all` 全绿；`README.md` 对外说明与更新日志、`assets` 截图、`dist` 同步与 SHA256 核对均已完成，证据见下。

### 最终实测与收口（v3.1.0）

- **代码检查点**：`4a69e5c`（双后端内核 + 诚实免驱动 UI + 胶囊对称修复 + 新增测试）。
- **双构建**：`build.ps1` **0 警告 0 错误**；`dotnet build -c Release` **0 警告 0 错误**。
- **单测**：KeyFilter 50 / AppSettings 12 / ProbeWatchdog 11 / RawDevice 23 / Hook 集成全绿 / Render 23 / Perf / GDI-USER Leak / Interception 10，全部通过。
- **真机枚举（只读）**：`内置 1 · 外接 1`；`ACPI\HPQ8002\4&263f72bb&0 → BuiltIn`、`HID\{00001812-…}_Dev_VID&0232c2_PID&6621… → External`；Auto 在驱动就绪时为 `BuiltInOnly`，免驱动时强制 `AllKeyboards`。
- **性能**：面板 432×462 动态 p95 `3.476ms`；OSD p95 `1.908ms`；静态缓存重建 `53.17ms`（均低于 4.0ms 帧门禁）。
- **视觉验收**：展开胶囊 `320×68`（296×44 + 12dp 投影）；未锁定/已锁定药丸文字 ink 中心 `147 / 146.5 px`；四字/五字标签在 88dp 药丸内左右留白 `≥17px`；免驱动面板左右段 ⊘ + 灰字、中段绿/红点；100%/150% 与浅/深底全套导出逐张查看。
- **最终压测第 1 轮**（独立进程，最终源码）：100 万按键 `40.0 ns/event`，残留 `0/0/0`，堆增长 `0 KB`；UI 帧 p95 `2.014ms`；7 天等效帧 p95 `1.974ms`；GDI/USER `19/14 → 19/14`（Δ`0/0`）；heap `+0.03%`；private `-0.20%`；耗时 `134.7s`。
- **最终压测第 2 轮**（独立进程重跑）：100 万按键 `44.3 ns/event`，残留 `0/0/0`，堆增长 `0 KB`；UI 帧 p95 `1.974ms`；7 天等效帧 p95 `1.972ms`；GDI/USER `19/14 → 19/14`（Δ`0/0`）；heap `+0.64%`；private `+1.50%`；耗时 `132.3s`。
- **产物**：`dist\KeyboardLock.exe` `349,696 B` / `3.1.0.0`；SHA256 `CAA776C7BB62C966D92E4FAF79409CC94AAF67378B87EF7C26B72F7C7534615F`。
- **文档**：`README.md` 已更新为双后端对外说明与 `v3.1.0` 更新日志，全文无内部开发代号；`assets\screenshot.png` / `screenshot-locked.png` 已替换为 100% 免驱动真实形态；临时 `tests\snapshots\` 已清理。
- **桌面同步**：停止旧 `3.0.1.0` 进程后，将最终 exe 复制到 `E:\AgentWorkspace\_shared\tools\keyboardlock\KeyboardLock.exe`，复核源/目标均为 `349,696 B`、`3.1.0.0`、SHA256 `CAA776C7…4615F`，逐字节一致。

---

### v3.1.0 独立代码复核与帧率加固（最终收口）

- **P1（已修）**：`InterceptionBackend.ProcessStroke` 取消 `|| IsControlOrAlt(vk)` 无条件透传，被锁键盘上的 `Ctrl` / `Alt` 按 `KeyFilter` 策略正常拦截；新增 `InterceptionSasTracker` 以设备×左右键位掩码分别记录物理按住态与已放行态，仅在任意物理键盘触发 `Ctrl + Alt + Del` 时按需临时补发未放行的 `LCtrl` / `LAlt` `DOWN`，并在 `Delete` 抬起或修饰键提前松开时对称释放 `KEYUP`。
- **P1（已修）**：把 `RIDEV_DEVNOTIFY` 热插拔监听从 `WH_KEYBOARD_LL` 专用窗口迁入主窗体 `KeyboardLockForm`（`OnHandleCreated` 注册、`WndProc` 接 `WM_INPUT_DEVICE_CHANGE` 后台刷新 `RawDeviceManager` 并调用 `KeyboardHook.InvalidateDeviceKinds()`、`OnFormClosing` 注销），解决 Interception 模式下不感知外接键盘热插拔的问题，并精简 `KeyboardHook.cs` 冗余消息窗。
- **P2（已修）**：`InterceptionBackend` 从普通桌面切入安全桌面（锁屏 / UAC）瞬间调用 `filter.ResetHeld()` 与 `sasTracker.Reset()` 清理残余按住状态；`scripts\install-interception.ps1` 显式提取 `(Resolve-Path).Path` 并判空；同步修正 `README.md` v3.1.0 安全描述。
- **帧率与分配优化**：`AluDialPainter` 新增 `RenderDiscShadowBitmap` 预渲染圆形投影缓存、改用 `g.FillEllipse` 悬停着色与 `[ThreadStatic]` 复用 `ColorMatrix`；`AluPanelRenderer` 将恒定标题「键盘锁」合入 `BuildStaticCache` 并对 1:1 预渲染位图启用 `NearestNeighbor` 合成，`PerfBenchTests` 加 `/optimize+`。
- **最终源码全量实测**：
  - 双构建：`build.ps1` 与 `dotnet build -c Release` 均 **0 警告 0 错误**。
  - 9 组回归：`KeyFilter 50` / `AppSettings 12` / `ProbeWatchdog 11` / `RawDevice 23` / `Hook 集成 SKIPPED(headless/UIPI)` / `Render 23` / `PerfBench` 全绿（432×462 动态帧 `avg=2.171ms p95=3.612ms`、OSD `p95=2.011ms`、静态重建 `57.70ms`）/ `Leak` 480 次循环 `gdi=18->18 user=14->14` / `InterceptionTests 14`（新增 `X11–X14` 修饰键阻塞、左右掩码、SAS 按需补发、孤立释放与安全桌面 Reset）。
  - 最终完整压测（`run-stress.ps1 --all`）：100 万按键 `48.3ns/event` 残留 `0/0/0`；UI 帧 `avg=1.316ms p95=2.057ms`；7 天等效压测 `148.4s`，`frame avg=1.430ms p95=2.315ms`，`gdi_delta=0 user_delta=0`，`heap_growth=+0.03%`，`private_drift=+0.12%`。
- **最终产物与同步**：`dist\KeyboardLock.exe` 与 `E:\AgentWorkspace\_shared\tools\keyboardlock\KeyboardLock.exe` 均为 **`350,720 B` / `3.1.0.0`**，SHA256 `02AF67A5676CCADDEA587C761CD5F3F135EC5A9A32FAA72114B2E64C2C6ABA08`（同步前已停止旧进程 `21516`）。

---

## Interception 驱动安装核查（2026-12-01）

- **触发**：用户要求安装官方 Interception 驱动以启用「仅锁内置 / 仅锁外接」。
- **官方包**：GitHub `oblitum/Interception` 最新 Release 为 `v1.0.1`（发布于 2017-05-12），资产 `Interception.zip`（389,119 B），SHA256 `AD038963D6413055765128B0B931F6E765147C9916DBA79E65D872B261F9AF10`。
- **签名核查**：
  - `install-interception.exe`：`Get-AuthenticodeSignature` = `NotSigned`；
  - `library\x64\interception.dll`：`NotSigned`；
  - 从安装器内提取 21 个嵌入 PE（键盘/鼠标 Upper Filter Driver，含多套架构/构建变体）：全部 `NotSigned`。
- **系统环境**：Windows 11 家庭版 Build 26300；当前会话非管理员；`interception` 驱动服务不存在。
- **结论**：不执行该未签名安装器、不安装未签名内核驱动、不复制其 DLL、不关闭驱动签名强制，未对系统做任何修改。项目红线要求「严禁绕过 UAC/驱动签名/系统权限」，且该官方包与「已签名发行包」的前提不符。
- **随附修正**：
  - `README.md` 删除「签名过滤驱动 / 带数字签名」的错误表述，新增「签名与系统兼容性」说明；
  - `scripts\install-interception.ps1` 在安装前校验安装器 Authenticode 签名，`NotSigned`/`Invalid` 时直接拒绝并说明原因（卸载路径不受影响）。
- **影响**：本机继续使用免驱动「全部键盘」模式；只有拿到带有效签名、可在 Secure Boot / DSE 下加载的可信构建后，才可通过脚本启用单键盘分流。
- **下载位置**：`%TEMP%\KeyboardLock.Interception.v1.0.1\`（仅用于核查，未执行）。

---

## v3.2.0 彻底收口：纯粹免驱动全键盘锁（2026-12-01）

- **决策背景**：官方 Interception v1.0.1 全部内核驱动未签名且社区无免费 WHQL 替代品，按用户拍板收口为纯粹、零驱动、单文件的全键盘锁，清理所有不可落地的驱动与置灰占位代码。
- **精简与删除**：移除 `src/InterceptionBackend.cs`、`src/RawDeviceManager.cs`、`src/alu/AluScopeBarPainter.cs`、`scripts/install-interception.ps1`、`tests/InterceptionTests.cs`、`tests/RawDeviceManagerTests.cs` 及临时解压包 `%TEMP%\KeyboardLock.Interception.v1.0.1\`。
- **核心与界面**：
  - `KeyFilter` / `KeyboardHook` / `LockPolicy` / `AppSettings` 回归单通道全键盘保护与极简便携配置（向下兼容并忽略旧版 `LockMode` 键）。
  - 主面板收紧为 **288×264** 逻辑像素（圆盘中心 `(144, 128)`，页脚键帽 `y=216`），删除「内置 | 全部 | 外接」占位条与托盘范围子菜单。
  - OSD 展开状态药丸双态统一 5 字对称文案：「键盘已放行」/「按键已屏蔽」（异常态「检查安全软件」）；迷你常驻胶囊显示「键盘已锁定」。
- **最终实测**：
  - 双构建：`build.ps1` 与 `dotnet build -c Release -t:Rebuild` 均 **0 警告 0 错误**，版本号 `3.2.0.0`。
  - 7 组回归：`KeyFilter 41` / `AppSettings 12` / `ProbeWatchdog 11` / `Hook 集成 SKIPPED(headless/UIPI)` / `Render 20` / `PerfBench`（432×396 动态帧 `p95=3.230ms`、OSD `p95=2.449ms`、静态重建 `57.32ms`）/ `Leak`（480 次循环 `gdi=18->18 user=14->14`）。
  - 实拍与截图：检查 100% `288×264`、150% `432×396`、展开/迷你 OSD 均无裁剪与文字溢出，更新 `assets\screenshot.png` 与 `assets\screenshot-locked.png`。
  - 压测 `run-stress.ps1 --all`：100 万按键 `33.1ns/event`，残留 `0/0/0`，堆增长 `0 KB`；UI 帧 `p95=1.538ms`；7 天等效压测 `109.5s`，`frame p95=1.512ms`，`gdi_delta=0 user_delta=0`，`heap_growth=0.03%`，`private_drift=0.27%`。
- **文档**：重写 `README.md` 并确保零内部开发代号。
