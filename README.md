<div align="center">

# 屏幕时间 · ScreenTime

**本地优先、零隐私侵入、商用级稳定的 Windows 屏幕使用时间统计工具**

[简体中文](README.md) | [English](README.en.md)

[![Release](https://img.shields.io/github/v/release/lsaac335/windows-screen-time-open-source?label=Release&color=4F5CE0)](https://github.com/lsaac335/windows-screen-time-open-source/releases/tag/v0.8.0)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6)](https://github.com/lsaac335/windows-screen-time-open-source/releases/tag/v0.8.0)
[![Runtime](https://img.shields.io/badge/.NET-Desktop%20Runtime%208%2B-512BD4)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![UI](https://img.shields.io/badge/UI-%E7%AE%80%E4%BD%93%E4%B8%AD%E6%96%87%20%7C%20English-7C8AFF)](#核心功能)
[![Dependencies](https://img.shields.io/badge/Third--Party%20NuGet-0-34D399)](THIRD-PARTY-NOTICES.md)
[![License](https://img.shields.io/badge/License-MIT-34D399)](LICENSE)

[下载 Windows x64 便携版 (v0.8.0)](https://github.com/lsaac335/windows-screen-time-open-source/releases/tag/v0.8.0) · [详细使用说明](使用说明.md) · [贡献指南](CONTRIBUTING.md) · [问题反馈](https://github.com/lsaac335/windows-screen-time-open-source/issues)

</div>

---

![屏幕时间 ScreenTime v0.7.0 主面板示意：亮屏、活跃与前台时长、近 30 天视角、彩色分类占比条与应用排行](docs/images/overview.svg)

*注：上图为界面功能示意图，展示数据均为示例。*

---

## 为什么选择 ScreenTime？

| 维度 | ScreenTime 的设计原则 |
|---|---|
| **隐私底线** | 100% 本地运行、无需账号、零联网遥测；**绝不读取**窗口标题、网页 URL、聊天内容、截图或键盘内容 |
| **统计严谨** | 明确拆分 **亮屏 / 前台 / 活跃 / 多窗口可见** 四大口径，独立 STA 线程 + WinEvent 原始时间戳 + 单调时钟防跳变 |
| **原生高颜** | 黑曜石（Obsidian）深浅双主题实时跟随 Windows、全套圆角主题弹窗与轻 Toast、无任务栏桌面小组件、内置 **中/英双语实时切换** |
| **可靠省心** | 关机/注销静默抢救末段数据、原子写重试与损坏文件无损隔离、一键 `.zip` 完整备份/恢复、零第三方 NuGet 依赖 |

---

## 目录

- [核心功能](#核心功能)
- [统计口径说明](#统计口径说明)
- [快捷键速查](#快捷键速查)
- [快速开始与升级](#快速开始与升级)
- [数据存储、备份与隐私](#数据存储备份与隐私)
- [技术架构与项目结构](#技术架构与项目结构)
- [从源码构建与测试](#从源码构建与测试)
- [版本演进与当前边界](#版本演进与当前边界)
- [参与贡献与开源许可](#参与贡献与开源许可)

---

## 核心功能

![应用多口径分类统计、深浅双主题桌面小组件与本地隐私备份示意](docs/images/features.svg)

### 1. 多维洞察与极简交互

- **多周期统计视角**：支持 **今天 / 昨天 / 指定日期 / 近 7 天 / 近 30 天**，在多日视图下自动展示 **日均活跃时长** 以及 **工作日 vs 周末日均对比**。
- **应用分类与隐藏名单**：内置 6 大智能分类（**开发 / 办公效率 / 沟通协作 / 浏览信息 / 影音娱乐 / 其他**），概览页呈现彩色分类占比条，应用统计页支持按分类 + 关键词联合筛选；任意应用可在详情弹窗中覆盖自定义分类或从榜单隐藏（原始记录完整保留，随时可恢复）。
- **原生主题体验与双语界面**：极简黑曜石深色 / 浅色双主题通过系统通知实时跟随 Windows，全套圆角主题对话框 + 底部非阻塞 Toast 替代原生白底弹窗；支持 **简体中文 / English 实时切换**（主面板、小组件与托盘菜单即时生效，无需重启）。

### 2. 精准采集与更全识别

- **独立 STA 采集引擎**：WinEvent 监听前台切换并按原始事件时间戳切分归属，配合每秒校验，UI 渲染或开关窗口绝不拖慢计时。
- **提权进程与现代应用（UWP/MSIX）增强**：普通权限（`asInvoker`）下通过进程快照兜底识别管理员运行程序（不再轻易显示为“未识别应用”），并通过 `IShellItem` / `IShellItemImageFactory` 异步提取 UWP/MSIX 本地化名称与高清图标，零界面卡顿。
- **灵活的活跃度规则**：默认连续 5 分钟无键鼠操作后暂停活跃计时（可选 `1 / 3 / 5 / 10 / 15 / 30` 分钟），支持按应用单独设阈值或“前台始终计时”；可选开启 **媒体播放匹配**（按需加载 WinRT，不读曲名/封面）和 **XInput 手柄输入**（带摇杆死区过滤）作为活动补充依据。
- **多窗口可见时长**：支持分屏与多显示器场景，按 Z 顺序矩形遮挡估算展示区域，过滤最小化、完全遮挡、其他虚拟桌面与覆盖层窗口，同应用多窗口自动合并。

### 3. 桌面小组件与温和健康提醒

- **高度可定制桌面小组件**：无任务栏占位，支持拖拽记忆位置、锁定位置、独立置顶，并支持：
  - **紧凑 / 标准双尺寸**：一键精简为 168px 高度极简卡片，不挡屏幕
  - **透明度调节**：`100% / 90% / 80% / 70%` 自由切换
  - **指标快切**：点击顶部指标或右键菜单即时切换 **活跃 / 前台 / 可见**
- **温和健康提醒（可选、默认关闭）**：
  - **连续活跃久坐 / 护眼提醒**：连续活跃达 `30 / 45 / 60 / 90` 分钟时通过系统托盘温和通知，离开或锁屏 2 分钟自动重置计时。
  - **单应用每日软限额**：在应用详情页为单个软件设定每日时长提醒（`30 分钟 ～ 4 小时`），到达时温和提醒一次，绝不强制关闭程序。

### 4. 商用级稳定与后台常驻

- **关机 / 注销抢救与崩溃兜底**：响应 `SessionEnding` 与 `WM_ENDSESSION` 静默落盘末段记录；全链路异常捕获写入按天轮转的本地脱敏日志（`data/logs/`），设置页支持一键导出诊断日志包（不含使用历史）。
- **磁盘并发重试与损坏隔离**：统一原子落盘并在杀软/同步盘短锁时自动重试；单日记录或配置文件损坏时自动无损隔离为 `*.corrupt.<timestamp>`（保留原件不删），绝不阻断启动与当日记录。
- **低占用后台模式**：支持“隐藏窗口，后台记录”主动释放视图与缓存；`runtime-status.json` 节流写入减少 95%+ 后台切窗磁盘 IO；窗口最小化自动暂停 UI 重绘。

---

## 统计口径说明

不同指标衡量不同维度的使用情况，**请勿将它们直接相加**：

| 指标 | 定义与统计规则 | 是否扣空闲 | 多屏 / 重叠规则 |
|---|---|---|---|
| **亮屏时长** | Windows 报告本地会话显示器处于开启或变暗状态的累计时间，包含锁屏亮屏 | 否 | 多显示器不叠加 |
| **前台时长** | 解锁且亮屏时，应用获得前台焦点的累计时间 | 否（含空闲） | 单一前台，互斥累计 |
| **活跃时长** | 按记录时的空闲规则，从前台时长中扣除超过阈值的无操作区间（可选叠加媒体/手柄补充依据） | 是 | 单一前台，互斥累计 |
| **可见时长** | 解锁且亮屏时，应用窗口有足够区域展示在当前桌面上的估算时间 | 否 | 同应用多窗口合并；**不同应用可并行叠加**，总和可超过亮屏 |

> **使用与解读提示：**
> - 正常完整记录中，通常满足 `活跃时长 ≤ 前台时长 ≤ 亮屏时长`；而各应用的 `可见时长` 之和可能大于 `亮屏时长`。
> - **活跃与可见均为估算值，不能证明本人持续注视屏幕。** 媒体补计仅在系统播放来源明确匹配前台应用时生效（浏览器无法区分具体标签页）；可见时长基于窗口矩形估算，透明、异形或特殊全屏窗口可能存在一定误差，且无法补算开启前历史日期的可见数据。
> - **旧版本兼容**：v0.3 之前的记录未保留空闲期间的前台归属，包含旧记录时前台时长会显示 **`≥`** 作为已知下限。升级时会自动保留原统计，并在迁移旧格式日文件前生成 `.json.pre-v2` 备份。

---

## 快捷键速查

| 快捷键 | 功能 |
|---|---|
| `Ctrl + 1` / `Ctrl + 2` / `Ctrl + 3` | 快速切换 **概览 / 应用统计 / 设置** |
| `Ctrl + F` | 跳转应用统计并聚焦搜索框 |
| `Ctrl + R` / `F5` | 立即刷新当前统计数据 |
| `Alt + ←` / `Alt + →` | 切换至前一天 / 后一天 |
| `Ctrl + Q` | 安全保存并退出程序 |
| `Esc` | 关闭当前打开的详情页或弹窗 |

---

## 快速开始与升级

### 运行环境

- **操作系统**：Windows 10（1809 及以上）或 Windows 11（64 位 / x64）
- **运行依赖**：[.NET 8 Windows Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) 或更高兼容版本（便携包不捆绑运行时）

### 下载与首次运行

1. 前往 [v0.7.0 发布页](https://github.com/lsaac335/windows-screen-time-open-source/releases/tag/v0.7.0) 下载 `ScreenTime-v0.7.0-Windows-x64.zip`。
2. 将压缩包完整解压至任意本地目录，**请保留同目录下的所有 DLL 与 JSON 运行配置文件**，不要只单独复制 `ScreenTime.exe`。
3. 双击运行 `ScreenTime.exe`。程序默认自动开始记录并显示桌面小组件；双击小组件或点击右上角按钮即可打开完整面板。

### 平滑升级、迁移与卸载

- **平滑升级**：先通过托盘菜单 **退出** 旧版本，建议在设置页点击 **「完整备份 (.zip)」** 留档；用新版程序文件覆盖旧文件，保留原有 `data` 目录即可无缝延续全部历史与设置。
- **目录与自启兼容**：支持便携模式（程序目录含 `portable.flag` 或可写 `data/`）与标准安装目录自动回退 `%LocalAppData%\ScreenTime\data`；移动程序目录后，若检测到旧路径开机自启项会在主面板横幅提醒一键修复。
- **彻底移除**：先在 **设置** 中关闭 **开机自启**，再完全退出程序；删除便携目录即可完成卸载。

更多操作细节请参阅 [详细使用说明](使用说明.md)。

---

## 数据存储、备份与隐私

### 隐私承诺

- **完全本地**：所有记录与配置均保存在本地 `data/` 目录中，无需注册登录，成品运行全程零网络请求。
- **最小采集原则**：仅记录应用进程标识、显示名称、小尺寸缓存图标、时间片段与系统显示/会话状态；**绝不读取**窗口标题、网页 URL、聊天记录、屏幕画面或按键内容。

### 存储策略与一键备份恢复

- **可自定义保留周期**：默认明细保留 **90 天**（可选 `30 / 90 / 180 / 365` 天），每日汇总保留 **365 天**（可选 `180 / 365 / 730` 天或 **永久保留**）。
- **一键完整备份 / 恢复（`.zip`）**：在设置页可一键将所有日记录、可见时间、元数据与配置打包为 `.zip`；恢复时自动校验路径安全并先将现有数据快照至 `pre-restore-*` 目录，确保零丢失。
- **数据文件说明**：
  - `data/YYYY-MM-DD.json`：每日亮屏、前台与活跃统计记录。
  - `data/visibility/`：独立存放的多窗口可见小时/日累计文件。
  - `data/settings.json`：主题、语言、分类覆盖、隐藏名单、提醒与小组件偏好。
  - `data/logs/`：按天轮转的本地错误与运行日志（最多保留 7 天，仅含脱敏运行信息）。
  - `data/runtime-status.json`：节流写入的轻量运行状态快照。

### CSV 导出字段速查

支持按当前选定单日、近 7 天或近 30 天导出 CSV（内置防表格公式注入，时长单位为秒）：

| CSV 字段 | 含义说明 |
|---|---|
| `app_active` / `app_foreground` | 应用的活跃时长 / 前台时长 |
| `app_media_inferred` / `app_gamepad` | 媒体 / 手柄补充活动依据（已包含在 `app_active` 内，切勿重复相加） |
| `app_visible` | 应用的估算可见时长 |
| `visible_parallel_sum` | 允许并行重叠的所有应用可见时长合计 |
| `visibility_coverage` | 实际采集到有效窗口可见状态的覆盖时长 |

---

## 技术架构与项目结构

- **技术栈**：C# 10 / 条件式 `.NET 8 / .NET 6` 目标框架（`RollForward=LatestMajor`）、WPF 主界面、WinForms 仅用于系统托盘、Win32 / DWM / WTS / Shell / Toolhelp32 / XInput / WinRT 原生接口。
- **零第三方 NuGet 依赖**：仅使用微软官方 Windows SDK 与 CsWinRT 运行时组件，详见 [第三方组件声明](THIRD-PARTY-NOTICES.md)。生产发布包彻底剥离测试代码。

```text
.
├── ScreenTime/                       # 主程序源码（WPF + 原生采集引擎，零测试代码编译进成品）
│   ├── NativeTracker.cs              # 前台进程/提权快照/UWP 名称、显示状态、WTS、电源与关机事件
│   ├── TrackingService.cs            # 独立 STA 采集线程、WinEvent 监听与每秒采样
│   ├── WindowVisibilityMonitor.cs & VisibilityGeometry.cs  # 多窗口 Z 序矩形遮挡估算
│   ├── IdleTimeFilter.cs & ActivityEvidence.cs             # 空闲过滤、媒体与手柄补充依据
│   ├── UsageStore.cs & VisibleUsageStore.cs                # 原子落盘、损坏隔离、30 天范围、可配保留期与 CSV
│   ├── AtomicFile.cs & DataDirectoryResolver.cs            # 瞬时锁重试原子写与便携/安装目录解析
│   ├── AppLogger.cs & DataBackupService.cs                 # 按天轮转诊断日志、诊断包与完整备份恢复
│   ├── AppCategoryCatalog.cs & WellnessReminderService.cs  # 智能分类引擎与护眼/每日限额软提醒
│   ├── AppIconResolver.cs                                  # 独立 STA 后台线程异步提取 Win32 & UWP 图标
│   ├── MainWindow / AppDetailsWindow / WidgetWindow / ThemedDialog  # 主面板、详情页、小组件与主题弹窗
│   ├── UsageChart.cs, AppUsageBarChart.cs, ActivityRing.cs # 原生自绘图表与环形进度
│   └── ThemeManager.cs, SystemThemeMonitor.cs, LocalizationManager.cs  # 主题跟随与中英双语切换
├── tests/CoreTests/                  # 核心逻辑、阶段一/二可靠性与产品特性自动化测试（340+ 断言）
├── tests/DesktopTests/               # 独立桌面集成测试（原生主题通知、打包纯净度、独立采样线程）
├── docs/                             # 英文使用说明、界面示意图与各版本本地验证报告
├── build.ps1                         # 一键构建脚本（UTF-8 with BOM）
├── 使用说明.md                       # 完整中文使用手册
└── CONTRIBUTING.md                   # 中英双语贡献指南
```

---

## 从源码构建与测试

### 构建环境

- Windows 10 1809 或更新版本（x64）
- [.NET SDK 8](https://dotnet.microsoft.com/download/dotnet/8.0) 或 [.NET SDK 6](https://dotnet.microsoft.com/download/dotnet/6.0)（项目自动按已安装 SDK 版本匹配目标框架；成品运行无需联网）

### 编译主程序

在仓库根目录的 PowerShell 中执行：

```powershell
.\build.ps1
```

默认以 `Release` 模式编译，输出位于仓库根目录的 `首版/` 文件夹（可执行文件为 `首版\ScreenTime.exe`）。

### 运行全量测试与检查

```powershell
# 运行核心逻辑、可靠性与产品特性测试（340 项断言）
dotnet run --project tests/CoreTests/CoreTests.csproj -c Release

# 运行内存缓存预算与写入恢复检查
dotnet run --project tests/CoreTests/CoreTests.csproj -c Release -- --check-cache-budget

# 运行独立桌面与原生主题集成测试
dotnet run --project tests/DesktopTests/DesktopTests.csproj -c Release -- --theme-self-test
```

### 历史验证报告参考

- [多窗口可见时间与后台模式验证（v0.5.0）](docs/validation-0.5.0.md)
- [系统主题跟随验证（v0.5.1）](docs/validation-0.5.1.md)
- [历史资源占用对比记录（v0.4.0）](docs/validation-0.4.0.md)

---

## 版本演进与当前边界

### 近期版本亮点

- **v0.8.0**：深浅双主题精密架构重构（深色曜石炭黑 R1 + 浅色瓷白精密 L1，完整保留蓝青数据色条）、全高一体化贴边导航栏与顶部三联不对称独立 KPI 数据方块、桌面小组件升级为清晰轮廓的精密铭牌板块（含左侧渐变色标、迷你活跃环与亮屏/前台副行）、液态玻璃惯性追光（`PointerGlow`，停稳零占用）以及应用详情页三联数据块视觉升级。
- **v0.7.0**：近 30 天月度视图与工作日/周末日均趋势、智能应用分类占比条与自定义覆盖、榜单隐藏名单、护眼久坐提醒与单应用每日软限额、桌面小组件紧凑模式/透明度/指标快切、全套圆角主题弹窗与非阻塞 Toast、一键 `.zip` 完整备份恢复与自定义保留天数、内置简体中文/English 实时切换、全局快捷键与多屏高 DPI 窗口还原。
- **v0.6.0**：关机/注销静默抢救末段数据、全线程崩溃捕获与本地环形诊断日志包、原子写重试与损坏文件无损隔离、便携/安装双目录解析、管理员提权进程快照识别、UWP 本地化名称与后台异步高清图标加载、后台写盘节流、生产包剥离测试代码。
- **v0.5.3**：极简黑曜石（Obsidian）视觉界面、真实应用图标展示与渲染性能优化。
- **v0.5.2**：焕新界面、活跃占比环形图（ActivityRing）、分时明细窗口与自定义深浅色托盘菜单。
- **v0.5.1**：跟随 Windows 系统主题（零轮询系统通知驱动，即时换色）。
- **v0.5.0**：多窗口/多显示器可见时长统计、无任务栏桌面小组件与“隐藏窗口，后台记录”模式。
- **v0.4.0**：按需创建与释放主面板、有界历史与图标缓存、可选媒体播放与 XInput 手柄活动依据。
- **v0.3.0**：独立采集线程、前台事件原始时间戳归属、前台/活跃双指标、按应用空闲规则。

### 当前版本边界

本项目坚持**本地隐私优先、准确克制、低打扰**，目前刻意不包含或尚未提供：

- 强制锁屏或强行终止应用（提醒均为温和软提醒）
- 浏览器具体网站域名 / 标签页级内容统计（不读取窗口标题与 URL）
- 账号体系与云端跨设备同步（可用本地 `.zip` 备份自主迁移）
- 安装向导（MSI/MSIX）与商业代码签名证书

---

## 参与贡献与开源许可

- **参与贡献**：欢迎提交 Bug 报告、功能建议、文档改进或 Pull Request！详细规范见 [贡献指南 / Contributing](CONTRIBUTING.md)。
- **开源许可**：本项目源码基于 [MIT License](LICENSE) 开源；随附微软运行组件的许可说明见 [第三方组件声明](THIRD-PARTY-NOTICES.md)。
