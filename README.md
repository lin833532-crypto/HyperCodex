# HyperCodex

> Codex（ChatGPT 订阅账号）多账号用量管理与一键切换 · Windows 本地小工具

**一次只登一个号，看得到每个号的实时用量，用完了手动切下一个号。** 只改 `~/.codex/auth.json` 一个文件，不碰任何会话数据——切号后历史对话照旧在、可以继续聊。

![主界面](assets/screenshot.png)

*界面预览使用示例账号渲染，非真实数据。*

## 功能特性

- **用量总览**：5 小时 / 7 天两个窗口的余量（电池式，越用越短）、重置倒计时、会员到期时间、重置卡数量与最近到期时间
- **一键切换**：自动关闭并重启 Codex，携带项目列表与会话归属，切号后侧边栏不空
- **账号收录**：三步引导添加新账号；也可不打断当前登录、原地快照刷新已有账号
- **登录态自愈**：token 失效自动从 Codex 当前登录态找回（严格比对 account_id，绝不串号）；续期后同步写回 `auth.json`，根治 token 互踢
- **通用连接协商**：手动代理 > 系统代理 > 环境变量代理 > 本地常见代理端口 > 直连，逐条尝试、失败自动切换，无代理机器自动落直连
- **高分屏适配**：Per-Monitor V2 DPI 感知 + 构造期等比缩放，125% / 150% / 200% 下清晰不模糊
- **零依赖**：C# WinForms + .NET Framework 4.x 自带运行时，单文件源码 `csc` 直编，无 NuGet、无安装器

## 快速开始

### 从源码构建

要求：Windows + .NET Framework 4.x（系统自带编译器 `csc.exe`）。

```bat
git clone https://github.com/lin833532-crypto/HyperCodex.git
cd HyperCodex
src\build.cmd
```

构建产物为仓库根目录下的 `HyperCodex.exe`，双击即可运行。

### 首次使用

1. 点 **「添加账号」**：
   - **① 开始登录** → 程序关掉 Codex、备份并清空当前登录态，再拉起 Codex；
   - **② 在 Codex 里用要添加的账号完成登录**；
   - **③ 点「我已登录，收录账号」** → 该账号进入列表。
2. 加第二个号就再来一遍（会自动清空上一个号的登录态）。
3. 日常：选中要用的号 → **「切换并使用选中账号」**。

> 「添加账号」与「收录当前登录的账号」的区别：前者清空当前登录态去登新号；后者不打断当前登录，只把 `auth.json` 原地快照进槽（用于刷新已有账号的 token）。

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

## 配置（settings.json）

程序目录下的可选配置文件，属于数据文件，升级不覆盖：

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

**Codex 目录探测顺序**：`settings.json` 的 `codex_home` > 环境变量 `CODEX_HOME` > `%USERPROFILE%\.codex` > `%LOCALAPPDATA%\codex`。界面右下角可点击修改。

## 命令行

```
HyperCodex.exe                       打开界面
HyperCodex.exe --nogui               只打印各账号用量后退出
HyperCodex.exe --collect             收录当前 Codex 登录账号
HyperCodex.exe --switch <slot>       直接切到指定槽
HyperCodex.exe --debug               打印 Root / LiveAuth / 各槽状态
HyperCodex.exe --snapshot <png>      离屏渲染主界面截图
HyperCodex.exe --snapshot-add <png>  离屏渲染「添加账号」弹窗
```

exe 编译为 `winexe`，双击看不到控制台输出；要读输出请用 cmd 运行或重定向到文件。

## 数据与隐私

- 账号凭据只存在程序目录 `accounts\acc-*.json`（`auth.json` 快照），**绝不写入账号密码**，只处理 OAuth 登录态。
- `settings.json` 里不要放任何 token / 密码。
- 切换/添加时自动生成 `auth.json.prev`、`auth-before-add-<时间>.json` 备份。
- 会话数据（`~/.codex/sessions`、`thread_history_1.sqlite` 等）**只读**，不删除、不改写、不迁移。
- **`accounts\*.json` 不可跨机器复制**：同一条 refresh token 链两地共用会互相刷废。多机请各自走「添加账号」拿独立 token 链。额度是账号级、存在服务端的，多机看到同一份用量属正常。

## 技术要点

### 切换账号的固定顺序（顺序错了会失效）

1. 关闭 Codex 相关进程
2. 读 live `auth.json`，按 `account_id` 回写到它所属的槽——保住 refresh token 轮换
3. 目标槽 token 剩余 <300s 则续期并回存
4. 备份 `auth.json` → 写入目标账号
5. 携带项目与会话归属（`CarryOverProjectState`）：Codex 把项目列表/会话归属按账号分桶存在 `.codex-global-state.json`，切号时把各桶并回顶层，避免侧边栏变空
6. 启动 Codex

### 外部接口

```
用量    GET https://chatgpt.com/backend-api/wham/usage
订阅    GET https://chatgpt.com/backend-api/accounts/check/v4-2023-04-27
重置卡  GET https://chatgpt.com/backend-api/wham/rate-limit-reset-credits
续期    POST https://auth.openai.com/oauth/token
        grant_type=refresh_token&client_id=app_EMoamEEZ73f0CkXaXp7hrann&scope=openid profile email
```

请求头：`Authorization: Bearer <access_token>`、`chatgpt-account-id: <account_id>`、`originator: codex_cli_rs`。

### 高分屏适配

- `Dpi.Enable()` 在 `Main` 第一行声明 Per-Monitor V2 感知（逐级兜底），避免系统位图拉伸。
- 布局按 96dpi 基准写绝对坐标，构造期按主屏 DPI 等比缩放控件位置与尺寸。
- **字号绝不乘缩放系数**：`Font.Size` 单位是点，DPI 感知进程里 GDI 自动换算像素，再乘就会二次放大导致文字被裁。

### 关键函数（Manager）

| 函数 | 作用 |
|---|---|
| `ResolveCodexHome()` / `SetCodexHome()` | 解析 / 固化 Codex 目录 |
| `ReadAuth()` / `WriteAuth()` | 读写 auth.json（临时文件 + 替换，防写坏） |
| `EnsureFresh()` / `Refresh()` | access token 快到期时续期并回存 |
| `SyncLiveIfSame()` | 续期后若与 live 账号一致，同步写回 auth.json |
| `TryAdoptLiveAuth()` | 登录态失效时从 Codex 当前登录态自动找回 |
| `GetUsage()` / `RefreshUsage()` | 拉用量、汇总成 UsageRow |
| `Switch()` / `CarryOverProjectState()` | 切换账号 / 携带项目状态 |
| `CollectCurrent()` / `StartLoginMode()` | 收录当前登录 / 添加账号第一步 |

## 开发指南

- **编译器是 C# 6 时代的 csc（.NET Framework 自带）**：不要用 `out var`、局部函数、`??=`、模式匹配等 C# 7+ 语法。
- JSON 用 `System.Web.Extensions` 的 `JavaScriptSerializer`，HTTP 用 `HttpWebRequest`，无第三方依赖。
- 覆盖 exe 前先结束进程，否则报 CS0016「文件正在使用」。
- 改布局：新增控件按 96dpi 写绝对坐标，缩放运行期统一做；自绘控件内部坐标按 `Ui.S` 现算，字号只写点数。
- 核对真实渲染用 Win32 `PrintWindow` 抓窗口（`--snapshot` 的 `DrawToBitmap` 是 96dpi Graphics，与真机不一致，不能用来判断文字是否被裁）。
- 自检流程：`build.cmd` → `--debug` → `--snapshot` 看图 → `--nogui` 拉用量 → 涉及写文件先备份再 `--switch` 实测。

## 常见问题

**Q：切换后 Codex 要求重新登录？**
A：可能是另一台机器/其他工具在用同一账号、把 refresh token 刷掉了。程序会先尝试自动找回；若 Codex 当前登录的是别的账号，在该机器上「添加账号」重新登录一次即可。

**Q：用量显示「—」/ 查询失败？**
A：网络无法访问 `chatgpt.com`，或该槽 token 已失效。点「收录当前登录的账号」刷新一次，仍失败就该重登。网络抖动时程序保留上次成功数据并显示灰色「暂不可刷新」。

**Q：切号后侧边栏的项目/会话不见了？**
A：程序切换时会自动携带（`CarryOverProjectState`）。若仍为空，命令行执行一次 `HyperCodex.exe --switch <槽名>` 强制携带，或检查 `global-state.prev.json` 备份。

**Q：切号会不会丢会话？**
A：不会。会话在 `~/.codex/sessions` 与 `thread_history_1.sqlite`，切号只换 `auth.json` 与 UI 状态。

**Q：能不能自动切换？**
A：不做。设计就是「一次一个号、手动切」，避免账号被同时消耗。

## 版本历史

见 [CHANGELOG.md](CHANGELOG.md)。

## 许可证

[MIT](LICENSE)