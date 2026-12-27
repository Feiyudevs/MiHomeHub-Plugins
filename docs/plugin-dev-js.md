# JS 插件开发指南（主推）

MiHomeHub 品牌插件默认用 **JavaScript** 开发：宿主内置脚本引擎直接执行 `index.js`，不需要安装 .NET SDK、不需要编译，改完保存点一下「重新加载」就能看到效果。C# 原生插件仍保留（`runtime: "csharp"`），作为后续 / 独立备用，新插件一律推荐 JS。

> 不会写代码？先看 **[ai-plugin-guide.md](ai-plugin-guide.md)**，把 [AI-PROMPT.md](../AI-PROMPT.md) 交给豆包 WorkBuddy 等 AI 助手即可。

---

## 1. 文件结构

```
plugins/<id>/
  manifest.json   插件清单（runtime: "js"，entry: "index.js"）
  index.js        插件逻辑（单文件，module.exports 导出）
  README.md       说明、支持品类、已知限制、免责声明
```

JS 插件只支持单文件入口，不支持 `require` 拆成多个脚本；代码都写在 `entry` 指向的 `.js` 里。

### manifest.json 示例

```json
{
  "schema": 1,
  "id": "mybrand",
  "name": "我的品牌",
  "description": "支持 XX 空调的局域网 / 云端接入",
  "author": "your-github-name",
  "contributors": ["your-github-name"],
  "version": "0.1.0",
  "license": "GPL-3.0-only",
  "minHostVersion": "1.1.8",
  "runtime": "js",
  "didPrefix": "mybrand:",
  "entry": "index.js",
  "categories": ["ac"],
  "confirmation": false,
  "auth": [],
  "permissions": ["cloud:api.example.com"]
}
```

- `runtime`：`js`（主推）或 `csharp`（原生备用）；JS 插件不需要 `assembly` / `sdkVersion`。
- **一个品牌只有一个插件目录**：同一个品牌固定用一个 `plugins/<id>/`（例如美的 = `midea`）；后来者要增加设备 / 型号，直接在原目录里扩充代码，并把名字追加到 `contributors` 数组，不要新建第二个同品牌插件。插件页会把 `author` 与 `contributors` 去重合并显示为「作者 A、B」。同一品牌在客户端也只能安装一个。
- `entry`：相对插件目录的 `.js` 脚本路径（不能是绝对路径或含 `..`）。
- `auth`：声明式登录表单，支持 `text` / `password` / `token` / `select`；没有登录填 `[]`。`qr` 仅保留类型，扫码 / 授权类登录改成「粘贴回调链接或授权码」的 `text` / `token` 字段。
- `permissions`：只声明实际用到的 `cloud:域名`（`host.http` 按它做白名单）或 `lan:...` / `storage`。`host.http` 只允许访问白名单域名及其子域名，其余直接报错。
- `confirmation`：零配置局域网广播发现的品牌填 `true`；纯云端账号品牌填 `false`。

---

## 2. index.js 导出约定

```js
module.exports = {
  didPrefix: 'mybrand:',          // 与 manifest.didPrefix 一致
  discover() { /* 返回设备数组 */ },
  read(deviceId) { /* 返回状态对象或 null */ },
  write(deviceId, command) { /* 下发控制，成功无需返回值 */ },
  authorize(fields) { /* 需要登录时才有；fields 键与 manifest.auth[].key 一致 */ },
  panel(deviceId) { /* 可选：标准面板表达不了这台设备时，返回自定义面板 { title, items } */ }
};
```

**硬性要求：所有方法必须是同步函数，直接返回普通对象**（不要 `async` / `Promise`）。宿主在线程池上串行调用它们，单次调用有 20 秒超时；网络慢时在 `host.http` 里调小 `timeoutMs`。

### discover()

返回设备数组，每项字段（都可省略，`id` 必填）：

```js
{
  id: 'stable-device-id',   // 稳定标识（云端设备 id / MAC），不带 didPrefix
  name: '客厅空调',
  model: 'KFR-35GW',
  category: 'ac',           // ac / washer / dryer / oven / vacuum / refrigerator / lamp / water-heater / ...
  typeName: '',             // 可选的品类中文名，如 燃气热水器
  ip: '', port: 0,
  controllable: true,       // 缺少授权暂时不能控制时填 false
  note: '',                 // 不可控时给用户看的一句话
  cloudOwned: true,         // 云端账号名下的设备填 true
  iconUrl: ''
}
```

### read(deviceId)

`deviceId` 不带 `didPrefix`。返回状态对象（认识的字段才写，不认识就省略，不要猜）：

```js
{
  online: true,
  power: true,
  mode: 1,               // 品牌原始模式码（空调：0 自动 / 1 制冷 / 2 除湿 / 3 送风 / 4 制热）
  targetTemp: 26,
  fanLevel: 2,           // 品牌原始档位码
  currentTemp: 27.5,
  quiet: false, turbo: false, light: false,
  running: true, remainingMinutes: 35, status: '洗涤中',
  batteryPercent: 80, waterLevel: 2, mopMode: 0,
  vacuum: {              // 仅扫地机等带基站的设备，可省略
    hasFan: true, hasWater: true, hasMop: true, hasDock: true, hasDry: false, hasDnd: true,
    dndEnabled: false, dndStartHour: 22, dndStartMinute: 0, dndEndHour: 8, dndEndMinute: 0,
    consumables: [{ name: '主刷', percent: 80 }],
    featureText: '', detail: ''
  },
  raw: { /* 原始字段，排障区原样展示 */ },
  props: {               // 仅自定义面板用：key 与 panel().items[].key 一一对应
    light: true, fan: 2, temp: 46
  }
}
```

离线或读不到时返回 `{ online: false }` 或 `null`。

### write(deviceId, command)

`command` 是标准化动作：

```js
{ kind: 'Power', value: 1, mode: null, temperature: null, minutes: null }
```

`kind` 可选值：`Power`、`Mode`、`TargetTemp`、`FanLevel`、`AcEco`、`AcTurbo`、`AcSleep`、`AcFollowMe`、`Start`、`Pause`、`Charge`、`FindMe`、`VacuumFan`、`VacuumWater`、`VacuumMop`、`VacuumDnd`、`VacuumCleanMode`、`Cook`、`ApplianceProgram`、`ApplianceParam1`、`ApplianceParam2`、`ApplianceWaterLevel`、`StartParams`。

- 布尔量用 `value` 的 `1` / `0` 表示。
- 不支持的类型必须抛 `NotSupported`，不要静默成功：

```js
throw new Error('NotSupported: ' + command.kind);
```

- 协议失败抛普通 `Error('说明')`，宿主会把消息报给用户。

### cameraStream(deviceId, options)（摄像头插件可选）

品类为 `camera` 的插件导出 `cameraStream(deviceId, options)`：宿主复用米家摄像头监控画面 UI 与播放链路，打开画面时调用它换取直播地址（`options.high` 为是否优先高清）。返回 `{ url }`，失败返回 `{ error }`；`url` 支持 rtsp / rtmp / http(s) 等 go2rtc 可拉流的源。

```js
cameraStream(deviceId, options) {
  return { url: 'rtsp://...' };   // 或 { error: '登录已失效' }
}
```

### panel(deviceId)（可选：自定义面板 / 自己写 UI）

标准品类（空调 / 洗衣机 / 灯 / 开关…）的面板表达不了这台设备时（例如油烟机、特定净水器、带专有档位的厨电），额外导出 `panel(deviceId)`，返回一个**扁平控件数组**；宿主会把它自动渲染成详情页面板，不需要你写任何界面代码：

```js
panel(deviceId) {
  return {
    title: '油烟机面板',            // 可选，面板标题
    items: [
      { key: 'power', label: '电源', type: 'bool', writable: true, group: '常用' },
      { key: 'fan', label: '风速', type: 'enum', writable: true, group: '常用',
        options: [{ value: 0, label: '关' }, { value: 1, label: '低' }, { value: 2, label: '中' }, { value: 3, label: '高' }] },
      { key: 'light', label: '照明', type: 'bool', writable: true, group: '常用' },
      { key: 'temp', label: '机身温度', type: 'number', unit: '°C', group: '状态' },
      { key: 'delay', label: '延时关机', type: 'number', writable: true, min: 0, max: 10, step: 1, unit: '分钟', stepper: true, group: '设置' }
    ]
  };
}
```

**控件数组字段**

| 字段 | 必填 | 说明 |
| --- | --- | --- |
| `key` | 是 | 字段名，字母开头，只含字母 / 数字 / `_` `-` `.`（≤48 字符），同设备不可重复 |
| `label` | 是 | 控件标题，最多 32 字 |
| `type` | 是 | `bool`（开关）/ `enum`（下拉，需 `options`）/ `number`（数字，滑杆或步进器）/ `text`（只读文本） |
| `writable` | 否 | 是否可写，默认 `false`；`text` 始终只读 |
| `group` | 否 | 分组标题（同组控件排在同一块），默认用面板标题 |
| `options` | enum 必填 | `[{ value: 数字, label: '显示名' }]`，最多 64 项；`value` 必须是整数（协议是字符串码时在插件里做码表映射） |
| `min` / `max` / `step` | number 可写建议填 | 范围与步长（缺省 0~100、步长 1）；`stepper: true` 用加减步进器，否则滑杆 |
| `unit` | 否 | 单位，如 `°C`、`%`、`分钟` |

**和宿主数组怎么接通（三步闭环）**

1. `panel().items` → 宿主转成详情页的「属性数组」（每个控件自动生成一个内部 `siid/piid` 并记住 ↔ `key` 的映射），自动渲染开关 / 下拉 / 滑杆 / 步进器 / 读数；
2. 轮询 `read(deviceId)` → 把每个控件的当前值放进返回对象的 `props`（**键就是 item 的 `key`**；`bool` 写 `true/false`，`enum`/`number` 写数字，`text` 写字符串）→ 宿主按 `props` 更新界面值；
3. 用户在界面上动控件 → 宿主回调 `write(deviceId, { kind: 'SetProp', key: 'fan', value: 2 })`（`bool` 的 `value` 是 `1` / `0`，`enum` 是选项数值，`number` 是数值）→ 插件发品牌指令；下一次 `read()` 再刷新界面。

注意：
- `panel(deviceId)` 应返回静态控件表（不要在里面发网络请求），`read()` 只返回当前值；
- 用自定义面板时建议 `category: 'other'`（填 `ac` / `washer` 等标准品类时，宿主仍会叠加对应标准卡片）；
- 完整可运行示例见 `plugins/_example-panel-js/`；标准品类能表达的设备**不要**再写 `panel()`，直接用内置面板即可。

### authorize(fields)（需要登录时）

`fields` 是对象，键与 `manifest.auth[].key` 一致，值为用户填写的字符串。返回：

```js
{ ok: true, deviceCount: 12, detail: '登录成功' }
// 或
{ ok: false, detail: '账号或密码不正确' }
```

登录成功后用 `host.setCredential('token', token)` 保存令牌；之后用 `host.getCredential('token')` 读取。令牌过期时在 `read` / `write` / `discover` 里自动续期并重试一次。

---

## 3. host 对象（唯一可用的宿主能力）

`index.js` 运行时全局只有 `host`（和调试用的 `console`）。没有 `require`、`process`、`fetch`、文件系统；`validate.ps1` 会拒绝出现这些写法。

| API | 说明 |
| --- | --- |
| `host.log(level, msg)` | 写应用日志，`level`：`debug` / `info` / `warn` / `error`；不要打印令牌、密码、完整手机号 |
| `host.getCredential(key)` | 读取凭据，没有返回 `null`；由宿主加密落盘 |
| `host.setCredential(key, value)` | 保存凭据，空字符串 / `null` 表示删除 |
| `host.storage.read(key)` | 读取插件专属数据（JSON 反序列化后的对象），没有返回 `null` |
| `host.storage.write(key, value)` | 写入任意可 JSON 序列化的数据 |
| `host.storage.remove(key)` | 删除一项数据 |
| `host.http.get(url, options?)` | GET 请求，返回 `{ status, body, json }` |
| `host.http.post(url, body?, options?)` | POST 请求，`body` 可以是对象（自动 JSON）或字符串 |
| `host.http(method, url, options?)` | 通用请求；`options = { headers, body, timeoutMs, raw }` |

说明：

- `key` 只能包含字母、数字、`_ - .`，长度 1~64；`storage` 存在插件自己的数据目录里。
- `host.http` 域名必须在 `manifest.permissions` 里用 `cloud:域名` 声明，支持其子域名；只允许 `http` / `https`。
- 响应体上限 1MB，超时默认 15 秒（`timeoutMs` 范围 1000~30000）。
- `res.json` 是尝试把 `body` 解析成 JSON 的结果，不是 JSON 时为 `null`；`options.raw: true` 时不解析。
- 非 2xx 不会自动抛错，用 `res.status` 自己判断并抛 `Error`。

工具函数：

- `host.md5(str)` / `host.sha1(str)` / `host.sha256(str)` / `host.hmacSha256(key, str)`：返回小写十六进制摘要
- `host.aes256CbcEncrypt(key, iv, str)`：AES-256-CBC（PKCS7）加密，返回小写十六进制
- `host.base64Encode(str)` / `host.base64Decode(str)`
- `host.uuid()`
- `console.log / info / warn / error`：等价于 `host.log('info' / 'warn' / 'error', ...)`

---

## 4. 最小示例

仓库里的 [`plugins/_example-js`](../plugins/_example-js/index.js) 是一台不访问网络的内存示例空调；[`templates/brand-plugin-js`](../templates/brand-plugin-js/index.js) 是带云端接口、登录与控制的骨架模板。

```powershell
# 生成骨架（默认 JS）
pwsh tools/new-plugin.ps1 -Id mybrand -Name "我的品牌" -Author "你的名字" -Category ac
```

---

## 5. 本地调试（不打包、不上架）

把环境变量 `MIHOMEHUB_PLUGIN_DEV_DIR` 指向插件目录（或整个 `plugins/` 目录），启动 MiHomeHub：

```powershell
$env:MIHOMEHUB_PLUGIN_DEV_DIR = (Resolve-Path "plugins/_example-js").Path
```

- 「接入设置 → 插件」页最前面会出现标「本地调试」的插件；
- 改完 `index.js` 保存后点「重新加载」，宿主会销毁旧引擎并重新执行脚本，立即生效；
- 看错误：加载失败原因会直接显示在插件行；`host.log` 的输出写进应用运行日志；
- 多个调试目录用 `;` 分隔。调试地址不要提交进仓库。

---

## 6. 校验、打包与分享

```powershell
pwsh tools/validate.ps1   # 清单字段 / 权限白名单 / 入口脚本存在 / 禁用 API 扫描（JS 不编译）
pwsh tools/package.ps1    # 打出 artifacts/packages/<id>-<version>.mhplugin（manifest.json + index.js + README + LICENSE）
```

- **分享给朋友**：把 `.mhplugin` 发给对方，让对方在 MiHomeHub「设置 → 第三方 → 接入设置 → 插件 → 从文件安装」里选中即可；已装插件也能在插件行点「导出」再分享。
- **上架市场**：把 `plugins/<id>/` 提 PR 到本仓库，合并后 CI 自动打包、发布 Release 并刷新 `index.json`，所有用户刷新插件清单就能安装；想支持更多设备时改版本号再提 PR。
- **隐藏发布**：在 `manifest.json` 增加 `"visibility": "hidden"`。插件仍会打包并写入 `index.json`，下载地址可用，但客户端市场应默认过滤此项；适合测试用户或定向分享。
- 感谢你为社区出的这一份力，欢迎分享你的杰作！

---

## 7. 禁止事项

`validate.ps1` 会扫描 JS 脚本并拒绝以下内容：

- `require(...)`、`import(...)`、`eval(...)`、`new Function`
- `process.*`、`child_process`、`Deno.*`、`Bun.*`
- `fetch(...)`、`XMLHttpRequest`（网络只能走 `host.http`）
- 插件包里不能夹带可执行文件或真实账号 / 令牌 / 设备编号

同时切勿把凭据写进 `index.js`、`README.md`、`docs/protocols/` 或日志；只存 `host.setCredential`。