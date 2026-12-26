# 示例自定义面板（JS）

演示 JS 插件 `panel(deviceId)` 自定义面板的写法：一台内存里的示例油烟机，不接入真实品牌。

- 目录：`plugins/_example-panel-js/`
- 展示内容：电源 / 风速 / 照明 / 机身温度 / 延时关机（switch、enum、滑杆、步进器、只读读数）
- 对应接口：`panel()` 返回控件数组，`read().props` 返回当前值，`write()` 处理 `SetProp` 写回
- 说明文档：[docs/plugin-dev-js.md](../../docs/plugin-dev-js.md)「自定义面板」一节

这个示例目录以下划线开头，不会出现在插件市场索引里；接入真实品牌时复制成 `plugins/<品牌id>/` 并替换协议请求即可。