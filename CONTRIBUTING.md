# 参与贡献

## 提交插件

1. Fork 本仓库。
2. 从 `templates/brand-plugin/` 复制到 `plugins/<id>/`：
   - `<id>` 用小写字母、数字、连字符，2~24 位，且与 `manifest.json` 的 `id`、`didPrefix`（`<id>:`）一致。
   - 把工程名、程序集名、命名空间里的 `MyBrand` 换成自己的品牌名。
3. 填写 `manifest.json`：`name` / `description` / `author` / `version` / `categories` / `auth` / `permissions` / `confirmation`。
4. 写 `README.md`：支持品类、接入方式、已知限制、免责声明（可参考模板）。
5. 本地验证：

   ```powershell
   pwsh tools/validate.ps1
   ```

6. 提 PR，PR 描述里写清：品牌、支持的品类与型号、接入通道（局域网 / 云端）、测试过的设备、是否逆向自公开资料。

## 审核

- 每个 PR 必须通过 `validate` 工作流（清单字段、GPL-3.0-only、权限白名单、危险 API 扫描、编译）。
- 维护者按 [docs/review-checklist.md](docs/review-checklist.md) 人工复核后合并。
- 合并后 CI 自动发布并更新 `index.json`，无需手动改索引。

## 禁止事项

- 不要在插件里启动进程、读写注册表、P/Invoke、动态加载程序集、访问插件目录以外的用户文件。
- 不要在插件里直接读系统凭据或应用数据目录，凭据一律通过 `IPluginHost`。
- 不要在日志、README、Release 说明里出现任何人的账号、密码、令牌、设备编号。
- 不要提交与插件无关的文件或二进制产物（`bin/`、`obj/` 已忽略）。

## 许可

提交即表示同意以 GPL-3.0-only 授权你的贡献。