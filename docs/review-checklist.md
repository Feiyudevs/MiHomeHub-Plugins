# 审核清单

合并 PR 前逐条确认；任意一条不满足打回修改。

## 清单与许可

- [ ] `plugins/<id>/manifest.json` 的 `id`、`didPrefix` 与目录名一致，未与已有插件冲突
- [ ] `license` 为 `GPL-3.0-only`，源码文件头带 GPL-3.0-only 声明
- [ ] `description`、`README.md` 不含夸大宣传，说明了支持品类、接入方式、已知限制
- [ ] `README.md` 带免责声明（非官方 / 协议来源 / 自用）
- [ ] `version` 符合 semver；改动行为时已提升版本号
- [ ] `categories` 与实际支持品类一致

## 权限与网络

- [ ] `permissions` 最小化：只声明实际使用的局域网端口 / 云端域名
- [ ] 源码里的网络请求域名都能在 `permissions` 里找到对应项
- [ ] `confirmation: true` 仅用于局域网零配置广播发现的品牌；需要账号绑定的品牌为 `false`

## 凭据与隐私

- [ ] 凭据只通过 `IPluginHost.GetCredential / SaveCredential` 读写，键名语义清晰
- [ ] 没有把账号、密码、令牌、设备 MAC / SN 写进日志、README、示例或 Release 说明
- [ ] 落盘数据只写 `IPluginHost.DataDirectory`
- [ ] `auth` 表单字段与 `IPluginAuthFlow` 实际读取的键一致；密码 / 令牌字段用 `password` / `token` 类型

## 代码质量

- [ ] `validate` 工作流通过（危险 API 扫描 + 编译）
- [ ] `ReadAsync` 不可读字段留 `null`，不编造值；离线返回 `Online = false`
- [ ] `WriteAsync` 不支持的能力抛 `NotSupportedException`，不静默成功
- [ ] 没有超大资源文件（图标 < 100KB，仓库总增量合理）
- [ ] 没有提交 `bin/`、`obj/`、`.zip` 等产物

## 协议合规

- [ ] PR 描述说明了协议来源（公开文档 / 抓包 / 开源参考），并附参考链接
- [ ] 没有绕过设备安全机制的越权操作（如未授权的固件刷写、远程锁死等）