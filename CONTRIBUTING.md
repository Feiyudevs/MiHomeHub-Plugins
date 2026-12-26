# 参与贡献

## 提交插件（默认 JavaScript）

> 不会写代码：按 [docs/ai-plugin-guide.md](docs/ai-plugin-guide.md) 把 [AI-PROMPT.md](AI-PROMPT.md) 交给豆包 WorkBuddy 等 AI 助手，说清公司和 App / 小程序名称即可，由它带你采集资料、生成并校验代码，你只负责点几下和确认。
>
> 不想装 Git：在 GitHub 网页点 **Add file → Create new file**，文件名框直接输入 `plugins/<id>/manifest.json`（输入 `/` 自动建文件夹），再依次加 `index.js`、`README.md`，提交时选 **Create a new branch … start a pull request** 提 PR。已有同品牌目录时只改原目录，不要新建。
>
> 只是先给朋友用：`tools/package.ps1` 打出的 `.mhplugin` 文件可直接分享，对方在 MiHomeHub「插件 → 从文件安装」即可使用；再把它提 PR 到这里，就能让所有用户安装。感谢你为社区出一份力！

1. Fork 本仓库。
2. **先看这个品牌是不是已经有插件**：去 `plugins/` 里找同一品牌的文件夹（例如美的固定是 `plugins/midea/`）。
   - **已有**：直接在原文件夹里继续加设备 / 改代码，不要新建第二个同品牌目录或换一个 id；在 `manifest.json` 的 `contributors` 数组里加上自己的名字（保留原有作者和贡献者），并把 `version` 加一。
   - **没有**：再运行 `pwsh tools/new-plugin.ps1 -Id <id> -Name "<品牌名>" -Author "<你的 GitHub 名>" -Category ac` 从 `templates/brand-plugin-js/` 新建 `plugins/<id>/`。
   - `<id>` 用小写字母、数字、连字符，2~24 位，且与 `manifest.json` 的 `id`、`didPrefix`（`<id>:`）一致；一个品牌只能对应一个 id 和一个目录。
   - 插件是单文件 `index.js`，`module.exports` 导出 `didPrefix` / `discover` / `read` / `write` / `authorize`，全部同步返回普通对象。
3. 填写 `manifest.json`：`name` / `description` / `author` / `contributors` / `version` / `categories` / `auth` / `permissions` / `confirmation`（`runtime` 保持 `js`，`entry` 为 `index.js`）。多人贡献时 `contributors` 列出所有参与者，插件页会合并显示。
4. 写 `README.md`：支持品类、接入方式、已知限制、免责声明（可参考模板）。
5. 本地验证：

   ```powershell
   pwsh tools/validate.ps1
   ```

6. 本地调试：设置 `MIHOMEHUB_PLUGIN_DEV_DIR` 指向插件目录，重启 MiHomeHub，在「接入设置 → 插件」里点「重新加载」即可生效。
7. 提 PR，PR 描述里写清：品牌、支持的品类与型号、接入通道（局域网 / 云端）、测试过的设备、资料来源（公开资料 / 设备通信分析 / 开源参考）。

> 仅当确实需要 .NET 原生能力时才用 C# 插件：`pwsh tools/new-plugin.ps1 ... -Runtime csharp`，写法见 [docs/plugin-dev.md](docs/plugin-dev.md)。C# 目前保留作后续 / 独立备用，不主推。

## 审核

- 每个 PR 必须通过 `validate` 工作流（清单字段、GPL-3.0-only、权限白名单、禁用 API 扫描、入口脚本存在性、同品牌重复检测；C# 额外编译）。
- 维护者按 [docs/review-checklist.md](docs/review-checklist.md) 人工复核后合并。
- 合并后 CI 自动发布并更新 `index.json`，无需手动改索引。

### 两个 PR 撞了同一个品牌怎么办

`tools/validate.ps1` 会按同名品牌名（如「美的」「美的智能」）和同品牌 id 骨架（如 `midea` / `midea2` / `midea-home`）拦截重复插件，但这个检查只有基于**最新 main** 才看得见先合并的那份。因此：

1. 仓库 `main` 分支开启 **Require status checks to pass**（勾选 `validate`）和 **Require branches to be up to date before merging**；
2. 两个同品牌 PR 同时出现时，先合第一个，第二个 PR 必须点 **Update branch** 让 CI 以最新 `main` 重跑；
3. 后一个 PR 按报错提示改成：把设备 / 型号代码并进先合并的 `plugins/<已有id>/`，删除新目录，把作者追加到原 `manifest.json` 的 `contributors`、`version` 加一、README 合并；
4. 若已有品牌 PR 还没合并，则由维护者指定一个目录作为唯一入口，另一个并入；不要两个都合。

> 如果因为分支保护没开导致两个同品牌目录都被合进 `main`：`publish` 工作流会在发布前再次运行 `validate` 并失败，不会生成重复的插件包或更新 `index.json`；此时提一个修复 PR 把两份并成一个目录（保留 `contributors` 里所有人）即可恢复。

## 禁止事项

- JS 插件不能用 `require` / `import()` / `eval` / `new Function`、`process` / `child_process`、`fetch` / `XMLHttpRequest`、`Deno` / `Bun`；网络只能走 `host.http`，域名必须在 `manifest.permissions` 中声明。
- C# 插件（备用）不要在插件里启动进程、读写注册表、P/Invoke、动态加载程序集、访问插件目录以外的用户文件。
- 不要在插件里直接读系统凭据或应用数据目录，凭据一律通过 `host.getCredential / setCredential`（C# 为 `IPluginHost`）。
- 不要在日志、README、Release 说明里出现任何人的账号、密码、令牌、设备编号。
- 不要提交与插件无关的文件或临时产物（`bin/`、`obj/`、`.mhplugin`、`artifacts/` 已忽略）。

## 许可

提交即表示同意以 GPL-3.0-only 授权你的贡献。