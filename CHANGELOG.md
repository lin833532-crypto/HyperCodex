# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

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