# 示例设备（JS）

一个不访问网络的 JavaScript 内存示例插件：一台示例空调，演示 `discover` / `read` / `write` 的返回格式。

以 `_` 开头，不打包、不上架，只作开发参考。

## 本地试跑

在启动 MiHomeHub 前设置环境变量，把本地调试目录指向本目录（或 `plugins/`）：

```powershell
$env:MIHOMEHUB_PLUGIN_DEV_DIR = (Resolve-Path "plugins/_example-js").Path
```

重启后到「接入设置 → 插件」里可以看到它，点「重新加载」后设备会像内置品牌一样出现在设备列表。