# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.5.10] - 2026-12-26

- 本地开发直接调试项目。图形界面与命令行共用仓库根目录的白名单、账号数据和单实例锁。
- 版本号统一取自项目文件。
- 移除旧版 WinForms 源码及其独立构建入口。

- 可选用数据目录中的 `session-whitelist.json` 指定共享本机分组的账号，默认停用。
- 新会话和分组移动通过文件事件记录。切出时再次保存，切入时核对目标账号，备份原布局并在事务中回读。
- 移除单独的「本机会话」窗口，无需外部 CodexSidebarSync。检测到账号分区时提示本地布局可能不代表原生左栏。

## [0.5.7] - 2026-12-25

### Fixed
- **周额度耗尽时 5h 仍显示余量、容易误切换**：当 7d 已用达到耗尽阈值（≥99.5%）时，即使 5h 接口仍返回余量，主界面 5h 剩余也统一按 `0%`（空进度条、耗尽色）显示，状态显示为额度已耗尽；后续刷新读到周额度恢复（<99.5%）时，5h 自动恢复正常显示。
- 新增纯逻辑 `Manager.EffectiveP5Used` 与 7 条边界单测，覆盖周额度耗尽、临界值、恢复、5h/7d 无数据等场景（共 60 用例）。

## [0.5.6] - 2026-12-25

### Added
- **本机会话分组（严格按设备隔离）**：新增「本机会话」窗口，只读读取本机 Codex 会话（`state_5.sqlite`，过滤归档、agent 与无效会话），以本机分组、项目和「最近」展示；支持搜索、折叠，点击通过 `codex://threads/<id>` 打开会话，右键移动到分组或项目。
- 新增 `Core/LocalLibrary.cs` 与 `Views/LocalLibraryWindow.cs`：分组、项目归属和映射只保存在 `%LOCALAPPDATA%\HyperCodex\<设备哈希>\groups.json`；设备哈希由本机 MachineGuid 与规范化 Codex 目录计算，同一台电脑的所有账号共享，不同电脑各自独立，复制到其他设备的布局会被校验拒绝。
- 新增 `LocalLibraryTests`，覆盖设备隔离校验、项目/分组/「最近」归属不重复以及会话索引只读过滤。

### Changed
- `Manager.Switch` 不再合并旧版全局项目设置；Codex 原生侧边栏布局继承保持停用（`SidebarLayoutSync.InheritanceEnabled = false`），不恢复 `CodexSidebarSync`，也不向账号级云端分区写入本机布局。
- 主界面新增「本机会话」入口（Windows），副标题与添加账号说明更新为 `V0.5.6`；版本号提升到 `0.5.6`。macOS 端暂不显示该入口。

### Tests
- `dotnet test tests/HyperCodex.Core.Tests -c Release --nologo`：53 项通过、0 失败。

## [0.5.5] - 2026-12-25

### Changed
- **默认停用侧边栏布局继承（严格设备隔离修复）**：审查当前 Codex 桌面版（26.1218.6710.0）确认，本机 `sidebar-custom-sections-v3` 与 app-server `thread_sections` 会被客户端自动导入账号级云端分区（`account-section-import` / `account-section-host-import` → `updateAccountUserSidebarSections`，受服务端 gate `4211000314` 控制），再由其他设备通过 `getAccountUserSidebarSections` 读取；当前版本不提供受支持的纯本地隔离机制。
- `SidebarLayoutSync` 仅保留停用说明：`InheritanceEnabled = false`。`Manager.Switch` / `StartLoginMode` / `CollectCurrent` 不再读取或写入 `.codex-global-state.sqlite` 的 `sidebar-custom-sections-v3` 与侧边栏视图偏好，不再创建/使用 `sidebar-pending-layout.json`、`sidebar-layout.cache.json`，也不会为了应用布局自动重启 Codex。
- 移除不再需要的 `Microsoft.Data.Sqlite` 依赖；保留既有本地会话、项目、本地分区与账号侧分区，不自动删除或覆盖任何已有分区。
- 主界面副标题、添加账号弹窗与 README 明确标注「侧边栏布局继承已停用」及原因（Codex 会把本机分区同步到账号云端，无法保证设备隔离）。

### Tests
- 新增 `SidebarLayoutV055Tests`：验证默认停用与原因说明；切换/已有账号/旧缓存/旧 pending/收录新账号/开始登录均不触碰侧边栏数据库、不创建待继承缓存、不自动重启，也不应用旧缓存。

## [0.5.4] - 2026-12-24

### Added
- **本机会话布局继承（侧边栏分类布局）**：内置 `Core/SidebarLayoutSync.cs`，直接读写本机 Codex 的 `.codex-global-state.sqlite`，引入 `Microsoft.Data.Sqlite`。只搬运侧边栏布局，不碰会话内容、分类关系与项目归属（仍由 Codex 自己维护）。
  - **切换账号**：关闭 Codex 后立即读取当前账号最新的侧边栏布局（自定义分类 `sidebar-custom-sections-v3` + 6 项侧边栏视图偏好），在目标账号启动前移植过去；保留目标已有同身份分类的 UUID、清理已删除分类并维护 `appServerDeletedSectionIds`、重映射 `sectionOrder`/`threadHostIds`、缺失的偏好键同步删除。每次切换都以切换前的实际布局为准，手动调整分类后无需额外同步操作。
  - **目标账号本机无 profile**：启动 Codex 后等待其首次加载并生成 profile，再写入布局并自动重载一次 Codex，无需用户手动重启。
  - **新增账号**：开始登录时先记录当前电脑最新布局到 `sidebar-pending-layout.json`；新账号登录后点「收录账号」时自动移植布局并重载 Codex，首次进入即可正确显示。主界面收录改为后台线程执行，不冻结界面。
  - **目标账号已有 profile 的普通切换**：布局在启动前写完，直接启动即生效，不额外重启。
  - 所有操作限定在当前设备的 Codex 本地数据；台式机与笔记本各自维护独立布局，不依赖独立 `CodexSidebarSync`、Python 脚本或后台同步任务。

## [0.5.3] - 2026-12-24

### Fixed
- **刷新失败原因串号**：`RefreshUsage` 里 `LastRefreshError` / `LastRefreshAuthFail` 是实例字段，上一槽的报错会带到下一槽的「需重新登录」提示里；现在每个槽独立重置失败上下文，鉴权失败优先用本槽最近一次续期错误，其余用本槽异常原文。
- **续期时网络失败被误报为需重新登录**：用量接口 401 后尝试续期，如果续期本身是网络错误（不是 401），不再把账号标成「需重新登录」，而是按「网络异常」保留旧数据并自动重试。`Manager.Refresh` 新增 `LastRefreshException` 记录原始异常；续期响应缺 `access_token` 时明确置错，不再静默沿用旧错误。
- **无缓存数据时的网络失败状态**：之前 `Stale` 只在有上次成功数据时置位，没有任何缓存的账号网络失败会显示「查询失败」且状态栏仍写「用量已刷新」；现在一律标「● 网络异常」，状态栏汇总为「网络异常：部分账号暂不可刷新，稍后自动重试」。
- **切换到登录态文件缺失/损坏的槽会写坏 `auth.json`**：`Manager.Switch` 在关停 Codex 之前先校验目标槽，文件缺失或没有 `refresh_token` 直接报错，不再把 `null` 写进 `auth.json`。
- **收录匹配与元数据**：`account_id` 为空时不再按空值合并槽（会错并两个账号），改按邮箱匹配；重新收录已有账号时同时刷新索引里的邮箱/套餐/account_id，并把指向旧目录的 `auth_path` 归位到本程序 `accounts\` 目录。
- **订阅到期兜底不再乱猜**：`RefreshSub` 在 accounts 接口里找不到当前 account_id 时，只在接口仅返回一个账号的情况下兜底取用，避免多账号时把别人的到期时间显示到本行；重置卡数量只在响应确实带对应字段时覆盖。
- **写文件原子性**：`WriteAuth` 改为 `File.Move(tmp, path, overwrite: true)` 一次替换，去掉先删后移的空窗。
- **列表滚动位置**：账号行数变少或窗口变矮后，滚动偏移量没有回收，会停在内容之外导致整表空白；`AccountList.Render` 开头先 `Clamp()`。
- **添加账号备份清理**：`auth-before-add-*.json` 只保留最近 5 份，不再无限堆积。
- **单实例保护**：两个 HyperCodex 同时运行会并发轮换同一批 `refresh_token`，直接导致刷新令牌冲突/会话失效；GUI 模式用独占锁文件（`Core/SingleInstance.cs`）保证只跑一个实例，Windows 下重复启动会把已有窗口还原到前台后退出。示例模式（`HYPERCODEX_MOCK=1`）不加锁，方便调试截图。

### Changed
- **切换 / 开始登录不再卡界面**：`Manager.Switch`（关停 Codex 1.5 秒 + token 续期网络请求）与 `StartLoginMode` 放到后台线程执行，状态文字实时更新；切换期间操作按钮禁用，窗口不再「未响应」。
- **忙时操作排队**：刷新进行中点「切换并使用选中账号」或「收录当前登录的账号」不再被拒绝或白等 60 秒，而是等本轮刷新结束自动执行（优先级：切换 > 收录 > 强制刷新）；看门狗作废挂死轮次时同样生效。
- **「添加账号」按钮旁常驻提醒**：主界面按钮行新增「请勿在 Codex 内点退出登录，否则旧账号会话会被吊销」提示；添加账号弹窗同步保留该说明。
- **失效提示更直接**：`AuthFailReason` 文案改为「会话已被结束，需重新登录」/「刷新令牌冲突，需重新登录」/「登录态已过期，需重新登录」/「登录态已失效，需重新登录」；状态栏格式为「登录态失效：邮箱 —— 原因。在 Codex 里重新登录后，点『收录当前登录的账号』即可恢复」，状态栏加悬停全文提示并加宽。
- **当前登录账号未收录时给出指引**：全部账号正常但没有任何一行标「使用中」时，状态栏提示「当前 Codex 登录的账号不在列表里，点『收录当前登录的账号』即可加入」（Codex 未登录则提示先登录）。
- 更换 Codex 数据目录后立即强制刷新，不再被进行中的刷新吞掉；CLI 输出补充「网络异常」状态。

## [0.5.2] - 2026-12-24

### Fixed
- **收录 / 切换后立即刷新不再被丢弃**：若点击时恰好有一轮自动刷新在跑，之前的强制刷新请求会被静默忽略，界面要等下一次 60 秒定时刷新才出现新账号行。现在强制刷新会排队（`RefreshPolicy.QueueForce`），当前轮收尾后立刻补刷一轮；看门狗作废挂死轮次时同样会补上排队请求。
- **鉴权失效与网络异常文案分开**：`Manager.AuthFailReason` 把 401 / 令牌错误码归类为可读原因——`refresh_token_invalidated` / `token_revoked` 显示「会话已被结束（在 Codex 里点『退出登录』会触发）」；`refresh_token_reused` 显示「刷新令牌冲突」；过期/其他 401 各有文案。网络失败行状态改为「● 网络异常」并提示稍后自动重试，不再与登录态失效混为一谈。`HasAuthMarker` 补齐 `refresh_token_invalidated` / `token_revoked` 两个标记。
- **添加账号引导**：弹窗明确提示「只从这里进入登录页，不要在 Codex 里点『退出登录』——否则旧账号会话会被服务端吊销」，开始登录后的状态提示同步补上这一句。

## [0.5.1] - 2026-12-18

### Fixed
- **响应体读取加超时**（成功体 15s、错误页体 10s）：修复"响应头到达但响应体停滞"时刷新线程永久挂死、自动刷新停摆、界面时间戳冻结的问题（2026-12-18 双机故障根因）。
- **边缘拦截页自愈**：4xx/5xx 且响应体为 HTML（Cloudflare 拦截页等）时，丢弃该路径缓存的 HttpClient 连接池、同路径新建连接重试一次；仍失败才抛错且不换路径。修复长连接钉住被封锁出口后持续 403 的问题。
- **传输层失败丢弃连接池**：SSL 握手失败/超时等传输错误先 Recycle 该路径客户端再 failover，避免污染的连接池被后续周期复用。
- **刷新看门狗加强**：单轮硬上限 180s（原 300s 且仅在新刷新入口检查）；轮次序号守卫使被作废轮次的收尾回调不再改状态；看门狗在 busy 粘滞时主动作废并重开，界面不再冻结。

### Added
- `Core/RefreshPolicy.cs`：看门狗/粘滞判定纯逻辑；`Manager.IsEdgeBlock`：边缘拦截页分类。两者均带单元测试（SelfHealTests）。

## [0.5.0] - 2026-12-14

### Added
- **跨平台重写**：UI 层由 WinForms 迁移到 Avalonia（.NET 10），Windows 与 macOS 同一套布局、配色与交互；核心 Manager 逻辑完整保留。
- 平台抽象层：Codex 进程关闭/启动、系统代理探测（WinINET / `scutil --proxy`）、深色标题栏按平台实现。
- 自包含单文件发布：`scripts/publish.cmd` 一键产出 win-x64 / osx-arm64 / osx-x64，目标机器无需安装运行时。
- 示例模式 `HYPERCODEX_MOCK=1`：虚构账号渲染，不读凭据、不发请求、动作按钮空操作，供截图与 UI 调试；`--dialog` 单开添加账号弹窗。

### Changed
- HTTP 由 `HttpWebRequest` 迁移到 `HttpClient`（保留逐路径 failover 与「服务器应答不换路」语义）；JSON 由 `JavaScriptSerializer` 迁移到 `System.Text.Json`。
- 旧 WinForms 实现移入 `legacy/winforms/` 存档，仍可独立构建。

## [0.4.3] - 2026-12-14

### Changed
- 全面启用 HyperCodex 品牌：全新闪电图标（多尺寸 ICO + 72px 头部图，圆角外透明），窗口标题、程序集信息、构建产物（`HyperCodex.exe`）与桌面快捷方式统一更名。

## [0.4.2] - 2026-12-14

### Added
- 重置卡到期时间精确到分钟：副行显示「MM-dd HH:mm 到期」，距今 ≤3 天橙色提醒。

### Changed
- 开源发布：项目更名 **HyperCodex**，全新闪电图标，规范化仓库结构（`Program.cs` / `AssemblyInfo.cs` / `CHANGELOG.md` / `LICENSE` / `.editorconfig`）。

## [0.4.1] - 2026-12-10

### Added
- 重置卡显示最近一张到期时间：新增明细接口 `wham/rate-limit-reset-credits`（10 分钟缓存），取可用卡中最早的 `expires_at`；`--nogui` 追加「最近到期」。

## [0.4.0] - 2026-12-10

### Added
- 「会员到期」「重置卡」两列：会员到期取自 `accounts/check` 的 `entitlement.expires_at`（10 分钟缓存），副行标注「自动续费」/「到期不续 · 剩N天」（≤7 天橙）/「已过期」（红）；重置卡取自用量接口 `rate_limit_reset_credits`，显示总数 + 当前可用数。窗口加宽容纳 8 列；`--nogui` 同步输出。

## [0.3.1] - 2026-11-30

### Added
- 登录态自动找回：判定失效后比对 Codex 当前登录账号的 `account_id`，一致则直接采用其新登录态写回、按需续期并重试。

### Fixed
- 根治 token 互踢：给当前正在用的账号续期后同步写回 `auth.json`（留 `auth.json.prev`），不再出现「收录后过一阵又变需重新登录」。

## [0.3.0] - 2026-12-02

### Added
- 登录态失效自愈：用量接口 401 `token_expired` 时无视本地 exp 强制换 token 重试；`refresh_token_reused` / `invalid_grant` 不再伪装成网络失败，橙色「需重新登录」徽章 + 状态栏点名邮箱指引。

## [0.2.9] - 2026-11-27

### Added
- 通用连接协商 + 抗抖动：手动代理 > 系统代理 > 环境变量代理 > 本地监听代理端口 > 直连，逐条尝试、网络失败自动切换、选中者缓存并在状态栏输出「连接:xxx」；最终失败保留上次成功数据 + 灰徽章「暂不可刷新」，失败明细写 `refresh-log.txt`。

## [0.2.8] - 2026-11-24

### Fixed
- 「全部查询失败 / 基础连接已经关闭」：TUN 虚拟网卡 DNS 劫持对 chatgpt 失效。新增本地代理回退（探测 Clash HTTP 端口），支持 `settings.json` 的 `proxy` 手动指定。

## [0.2.7] - 2026-11-23

### Changed
- 方案 A 界面：文字中性、颜色只占小面积（3px 进度条 + 状态徽章）；用量口径改余量/电池式（数字 = 100 - 已用，进度条越用越短），分档颜色镜像到余量。

## [0.2.6] - 2026-11-19

### Fixed
- 「异常缩小」真正根因：最小化态写/读尺寸污染还原位置 + `WM_GETMINMAXINFO` 钉死成自锁。改为只记目标客户区、最小化不写不读、还原重落地、`ClampToScreen` 夹回工作区。

### Changed
- 表格定为「账号 / 5h 已用 / 5h 重置 / 7d 已用 / 7d 重置 / 状态」（去掉套餐列）。

## [0.2.5] - 2026-11-19

### Added
- 用满＝红、≥95%＝黄、使用中＝绿，「用尽」优先于「使用中」；还原/切回前台立刻补刷，30 秒看门狗与 busy 卡死自愈。

## [0.2.4]

### Changed
- 表头明确「已用量」口径；列宽微调。

## [0.2.3]

### Added
- 用量自动刷新：默认 60 秒后台刷新，间隔可配（15~3600）；最小化跳过，切换/添加/收录期间暂停。

## [0.2.2]

### Changed
- 界面重做：深色卡片式布局、圆角自绘按钮、顶部「当前使用」胶囊、自绘 `AccountList`、深色标题栏；表格与窗口高度按账号数收缩。

### Fixed
- DPI 下字号被二次缩放的 bug（`Ui.ScaleControl` 不再乘 `Font.Size`）——「字体被遮」的根因。

## [0.2.1]

### Added
- 高分屏适配：Per-Monitor V2 DPI 感知 + 构造期等比缩放。

## [0.2] - 2026-11-16

### Fixed
- 切号后侧边栏项目/会话消失（`CarryOverProjectState`）。

### Changed
- 账号索引改为按槽名解析，程序目录可整体迁移。

## [0.1] - 2026-11-13

### Added
- 初始版本：用量总览（5h / 7d + 重置倒计时）、一键切换（自动重启 Codex）、添加账号三步引导、收录当前登录账号、Codex 目录自动探测与手动指定、独立 exe 与自绘图标。
