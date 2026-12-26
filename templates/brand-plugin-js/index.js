// 品牌 JS 插件模板（MiHomeHub）
// 约定：module.exports 导出 didPrefix / discover / read / write / authorize（不需要登录可删掉 authorize）；
// 标准品类面板表达不了的特殊设备，可额外导出 panel(deviceId) 返回自定义控件数组（见 docs/plugin-dev-js.md）。
// 所有方法都必须【同步】返回普通对象，不要用 async / Promise；需要请求网络一律走 host.http。
// 修改本文件后重新加载插件就会立即生效，不需要编译。

const DID_PREFIX = 'mybrand';

// 内存里缓存最近一次 discover 到的设备（deviceId -> 设备对象）
let _devices = {};

function apiBase() {
  return 'https://api.example.com';
}

function authHeaders() {
  const token = host.getCredential('token');
  return token ? { Authorization: 'Bearer ' + token } : {};
}

function findDevice(deviceId) {
  return _devices[deviceId] || null;
}

module.exports = {
  didPrefix: 'mybrand:',

  // 登录后 / 手动刷新时调用：返回设备数组，字段含义见 docs/plugin-dev-js.md
  discover: function () {
    const token = host.getCredential('token');
    if (!token) {
      host.log('info', '尚未登录，暂时没有可发现的设备');
      _devices = {};
      return [];
    }
    const res = host.http.get(apiBase() + '/devices', { headers: authHeaders() });
    if (res.status !== 200 || !res.json) throw new Error('获取设备列表失败：HTTP ' + res.status);
    const list = Array.isArray(res.json) ? res.json : (res.json.devices || []);
    _devices = {};
    return list.map(function (raw) {
      const id = String(raw.id);
      _devices[id] = raw;
      return {
        id: id,
        name: raw.name || ('设备 ' + id),
        model: raw.model || '',
        category: 'ac',
        typeName: '',
        ip: raw.ip || '',
        controllable: true,
        cloudOwned: true
      };
    });
  },

  // 读取一台设备的当前状态；不认识的字段直接不写，不要猜
  read: function (deviceId) {
    const device = findDevice(deviceId);
    if (!device) return { online: false };
    const res = host.http.get(apiBase() + '/devices/' + encodeURIComponent(deviceId) + '/state', {
      headers: authHeaders()
    });
    if (res.status !== 200 || !res.json) return { online: false };
    const state = res.json;
    return {
      online: state.online !== false,
      power: !!state.power,
      mode: state.mode,              // 品牌原始模式码：0 自动 / 1 制冷 / 2 除湿 / 3 送风 / 4 制热
      targetTemp: state.targetTemp,
      fanLevel: state.fanLevel,      // 品牌原始档位码
      currentTemp: state.currentTemp,
      raw: state                       // 排障区原样展示
    };
  },

  // 下发一条标准指令；不支持的类型务必抛 NotSupported
  write: function (deviceId, command) {
    let path;
    switch (command.kind) {
      case 'Power':
        path = command.value ? '/power/on' : '/power/off';
        break;
      case 'Mode':
        path = '/mode/' + Math.round(command.value);
        break;
      case 'TargetTemp':
        path = '/temperature/' + Math.round(command.value);
        break;
      case 'FanLevel':
        path = '/fan/' + Math.round(command.value);
        break;
      default:
        throw new Error('NotSupported: ' + command.kind);
    }
    const res = host.http.post(apiBase() + '/devices/' + encodeURIComponent(deviceId) + path, null, {
      headers: authHeaders()
    });
    if (res.status !== 200) throw new Error('控制失败：HTTP ' + res.status);
  },

  // 需要登录时在 manifest.auth 声明字段；这里用用户填写的账号拿令牌并存进宿主凭据
  authorize: function (fields) {
    const res = host.http.post(apiBase() + '/login', {
      account: fields.account || '',
      password: fields.password || ''
    });
    if (res.status !== 200 || !res.json || !res.json.token) {
      return { ok: false, detail: '账号或密码不正确' };
    }
    host.setCredential('token', res.json.token);
    host.setCredential('account', fields.account || '');
    return { ok: true, deviceCount: 0, detail: '登录成功' };
  }
};