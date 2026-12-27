// 小翼管家 / 天翼看家（ehome.21cn.com）摄像头 JS 插件
// 所有方法同步返回；网络只走 host.http，凭据由宿主加密保存。

var BASE = 'https://ehome.21cn.com';
var APP_KEY = '8135869954';
var SECRET = 'nrojDbprTLk0CFE3tiZwWHC1XsQgawf7';
var AES_IV = 'tiZwWHC1XsQgawf7';
var API_VERSION = 'v1.1';
var CLIENT_TYPE = '3';
var OLD_VERSION = '1.0';
var OLD_CLIENT_TYPE = '2000';

var _devices = {};
var _statusAt = 0;

// ---------- 字节 / 编码 ----------

function utf8Encode(str) {
  var out = [];
  for (var i = 0; i < str.length; i++) {
    var c = str.charCodeAt(i);
    if (c < 0x80) {
      out.push(c);
    } else if (c < 0x800) {
      out.push(0xc0 | (c >> 6), 0x80 | (c & 0x3f));
    } else if (c >= 0xd800 && c <= 0xdbff && i + 1 < str.length) {
      var c2 = str.charCodeAt(++i);
      var cp = 0x10000 + ((c - 0xd800) << 10) + (c2 - 0xdc00);
      out.push(0xf0 | (cp >> 18), 0x80 | ((cp >> 12) & 0x3f), 0x80 | ((cp >> 6) & 0x3f), 0x80 | (cp & 0x3f));
    } else {
      out.push(0xe0 | (c >> 12), 0x80 | ((c >> 6) & 0x3f), 0x80 | (c & 0x3f));
    }
  }
  return out;
}

function utf8Decode(bytes) {
  var out = '';
  var i = 0;
  while (i < bytes.length) {
    var b = bytes[i++];
    if (b < 0x80) {
      out += String.fromCharCode(b);
    } else if ((b & 0xe0) === 0xc0 && i < bytes.length) {
      out += String.fromCharCode(((b & 0x1f) << 6) | (bytes[i++] & 0x3f));
    } else if ((b & 0xf0) === 0xe0 && i + 1 < bytes.length) {
      var b2 = bytes[i++];
      var b3 = bytes[i++];
      out += String.fromCharCode(((b & 0x0f) << 12) | ((b2 & 0x3f) << 6) | (b3 & 0x3f));
    } else if ((b & 0xf8) === 0xf0 && i + 2 < bytes.length) {
      var b4 = bytes[i++];
      var b5 = bytes[i++];
      var b6 = bytes[i++];
      var cp = ((b & 0x07) << 18) | ((b4 & 0x3f) << 12) | ((b5 & 0x3f) << 6) | (b6 & 0x3f);
      cp -= 0x10000;
      out += String.fromCharCode(0xd800 + (cp >> 10), 0xdc00 + (cp & 0x3ff));
    } else {
      out += String.fromCharCode(b);
    }
  }
  return out;
}

function bytesToHex(bytes) {
  var s = '';
  for (var i = 0; i < bytes.length; i++) {
    var h = (bytes[i] & 0xff).toString(16);
    if (h.length < 2) h = '0' + h;
    s += h;
  }
  return s;
}

function hexToBytes(hex) {
  var out = [];
  for (var i = 0; i + 1 < hex.length; i += 2) out.push(parseInt(hex.substr(i, 2), 16));
  return out;
}

var B64 = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';

function base64ToBytes(text) {
  var s = String(text || '').replace(/[^A-Za-z0-9+/=]/g, '');
  var out = [];
  var buffer = 0;
  var bits = 0;
  for (var i = 0; i < s.length; i++) {
    var ch = s.charAt(i);
    if (ch === '=') break;
    var v = B64.indexOf(ch);
    if (v < 0) continue;
    buffer = (buffer << 6) | v;
    bits += 6;
    if (bits >= 8) {
      bits -= 8;
      out.push((buffer >> bits) & 0xff);
    }
  }
  return out;
}

// ---------- XXTEA ----------

function toInts(data, includeLength) {
  var n = Math.ceil(data.length / 4);
  var out = [];
  for (var i = 0; i < (includeLength ? n + 1 : n); i++) out.push(0);
  for (var j = 0; j < data.length; j++) out[j >>> 2] |= data[j] << ((j & 3) << 3);
  if (includeLength) out[n] = data.length;
  return out;
}

function fromInts(words, includeLength) {
  var len = words.length << 2;
  var n = includeLength ? words[words.length - 1] : len;
  var out = [];
  for (var i = 0; i < n; i++) out.push((words[i >>> 2] >>> ((i & 3) << 3)) & 0xff);
  return out;
}

function keyWords(key) {
  var k = toInts(key, false);
  while (k.length < 4) k.push(0);
  return k.slice(0, 4);
}

function xxteaEncrypt(data, key) {
  if (!data.length) return data;
  var v = toInts(data, true);
  var k = keyWords(key);
  var n = v.length - 1;
  var z = v[n];
  var sum = 0;
  var q = 6 + Math.floor(52 / (n + 1));
  var DELTA = 0x9e3779b9;
  while (q-- > 0) {
    sum = (sum + DELTA) | 0;
    var e = (sum >>> 2) & 3;
    var p;
    for (p = 0; p < n; p++) {
      var y = v[p + 1];
      v[p] = (v[p] + ((((z >>> 5) ^ (y << 2)) + ((y >>> 3) ^ (z << 4))) ^ ((sum ^ y) + (k[(p & 3) ^ e] ^ z)))) | 0;
      z = v[p];
    }
    var y2 = v[0];
    v[n] = (v[n] + ((((z >>> 5) ^ (y2 << 2)) + ((y2 >>> 3) ^ (z << 4))) ^ ((sum ^ y2) + (k[(n & 3) ^ e] ^ z)))) | 0;
    z = v[n];
  }
  return fromInts(v, false);
}

function xxteaDecrypt(data, key) {
  if (!data.length) return data;
  var v = toInts(data, false);
  var k = keyWords(key);
  var n = v.length - 1;
  if (n < 1) throw new Error('XXTEA 数据过短');
  var y = v[0];
  var q = 6 + Math.floor(52 / (n + 1));
  var DELTA = 0x9e3779b9;
  var sum = (DELTA * q) | 0;
  while (sum !== 0) {
    var e = (sum >>> 2) & 3;
    var p;
    for (p = n; p > 0; p--) {
      var z = v[p - 1];
      v[p] = (v[p] - ((((z >>> 5) ^ (y << 2)) + ((y >>> 3) ^ (z << 4))) ^ ((sum ^ y) + (k[(p & 3) ^ e] ^ z)))) | 0;
      y = v[p];
    }
    var z2 = v[n];
    v[0] = (v[0] - ((((z2 >>> 5) ^ (y << 2)) + ((y >>> 3) ^ (z2 << 4))) ^ ((sum ^ y) + (k[e] ^ z2)))) | 0;
    y = v[0];
    sum = (sum - DELTA) | 0;
  }
  return fromInts(v, true);
}

// ---------- 协议封装 ----------

function formEncode(map) {
  var parts = [];
  for (var key in map) {
    if (Object.prototype.hasOwnProperty.call(map, key)) {
      parts.push(encodeURIComponent(key) + '=' + encodeURIComponent(map[key] === undefined || map[key] === null ? '' : String(map[key])));
    }
  }
  return parts.join('&');
}

function newForm(params) {
  var map = {
    appVersion: '',
    osVersion: '35',
    mobileBrand: 'Android',
    mobileModel: 'Pixel',
    timestamp: String(Date.now())
  };
  for (var key in params) {
    if (Object.prototype.hasOwnProperty.call(params, key)) map[key] = params[key];
  }
  var parts = [];
  for (var k in map) {
    if (Object.prototype.hasOwnProperty.call(map, k)) parts.push(k + '=' + String(map[k]));
  }
  var plain = parts.join('&');
  var encrypted = bytesToHex(xxteaEncrypt(utf8Encode(plain), utf8Encode(SECRET)));
  var signature = host.hmacSha256(SECRET, encrypted + APP_KEY + API_VERSION + CLIENT_TYPE).toUpperCase();
  return formEncode({
    signature: signature,
    params: encrypted,
    appId: APP_KEY,
    version: API_VERSION,
    clientType: CLIENT_TYPE
  });
}

function randomDigits(n) {
  var s = '';
  for (var i = 0; i < n; i++) s += String(Math.floor(Math.random() * 10));
  return s;
}

function legacyForm(method, data, token) {
  var ts = String(Math.floor(Date.now() / 1000));
  var nonce = '1' + randomDigits(15);
  var encrypted = host.aes256CbcEncrypt(SECRET, AES_IV, 'accessToken=' + token + '&data=' + data);
  var toSign = 'appKey' + APP_KEY + 'clientType' + OLD_CLIENT_TYPE + 'method' + method +
    'nonce' + nonce + 'params' + encrypted + 'timestamp' + ts + 'version' + OLD_VERSION;
  var signature = host.hmacSha256(SECRET, toSign).toLowerCase();
  return formEncode({
    method: method,
    appKey: APP_KEY,
    clientType: OLD_CLIENT_TYPE,
    version: OLD_VERSION,
    timestamp: ts,
    nonce: nonce,
    signature: signature,
    params: encrypted
  });
}

function postForm(path, body) {
  var res = host.http.post(BASE + path, body, {
    headers: {
      'Content-Type': 'application/x-www-form-urlencoded',
      'User-Agent': 'okhttp/4.12.0'
    },
    timeoutMs: 12000
  });
  if (res.status < 200 || res.status >= 300) throw new Error('小翼管家接口请求失败：HTTP ' + res.status);
  if (!res.json) throw new Error('小翼管家接口返回格式异常');
  return res.json;
}

function postNew(path, params) {
  return postForm(path, newForm(params));
}

function postLegacy(path, token, data) {
  var method = path.substring(path.lastIndexOf('/') + 1);
  return postForm(path, legacyForm(method, data || '', token));
}

function codeOf(root) {
  if (!root) return null;
  var v = root.result;
  if (v === undefined || v === null) v = root.code;
  if (v === undefined || v === null) return null;
  var n = Number(v);
  return isNaN(n) ? null : n;
}

function messageOf(root) {
  if (!root) return '';
  var m = root.msg || root.MSG || root.message || root.CODE || '';
  return String(m || '');
}

function decryptToken(raw) {
  if (!raw) return raw;
  try {
    var bytes = /^[0-9a-fA-F]+$/.test(raw) && raw.length % 2 === 0
      ? hexToBytes(raw)
      : base64ToBytes(raw);
    if (bytes.length < 8) return raw;
    var plain = utf8Decode(xxteaDecrypt(bytes, utf8Encode(SECRET)));
    if (!plain || /[\x00-\x1f\x7f]/.test(plain)) return raw;
    return plain;
  } catch (e) {
    return raw;
  }
}

function tokenFrom(root) {
  if (!root) return null;
  var data = root.data || {};
  var raw = data.accessToken || root.accessToken || data.token || '';
  if (!raw) return null;
  return decryptToken(String(raw));
}

// ---------- 设备 ----------

function listOf(root) {
  if (!root) return [];
  if (Array.isArray(root.data)) return root.data;
  if (root.data && Array.isArray(root.data.list)) return root.data.list;
  if (root.data && Array.isArray(root.data.devices)) return root.data.devices;
  if (Array.isArray(root.list)) return root.list;
  return [];
}

function parseDevice(raw, legacy) {
  if (!raw) return null;
  var code = raw.deviceCode || raw.device_code || raw.code || '';
  if (!code) return null;
  var name = raw.cameraNickName || raw.deviceName || raw.cameraTypeName || raw.name || code;
  var status = raw.deviceStatus !== undefined && raw.deviceStatus !== null ? raw.deviceStatus : raw.status;
  var online = status === undefined || status === null ? true : Number(status) === 1;
  var model = raw.cameraType || raw.cameraTypeName || raw.deviceType || 'camera';
  return {
    code: String(code),
    name: String(name),
    model: String(model),
    typeName: String(raw.cameraTypeName || ''),
    online: online,
    legacy: !!legacy,
    raw: raw
  };
}

function collect(list, legacy, seen, out) {
  for (var i = 0; i < list.length; i++) {
    var d = parseDevice(list[i], legacy);
    if (!d || seen[d.code]) continue;
    seen[d.code] = true;
    out.push(d);
  }
}

/// 设备列表接口不带在线状态，单独查一次批量状态（status: 1 在线 / 0 离线）。
function refreshOnline(token, devices) {
  if (!token || !devices || devices.length === 0) return false;
  try {
    var codes = [];
    for (var i = 0; i < devices.length; i++) codes.push(devices[i].code);
    var root = postLegacy('/app2/ehome/device/batchGetDeviceStatus', token, JSON.stringify({ uid: codes.join(',') }));
    var list = root && root.data;
    if (!Array.isArray(list)) return false;
    var map = {};
    for (var j = 0; j < list.length; j++) {
      if (list[j] && list[j].uid !== undefined) map[String(list[j].uid)] = String(list[j].status);
    }
    for (var k = 0; k < devices.length; k++) {
      var s = map[devices[k].code];
      if (s === '1') devices[k].online = true;
      else if (s === '0') devices[k].online = false;
    }
    return true;
  } catch (e) {
    return false;
  }
}

// ---------- 插件导出 ----------

module.exports = {
  didPrefix: 'xiaoyi:',

  authAction: function (action, fields) {
    if (action !== 'send_code' && action !== 'sendCode') return { ok: false, detail: '不支持的操作：' + action };
    var mobile = String((fields && fields.mobile) || '').trim();
    if (!mobile) return { ok: false, detail: '请先填写手机号' };
    try {
      var root = postNew('/gw/accountservice/sendLoginCode', { mobile: mobile });
      var code = codeOf(root);
      if (code === 0) return { ok: true, detail: '验证码已发送' };
      return { ok: false, detail: messageOf(root) || ('发送验证码失败（' + (code === null ? '未知错误' : code) + '）') };
    } catch (e) {
      return { ok: false, detail: String(e && e.message ? e.message : e) };
    }
  },

  authorize: function (fields) {
    var mobile = String((fields && fields.mobile) || '').trim();
    var smsCode = String((fields && (fields.smsCode || fields.code)) || '').trim();
    if (!mobile) return { ok: false, detail: '请填写手机号' };
    if (!smsCode) return { ok: false, detail: '请填写短信验证码' };
    try {
      var root = postNew('/gw/accountservice/smsLoginSubmit', { mobile: mobile, smsCode: smsCode });
      var code = codeOf(root);
      var token = tokenFrom(root);
      if (!token || (code !== null && code !== 0)) {
        return { ok: false, detail: messageOf(root) || (token ? '登录失败' : '登录响应缺少访问令牌') };
      }
      host.setCredential('token', token);
      host.setCredential('mobile', mobile);
      var count = 0;
      try { count = module.exports.discover().length; } catch (e2) { host.log('warn', '登录后拉取设备失败：' + String(e2 && e2.message ? e2.message : e2)); }
      return { ok: true, deviceCount: count, detail: '登录成功' };
    } catch (e) {
      return { ok: false, detail: String(e && e.message ? e.message : e) };
    }
  },

  discover: function () {
    var token = host.getCredential('token');
    if (!token) {
      _devices = {};
      return [];
    }
    var rawNew = null;
    var rawOld = null;
    var errNew = '';
    var errOld = '';
    try {
      rawNew = postNew('/app/share/device/getDeviceList', { accessToken: token });
    } catch (e) { errNew = String(e && e.message ? e.message : e); }
    try {
      rawOld = postLegacy('/app2/ehome/device/e_getDeviceList', token, '');
    } catch (e) { errOld = String(e && e.message ? e.message : e); }

    var devices = [];
    var seen = {};
    if (rawNew) collect(listOf(rawNew), false, seen, devices);
    if (rawOld) collect(listOf(rawOld), true, seen, devices);

    if (devices.length === 0) {
      var okNew = rawNew && codeOf(rawNew) === 0;
      var okOld = rawOld && codeOf(rawOld) === 0;
      if (!okNew && !okOld) {
        var msg = messageOf(rawNew) || messageOf(rawOld) || errNew || errOld || '获取设备列表失败';
        throw new Error(msg);
      }
    }

    if (devices.length > 0) refreshOnline(token, devices);

    _devices = {};
    _statusAt = Date.now();
    var result = [];
    for (var i = 0; i < devices.length; i++) {
      var d = devices[i];
      _devices[d.code] = d;
      result.push({
        id: d.code,
        name: d.name || ('摄像头 ' + d.code),
        model: 'xiaoyi.' + (d.model || 'camera'),
        category: 'camera',
        typeName: d.typeName || '摄像头',
        controllable: false,
        note: '',
        cloudOwned: true
      });
    }
    return result;
  },

  read: function (deviceId) {
    var token = host.getCredential('token');
    if (token && Date.now() - _statusAt > 15000) {
      var list = [];
      for (var k in _devices) {
        if (Object.prototype.hasOwnProperty.call(_devices, k)) list.push(_devices[k]);
      }
      if (refreshOnline(token, list)) _statusAt = Date.now();
    }
    var d = _devices[deviceId];
    if (!d) return { online: true };
    return {
      online: d.online !== false,
      raw: {
        deviceCode: d.code,
        cameraType: d.model,
        cameraTypeName: d.typeName,
        online: d.online !== false
      }
    };
  },

  write: function (deviceId, command) {
    throw new Error('NotSupported: ' + (command && command.kind ? command.kind : ''));
  },

  // 打开监控画面时由宿主调用：换取实时流地址
  cameraStream: function (deviceId, options) {
    var high = !options || options.high !== false;
    var token = host.getCredential('token');
    if (!token) return { error: '请先登录小翼管家' };
    var types = high ? ['1', '0'] : ['0', '1'];
    var lastError = '';
    for (var i = 0; i < types.length; i++) {
      try {
        var root = postNew('/gw/accountservice/getDeviceMediaUrl', {
          accessToken: token,
          deviceCode: deviceId,
          mediaType: types[i]
        });
        var data = root && root.data ? root.data : {};
        var url = (root && root.url) || data.url || data.mediaUrl || '';
        if (url) return { url: String(url) };
        var code = codeOf(root);
        if (code === 50082) lastError = '设备流媒体服务暂不可用，请稍后重试';
        else if (code === 50021) lastError = '登录已失效，请重新登录小翼管家';
        else lastError = messageOf(root) || ('获取视频地址失败' + (code === null ? '' : '（' + code + '）'));
      } catch (e) {
        lastError = String(e && e.message ? e.message : e);
      }
    }
    return { error: lastError || '获取视频地址失败' };
  }
};