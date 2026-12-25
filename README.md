# HyperCodex

[![CI](https://github.com/lin833532-crypto/HyperCodex/actions/workflows/ci.yml/badge.svg)](https://github.com/lin833532-crypto/HyperCodex/actions/workflows/ci.yml)

> Codex（ChatGPT 订阅账号）多账号用量管理与一键切换 · **Windows + macOS** 桌面小工具

**一次登录一个账号，按需切换。** HyperCodex 管理登录态和用量，保留 Codex 的会话正文。

![主界面](assets/screenshot.png)

*界面预览使用示例账号渲染，非真实数据。*

## 功能特性

- **用量总览**：5 小时 / 7 天两个窗口的余量（电池式，越用越短）、重置倒计时、会员到期时间、重置卡数量与最近到期时间；**周额度耗尽时 5h 也同步显示 `0%`**（即使接口仍返回 5h 余量），周额度恢复后 5h 自动恢复正常显示（v0.5.7）
- **一键切换**：保存当前账号的登录态，切换后重启 Codex。
- **[本机分组白名单](#本机分组白名单)**：默认关闭。启用后在指定账号间复用 Codex 的本地布局。账号分区可能优先显示。
- **操作不卡界面、不用干等**：切换 / 开始登录 / 收录账号在后台线程执行；刷新进行中点「切换」或「收录」会自动排队，本轮结束立刻执行，不会白等 60 秒
- **单实例保护**：重复双击 exe 只会唤起已打开的窗口，不会出现两个进程并发轮换同一批令牌把会话顶掉
- **账号收录**：三步引导添加新账号；也可不打断当前登录、原地快照刷新已有账号
- **登录态自愈**：token 失效自动从 Codex 当前登录态找回（严格比对 account_id，绝不串号）；续期后同步写回 `auth.json`，根治 token 互踢
- **通用连接协商**：手动代理 > 系统代理 > 环境变量代理 > 本地常见代理端口 > 直连，逐条尝试、失败自动切换，无代理机器自动落直连
- **跨平台**：Avalonia UI，Windows 与 macOS 同一套布局、配色与交互；自包含单文件发布，目标机器无需安装任何运行时
- **高分屏适配**：设备无关单位布局，Windows 125% / 150% / 200% 与 macOS Retina 下均清晰

## 快速开始

### 本地开发和调试

要求：[.NET 10 SDK](https://dotnet.microsoft.com/download)（Windows / macOS / Linux 均可构建）。

```bat
git clone https://github.com/lin833532-crypto/HyperCodex.git
cd HyperCodex
dotnet run --project src/HyperCodex
```

日常调试直接运行项目，关闭当前 HyperCodex 窗口后再构建。Debug 和 Release 本地构建共用仓库根目录的配置、账号文件、白名单及单实例锁。请勿把白名单或登录态复制到构建输出目录。运行测试可用 `dotnet test tests/HyperCodex.Core.Tests`。

### 可选的独立发布

在需要分发时运行 `scripts\publish.cmd`。独立发布版使用可执行文件所在目录存放配置和账号数据。

产物在 `dist\` 下，均为自包含单文件，拷到目标机器双击即用：

| 平台 | 产物 |
|---|---|
| Windows x64 | `dist\win-x64\HyperCodex.exe` |
| macOS Apple Silicon | `dist\osx-arm64\HyperCodex` |
| macOS Intel | `dist\osx-x64\HyperCodex` |

macOS 首次运行如被 Gatekeeper 拦截：右键 → 打开，或 `xattr -d com.apple.quarantine HyperCodex`。

### 首次使用

1. 点 **「添加账号」**：
   - **① 开始登录** → 程序关掉 Codex、备份并清空当前登录态，再拉起 Codex；
   - **② 在 Codex 里用要添加的账号完成登录**；
   - **③ 点「我已登录，收录账号」** → 该账号进入列表；不改动 Codex 的会话和侧边栏分区，也不自动重启 Codex。
2. 加第二个号就再来一遍（会自动清空上一个号的登录态）。
3. 日常：选中要用的号 → **「切换并使用选中账号」**。

> 「添加账号」与「收录当前登录的账号」的区别：前者清空当前登录态去登新号；后者不打断当前登录，只把 `auth.json` 原地快照进槽（用于刷新已有账号的 token）。
>
> 主界面「添加账号」按钮旁也有常驻提醒：**请勿在 Codex 内点「退出登录」，否则旧账号会话会被吊销**（旧账号会变成「需重新登录」，只能重新登录后再点「收录当前登录的账号」恢复）。

## 界面说明

深色卡片式布局：头部信息卡 + 账号表格卡 + 操作按钮行 + 底部状态条。

- **数字是「余量」（电池式），不是已用**：`100%` = 满电，`0%` = 用光。接口返回已用，界面显示 `100% - 已用`。
- **颜色只占小面积**：邮箱与百分比恒白，颜色只出现在百分比下方 3px 进度条和状态徽章上。

  | 余量 | 进度条/徽章 | 状态徽章 |
  |---|---|---|
  | > 30% | 绿 `#4EC982` | `使用中` / `余量充足` |
  | 10% ~ 30% | 黄 `#E2B368` | `余量偏低` |
  | 0% ~ 10% | 橙 `#E08D5A` | `余量告急` |
  | 0%（已用 ≥99.5%） | 红 `#DE8686` | `已耗尽` |

- **会员到期列**：副行标注「自动续费」（灰）/「到期不续 · 剩N天」（≤7 天橙）/「已过期」（红）。
- **重置卡列**：副行显示最近一张可用卡的到期时间（精确到分钟，≤3 天橙色提醒）。
- **自动刷新**：默认每 60 秒后台刷新；最小化时暂停，还原/切回前台立刻补刷；切换/添加/收录期间暂停避免写冲突。
- 当前使用的行有绿色竖条 + 深绿底 + 加粗；「已耗尽」优先于「使用中」。

「添加账号」三步引导弹窗：

![添加账号](assets/screenshot-dialog.png)

## 配置（settings.json）

数据目录下的可选配置文件，升级时保留。

```json
{
  "refresh_seconds": 60
}
```

| 字段 | 作用 | 取值 | 默认 |
|---|---|---|---|
| `refresh_seconds` | 自动刷新间隔（秒） | 15 ~ 3600 | `60` |
| `codex_home` | 手动指定 Codex 数据目录 | 绝对路径 | 自动探测 |
| `proxy` | 手动指定 HTTP 代理 | 如 `http://127.0.0.1:7897` | 自动协商 |

修改后重启程序生效。文件必须是合法 JSON（无注释、无单引号、无尾逗号）；写坏或缺失时按默认值运行。

**Codex 目录探测顺序**：`settings.json` 的 `codex_home` > 环境变量 `CODEX_HOME` > `~/.codex` > `%LOCALAPPDATA%\codex`（Windows）。界面右下角可点击修改。

## 命令行

```
HyperCodex                       打开界面
HyperCodex --nogui               只打印各账号用量后退出
HyperCodex --collect             收录当前 Codex 登录账号
HyperCodex --switch <slot>       直接切到指定槽
HyperCodex --debug               打印 Root / LiveAuth / 各槽状态
HyperCodex --dialog              直接显示「添加账号」弹窗（调试用）
```

Windows 上 exe 为 `winexe` 子系统，CLI 输出会自动附加到父控制台；也可重定向到文件读取。

**示例模式**：设环境变量 `HYPERCODEX_MOCK=1` 后启动，界面用虚构账号（alice/bob@example.com）渲染，不读真实凭据、不发网络请求、所有动作按钮为空操作——用于截图与 UI 调试。

## 数据与隐私

- 账号凭据保存在数据目录的 `accounts/acc-*.json`（`auth.json` 快照），**绝不写入账号密码**，只处理 OAuth 登录态。
- `settings.json` 里不要放任何 token / 密码。
- 切换/添加时自动生成 `auth.json.prev`、`auth-before-add-<时间>.json` 备份。
- 会话正文只读。启用白名单后会更新 Codex 本地布局和视图偏好。Codex 自己可能将分组导入账号，其他机器可能看见。
- **`accounts/*.json` 不可跨机器复制**：同一条 refresh token 链两地共用会互相刷废。多机请各自走「添加账号」拿独立 token 链。额度是账号级、存在服务端的，多机看到同一份用量属正常。

## 本机分组白名单

将仓库中的 `session-whitelist.example.json` 复制到程序数据目录并改名为 `session-whitelist.json`。本地开发时放在仓库根目录，与 README.md 同级。独立发布时放在可执行文件旁。真实白名单由 Git 忽略，只提交示例文件。将 `accountId` 填为本机 accounts.json 中对应的 `account_id`。名称仅供识别。每台电脑单独配置，修改后重启 HyperCodex。

- 缺少文件、配置无效或没有启用的账号时不记录分组。未列出的账号以及 `capture: false` 的账号不会作为来源或目标。首次使用时请从布局正确、使用本地分区的账号开始。
- 运行期间监听本机 Codex 数据库变化，合并短时间内的写入。切换前再次记录当前白名单账号的布局。启动目标账号前，只写入能唯一确认的本地配置。不会猜测缺失的账号，也不会从旧版缓存导入。
- 快照保存到系统的 LocalApplicationData/HyperCodex/sidebar/设备与目录哈希/sidebar-layout.json，含分区、视图偏好及本地会话与项目 ID。替换时保留上一版 .bak 和最近一次写入前的 .restore.json。会话正文和项目归属由 Codex 维护。白名单和快照请勿提交或分享。
- **账号分区限制**。Codex 可以自行导入分组并跨设备显示。HyperCodex 不调用账号分区写入接口。检测到账号分区偏好时仅更新本地会话索引，防止过时的本地副本替换快照。账号左栏的分组移动可能不会反映到本地。没有开启白名单的电脑仍可能看见 Codex 的账号分区。

## 技术要点

### 切换账号的固定顺序（顺序错了会失效）

1. 关闭 Codex 相关进程
2. 按白名单记录切出账号的本地分组。读 live `auth.json`，按 `account_id` 回写到它所属的槽——保住 refresh token 轮换
3. 目标槽 token 剩余 <300s 则续期并回存
4. 备份 `auth.json` → 写入目标账号
5. 仅在目标账号也已加入白名单时，核对并恢复已有本地布局，失败时保留原数据
6. 启动 Codex

> 仅当白名单已启用且切出/切入账号都在白名单内时，HyperCodex 才会记录和恢复本地布局；未启用时不会读写 Codex 的 `sidebar-custom-sections-v3` 或侧边栏视图偏好，也不会为了应用布局自动重启 Codex。

### 平台抽象（`Core/Platform.cs`）

| 能力 | Windows | macOS |
|---|---|---|
| 关闭 Codex | 按进程名 Kill（ChatGPT / codex / 辅助进程） | 同左 |
| 启动 Codex | `shell:AppsFolder\OpenAI.Codex_…!App` | `open -b com.openai.codex` → `-a Codex` → ChatGPT 应用逐级兜底 |
| 系统代理 | WinINET（`WebRequest.GetSystemWebProxy`） | `scutil --proxy` 解析 |
| 深色标题栏 | DWM `DWMWA_USE_IMMERSIVE_DARK_MODE` | 跟随系统外观 |

### 外部接口

```
用量    GET https://chatgpt.com/backend-api/wham/usage
订阅    GET https://chatgpt.com/backend-api/accounts/check/v4-2023-04-27
重置卡  GET https://chatgpt.com/backend-api/wham/rate-limit-reset-credits
续期    POST https://auth.openai.com/oauth/token
        grant_type=refresh_token&client_id=app_EMoamEEZ73f0CkXaXp7hrann&scope=openid profile email
```

请求头：`Authorization: Bearer <access_token>`、`chatgpt-account-id: <account_id>`、`originator: codex_cli_rs`。

### 关键函数（`Core/Manager.cs`）

| 函数 | 作用 |
|---|---|
| `ResolveCodexHome()` / `SetCodexHome()` | 解析 / 固化 Codex 目录 |
| `ReadAuth()` / `WriteAuth()` | 读写 auth.json（临时文件 + 替换，防写坏） |
| `EnsureFresh()` / `Refresh()` | access token 快到期时续期并回存 |
| `SyncLiveIfSame()` | 续期后若与 live 账号一致，同步写回 auth.json |
| `TryAdoptLiveAuth()` | 登录态失效时从 Codex 当前登录态自动找回 |
| `GetUsage()` / `RefreshUsage()` | 拉用量、汇总成 UsageRow |
| `SendWithFailover()` | 连接协商 + 失败换路（服务器 4xx/5xx 不换路） |
| `Switch()` / `SidebarLayoutSync` | 切换账号 / 按白名单记录并核对本机分组 |
| `SidebarCaptureWatcher` / `SessionWhitelist` | 监听本机布局变化 / 读取设备私有白名单（默认停用） |
| `CollectCurrent()` / `StartLoginMode()` | 收录当前登录 / 添加账号第一步 |

## 开发指南

- **技术栈**：.NET 10 + Avalonia（跨平台 UI）；JSON 用 `System.Text.Json`，HTTP 用 `HttpClient`。核心逻辑在 `Core/`，与 UI 完全解耦。
- **布局**：按 96dpi 基准写设备无关坐标（Avalonia 自动处理 DPI/Retina）；字号由 pt 换算为 px（×96/72）。
- **自绘表格**：`Controls/AccountList.cs` 用 `DrawingContext` 重绘，hover/选中/滚轮与旧版一致。
- **示例模式**：`HYPERCODEX_MOCK=1` 渲染假数据；`--dialog` 单开弹窗。截图核对用 Win32 `PrintWindow`（Windows）或系统截图（macOS）。
- **单元测试**：`dotnet test tests/HyperCodex.Core.Tests`（xUnit，覆盖 JWT 解析、JSON 助手、重置倒计时格式化、索引迁移自愈、收录与项目携带等纯逻辑；不碰网络与真实凭据）。
- **CI**：push / PR 自动构建 + 跑测试；打 `v*` tag 自动编译三平台并创建 GitHub Release（见 `.github/workflows/ci.yml`）。**发版只需打 tag 推上去，不要再手动建 Release**，否则会和 CI 并发冲突。
- 自检流程：`dotnet build` → `dotnet test` → `--debug` → mock 模式看图 → `--nogui` 拉用量 → 涉及写文件先备份再 `--switch` 实测。

## 常见问题

**Q：切换后 Codex 要求重新登录？**
A：可能是另一台机器/其他工具在用同一账号、把 refresh token 刷掉了。程序会先尝试自动找回；若 Codex 当前登录的是别的账号，在该机器上「添加账号」重新登录一次即可。

**Q：用量显示「—」/ 查询失败？**
A：网络无法访问 `chatgpt.com`，或该槽 token 已失效。点「收录当前登录的账号」刷新一次，仍失败就该重登。网络抖动时程序保留上次成功数据并显示灰色「暂不可刷新」。

**Q：切号后侧边栏的项目/会话不见了？**
A：先检查窗口上方的分组提示和白名单文件。如果 Codex 启用了账号分区，左栏可以与已核对的本地分组不同。请勿通过反复切号或删除账号分区来强制刷新。

**Q：为什么 v0.5.5 停用了侧边栏布局继承？v0.5.10 又启用了什么？**
A：当前 Codex 客户端会把本机 `sidebar-custom-sections-v3` 和 app-server 自定义分区自动导入账号级云端分区，并能通过 `getAccountUserSidebarSections` 被其他设备读取，没有受支持的纯本地隔离机制。v0.5.5 因此默认停用布局继承；v0.5.10 将其改为可选的、仅对设备私有白名单账号生效的本机布局保持，默认仍关闭，且账号启用云分组时无法保证左栏优先显示本地分组。HyperCodex 不删除或覆盖账号侧分区。

**Q：之前已经被同步到账号云端的分类怎么办？**
A：需要单独清理账号侧分区（先备份并确认只删除泄漏的分类，不影响会话内容），清理前请确认对同账号其他设备的影响；HyperCodex 不会自动删除或覆盖任何账号侧分区。

**Q：切号会不会丢会话？**
A：不会。会话在 `~/.codex/sessions` 与 `thread_history_1.sqlite`，切号只换 `auth.json` 与 UI 状态。

**Q：能不能自动切换？**
A：不做。设计就是「一次一个号、手动切」，避免账号被同时消耗。

**Q：macOS 上打不开 / 提示已损坏？**
A：未签名应用被 Gatekeeper 隔离：右键 → 打开，或终端执行 `xattr -d com.apple.quarantine ./HyperCodex`。

## 版本历史

见 [CHANGELOG.md](CHANGELOG.md)。

## 许可证

[MIT](LICENSE)
