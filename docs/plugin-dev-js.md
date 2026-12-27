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
- `permissions`：只声明实际用到的能力，宿主在调用时按白名单放行：
  - `cloud:域名`：`host.http` 访问云端域名（含其子域名），以及 `host.ws` / `host.mqtt` 连接该域名；
  - `lan:udp:<port>`：`host.udp.send` / `host.udp.request` 单播，以及广播的目标端口；
  - `lan:broadcast`：`host.udp.broadcast` 局域网广播（需同时写对应的 `lan:udp:<port>`）；
  - `lan:tcp:<port>`：`host.tcp.request` / `host.tcp.open` 的 TCP 端口，以及 `host.ws` / `host.mqtt` 连接局域网地址时对应的端口；
  - `lan:http`（任意端口）或 `lan:http:<port>`：`host.http` 访问局域网 IP / `localhost` / `*.local`；
  - `storage`：`host.storage` 插件数据目录。
  未声明的域名 / 端口 / 地址直接报错；UDP、TCP、局域网 HTTP 仅允许局域网与回环地址，外网地址会被宿主拒绝。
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

### 生活服务插件（`service`）

水电燃气、话费、快递等生活服务插件在 `manifest.json` 里声明 `"capabilities": ["service"]`，`index.js` 不导出 `discover`，只导出 `service` 对象（只导出 `service` 的插件不会被注册成空的品牌设备插件）：

```js
module.exports = {
  didPrefix: 'guizhou-gas:',
  service: {
    descriptor() { /* 返回服务描述 */ },
    authAction(action, fields) { /* 可选：获取授权链接 / 发验证码等辅助动作 */ },
    authorize(fields) { /* 登录并返回绑定的户号与凭据 */ },
    fetch(request) { /* 查询一次快照 */ },
    fetchBillYear(request, year) { /* 可选：按年补拉账单与缴费记录 */ },
    logout() { /* 可选：清理凭据 */ }
  }
};
```

**硬性要求**：`service` 里的方法同样必须同步返回普通对象，不能返回 `Promise`。错误用消息前缀约定宿主行为：

- `throw new Error('AUTH:登录已过期，请重新授权')` → 宿主当作登录失效，引导重新授权；
- `throw new Error('TRANSIENT:接口超时')` → 宿主当作临时故障，退避重试；
- 其它错误也按临时故障处理。`host.*` 抛出的错误可以在 `try/catch` 里接住并转成上述可读消息。

#### descriptor()

返回服务显示信息与展示区块（字段均为小驼峰）：

```js
{
  displayName: '贵州燃气',
  description: '复制授权链接到微信里完成授权，把跳转后的链接粘回来即可查询绑定户号与账单。',
  kinds: ['gas'],                    // 服务类型：electricity / water / gas / broadband / mobile / express
  regions: ['52', '贵州'],           // 可选，适用地区
  capabilities: ['balance', 'arrears', 'bills', 'paymentHistory', 'meterReading'],
  accountLabel: '燃气户号',
  accountPlaceholder: '登录后自动同步绑定户号，也可手动填写燃气户号',
  version: '1.1.0',
  blocks: [
    { type: 'metrics', items: [
      { field: 'currentBill' },
      { label: '账户余额', field: 'balance', format: 'money' },
      { label: '当前欠费', field: 'arrears', format: 'money' },
      { label: '今年用气', field: 'yearUsage', format: 'number', unit: 'm³' }
    ] },
    { type: 'notice' },
    { type: 'tabs', tabs: [
      { type: 'bills', title: '年度账单', field: 'bills' }
    ] },
    { type: 'tariff', title: '气价与阶梯计费', field: 'tariff' }
  ]
}
```

区块 `type`：`metrics`（指标卡）/ `notice`（提示备注）/ `entries`（通用条目）/ `tabs`（页签，内含 `bills` / `payments` / `readings` 等子区块）/ `calendar` / `bills` / `tariff`。`field` 常用值：`balance`、`arrears`、`currentBill`、`yearUsage`、`lastPayment`、`lastPaymentDate`、`lastPaymentAmount`、`dueDate`、`note`、`dailyUsages`、`bills`、`payments`、`readings`、`entries`、`tariff`；指标项 `format`：`money` / `number` / `text` / `date`。

#### authAction(action, fields)

对应 `manifest.authActions`，返回 `{ ok, deviceCount, detail, link }`。`link` 会交给界面显示，供用户复制或点击（例如微信授权链接）；`deviceCount` 填 `0` 即可。

#### authorize(fields)

`fields` 键与 `manifest.auth[].key` 一致，返回：

```js
{
  ok: true,
  detail: '已找到 1 个燃气户号',
  accounts: [
    { accountNo: '12345678', name: '燃气户号', region: '贵州', kind: 'gas', loginAccount: 'openid' }
  ],
  credentials: { token: '...', openid: '...', tenantId: '...', tenantCode: '...' }
}
```

`accounts` 用于登录后自动添加户号，没有可返回空数组；`credentials` 会被宿主加密保存，并在之后的每次 `fetch` / `fetchBillYear` 请求里通过 `request.credentials` 带回。也可同时用 `host.setCredential` 保存额外会话（如某些需要静默续期的令牌）。

#### fetch(request) / fetchBillYear(request, year)

`request` 字段：

```js
{
  accountId: '账号 id',
  accountNo: '户号',
  displayName: '户号名称',
  region: '地区',
  loginAccount: '登录账号',
  credentials: { token: '...', openid: '...' },  // 宿主保存的会话凭据
  includeBills: true,
  includeReadings: true
}
```

`fetch` 返回一次快照（缺的字段可以省略或填 `null`）：

```js
{
  balance: 12.5,
  arrears: 3,
  currentBillAmount: 10.25,
  currentBillPeriod: '2026-12',
  dueDate: '2026-12-31',                   // yyyy-MM-dd 或 null
  lastPaymentDate: '2026-12-10',
  lastPaymentAmount: 10.25,
  yearUsage: 123.4,
  note: '阶梯气价 2.5 / 3.0 元/m³',
  bills: [
    { id: '123:2026-12', period: '2026-12', amount: 10.25, isPaid: false, note: '用气 2 m³' }
  ],
  payments: [
    { id: '123:pay:1', paidOn: '2026-12-10', amount: 10.25, period: '2026-12', method: '微信缴费' }
  ],
  readings: [
    { meterId: '123:month', at: '2026-12-01T00:00:00+08:00', value: 2, unit: 'm³', kind: 'gas', aggregation: 'total' }
  ],
  tariff: { tier: 1, unitPrice: 2.5, averagePrice: 2.5 }
}
```

- `bills[].dueDate` / `paidOn` 用 `yyyy-MM-dd`；`payments[].paidOn` 必填。
- `readings[].aggregation`：`total`（周期量）/ `totalIncreasing`（累计表读数）/ `measurement`；`kind`：`gas` / `water` / `power` / `money`。
- `tariff.tiers` 可选，每项 `{ name, fromValue, toValue, unitPrice }`；`tierRemaining` 可空。
- `fetchBillYear(request, year)` 在账单翻年时按年补拉，返回 `{ bills, payments }` 即可（没有可补的数据返回 `null`）；不导出 `fetchBillYear` 表示不支持按年补拉。
- `logout()` 里调用 `host.setCredential('session', '')` 删掉插件保存的会话凭据；宿主也会清掉它保存的 `credentials`。

完整示例见 [`plugins/guizhou-gas/index.js`](../plugins/guizhou-gas/index.js)。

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
| `host.udp.send(ip, port, data, options?)` | 单播发一次 UDP，返回 `{ bytes }` |
| `host.udp.request(ip, port, data, options?)` | 单播发一次并等第一个回包；超时 / 无回包返回 `null` |
| `host.udp.broadcast(ports, data, options?)` | 局域网广播并收集回包，返回回包数组 |
| `host.tcp.request(ip, port, data, options?)` | 一次 TCP 连接：发数据，读到空闲 / 超时后断开，返回读取结果 |
| `host.tcp.open(ip, port, options?)` | 打开 TCP 会话，返回 `{ write, read, close }` |
| `host.ws.open(url, options?)` | 打开 WebSocket 会话（`ws://` / `wss://`），返回 `{ send, recv, close }` |
| `host.mqtt.connect(options)` | 连接 MQTT broker（3.1.1 / 5.0，支持 TLS），返回 `{ subscribe, publish, recv, close }` |
| `host.sm3(text, options?)` | SM3 摘要，返回小写十六进制 |
| `host.sm4Encrypt(data, key, options?)` | SM4 加密（CBC / ECB，PKCS7 / 无填充） |
| `host.sm4Decrypt(data, key, options?)` | SM4 解密 |
| `host.sm2Encrypt(data, publicKeyHex, options?)` | SM2 公钥加密（默认 C1C3C2，输出带 `04` 前缀 hex） |
| `host.sm2Decrypt(data, privateKeyHex, options?)` | SM2 私钥解密 |
| `host.decompress(data, options?)` | 解压 gzip / zlib / deflate 数据，返回指定编码的字符串 |

说明：

- `key` 只能包含字母、数字、`_ - .`，长度 1~64；`storage` 存在插件自己的数据目录里。
- `host.http` 域名必须在 `manifest.permissions` 里用 `cloud:域名` 声明，支持其子域名；局域网地址需声明 `lan:http` 或 `lan:http:<端口>`。只允许 `http` / `https`。
- 响应体上限 1MB，超时默认 15 秒（`timeoutMs` 范围 1000~30000）。
- `res.json` 是尝试把 `body` 解析成 JSON 的结果，不是 JSON 时为 `null`；`options.raw: true` 时不解析。
- 非 2xx 不会自动抛错，用 `res.status` 自己判断并抛 `Error`。

### 局域网 UDP / TCP（`host.udp` / `host.tcp`）

宿主提供局域网收发原语，插件只需要拼协议；目标地址必须是局域网 IP（10/8、172.16/12、192.168/16、169.254/16）或回环地址，UDP / TCP 还需在 manifest 里声明对应端口。

**编码**：`data` 默认按 `utf8` 收发，可选 `encoding: 'hex' | 'base64' | 'latin1'`（`latin1` 即二进制字符串：每个字符按低 8 位转成一个字节，适合拼二进制包）。回包对象总带 `data`、`base64`、`hex` 三种形式，按需取用。

```js
// 格力局域网发现（UTF-8 JSON）
const replies = host.udp.broadcast(7000, '{"t":"scan"}', { timeoutMs: 1000 });
// replies: [{ ip, port, data, base64, hex }, ...]

// 美的局域网发现（二进制探测包，发到 6445 和 20086 两个端口）
const hits = host.udp.broadcast([6445, 20086], '5a5a011148009200...', {
  encoding: 'hex',
  timeoutMs: 1200,
  hosts: ['192.168.1.50']   // 路由器挡广播时的手动 IP（可选）
});

// 单播问一台设备
const reply = host.udp.request('192.168.1.20', 7000, '{"t":"scan"}', { timeoutMs: 1500 });
```

`host.udp.broadcast(ports, data, options?)`

- `ports`：端口或端口数组；每个端口都要在 manifest 声明 `lan:udp:<port>`，并且要声明 `lan:broadcast`。
- `options`：`encoding`、`timeoutMs`（默认 1500）、`hosts`（额外单播的局域网 IP 数组）、`repeats`（重复发包轮数，默认 2）、`maxReplies`（最多收集回包数，默认 128）。
- 宿主会同时发 `255.255.255.255` 和各已启用网卡的子网广播（避免 TUN 虚拟网卡把广播截走），窗口内收到的回包全部返回。

**TCP 会话**

```js
// 一次性请求-响应（连上→发→读到空闲 200ms 或超时→断开）
const res = host.tcp.request('192.168.1.20', 6444, frameHex, {
  encoding: 'hex', timeoutMs: 5000, idleMs: 200, maxBytes: 65536
});
// res: { data, base64, hex, bytes, eof }

// 长连接会话（协议需要先握手 / 多轮请求响应 / 按长度分帧时用）
const conn = host.tcp.open('192.168.1.20', 6444, { timeoutMs: 5000, encoding: 'hex' });
try {
  conn.write(frameHex, { encoding: 'hex' });          // 返回 { bytes }
  const head = conn.read({ bytes: 6, timeoutMs: 5000 }); // 精确读满 6 字节；超时 / 断连抛错
  const body = conn.read({ bytes: Number(head.hex.slice(-4)), timeoutMs: 5000 });
  // 帧长不固定时：conn.read({ timeoutMs: 3000, idleMs: 150, maxBytes: 8192 })
} finally {
  conn.close();   // 用完必须关；120 秒无操作的会话宿主也会自动回收
}
```

- `conn.read(options?)`：传 `bytes: N` 精确读满 N 字节；不传则读到空闲 `idleMs`（默认 200）、达到 `maxBytes` 或 `timeoutMs` 后返回；返回 `{ data, base64, hex, bytes, eof }`，对端关闭时 `eof: true`。
- 连接失败、写失败、精确读取超时 / 断连都会抛 `Error('...')`，插件里用 `try/catch` 转成可读错误。
- 同一插件的 JS 方法由宿主串行调用，不需要在脚本里自己加锁；TCP 会话尽量在一个方法里开完用完并 `close()`。

### WebSocket / MQTT 长连接（`host.ws` / `host.mqtt`）

云端地址用 `cloud:域名` 授权（含 `wss://` 与 TLS MQTT）；局域网 / 回环地址用 `lan:tcp:<端口>` 授权。会话可存在模块级变量里跨调用复用，用完记得 `close()`；600 秒无操作的会话宿主会自动回收。

**WebSocket**

```js
const ws = host.ws.open('wss://gw.example.com/userag?token=xxx', {
  timeoutMs: 10000,               // 连接超时，默认 10000
  headers: { 'X-Client': 'mihomehub' },  // 可选
  encoding: 'utf8'                // recv 默认按该编码返回 data
});
try {
  ws.send('{"cmd":"HeartBeat"}');                  // 文本帧；options 可传 encoding，binary: true 发二进制帧
  const msg = ws.recv({ timeoutMs: 5000, maxBytes: 1048576 });
  // msg: { data, base64, hex, bytes, binary, timeout, closed }
  if (!msg.timeout && !msg.closed) { /* 处理 msg.data / msg.hex */ }
} finally {
  ws.close();
}
```

- `ws.recv` 超时返回 `{ timeout: true, closed: false, ... }` 不抛错；连接断开返回 `{ closed: true, ... }`；单条消息上限 4MB。
- `ws.send(data, { encoding?, binary? })` 支持 `utf8` / `hex` / `base64` / `latin1`。

**MQTT**

```js
const mqtt = host.mqtt.connect({
  host: 'mqtt.example.com', port: 8883, tls: true,
  insecure: false,                 // true 跳过证书校验（部分品牌 broker 用自签证书）
  protocol: 4,                     // 4 = MQTT 3.1.1，5 = MQTT 5.0，默认 4
  clientId: 'app_0123456789abcdef',
  username: 'uid', password: 'token',
  keepAliveSec: 60, timeoutMs: 10000
});
try {
  mqtt.subscribe('devices/status', { qos: 1, timeoutMs: 5000 });   // 也可传主题数组
  mqtt.publish('devices/cmd', '{"power":1}', { qos: 1, encoding: 'utf8', timeoutMs: 5000 });
  const msg = mqtt.recv({ timeoutMs: 5000 });
  // msg: { topic, data, base64, hex, bytes, timeout, closed }
} finally {
  mqtt.close();
}
```

- 订阅 / 发布支持 QoS 0 / 1；二进制载荷用 `encoding: 'hex' | 'base64'` 发，收到的消息总带 `data` / `base64` / `hex`。
- 握手失败（CONNACK 非 0）或订阅被拒（SUBACK 0x80）会抛错；`recv` 超时返回 `timeout: true`，断开返回 `closed: true`。
- 宿主后台自动按 `keepAliveSec / 2` 发 PINGREQ 心跳。

### 国密（`host.sm3` / `host.sm4Encrypt` / `host.sm4Decrypt` / `host.sm2Encrypt` / `host.sm2Decrypt`）

```js
host.sm3('abc');                       // 小写 hex；options.encoding 可选 utf8 / hex / base64 / latin1
const enc = host.sm4Encrypt('{"a":1}', '0123456789abcdef', {
  mode: 'cbc', iv: 'fedcba9876543210', // 密钥 / iv 都必须 16 字节
  encoding: 'utf8', outputEncoding: 'base64'
});
host.sm4Decrypt(enc, '0123456789abcdef', { mode: 'cbc', iv: 'fedcba9876543210', encoding: 'base64', outputEncoding: 'utf8' });
// payload 常用编码：encoding / outputEncoding / keyEncoding / ivEncoding，默认 utf8；mode 默认 cbc（ecb 不用 iv），padding 可选 'pkcs7'（默认）或 'none'
const wrapped = host.sm2Encrypt('hello', publicKeyHex, { mode: 'C1C3C2', outputEncoding: 'hex' });
host.sm2Decrypt(wrapped, privateKeyHex, { encoding: 'hex', outputEncoding: 'utf8' });
```

- SM4 `key`（以及 CBC 的 `iv`）必须 16 字节；`keyEncoding` / `ivEncoding` 可传 `hex` / `base64` / `utf8`。
- SM2 公钥支持 130 位 `04||X||Y` 或 128 位 `X||Y`（自动补 `04`）；私钥为 64 位 hex；`mode` 支持 `C1C3C2`（默认）/ `C1C2C3`；加密输出默认带 `04` 前缀的小写 hex，解密输入不带 `04` 会自动补上。

### 解压（`host.decompress`）

用于处理服务端压缩载荷（例如海尔网关推送的 `DigitalModel` 里 `args` 是 base64 包着的 zlib / gzip JSON）：

```js
const argsJson = host.decompress(argsRaw, { encoding: 'base64', outputEncoding: 'utf8' });
const args = JSON.parse(argsJson);
```

- `options.format`：`auto`（默认，按文件头自动识别 gzip / zlib，其余按 raw deflate）、`gzip`、`zlib`、`deflate`。
- `options.encoding`：输入数据的编码，默认 `base64`，可选 `hex` / `utf8` / `latin1`。
- `options.outputEncoding`：输出编码，默认 `utf8`，可选 `hex` / `base64` / `latin1`。
- `options.maxBytes`：解压结果上限，默认 8MB（最大 32MB）；超过上限抛错。
- 数据损坏或格式不匹配会抛 `Error('解压失败…')`，可用 `try/catch` 接住。宿主所有 `host.*` 抛出的错误都可以在 JS 里用 `try/catch` 捕获。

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
- `fetch(...)`、`XMLHttpRequest`（网络只能走 `host.http` / `host.udp` / `host.tcp` / `host.ws` / `host.mqtt`）
- 插件包里不能夹带可执行文件或真实账号 / 令牌 / 设备编号

同时切勿把凭据写进 `index.js`、`README.md`、`docs/protocols/` 或日志；只存 `host.setCredential`。