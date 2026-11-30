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
| **Phase 0** | `[ ] 待开始` | 插件与 Skill 安装确认 | — | — |
| **Config** | `[x] 完成` | `src\AppSettings.cs` + `src\LockPolicy.cs` + `tests\AppSettingsTests.cs` | 12/12 测试通过；便携优先/原子写入/损坏回退全部实测；两套构建 0 警告 | `6752793` |
| **Sprint 1** | `[x] 完成` | `VK_F24` 自检 + 可配置盲打口令解锁 | KeyFilter 40/40（24 基线 + 16 新增）、ProbeWatchdog 10/10（含 x64 INPUT=40 布局）；两套构建 0 警告；端到端 SendInput 心跳留待 Sprint 6 集成压测复核 | `待记录` |
| **Sprint 2** | `[ ] 待开始` | `RawDeviceManager.cs` + `WM_INPUT` 混合分流 + 4 种模式 | — | — |
| **Sprint 3** | `[ ] 待开始` | `AluOsdForm.cs` + `AluOsdPainter.cs`（自动收起 / 常驻双模式） | — | — |
| **Sprint 4** | `[ ] 待开始` | 早年苹果拟物 CNC 铝合金 UI 重构 + 视觉多轮精修 | — | — |
| **Sprint 5** | `[ ] 待开始` | `AluAnimator.cs` 120fps 引擎 + 静态缓存 + 托盘低内存审计 | — | — |
| **Sprint 6** | `[ ] 待开始` | 暴力混沌测试 + 7 天等效压测（2 轮全绿）+ `v3.0.0` 收口 | — | — |

---

## Sprint 4 视觉自审迭代记录（至少 2~3 轮）
| 轮次 | 审查重点（对照 `UI_DESIGN_SPEC.md` 12 项清单） | 发现的缺陷 | 修复结果 |
| :--- | :--- | :--- | :--- |
| Round 1 | — | — | — |
| Round 2 | — | — | — |
| Round 3 | — | — | — |

---

## Sprint 5 性能与内存基准对比（实测填写）
- **隐藏入托盘前 Private Working Set**：_待测_ MB
- **隐藏入托盘后 Private Working Set（释放离线缓存后）**：_待测_ MB
- **120fps 动态单帧平均耗时 / p95 耗时**：_待测_ ms / _待测_ ms（门禁 `p95 <= 4.0ms`）
- **待机静止 CPU 占用**：_待测_ %（门禁 `0%`）

---

## Sprint 6 7 天等效加速稳定性压测记录（实测填写）
> 门禁要求：`Delta(GDI) == 0`、`Delta(USER) == 0`、`Delta(Heap) < 2%`、`Delta(PrivateMem) < 5%`，且必须完成 **2 轮** 连续全绿运行。

### 第 1 轮全量压测记录
| 采样点 | GDI 对象数 | USER 对象数 | 句柄总数 | 托管堆 (MB) | 私有内存 (MB) | 异常 / 失败数 |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| Baseline (Warmup) | — | — | — | — | — | — |
| Day 1 (24h) | — | — | — | — | — | — |
| Day 3 (72h) | — | — | — | — | — | — |
| Day 5 (120h) | — | — | — | — | — | — |
| Day 7 (168h) | — | — | — | — | — | — |

### 第 2 轮全量复验记录
- **复验结论**：_待测_
- **GDI / USER 净增长**：_待测_ / _待测_
- **100 万次按键风暴耗时与卡键数**：_待测_ ms / _待测_
- **最终产出 `dist\KeyboardLock.exe` 大小与版本**：_待测_
