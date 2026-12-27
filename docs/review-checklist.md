# 审核清单

合并 PR 前逐条确认；任意一条不满足打回修改。新插件默认审核 JS（`runtime: "js"`）；C# 插件按同样标准额外检查编译与程序集。

## 清单与许可

- [ ] `plugins/<id>/manifest.json` 的 `id`、`didPrefix` 与目录名一致，未与已有插件冲突
- [ ] 同一品牌只有一个插件目录 / 一个 id / 一个 didPrefix；给已有品牌加设备是在原目录里扩充，不是另建第二个插件
- [ ] 若仓库里已有同品牌（即使目录名 / id 被换成了 `xxx2`、`xxx-home` 等）：要求 PR 改成并入原目录，保留原目录、删除新目录，把后一个作者加入 `contributors`，`version` 加一；不要直接合并两个同品牌目录
- [ ] 若两个同品牌 PR 同时待合：只先合一个，另一个点 Update branch 后按上面规则合并；`validate` 已内置品牌名与品牌 id 骨架重复检测
- [ ] 多人贡献时 `contributors` 已补上贡献者名字（不含空项、不重复），`author` 保留主作者
- [ ] `runtime` 为 `js`（或明确说明为何用 `csharp`）；JS 插件 `entry` 是插件目录内的 `.js` 文件（无绝对路径 / `..`）
- [ ] `license` 为 `GPL-3.0-only`，源码文件头（若有）带 GPL-3.0-only 声明
- [ ] `description`、`README.md` 不含夸大宣传，说明了支持品类、接入方式、已知限制
- [ ] `README.md` 带免责声明（非官方 / 协议来源 / 自用）
- [ ] `version` 符合 semver；改动行为时已提升版本号
- [ ] `categories` 与实际支持品类一致

## 权限与网络

- [ ] `permissions` 最小化：只声明实际使用的局域网端口 / 云端域名
- [ ] JS 插件里所有 `host.http` 请求域名都能在 `permissions` 的 `cloud:域名` 里找到对应项；局域网 HTTP 声明 `lan:http` / `lan:http:<端口>`
- [ ] UDP 收发声明 `lan:udp:<端口>`（广播另需 `lan:broadcast`），TCP / 局域网 WebSocket / 局域网 MQTT 声明 `lan:tcp:<端口>`，且只访问局域网 / 回环地址；云端 WebSocket / MQTT 主机声明 `cloud:域名`
- [ ] 长连接（`host.ws` / `host.mqtt`）用完调用 `close()`；自签证书 broker 才用 `insecure: true`，并在 README 注明
- [ ] `confirmation: true` 仅用于局域网零配置广播发现的品牌；需要账号绑定的品牌为 `false`

## 凭据与隐私

- [ ] 凭据只通过 `host.getCredential / setCredential`（C# 为 `IPluginHost.GetCredential / SaveCredential`）读写，键名语义清晰
- [ ] 没有把账号、密码、令牌、设备 MAC / SN 写进日志、README、示例或 Release 说明
- [ ] 落盘数据只写 `host.storage`（C# 为 `IPluginHost.DataDirectory`）
- [ ] `auth` 表单字段与 `authorize(fields)` 实际读取的键一致；密码 / 令牌字段用 `password` / `token` 类型
- [ ] 回调链接 / 授权码类一次性凭据由用户现场粘贴，不写死在脚本里

## 代码质量

- [ ] `validate` 工作流通过（清单 + 禁用 API 扫描；C# 额外编译）
- [ ] JS 插件的 `discover` / `read` / `write` / `authorize` 都是同步函数，不返回 Promise
- [ ] 生活服务插件（`capabilities: ["service"]`）只导出 `service` 对象时不要导出 `discover`（否则会被当成品牌设备插件加载）；`descriptor` / `fetch` / `authorize` / `authAction` 等 `service` 方法同样必须同步返回普通对象，错误用 `AUTH:` / `TRANSIENT:` 前缀区分登录失效与临时故障
- [ ] `authAction` 返回的 `link`、`authorize` 返回的 `accounts` 与 `credentials` 字段齐全；凭据不写进代码、日志或 `host.storage`
- [ ] `read` 不可读字段省略，不编造值；离线返回 `{ online: false }` 或 `null`
- [ ] `write` 不支持的能力抛 `Error('NotSupported: ...')`，不静默成功
- [ ] 没有超大资源文件（图标 < 100KB，仓库总增量合理）
- [ ] 没有提交 `bin/`、`obj/`、`.mhplugin`、`.zip`、`artifacts/` 等产物

## 协议合规

- [ ] PR 描述说明了协议来源（公开文档 / 接口资料整理 / 开源参考），并附参考链接
- [ ] 没有绕过设备安全机制的越权操作（如未授权的固件刷写、远程锁死等）