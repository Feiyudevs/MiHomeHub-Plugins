# 我的品牌（JS 插件）

用 `templates/brand-plugin-js` 生成的插件骨架，默认使用 JavaScript（宿主内置引擎直接执行，无需编译）。

## 文件

- `manifest.json` — 插件清单（`runtime` 为 `js`，`entry` 指向 `index.js`；多人贡献时在 `contributors` 里列出名字）
- `index.js` — 插件逻辑，`module.exports` 导出 `discover` / `read` / `write` / `authorize`

> 同一个品牌只保留一个插件目录：如果 `plugins/` 里已经有这个品牌的文件夹（例如美的 = `plugins/midea/`），请不要新建第二个，直接在原目录里继续扩充设备 / 代码，并把你的名字加到 `contributors`。

## 开发

1. 按实际品牌协议修改 `index.js`（只通过 `host.http` 访问网络，域名要和 `manifest.json` 的 `permissions` 对应）
2. 补全 `manifest.json` 的 `permissions`、`auth`、`categories` 与说明
3. 用 AI 助手开发时，把仓库里的 `AI-PROMPT.md` 直接拖给 AI（不用复制），需要时再附上 `docs/plugin-dev-js.md`

## 本地调试

把环境变量 `MIHOMEHUB_PLUGIN_DEV_DIR` 指向本目录（或 `plugins` 目录），重启 MiHomeHub 后在「接入设置 → 插件」里能看到并「重新加载」。改完 `index.js` 保存后点「重新加载」即可生效。

## 打包分享 / 上架

```powershell
pwsh tools/package.ps1
```

生成的 `artifacts/packages/<id>-<版本>.mhplugin` 可以直接发给别人在「插件 → 从文件安装」里安装，也可以提 PR 上架到插件市场。