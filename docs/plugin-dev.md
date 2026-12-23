# 插件开发指南

## 1. 插件是什么

一个品牌插件是一个 .NET 10 类库，实现 SDK 里的 `IBrandPlugin`，包含：

- `manifest.json`：品牌 id、did 前缀、程序集/入口类型、声明式登录表单、权限声明。
- 编译出的 dll：宿主按 manifest 的 `entry` 加载，SDK 由宿主提供（不随插件分发）。

宿主把第三方设备投影成「伪米家设备」：did = `<didPrefix><设备 Id>`，列表、卡片、场景、AI 面板沿用现有界面，插件不需要关心 UI。

## 2. 最小实现

```csharp
public sealed class MyBrandPlugin : IBrandPlugin
{
    public IThirdPartyProvider CreateProvider(IPluginHost host) => new MyBrandProvider(host);
}

public sealed class MyBrandProvider : IThirdPartyProvider
{
    public string DidPrefix => "mybrand:";                       // 与 manifest.didPrefix 一致
    public IReadOnlyList<ThirdPartyDevice> Devices { get; }      // 当前已知设备
    public Task<int> DiscoverAsync(CancellationToken ct);         // 扫局域网 / 拉云端，返回发现数量
    public Task<DeviceSnapshot?> ReadAsync(string deviceId, CancellationToken ct);   // 传 Id（不带前缀）
    public Task WriteAsync(string deviceId, ThirdPartyCommand command, CancellationToken ct);
}
```

要点：

- `ThirdPartyDevice.Brand` 填 manifest 的 `id`；`Id` 是品牌内唯一标识（MAC / 云端设备 id，不含前缀）。
- `ReadAsync` 不认识的字段一律留 `null`，不要猜；原始字段放进 `DeviceSnapshot.Raw`，客户端排障区会原样显示。
- `WriteAsync` 不支持的能力抛 `NotSupportedException`，协议失败抛其他异常——**不要静默成功**。
- `Category` 决定投影成的卡片类型：`ac` / `washer` / `dryer` / `oven` / `vacuum` / `refrigerator` 等。

## 3. 凭据与登录

需要账号 / 令牌的品牌：

1. 在 `manifest.json` 的 `auth` 里声明表单字段：

   ```json
   "auth": [
     { "key": "account", "type": "text", "label": "账号", "required": true },
     { "key": "password", "type": "password", "label": "密码", "required": true },
     { "key": "region", "type": "select", "label": "区域",
       "options": [ { "value": "cn", "label": "中国" }, { "value": "eu", "label": "欧洲" } ] }
   ]
   ```

   支持类型：`text` / `password` / `token` / `select` / `qr`。宿主用通用 UI 渲染，不需要改客户端。

2. 插件类同时实现 `IPluginAuthFlow`：

   ```csharp
   public Task<PluginAuthResult> AuthorizeAsync(IReadOnlyDictionary<string, string> fields, CancellationToken ct)
   ```

   登录成功后用 `host.SaveCredential("refresh_token", token)` 保存；平时用 `host.GetCredential("refresh_token")` 读取。

3. 凭据由宿主加密落盘，键名自己约定；不要把凭据写进 `DataDirectory` 或日志。

## 4. 权限声明

`manifest.json` 的 `permissions` 会在安装时展示给用户，只允许以下格式：

| 写法 | 含义 |
| --- | --- |
| `lan:broadcast` | 局域网广播发现 |
| `lan:udp:7000` / `lan:tcp:8080` | 指定端口的局域网通信 |
| `lan:mdns` | mDNS 发现 |
| `cloud:api.example.com` | 访问指定云端域名 |
| `storage` | 使用插件专属数据目录 |

按实际需要最小化声明；声明外的网络行为在审核时会被拒绝。

## 5. 局域网发现与确认接入

`manifest.json` 的 `confirmation: true` 表示这是零配置局域网发现的品牌：扫到的设备可能是邻居家的，必须用户在客户端确认「添加」（或云端账号档案 `CloudOwned = true` 自动认领）后才会投影成卡片。纯云端 / 需要绑定账号的品牌填 `false`。

## 6. 调试与本地验证

```powershell
# 校验所有插件（清单 + 危险 API 扫描 + dotnet build）
pwsh tools/validate.ps1

# 只看自己的插件
pwsh tools/validate.ps1 -SkipBuild   # 不编译，只查清单与源码

# 打包（生成 artifacts/packages/*.zip 与 metadata.json）
pwsh tools/package.ps1

# 演练发布与索引更新（不实际调 gh）
pwsh tools/publish-release.ps1 -DryRun
pwsh tools/update-index.ps1 -Repo Feiyudevs/MiHomeHub-Plugins
```

客户端加载路径（宿主集成后）：`%APPDATA%\Feiyu\MiHomeHub\plugins\<id>\<version>\`，manifest 与 dll 同目录。

## 7. 禁止使用的 API

`tools/validate.ps1` 会扫描并拒绝以下内容（出现即校验失败）：

- 进程：`System.Diagnostics.Process`、`Process.Start`
- 注册表 / Win32：`Microsoft.Win32`、`Registry`、`DllImport`、`LibraryImport`
- 动态加载：`Assembly.Load*`、`AssemblyLoadContext`、`AppDomain.*`
- 其他：`Environment.FailFast`、`Marshal.GetDelegateForFunctionPointer`、`System.IO.Pipes`、`HttpListener`、`Environment.GetFolderPath`、`SpecialFolder`

需要落盘只写 `IPluginHost.DataDirectory`；需要 HTTP 直接用 `HttpClient`，但域名必须在 `permissions` 里声明。

## 8. SDK 版本

`manifest.sdkVersion` 必须与 `sdk/MiHomeHub.Plugin.Sdk/MiHomeHub.Plugin.Sdk.csproj` 的 `Version` 一致（当前 `1.0.0`）。SDK 只在主版本内保持二进制兼容；破坏性修改会同时提升主版本并更新本文档。