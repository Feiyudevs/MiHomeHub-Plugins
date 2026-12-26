# 零基础：让 AI 帮你做一个品牌插件（JavaScript）

> 不会写代码也能参与：**你只需要告诉 AI「哪个公司、哪个 App / 小程序、哪台设备」，其余全部由 AI 接手**——确定需要哪些接口、给出采集步骤、整理协议、写 JS 插件、跑校验、改错、提 PR。
> 插件默认使用 **JavaScript**（宿主内置引擎直接执行 `index.js`，不用安装 .NET、不用编译）；C# 原生插件只作为后续 / 独立备用保留。
>
> **开始前准备**：先把整个仓库下载到本地（`git clone https://github.com/Feiyudevs/MiHomeHub-Plugins.git`，或在 GitHub 点 `Code → Download ZIP` 解压到本地目录），再把**整个项目文件夹添加进豆包 WorkBuddy 等 AI 助手的工作区 / 项目目录**（允许读写文件与执行命令），最后把根目录的 [`AI-PROMPT.md`](../AI-PROMPT.md) **直接拖给 AI**（不用复制内容），按下面的流程走。工作区里要有完整仓库（`plugins/`、`tools/`、`templates/`、`docs/`），不能只放任务书这一个文件。

---

## 0. 你只需要准备这些

- **公司 / 品牌名称**，例如「海信」「科龙」「XX 智能」；
- **它家的 App 或微信小程序名称**（哪个平台登录、哪台设备要接）；
- 要支持的**设备型号 / 品类**（例如空调、热水器、洗衣机）；
- 手机和电脑，以及 **豆包 WorkBuddy** 等 AI 助手（允许它读写本仓库文件夹、执行命令）；
- 已装 **PowerShell 7**（`pwsh`）用来跑仓库里的校验 / 打包脚本；JS 插件不需要 .NET SDK。

**不需要**会编程，**不需要**自己研究接口，也**不需要**自己判断某个字段是干嘛的——这些交给 AI。

---

## 1. 分工一览

| 阶段 | 你做什么 | AI 做什么 |
| --- | --- | --- |
| ① 定方向 | 说清公司、App / 小程序、设备型号与品类 | 确认品牌 id、品类、接入通道（局域网直连 / 云端账号 / 混合） |
| ② 采集接口资料 | 按 AI 的指引，在手机或电脑上打开对应的 App / 小程序，登录并操作一次设备；把导出的调试记录文件路径告诉 AI（或让 AI 一步步教你导出） | 写好协议笔记 `docs/protocols/<id>.md`：登录令牌、设备清单、状态回读、控制指令；缺哪条就告诉你再点哪里补采 |
| ③ 生成插件 | 无 | 从 JS 模板生成 `plugins/<id>/`：写 `index.js`（`module.exports` 导出 `didPrefix` / `discover` / `read` / `write` / `authorize`）并补全 `manifest.json`（`runtime: "js"`）与 `README.md` |
| ④ 本地校验 | 无 | 跑 `pwsh tools/validate.ps1`，把报错全部改到通过（JS 插件不编译，只查清单与禁用写法） |
| ⑤ 真机试装 | 在 MiHomeHub「设置 → 第三方 → 接入设置 → 插件」里点安装 / 重载、登录、试读数与控制 | 设置本地调试目录让你直接重载；按报错修改 `index.js`，保存后点「重新加载」即可 |
| ⑥ 上架 / 分享 | 确认没有隐私内容，同意后点合并 / 让 AI 提 PR；或先用 `.mhplugin` 发给朋友 | 打包 `.mhplugin`、检查改动、写 PR 说明、提 PR；合并后 CI 自动发布并刷新 `index.json` |

> 采集用的调试代理工具（手机端 Reqable / ProxyPin / Stream，电脑端 Reqable / Proxyman / mitmproxy）让 AI 根据你的手机系统给出具体设置步骤即可，不用提前研究。
> **只采集自己账号、自己设备的调试记录**；记录文件里含真实账号、令牌、设备编号，只放在本机给 AI 看，绝不提交、不发群、不贴到公开 Issue。

---

## 2. 接口资料：全流程说明（AI 为主，你配合操作）

### 2.1 先告诉 AI 三件事

1. 公司 / 品牌名；
2. App 或小程序名称（以及它大概在什么平台：iOS / Android / 微信小程序）；
3. 你要接的设备型号和品类。

AI 会先列出它需要确认的几类接口，然后给你一份「点几下就能完成」的采集步骤。

### 2.2 需要确认的四类接口

| 类别 | 通常长什么样 | 用来做什么 |
| --- | --- | --- |
| 登录 / 换取令牌 | 登录、短信验证码、微信授权、`/oauth/token` | 插件 `authorize(fields)`：用户填的字段 → 换令牌 → `host.setCredential` 保存 |
| 令牌续期 | 刷新请求、带刷新令牌 / cookie 的请求 | 过期自动续期，不用用户天天重登 |
| 设备清单 | `/devices`、`/user/devices`、家庭设备列表 | 插件 `discover()`：设备 id、名字、型号、品类 |
| 状态回读 | `/device/{id}/status`、状态推送 | 插件 `read(deviceId)`：映射成标准状态字段 |
| 控制指令 | `/device/{id}/command`、`/control` | 插件 `write(deviceId, command)`：把标准动作翻成品牌指令 |

### 2.3 手机 App 类：AI 会带你完成的采集动作

你只需要按 AI 说的操作，通常是：

1. 在电脑上打开调试代理工具，按 AI 给的方式让手机走电脑代理（同一 Wi-Fi、手动代理、信任证书）；
2. 手机上打开对应 App：**退出后重新登录一次**（账号密码 / 短信验证码 / 微信授权都行）→ 回首页刷出**设备列表** → 点进设备等它刷新**状态** → 做一次**控制动作**（开/关、调温度、切模式、启动程序等）→ 杀后台重开让它自动续期一次；
3. 在工具里导出这次调试记录（HAR 或相关请求的 curl），把文件路径告诉 AI。

如果某类接口没出现，AI 会明确说「缺登录 / 缺续期 / 缺控制」，再告诉你补点哪里，不会自己猜。

### 2.4 微信小程序类

两种常见方式，AI 会根据你的情况选：

- **电脑微信打开同一个小程序**，在电脑上开启调试代理采集（很多小程序的请求电脑上能直接看到）；
- **授权链接 / 授权码方式**：在小程序里完成「绑定账号 / 授权登录」，把跳转回来后的完整回调链接复制出来（形如 `https://xxx/auth/callback?code=一次性授权码&state=...`）交给 AI，AI 会和换取令牌的请求对上。

一次性授权码很快过期，**不要写死在代码里**——插件让用户在客户端粘贴新的授权链接或授权码，现场换取令牌后用 `host.setCredential(...)` 保存。

**App 内置密钥 / 签名**：有些品牌的接口需要 `sign` / `nonce` / 加密参数，AI 会从调试记录里复刻算法并在 `index.js` 里用纯 JS 实现（摘要可用 `host.md5` / `host.sha1` / `host.sha256` / `host.base64Encode`），不引入任何第三方包。

### 2.5 水电燃气类（国网 / 南网 / 贵州燃气这类）

方法和上面一致，常见两条通路：

- **账号密码 / 短信登录**：手机号 + 密码或短信验证码 → 会话令牌 → 户号列表、账单、逐日用量。验证码由用户临时填写，插件在 `manifest.auth` 里只提供「手机号 / 验证码」表单字段，`authorize(fields)` 现场换取令牌后保存。
- **微信授权**：小程序 / 公众号完成授权后，用户把回调链接里的授权码（或登录后的会话）粘贴给插件，由插件换长期令牌；授权凭据只存本机 `host.setCredential`。
- 如果是智能水表 / 燃气表 / 热水器 / 壁挂炉这类**可读数可控制的设备**，AI 按普通设备插件即可；某些 App 在登录后还需要在 App 里「绑定户号 / 添加表具」，告诉用户按 AI 指引点一次，再回到调试记录里看新增的户号与读数请求。

> 当前边界：插件 SDK 只开放了**设备类**插件（发现 → 读数 → 控制）。南网 / 国网 / 贵州燃气这种**账单类**接入目前只内置在主程序里，插件市场还没有账单面板接口。
> 想做智能水表、燃气表、热水器、壁挂炉这类**设备**可以直接按设备插件做；想做水 / 燃气**账号账单**类，先在仓库提 Issue 说明品牌和已整理的接口资料，维护者评估扩展 SDK 后再开始。

### 2.6 局域网设备（没有账号的）

很多空调、灯、插座可以在同一 Wi-Fi 里直接通信。AI 会让你采集一次局域网发现/控制记录（或参考公开协议资料），在 `manifest.json` 里声明 `lan:broadcast` / `lan:udp:端口` / `lan:tcp:端口` / `lan:mdns`，并把 `confirmation` 设为 `true`（扫到的设备需用户确认「添加」才进列表）。

---

## 3. AI 写代码时对应的约定（JavaScript）

AI 从 `templates/brand-plugin-js/` 生成 `plugins/<id>/`（或运行 `pwsh tools/new-plugin.ps1 -Id <id> -Name "<品牌名>" -Author "<作者>" -Category ac`），只需写单文件 `index.js`，导出下面几个**同步**方法（完整字段说明见 [plugin-dev-js.md](plugin-dev-js.md)）：

| 导出方法 | 用途 | 关键要求 |
| --- | --- | --- |
| `didPrefix` | did 前缀 | 与 `manifest.didPrefix` 一致，如 `mybrand:` |
| `discover()` | 设备清单 | 返回设备数组，`id` 稳定（云端设备 id / MAC，不带前缀）；网络失败抛 `Error` |
| `read(deviceId)` | 状态回读 | 认识的字段映射成标准字段，原始字段放 `raw`；不认识就省略不编造；离线返回 `{ online: false }` |
| `write(deviceId, command)` | 控制指令 | `command.kind` 不支持的抛 `Error('NotSupported: ...')`，不静默成功 |
| `authorize(fields)` | 登录 / 换取令牌 | 需要登录时才写；字段键与 `manifest.auth[].key` 一致；成功后 `host.setCredential(...)` 保存 |
| `panel(deviceId)` | 自定义面板（可选） | 标准品类面板表达不了的设备（油烟机 / 净水器 / 专有档位厨电）才写：返回控件数组 `{ title, items }`，`read().props` 按相同 `key` 回值，`write` 处理 `SetProp` |

**需要额外写 UI 怎么办**：插件不用自己画界面。AI 识别出设备是标准面板覆盖不了的特殊形态时，在 `index.js` 里导出 `panel(deviceId)` 返回一个**控件数组**（`bool` 开关 / `enum` 下拉 / `number` 滑杆或步进器 / `text` 只读），宿主自动把它铺成详情页的「自定义面板」；然后 `read(deviceId)` 把每个控件当前值放进 `props`（键就是 item 的 `key`），`write(deviceId, command)` 接收 `{ kind: 'SetProp', key, value }` 翻成品牌指令——**控件数组 → props 当前值 → SetProp 写回** 三者用同一个 `key` 对齐。字段说明与完整示例见 [`plugin-dev-js.md`](plugin-dev-js.md) 和 `plugins/_example-panel-js/`；标准品类能表达的设备不要写 `panel()`。

`host` 对象是插件唯一的宿主能力入口：`host.log`、`host.getCredential / setCredential`、`host.storage.read / write / remove`、`host.http.get / post`、`host.md5 / sha1 / sha256 / base64Encode / base64Decode / uuid`。**不能用** `require` / `process` / `fetch` / `eval`，也不用引入 npm 包；网络请求的域名必须在 `manifest.permissions` 里用 `cloud:域名` 声明。

`manifest.json` 的 `auth` 表单字段目前支持 `text` / `password` / `token` / `select`；`qr` 只是协议保留类型，客户端暂未做扫码交互，扫码 / 授权类登录统一改成「粘贴回调链接或授权码」的 `text` / `token` 字段。

**同一个品牌只保留一个插件**：一个品牌固定一个 `plugins/<id>/` 目录和一个 `didPrefix`（如美的 = `plugins/midea/`，仓库里已有一份真实完整的美的插件可作参考）。后来的人想增加同一品牌的其它型号 / 设备，直接在这个目录里扩充代码，把自己的名字追加到 `contributors` 数组（保留原有 `author` 与 `contributors`），不要新建第二个同品牌插件。插件页会把 `author` 与 `contributors` 合并显示为「作者 A、B」；客户端对同一品牌也只允许安装一个插件。如果两个人同时提了同品牌的两个目录，仓库检查会拦下后合并的那个（同品牌名或 `midea` / `midea2` / `midea-home` 这类同品牌 id 都算重复），把代码并进先合并的目录、名字补进 `contributors` 再合即可。

> C# 原生插件（`runtime: "csharp"`）的实现方式见 [plugin-dev.md](plugin-dev.md)，仅作为后续 / 独立备用保留，新插件默认一律用 JS。

---

## 4. 校验与真机试装（AI 执行，你确认）

```powershell
pwsh tools/validate.ps1   # 清单 + 权限白名单 + 禁用 API 扫描（JS 不用编译）
pwsh tools/package.ps1    # 打出 artifacts/packages/*.mhplugin（manifest.json + index.js + README + LICENSE）
```

试装几种方式，从简到繁任选：

- **手动放插件文件夹（最省事）**：把整个 `plugins/<id>/` 文件夹复制到 `%APPDATA%\Feiyu\MiHomeHub\plugins\<id>\<版本号>\`，重启 MiHomeHub 后「接入设置 → 插件」里就会出现；改完 `index.js` 覆盖过去点「重新加载」或重启即可。
- **手动压缩成 zip 导入**：把插件文件夹（`manifest.json` + `index.js` 等）压成 `.zip`（后缀 `.zip` / `.mhplugin` 均可，整文件夹带一层目录也认），在「接入设置 → 插件 → 从文件安装」里选中即可。
- **调试阶段（AI 一条命令，最快）**：AI 设置 `MIHOMEHUB_PLUGIN_DEV_DIR` 指向 `plugins` 目录（或单个插件目录），启动 MiHomeHub 后「插件」页最前面就会出现标「本地调试」的插件；AI 改完 `index.js` 保存后，点一下「重新加载」立即生效，不用编译、不用打包也不用索引。
- **上架前完整验证**：AI 把本地 `index.json` 和 `.mhplugin` 起一个本地服务，设置 `MIHOMEHUB_PLUGIN_INDEX` 指向它，在「设置 → 第三方 → 接入设置 → 插件 → 刷新清单」里走一遍下载、校验、安装、登录、更新、卸载。

- 设备 id 稳定，不会因为换 IP / 改名重复或丢失；
- 读数与官方 App 一致，控制后能回读确认；
- 令牌过期会自动续期一次并重试，不会直接报失败；
- 签名 / 时间戳按采集到的请求复刻，留出时钟误差。

---

## 5. 提交上架

1. AI 检查 `git status`：不得出现调试记录文件、真实令牌 / 账号 / 设备编号、`bin` / `obj` / `zip`；
2. AI 按 `.github/pull_request_template.md` 写 PR 描述：品牌、品类与型号、接入通道、协议资料来源与参考链接、测试情况、已知限制；
3. 推送分支、开 PR 前先问你确认；
4. CI 自动跑 `validate.ps1`，维护者按 [`review-checklist.md`](review-checklist.md) 审核合并，合并后 CI 自动打包、建 Release、更新 `index.json`，所有用户刷新插件清单就能看到。

不想用 GitHub 也可以：在仓库提 Issue 选「品牌需求」模板，把品牌、设备和整理好的协议笔记发给维护者，或让 AI 帮你完成 fork + PR，你只在浏览器点一下确认。

### 5.1 分享你的杰作：`.mhplugin` 插件文件

`pwsh tools/package.ps1` 打出来的 `artifacts/packages/<id>-<version>.mhplugin` 就是可以到处分享的插件文件（zip 结构，里面是 `manifest.json` + `index.js` + `README.md` + `LICENSE`）：

- 对方在 MiHomeHub「设置 → 第三方 → 接入设置 → 插件 → 从文件安装」里选中它即可安装并立即生效，不需要联网、不需要清单；
- 已装好的插件在插件行右侧点「导出」也能重新导出成 `.mhplugin` 发给别人；
- 想支持更多设备时，把 `plugins/<id>/` 上传到本仓库（提 PR 或让 AI 帮你提）就能让所有 MiHomeHub 用户搜到、一键安装，还能持续更新。

**感谢你为社区出的这一份力——欢迎分享你的杰作！**

---

## 6. 安全与隐私红线

- 只处理**自己账号、自己设备**的资料，不绕过设备安全机制，不做固件刷写等越权操作。
- 凭据只能走 `host.getCredential / setCredential`（C# 为 `IPluginHost.GetCredential / SaveCredential`），日志和界面提示里不出现令牌、密码、完整手机号。
- JS 插件禁止：`require` / `import()` / `eval` / `new Function`、`process` / `child_process`、`fetch` / `XMLHttpRequest`、`Deno` / `Bun`；C# 插件禁止启动进程、操作注册表、P/Invoke、动态加载程序集、访问插件数据目录以外的用户文件（`validate.ps1` 会直接拒绝）。
- 网络访问只走 `host.http`（C# 为 `HttpClient`）并声明最小化的 `permissions`（`cloud:域名` 或 `lan:端口`）。
- 插件一律 GPL-3.0-only；不提交无权分析的私有凭据、密钥和他人数据。