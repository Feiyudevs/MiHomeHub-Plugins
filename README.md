# MiHomeHub-Plugins

[MiHomeHub](https://github.com/Feiyudevs/MiHomeHub) 的第三方品牌插件社区仓库。

- 每个品牌一个插件，放在 `plugins/<id>/`，提交 PR 经审核合并后由 CI 自动打包发布并更新 `index.json`。
- MiHomeHub 客户端只读根目录的 `index.json`（GitHub raw，失败回落 jsDelivr 镜像）来展示与安装插件。
- 所有插件必须使用 GPL-3.0-only 许可（与主程序一致），且为非官方社区插件。

## 目录

```
plugins/<id>/        品牌插件（id = did 前缀去掉冒号；_ 开头的目录为示例/草稿，不上架）
  manifest.json      插件清单（字段见 schema/manifest.schema.json）
  README.md          说明、支持的品类、已知限制、免责声明
  src/               插件源码（类库工程，只引用 SDK）
sdk/                 插件 SDK（MiHomeHub.Plugin.Sdk），宿主提供，不打进插件包
schema/              manifest 与 index 的 JSON Schema
templates/           新插件模板
tools/               校验 / 打包 / 发布 / 生成索引脚本
docs/                开发文档与审核清单
index.json           客户端读取的插件市场索引（CI 生成，勿手改）
```

## 提交新品牌

1. 复制 `templates/brand-plugin/` 到 `plugins/<id>/`，改目录名、工程名、`manifest.json` 与命名空间。
2. 实现 `IBrandPlugin` / `IThirdPartyProvider`（需要登录的再实现 `IPluginAuthFlow`），详见 [docs/plugin-dev.md](docs/plugin-dev.md)。
3. 本地跑 `pwsh tools/validate.ps1` 确认清单与编译通过。
4. 提 PR，按 [docs/review-checklist.md](docs/review-checklist.md) 审核。
5. 合并到 `main` 后 CI 自动：打包 zip → 建 Release `tag = <id>-v<version>` → 更新 `index.json`。

## 版本与下架

- 插件改版本：改 `manifest.json` 的 `version` 提 PR，合并即发布新的 Release。
- 下架插件：把 `id` 加进 `index.json` 的 `revoked` 数组（维护者操作），客户端刷新后禁用并提示卸载。

## 免责声明

本仓库中的插件均由社区贡献，与各品牌官方无关，协议信息来自公开资料与逆向分析，仅用于个人自用设备的接入。请勿用于商业用途或违反所在地法律法规的场景。