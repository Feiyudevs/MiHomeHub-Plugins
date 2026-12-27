# MiHomeHub 插件社区

给 [MiHomeHub](https://github.com/Feiyudevs/MiHomeHub) 加新品牌电器的插件仓库。

不会写代码也没关系：**把整个文件夹交给 AI，说清品牌和 App，剩下的它来做。**

---

## 一、想让家里的品牌电器也能接入？

只需要四步，不需要懂编程。

**第 1 步：把整个项目下载到电脑**

在 GitHub 页面点绿色的 **Code → Download ZIP**，解压到本地任意文件夹（比如 `D:\MiHomeHub-Plugins`）。

会用 Git 的话，也可以：

```
git clone https://github.com/Feiyudevs/MiHomeHub-Plugins.git
```

> 一定要下载  
> **整个文件夹**  
> ，不要只拿其中一两个文件。

**第 2 步：把文件夹交给 AI 助手**

打开 **豆包 WorkBuddy**（或其它能读写本地文件的 AI 助手），把**整个项目文件夹添加进它的工作区 / 项目目录**，并允许它读写文件、执行命令。

**第 3 步：把任务书文件拖给 AI**

直接把 [AI-PROMPT.md](AI-PROMPT.md) **拖进 AI**，再补上你知道的信息：

- 公司 / 品牌名称，例如「海信」「XX 智能」
- 它家的 App 或微信小程序名称
- 你家里的设备型号和类型，例如「空调」「热水器」「燃气表」

AI 会接着带你走完剩下的流程，你只在手机上按它说的点几下、在电脑上点确认就行。

**第 4 步：调试与安装（AI 写好插件后）**

AI 写完 `plugins/<品牌id>/index.js` 并跑通校验后，会让你把插件装进 MiHomeHub 试一下，可以自己动手，也可以交给 AI：

**你手动做（不用碰命令）**

- **最简单，手动放插件文件夹**：把整个 `plugins/<品牌id>/` 文件夹复制到 `%APPDATA%\Feiyu\MiHomeHub\plugins\<品牌id>\<版本号>\`（在资源管理器地址栏粘贴 `%APPDATA%\Feiyu\MiHomeHub\plugins` 回车就能打开），重启 MiHomeHub，**设置 → 第三方 → 插件中心**，列表里就有它了；AI 改完 `index.js` 后，把文件复制覆盖过去，在插件页点一下按钮重新加载（或重启 MiHomeHub）即可生效。
- **手动压缩 zip 导入（分享给朋友也这样）**：把插件文件夹（`manifest.json` + `index.js` 等）右键压缩成 `.zip`；在 MiHomeHub 的 **设置 → 第三方 → 插件 → 从文件安装** 里选中这个 zip 即可安装。直接压缩整个插件文件夹也行（多一层文件夹也能识别）；zip 后缀保持 `.zip` 或改成 `.mhplugin` 都可以，从文件安装两种都认。

**让 AI 做（把命令丢给它）**

- **AI 一条命令调试（改代码最快）**：不用打包、不用安装，让 AI 把插件文件夹设为 MiHomeHub 的本地调试目录（设置环境变量 `MIHOMEHUB_PLUGIN_DEV_DIR`，值是插件文件夹的完整路径，例如 `D:\MiHomeHub-Plugins\plugins\haiXin`），然后重启 MiHomeHub，**设置 → 第三方 → 插件中心**，最前面就会多出一个带「本地调试」标记的插件。AI 改完 `index.js` 后，你点一下按钮重新加载就生效，不用重新打包。
- **让 AI 打安装包（最接近正式安装）**：让 AI 执行 `pwsh tools/package.ps1`，生成 `artifacts/packages/<id>-<版本>.mhplugin` 文件；在 MiHomeHub 的 **设置 → 第三方 → 插件 → 从文件安装** 里选中它即可安装。这个 `.mhplugin` 也可以直接发给朋友安装。

装好后按 AI 给的清单试一遍：**登录 → 看读数 → 点一下控制 → 重启 MiHomeHub 再看一次**。哪一步不对就把现象或报错告诉 AI，它改完你再点「重新加载」或重新安装即可。

> 现在调试用的账号、令牌、设备编号只留在你自己电脑上，**不要提交到仓库**。

---

## 二、你负责什么，AI 负责什么？

| 你只需要做                  | AI 会帮你做              |
| ---------------------- | -------------------- |
| 说出品牌、App / 小程序、设备类型    | 判断怎么接入，列出需要哪些资料      |
| 按 AI 指引在手机上点几下、配合导出记录  | 整理登录、令牌、设备列表、读数和控制方式 |
| 在 MiHomeHub 里试一下设备能不能用 | 写插件、改错、检查、打包、提交      |
| 点确认                    | 告诉你每一步做完了没有、下一步做什么   |

> 采集到的账号、令牌、设备编号只放在你自己电脑上，  
> **不要提交到仓库**  
> 。

更详细的图文流程（含微信小程序授权、水电燃气怎么取密钥、怎么用 `.mhplugin` 分享）看这里：[零基础指南](docs/ai-plugin-guide.md)。

---

## 三、同一个品牌只保留一个插件

比如「美的」固定放在 `plugins/midea/`。

- 后来的人想增加美的的其它型号或设备，**直接在这个文件夹里改**，不要另建「美的 2」或别的文件夹；
- 改完把自己的名字加到 `manifest.json` 的 `contributors` 里，插件页会把所有贡献者合并显示为「作者 张三、李四」；
- 同一个品牌在 MiHomeHub 里也只能装一个，避免设备重复或登录互相冲突；
- 万一两个人同时建了两个美的目录：**合并时只留先合并的那一个**，后一个 PR 会被要求把代码并进原目录、把名字补进 `contributors` 后再合，不会出现两个美的插件。

---

## 四、只想安装现成插件？

打开 MiHomeHub → **设置 → 第三方 → 接入设置 → 插件**：

- 页面上会列出社区里已经做好的插件，点「安装」即可；
- 朋友发来的 `.mhplugin` 文件，点「从文件安装」就能装；
- 装好的插件在列表里点「导出」，也能再分享给别人。

---

## 五、把插件分享给别人 / 上架到市场

- **只发给朋友**：让 AI 执行打包，生成一个 `.mhplugin` 文件，直接发给对方，对方在 MiHomeHub「插件 → 从文件安装」里选中即可。
- **让所有人都能装**：把做好的插件提交到本仓库（让 AI 帮你提 PR）。审核通过后会自动上架，所有用户在插件页刷新一下就能看到。
- **隐藏但允许下载**：在 `manifest.json` 增加 `"visibility": "hidden"`。它仍会发布并保留下载地址，但客户端市场应默认过滤隐藏项；拿到 `.mhplugin` 文件或专属下载地址的用户仍可安装。
- **给已有品牌加设备**：在原来的品牌文件夹里改，版本号加一，并把你的名字加进 `contributors`，再提 PR 即可。

感谢你为社区出的这一份力，欢迎分享你的作品！

---

## 六、给开发者 / 给 AI 助手看的资料

新插件默认用 **JavaScript** 编写：单文件 `index.js`，宿主直接运行，不用编译。C# 原生插件代码保留作后续备用；想参考真实品牌的完整实现，可以看 [`plugins/midea/`](plugins/midea/)（美的）、[`plugins/gree/`](plugins/gree/)（格力）、[`plugins/roborock/`](plugins/roborock/)（石头）、[`plugins/tuya/`](plugins/tuya/)（涂鸦）和 [`plugins/haier/`](plugins/haier/)（海尔）。

| 想了解           | 看这里                                                  |
| ------------- | ---------------------------------------------------- |
| 有哪些品牌 / 中文对照 | [plugins/README.md](plugins/README.md)（自动生成）        |
| 零基础让 AI 做插件   | [docs/ai-plugin-guide.md](docs/ai-plugin-guide.md)   |
| 给 AI 的任务书     | [AI-PROMPT.md](AI-PROMPT.md)                         |
| JS 插件怎么写、怎么调试 | [docs/plugin-dev-js.md](docs/plugin-dev-js.md)       |
| C# 原生插件（备用）   | [docs/plugin-dev.md](docs/plugin-dev.md)             |
| 审核标准          | [docs/review-checklist.md](docs/review-checklist.md) |
| 参与贡献          | [CONTRIBUTING.md](CONTRIBUTING.md)                   |

**目录说明**

```
plugins/<id>/       做好的插件（_ 开头是示例，不打包上架）
plugins/README.md   插件目录与中文品牌对照表（自动生成，逛仓库先看这个）
templates/          新插件模板（默认 JS）
tools/              校验、打包、发布脚本
docs/               开发文档和审核清单
schema/             清单格式说明
AI-PROMPT.md        发给 AI 的通用任务书
index.json          插件市场列表（自动生成，不用手改）
```

**本地调试（开发时用）**

```
# 让 MiHomeHub 直接加载本地插件，改完脚本点「重新加载」就生效
$env:MIHOMEHUB_PLUGIN_DEV_DIR = (Resolve-Path "plugins/_example-js").Path
```

**生成新插件骨架**

```
pwsh tools/new-plugin.ps1 -Id 品牌id -Name "品牌名" -Author "你的名字" -Category ac
```

---

## 免责声明

本仓库插件均由社区贡献，与各品牌官方无关。资料来自公开信息与设备通信分析，仅供个人自用。请勿用于商业用途或违反当地法律法规的场景。
