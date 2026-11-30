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
| **v3.0.1** | `[x] 完成` | 9 项独立审查缺陷定点清零 + 专项回归 + 2 轮全量压测 | 时钟偏移/回绕、OSD 刷新、RID_DEVICE_INFO、局部失效/隐藏停表/拖拽、OSD 重定位、圆角高光、注入键、任务管理器退出全部修复；50/12/12/25/16 门禁全绿（Hook 集成 9 项断言 / 无交互桌面或 UIPI 下为 `SKIPPED (headless/UIPI)`）；2 轮压测 GDI/USER 0/0、p95 1.222/1.247ms | `b3483d8` |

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

**v3.0.1 实测（最终代码）**
- `build.ps1`、`dotnet build -c Release`：0 警告 0 错误
- 单元/集成门禁：`50 / 12 / 12 / 25 / 16` 全绿 + Hook 集成 9 项断言（无交互桌面或 UIPI 下明确输出 `SKIPPED (headless/UIPI)`）+ 性能 + GDI/USER 泄漏全绿
- 压测第 1 轮：1M 按键 `50.8ns/event`、0 残留；7 天帧 p95 `1.222ms`；GDI/USER `0/0`；heap `+0.03%`；private `-0.09%`；耗时 `86.1s`
- 压测第 2 轮：1M 按键 `42.5ns/event`、0 残留；7 天帧 p95 `1.247ms`；GDI/USER `0/0`；heap `+0.03%`；private `-0.08%`；耗时 `87.7s`
- 两轮均完成 20,160 探针 / 504 模拟失联 / 1,400 锁切换 / 100,000 帧
- `dist/KeyboardLock.exe`：`326,656 B` / `3.0.1.0`

**v3.0.1 审查收口补充修复与测试强化**
- `AluAnimator.AnimateToAt`：目标值未变化时直接收敛短路并免启 8ms 定时器（同步修正 `AluEase` 注释）
- `AluPanelView`：隐藏入托盘期间切换锁定态直接收敛终值不唤醒定时器；`EndSliderDrag` 先把当前拖拽位置同步到 `animator`，防止松手回弹或翻转时首帧闪回拖拽前起点
- `KeyboardLockForm`：`OnHookWatchTick` 线程死亡清锁时同步刷新常驻 OSD；新增 `OnFormClosed` 确保静默启动在 `TaskManagerClosing` / `WindowsShutDown` 时结束消息循环
- 测试强化：`R24` 补全 `1/5/20/41ms`；`H12` 先注入扫描码兜底冲突再测注入键；`T7` 覆盖 `Locked`/`Unlocked` 双态；`E5` 覆盖已到位不启表（`AluRenderTests` 增至 16 项）

---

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
- 性能：面板 432×462 动态 p95 `3.106ms`；OSD p95 `1.911ms`；静态缓存重建 `49.94ms`
- 压测第 1 轮：1M 按键 `43.0ns/event`；帧 p95 `2.690ms`；GDI/USER `0/0`；heap `+0.03%`；private `-0.02%`；`197.5s`
- 压测第 2 轮：1M 按键 `49.0ns/event`；帧 p95 `2.691ms`；GDI/USER `0/0`；heap `+0.03%`；private `-0.02%`；`200.7s`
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
