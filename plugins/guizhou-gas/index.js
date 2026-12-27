// 贵州燃气（数联慧云微信服务大厅）生活服务 JS 插件
// 所有方法同步返回；网络只走 host.http，凭据由宿主加密保存。

var BASE_URL = 'https://bc.shulianhuiyun.com/business-hall-admin/';
var TENANT_ID = '1549700407420260355';
var TENANT_CODE = '10000001';
var CLIENT_ID = '1001';
var ORIGIN = 'https://bc.shulianhuiyun.com';
var USER_AGENT = 'Mozilla/5.0 (iPhone; CPU iPhone OS 16_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Mobile/15E148 MicroMessenger/8.0.47 NetType/WIFI Language/zh_CN';
var TIMEOUT_MS = 25000;

var OAUTH_LANDING_URL = 'https://bc.shulianhuiyun.com/';
var OAUTH_APP_ID = 'wx877c386296287c65';
var OAUTH_AUTHORIZE_ENDPOINT = 'https://open.weixin.qq.com/connect/oauth2/authorize';
var WX_AUTH_REDIRECT = 'https://bc.shulianhuiyun.com/portal/wxauth';

// ---------- 基础工具 ----------

function errorMessage(e) {
  if (e === null || e === undefined) return '';
  if (typeof e === 'string') return e;
  if (e.message) return String(e.message);
  return String(e);
}

function authError(message) { return new Error('AUTH:' + message); }
function transientError(message) { return new Error('TRANSIENT:' + message); }

function isObject(v) { return v !== null && typeof v === 'object' && !Array.isArray(v); }

function prop(obj, name) {
  if (obj === null || obj === undefined || typeof obj !== 'object') return undefined;
  if (Array.isArray(obj)) return undefined;
  if (Object.prototype.hasOwnProperty.call(obj, name)) return obj[name];
  var lower = name.toLowerCase();
  var keys = Object.keys(obj);
  for (var i = 0; i < keys.length; i++) {
    if (keys[i].toLowerCase() === lower) return obj[keys[i]];
  }
  return undefined;
}

function textOf(el) {
  if (el === null || el === undefined) return '';
  if (typeof el === 'string') return el;
  if (typeof el === 'number') return String(el);
  if (typeof el === 'boolean') return el ? 'true' : 'false';
  return '';
}

function numberText(el) {
  if (el === null || el === undefined) return '';
  if (typeof el === 'number') return isFinite(el) ? String(el) : '';
  if (typeof el !== 'string') return '';
  return el;
}

function jsonNumber(el) {
  if (el === null || el === undefined) return null;
  if (typeof el === 'number') return isFinite(el) ? el : null;
  if (typeof el !== 'string') return null;
  var s = el.replace(/^\s+|\s+$/g, '')
    .replace(/[¥￥元,]/g, '')
    .replace(/\s+/g, '');
  if (s === '' || !/^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$/.test(s)) return null;
  var n = Number(s);
  return isFinite(n) ? n : null;
}

function pickText(node, names) {
  if (!isObject(node)) return '';
  for (var i = 0; i < names.length; i++) {
    var t = textOf(prop(node, names[i]));
    if (t && t.replace(/\s+/g, '') !== '') return t.replace(/^\s+|\s+$/g, '');
  }
  return '';
}

function pickNumber(node, names) {
  if (!isObject(node)) return null;
  for (var i = 0; i < names.length; i++) {
    var v = prop(node, names[i]);
    if (v === null || v === undefined) continue;
    var n = jsonNumber(v);
    if (n !== null) return n;
  }
  return null;
}

function round(n, digits) {
  if (n === null || n === undefined || !isFinite(n)) return null;
  var f = Math.pow(10, digits);
  return Math.round(n * f) / f;
}

function pad2(n) { return n < 10 ? '0' + n : String(n); }

function fmtNum(n, pattern) {
  if (n === null || n === undefined || !isFinite(n)) return '';
  if (pattern === '0.00') return n.toFixed(2);
  if (pattern === '0.##') {
    var r = Math.round(n * 100) / 100;
    if (Math.abs(r - Math.round(r)) < 1e-9) return String(Math.round(r));
    var s = r.toFixed(2);
    return s.replace(/0+$/, '').replace(/\.$/, '');
  }
  return String(n);
}

function makeDate(y, m, d) {
  if (y < 1900 || y > 2200 || m < 1 || m > 12 || d < 1 || d > 31) return null;
  var dt = new Date(y, m - 1, d);
  if (dt.getFullYear() !== y || dt.getMonth() !== m - 1 || dt.getDate() !== d) return null;
  return dt;
}

function parseDate(el) {
  if (el === null || el === undefined) return null;
  if (typeof el === 'number') {
    var ms = null;
    if (Math.abs(el) > 1000000000000) ms = el;
    else if (Math.abs(el) > 100000000) ms = el * 1000;
    if (ms === null) return null;
    var unixDate = new Date(ms);
    if (isNaN(unixDate.getTime())) return null;
    return makeDate(unixDate.getFullYear(), unixDate.getMonth() + 1, unixDate.getDate());
  }
  if (typeof el !== 'string') return null;
  var s = el.replace(/^\s+|\s+$/g, '');
  if (!s) return null;
  var m = /^(\d{4})[-/.](\d{1,2})[-/.](\d{1,2})(?:$|[ T])/.exec(s);
  if (m) return makeDate(parseInt(m[1], 10), parseInt(m[2], 10), parseInt(m[3], 10));
  m = /^(\d{4})(\d{2})(\d{2})$/.exec(s);
  if (m) return makeDate(parseInt(m[1], 10), parseInt(m[2], 10), parseInt(m[3], 10));
  if (/^[+-]?\d+$/.test(s)) return parseDate(Number(s));
  var parsed = new Date(s);
  if (!isNaN(parsed.getTime()))
    return makeDate(parsed.getFullYear(), parsed.getMonth() + 1, parsed.getDate());
  return null;
}

function formatDate(d, pattern) {
  if (!d) return '';
  var y = d.getFullYear();
  var m = pad2(d.getMonth() + 1);
  var day = pad2(d.getDate());
  if (pattern === 'yyyyMMdd') return String(y) + m + day;
  if (pattern === 'yyyy-MM') return String(y) + '-' + m;
  if (pattern === 'MM-dd') return m + '-' + day;
  return String(y) + '-' + m + '-' + day;
}

function addMonths(date, delta) {
  var y = date.getFullYear();
  var m = date.getMonth() + delta;
  var d = date.getDate();
  var targetY = y + Math.floor(m / 12);
  var targetM = ((m % 12) + 12) % 12;
  var lastDay = new Date(targetY, targetM + 1, 0).getDate();
  if (d > lastDay) d = lastDay;
  return new Date(targetY, targetM, d);
}

function dayNumber(d) {
  return Math.floor(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()) / 86400000);
}

function offsetText(date) {
  var off = -date.getTimezoneOffset();
  var sign = off >= 0 ? '+' : '-';
  var abs = Math.abs(off);
  return sign + pad2(Math.floor(abs / 60)) + ':' + pad2(abs % 60);
}

// ---------- HTTP ----------

function send(method, path, body, token) {
  var url = BASE_URL + path.replace(/^\/+/, '');
  var headers = {
    'Accept': 'application/json, text/plain, */*',
    'Accept-Language': 'zh-CN,zh;q=0.9',
    'User-Agent': USER_AGENT,
    'Origin': ORIGIN,
    'Referer': ORIGIN + '/hallapp/',
    'tenantId': TENANT_ID,
    'tenantCode': TENANT_CODE
  };
  if (token) headers['token'] = token;
  var options = { headers: headers, timeoutMs: TIMEOUT_MS, raw: true };
  if (body !== null && body !== undefined) {
    headers['Content-Type'] = 'application/json';
    options.body = JSON.stringify(body);
  }
  var res;
  try {
    res = host.http(method, url, options);
  } catch (e) {
    throw transientError('贵州燃气接口网络请求失败：' + errorMessage(e));
  }
  var status = res && res.status !== undefined ? Number(res.status) : 0;
  if (status === 401 || status === 403)
    throw authError('贵州燃气登录已过期（HTTP ' + status + '），请重新授权');
  if (status < 200 || status >= 300)
    throw transientError('贵州燃气接口返回异常（HTTP ' + status + '）');
  var text = res && res.body ? String(res.body) : '';
  try {
    return JSON.parse(text);
  } catch (e) {
    throw transientError('贵州燃气接口返回的不是有效 JSON');
  }
}

function dataOf(root) {
  if (!isObject(root)) return null;
  var v = prop(root, 'data');
  return v === undefined ? null : v;
}

function rowsOf(root) {
  function from(node) {
    if (Array.isArray(node)) return node.slice();
    if (isObject(node)) {
      var keys = ['rows', 'list', 'records'];
      for (var i = 0; i < keys.length; i++) {
        var arr = prop(node, keys[i]);
        if (Array.isArray(arr)) return arr.slice();
      }
    }
    return [];
  }
  if (!isObject(root)) return [];
  var topRows = prop(root, 'rows');
  if (Array.isArray(topRows)) return from(topRows);
  var data = dataOf(root);
  if (data !== null && typeof data === 'object') return from(data);
  return [];
}

function ensureSuccess(root) {
  if (root === null || root === undefined || typeof root !== 'object')
    throw transientError('贵州燃气接口返回结构异常');
  var code = jsonNumber(prop(root, 'code'));
  if (code === null) throw transientError('贵州燃气接口返回缺少状态码');
  if (Math.abs(code) < 0.001) return;
  var message = pickText(root, ['msg', 'message']);
  if (Math.abs(code - 401) < 0.001 || Math.abs(code - 403) < 0.001)
    throw authError(message ? '贵州燃气登录已过期：' + message : '贵州燃气登录已过期，请重新授权');
  throw transientError(message ? '贵州燃气接口返回错误：' + message : '贵州燃气接口返回错误（code=' + Math.round(code) + '）');
}

// ---------- 授权链接 / code ----------

function queryValue(query, key) {
  if (!query) return null;
  var s = query.charAt(0) === '?' ? query.substring(1) : query;
  var parts = s.split('&');
  for (var i = 0; i < parts.length; i++) {
    if (!parts[i]) continue;
    var eq = parts[i].indexOf('=');
    var rawKey = eq >= 0 ? parts[i].substring(0, eq) : parts[i];
    var k = rawKey;
    try { k = decodeURIComponent(rawKey); } catch (e) { k = rawKey; }
    if (k.toLowerCase() === key.toLowerCase())
      return eq >= 0 ? parts[i].substring(eq + 1) : '';
  }
  return null;
}

function tryExtractAuthCode(input) {
  var raw = String(input === null || input === undefined ? '' : input).replace(/^\s+|\s+$/g, '');
  raw = raw.replace(/^["'“”\s]+/, '').replace(/["'“”\s]+$/, '');
  if (!raw) return '';
  if (raw.indexOf('://') >= 0 || raw.indexOf('code=') >= 0) {
    var extracted = null;
    var q = raw.indexOf('?');
    if (raw.indexOf('://') >= 0 && q >= 0) {
      var hash = raw.indexOf('#', q);
      extracted = queryValue(raw.substring(q + 1, hash >= 0 ? hash : raw.length), 'code');
    }
    if (!extracted) {
      var idx = raw.indexOf('code=');
      if (idx >= 0) {
        var rest = raw.substring(idx + 5);
        var m = /^[^&#\s\r\n]*/.exec(rest);
        extracted = m ? m[0] : '';
      }
    }
    var decoded = '';
    try { decoded = decodeURIComponent(extracted || ''); } catch (e) { decoded = String(extracted || ''); }
    decoded = decoded.replace(/^\s+|\s+$/g, '');
    return decoded;
  }
  if (raw.length < 16 || raw.length > 64) return '';
  return /^[A-Za-z0-9_-]+$/.test(raw) ? raw : '';
}

function buildAuthorizeUrl(from) {
  var landing = from && String(from).replace(/^\s+|\s+$/g, '') ? String(from).replace(/^\s+|\s+$/g, '') : OAUTH_LANDING_URL;
  var redirect = WX_AUTH_REDIRECT + '?from=' + encodeURIComponent(landing);
  return OAUTH_AUTHORIZE_ENDPOINT + '?appid=' + OAUTH_APP_ID
    + '&redirect_uri=' + encodeURIComponent(redirect)
    + '&response_type=code&scope=snsapi_userinfo&state=STATE#wechat_redirect';
}

// ---------- 登录 / 账号 ----------

function exchangeCode(code) {
  var root = send('POST', 'user/token/authLoginUser', {
    code: code,
    clientId: CLIENT_ID,
    tenantId: TENANT_ID,
    tenantCode: TENANT_CODE,
    thirdPlatform: 1
  }, null);
  var outerCode = jsonNumber(prop(root, 'code'));
  if (outerCode !== null && Math.abs(outerCode) > 0.001) {
    var message = pickText(root, ['msg', 'message']);
    throw authError('微信授权失败：' + (message || ('code=' + Math.round(outerCode))) + '，请重新打开授权链接');
  }
  var data = dataOf(root);
  if (!isObject(data)) throw authError('微信授权失败：未返回登录数据，请重新授权');
  var authData = prop(data, 'authData');
  var authPayload = null;
  if (isObject(authData)) {
    var innerCode = jsonNumber(prop(authData, 'code'));
    if (innerCode !== null && Math.abs(innerCode) > 0.001) {
      var innerMessage = pickText(authData, ['msg', 'message']);
      throw authError('微信授权失败：' + (innerMessage || ('code=' + Math.round(innerCode))) + '，请重新授权');
    }
    authPayload = prop(authData, 'data');
  }
  var token = pickText(data, ['token']);
  var openid = pickText(authPayload, ['openid']);
  if (!openid) openid = pickText(data, ['openid']);
  if (!openid) openid = pickText(authData, ['openid']);
  if (!token || !openid) throw authError('微信授权失败：未返回登录令牌或用户标识，请重新授权');
  var nick = pickText(authPayload, ['wxNickName', 'nickName', 'nickname']);
  if (!nick) nick = pickText(data, ['wxNickName', 'nickName', 'nickname']);
  var tenantId = pickText(data, ['tenantId']);
  var tenantCode = pickText(data, ['tenantCode']);
  return {
    token: token,
    openid: openid,
    tenantId: tenantId || TENANT_ID,
    tenantCode: tenantCode || TENANT_CODE,
    nick: nick
  };
}

function queryBoundAccounts(token, openid) {
  var root = send('GET', 'user/userucuser/list?ucUserId=' + encodeURIComponent(openid) + '&state=1', null, token);
  ensureSuccess(root);
  var rows = rowsOf(root);
  var list = [];
  for (var i = 0; i < rows.length; i++) {
    var row = rows[i];
    var accountNo = pickText(row, ['gasUserNumber', 'userNumber', 'acctId']);
    if (!accountNo) continue;
    list.push({
      accountNo: accountNo,
      userName: pickText(row, ['userName']),
      address: pickText(row, ['gasAddress', 'address']),
      meterNo: pickText(row, ['gasMeterNumber', 'badgeNbr']),
      cisDivision: pickText(row, ['cisDivision']),
      defaultFlag: pickText(row, ['defaultFlag'])
    });
  }
  return list;
}

function queryOpayAmt(token, acctId) {
  var root = send('GET', 'user/customerbilling/getOpayAmt?acctId=' + encodeURIComponent(acctId), null, token);
  ensureSuccess(root);
  return dataOf(root);
}

function queryBillList(token, acctId, startDate, endDate) {
  var path = 'user/customerbilling/getBillList'
    + '?dateStart=' + encodeURIComponent(formatDate(startDate, 'yyyyMMdd'))
    + '&dateEnd=' + encodeURIComponent(formatDate(endDate, 'yyyyMMdd'))
    + '&acctId=' + encodeURIComponent(acctId);
  var root = send('GET', path, null, token);
  ensureSuccess(root);
  return dataOf(root);
}

function queryPayments(token, acctId, startCreateDate, endCreateDate) {
  var all = [];
  for (var page = 1; page <= 10; page++) {
    var root = send('POST', 'api/cloudPayment/orderList', {
      page: page,
      limit: 50,
      gasUserNumber: acctId,
      startCreateDate: startCreateDate,
      endCreateDate: endCreateDate,
      cmPayId: '',
      payStatus: 1
    }, token);
    ensureSuccess(root);
    var rows = rowsOf(root);
    if (!rows.length) break;
    for (var i = 0; i < rows.length; i++) all.push(rows[i]);
    if (rows.length < 50) break;
  }
  return all;
}

// ---------- 账单 / 缴费解析 ----------

function parseTierLines(billRow) {
  var lines = prop(billRow, 'linesList');
  if (!Array.isArray(lines)) return { tiers: [], qtySum: null };
  var candidates = [];
  for (var i = 0; i < lines.length; i++) {
    var line = lines[i];
    var des = pickText(line, ['lineDes', 'lineDescr', 'lineDesc']);
    if (!des) continue;
    var match = /([一二三])阶梯/.exec(des);
    if (!match) continue;
    var tier = match[1] === '一' ? 1 : match[1] === '二' ? 2 : 3;
    var lineSeq = pickText(line, ['lineSeq']);
    var isCurrent = lineSeq === '10' || lineSeq === '11' || lineSeq === '12';
    var qty = pickNumber(line, ['lineQty']);
    var amount = pickNumber(line, ['lineAmt']);
    var unitPrice = null;
    var priceMatch = /￥\s*([0-9]+(?:\.[0-9]+)?)/.exec(des);
    if (priceMatch) {
      var parsed = parseFloat(priceMatch[1]);
      if (!isNaN(parsed)) unitPrice = parsed;
    } else if (qty !== null && qty > 0 && amount !== null) {
      unitPrice = round(amount / qty, 4);
    }
    candidates.push({
      tier: tier,
      unitPrice: unitPrice,
      qty: qty === null ? 0 : qty,
      isCurrent: isCurrent,
      order: candidates.length
    });
  }
  if (!candidates.length) return { tiers: [], qtySum: null };
  var hasCurrent = false;
  for (var c = 0; c < candidates.length; c++) if (candidates[c].isCurrent) hasCurrent = true;
  var selected = [];
  for (var j = 0; j < candidates.length; j++) {
    if (!hasCurrent || candidates[j].isCurrent) selected.push(candidates[j]);
  }
  selected.sort(function (a, b) { return a.order - b.order; });
  var byTier = {};
  var tiers = [];
  var totalQty = 0;
  for (var k = 0; k < selected.length; k++) {
    var item = selected[k];
    totalQty += item.qty;
    if (!byTier[item.tier]) {
      var entry = { tier: item.tier, unitPrice: item.unitPrice, quantity: item.qty };
      byTier[item.tier] = entry;
      tiers.push(entry);
    }
  }
  tiers.sort(function (a, b) { return a.tier - b.tier; });
  return { tiers: tiers, qtySum: totalQty > 0 ? round(totalQty, 2) : null };
}

function parseBills(data, accountId) {
  if (!isObject(data)) return [];
  var bsegNode = prop(data, 'bsegList');
  var rows = null;
  if (isObject(bsegNode)) {
    var arr = prop(bsegNode, 'bseg');
    if (Array.isArray(arr)) rows = arr;
  } else if (Array.isArray(bsegNode)) {
    rows = bsegNode;
  }
  if (!rows) return [];
  var byPeriod = {};
  var order = [];
  for (var i = 0; i < rows.length; i++) {
    var row = rows[i];
    var billDate = parseDate(prop(row, 'billDttm'));
    if (!billDate) billDate = parseDate(prop(row, 'endDate'));
    if (!billDate) continue;
    var amount = pickNumber(row, ['bsegAmt']);
    if (amount === null) continue;
    var period = formatDate(billDate, 'yyyy-MM');
    var cycleStart = parseDate(prop(row, 'startDate'));
    var cycleEnd = parseDate(prop(row, 'endDate'));
    var usage = null;
    var startReading = null;
    var endReading = null;
    var meters = prop(row, 'mtrList');
    if (Array.isArray(meters) && meters.length > 0) {
      var meter = meters[0];
      usage = pickNumber(meter, ['bsegQty']);
      startReading = pickNumber(meter, ['startBsegReading']);
      endReading = pickNumber(meter, ['endBsegReading']);
      if (!cycleStart) cycleStart = parseDate(prop(meter, 'startBsegDt'));
      if (!cycleEnd) cycleEnd = parseDate(prop(meter, 'endBsegDt'));
    }
    var tierInfo = parseTierLines(row);
    if (usage === null) usage = tierInfo.qtySum;
    var payoff = pickText(row, ['payoffFlg', 'payoffFlag']);
    var state = pickText(row, ['state']);
    var stateUpper = state.toUpperCase();
    var payoffUpper = payoff.toUpperCase();
    var isPaid = stateUpper !== 'N' && (payoffUpper === 'Y' || (payoffUpper.length === 0 && stateUpper === 'Y'));
    var noteParts = [];
    if (usage !== null) noteParts.push('用气 ' + fmtNum(usage, '0.##') + ' m³');
    if (cycleStart && cycleEnd)
      noteParts.push(formatDate(cycleStart, 'MM-dd') + '~' + formatDate(cycleEnd, 'MM-dd'));
    if (startReading !== null && endReading !== null)
      noteParts.push('表 ' + fmtNum(startReading, '0.##') + '→' + fmtNum(endReading, '0.##'));
    var bill = {
      id: accountId + ':' + period,
      period: period,
      amount: round(amount, 2),
      dueDate: null,
      isPaid: isPaid,
      paidOn: null,
      paidAmount: null,
      penalty: null,
      note: noteParts.join(' · ')
    };
    var info = {
      bill: bill,
      billDate: billDate,
      usage: usage,
      startReading: startReading,
      endReading: endReading,
      cycleStart: cycleStart,
      cycleEnd: cycleEnd,
      tiers: tierInfo.tiers
    };
    if (byPeriod[period]) {
      if (byPeriod[period].billDate.getTime() > billDate.getTime()) continue;
    } else {
      order.push(period);
    }
    byPeriod[period] = info;
  }
  var list = [];
  for (var p = 0; p < order.length; p++) {
    if (byPeriod[order[p]]) list.push(byPeriod[order[p]]);
  }
  list.sort(function (a, b) { return b.billDate.getTime() - a.billDate.getTime(); });
  return list;
}

function matchBillPeriod(paidOn, amount, infos) {
  var best = null;
  var paidDay = dayNumber(paidOn);
  for (var i = 0; i < infos.length; i++) {
    var info = infos[i];
    if (!info.bill.isPaid) continue;
    if (Math.abs(info.bill.amount - amount) > 0.005) continue;
    var days = paidDay - dayNumber(info.billDate);
    if (days < 0 || days > 70) continue;
    if (!best || info.billDate.getTime() > best.billDate.getTime()) best = info;
  }
  return best ? best.bill.period : null;
}

function parsePayments(rows, accountId, infos) {
  var payments = {};
  var list = [];
  for (var i = 0; i < rows.length; i++) {
    var row = rows[i];
    var paidOn = parseDate(prop(row, 'payTime'));
    if (!paidOn) paidOn = parseDate(prop(row, 'createDate'));
    if (!paidOn) continue;
    var amount = pickNumber(row, ['amountYuan']);
    if (amount === null) {
      var cents = pickNumber(row, ['amount']);
      if (cents !== null) amount = cents / 100;
    }
    if (amount === null) continue;
    var serial = pickText(row, ['tradeNumber', 'masterOrder', 'id']);
    if (!serial) serial = formatDate(paidOn, 'yyyyMMdd') + '-' + fmtNum(amount, '0.00');
    var id = accountId + ':pay:' + serial;
    if (payments[id]) continue;
    var channel = pickNumber(row, ['paymentChannel']);
    var method = channel !== null && Math.abs(channel - 3) < 0.001 ? '微信缴费' : null;
    var p = {
      id: id,
      paidOn: paidOn,
      amount: round(amount, 2),
      period: matchBillPeriod(paidOn, amount, infos),
      method: method
    };
    payments[id] = p;
    list.push(p);
  }
  list.sort(function (a, b) {
    var d = b.paidOn.getTime() - a.paidOn.getTime();
    if (d !== 0) return d;
    return a.id < b.id ? -1 : a.id > b.id ? 1 : 0;
  });
  return list;
}

// ---------- 凭据 ----------

function hasCreds(creds) {
  return !!(creds && String(creds.token || '').replace(/\s+/g, '') && String(creds.openid || '').replace(/\s+/g, ''));
}

function loadStoredSession() {
  try {
    var raw = host.getCredential('session');
    if (!raw) return {};
    var parsed = JSON.parse(raw);
    return isObject(parsed) ? parsed : {};
  } catch (e) {
    return {};
  }
}

function saveSession(creds) {
  try { host.setCredential('session', JSON.stringify(creds)); } catch (e) { /* 保存失败不影响本次登录返回凭据 */ }
}

function buildCreds(login) {
  var creds = {
    token: login.token,
    openid: login.openid,
    tenantId: login.tenantId || TENANT_ID,
    tenantCode: login.tenantCode || TENANT_CODE
  };
  if (login.nick) creds.nick = login.nick;
  return creds;
}

function resolveCreds(request) {
  var raw = request && request.credentials ? request.credentials : {};
  var creds = {};
  if (raw && typeof raw === 'object') {
    var keys = Object.keys(raw);
    for (var i = 0; i < keys.length; i++) {
      if (raw[keys[i]] !== null && raw[keys[i]] !== undefined) creds[keys[i]] = String(raw[keys[i]]);
    }
  }
  if (!hasCreds(creds)) creds = loadStoredSession();
  if (!hasCreds(creds)) throw authError('贵州燃气会话缺少参数，请重新授权');
  return creds;
}

function requireAccountNo(request) {
  var acctId = request && request.accountNo ? String(request.accountNo).replace(/^\s+|\s+$/g, '') : '';
  if (!acctId) throw authError('贵州燃气户号为空，请重新绑定户号');
  return acctId;
}

// ---------- 快照 ----------

function formatPayment(p) {
  return {
    id: p.id,
    paidOn: formatDate(p.paidOn, 'yyyy-MM-dd'),
    amount: p.amount,
    period: p.period || '',
    method: p.method || ''
  };
}

function buildReadings(infos, accountNo, now) {
  var readings = [];
  var tz = offsetText(now);
  for (var i = 0; i < infos.length; i++) {
    var info = infos[i];
    if (info.usage === null && info.endReading === null) continue;
    var atDate = info.cycleEnd || info.billDate;
    var atText = formatDate(atDate, 'yyyy-MM-dd') + 'T00:00:00' + tz;
    if (info.usage !== null) {
      readings.push({
        meterId: accountNo + ':month',
        at: atText,
        value: round(info.usage, 2),
        unit: 'm³',
        kind: 'gas',
        aggregation: 'total'
      });
    }
    if (info.endReading !== null) {
      readings.push({
        meterId: accountNo + ':meter',
        at: atText,
        value: round(info.endReading, 2),
        unit: 'm³',
        kind: 'gas',
        aggregation: 'totalIncreasing'
      });
    }
  }
  return readings;
}

function buildSnapshot(request) {
  var creds = resolveCreds(request);
  var acctId = requireAccountNo(request);
  var accountId = request && request.accountId ? String(request.accountId) : '';
  var includeBills = !request || request.includeBills !== false;
  var includeReadings = !request || request.includeReadings !== false;
  var token = creds.token;
  var now = new Date();
  var today = makeDate(now.getFullYear(), now.getMonth() + 1, now.getDate());

  var balance = null;
  var arrears = null;
  var opay = queryOpayAmt(token, acctId);
  if (isObject(opay)) {
    balance = pickNumber(opay, ['opayAmt']);
    arrears = pickNumber(opay, ['cmTotalAmt']);
  }

  var infos = [];
  if (includeBills || includeReadings) {
    var billData = queryBillList(token, acctId, addMonths(today, -13), today);
    infos = parseBills(billData, accountId);
  }

  var payments = [];
  if (includeBills) {
    var startMonth = formatDate(addMonths(today, -24), 'yyyy-MM');
    var endMonth = formatDate(today, 'yyyy-MM');
    var payRows = queryPayments(token, acctId, startMonth, endMonth);
    payments = parsePayments(payRows, accountId, infos);
  }

  var latest = infos.length > 0 ? infos[0] : null;
  for (var i = 1; i < infos.length; i++) {
    if (infos[i].billDate.getTime() > latest.billDate.getTime()) latest = infos[i];
  }
  var latestPayment = payments.length > 0 ? payments[0] : null;
  for (var p = 1; p < payments.length; p++) {
    var diff = payments[p].paidOn.getTime() - latestPayment.paidOn.getTime();
    if (diff > 0 || (diff === 0 && payments[p].id < latestPayment.id)) latestPayment = payments[p];
  }

  var noteParts = ['贵州燃气微信服务大厅'];
  var tariff = null;
  if (latest && latest.tiers && latest.tiers.length > 0) {
    var used = [];
    for (var t = 0; t < latest.tiers.length; t++) {
      if (latest.tiers[t].quantity > 0) used.push(latest.tiers[t]);
    }
    used.sort(function (a, b) { return a.tier - b.tier; });
    var currentTier = used.length > 0 ? used[used.length - 1] : 1;
    var top = used.length > 0 ? used[used.length - 1] : latest.tiers.slice().sort(function (a, b) { return a.tier - b.tier; })[0];
    var unitPrice = top && top.unitPrice !== undefined ? top.unitPrice : null;
    var sortedTiers = latest.tiers.slice().sort(function (a, b) { return a.tier - b.tier; });
    if (unitPrice === null || unitPrice === undefined) {
      for (var u = 0; u < sortedTiers.length; u++) {
        if (sortedTiers[u].unitPrice !== null && sortedTiers[u].unitPrice !== undefined) {
          unitPrice = sortedTiers[u].unitPrice;
          break;
        }
      }
    }
    var averagePrice = latest.usage !== null && latest.usage > 0
      ? round(latest.bill.amount / latest.usage, 4)
      : null;
    tariff = {
      tier: currentTier,
      unitPrice: unitPrice,
      tierRemaining: null,
      averagePrice: averagePrice
    };
    var priceParts = [];
    for (var s = 0; s < sortedTiers.length; s++) {
      if (sortedTiers[s].unitPrice !== null && sortedTiers[s].unitPrice !== undefined)
        priceParts.push(fmtNum(sortedTiers[s].unitPrice, '0.##'));
    }
    if (priceParts.length > 0) noteParts.push('阶梯气价 ' + priceParts.join(' / ') + ' 元/m³');
  }

  var yearUsage = null;
  var thisYear = now.getFullYear();
  var sum = 0;
  var hasUsage = false;
  for (var y = 0; y < infos.length; y++) {
    if (infos[y].billDate.getFullYear() !== thisYear || infos[y].usage === null) continue;
    sum += infos[y].usage;
    hasUsage = true;
  }
  if (hasUsage) yearUsage = round(sum, 2);

  var billsOut = [];
  for (var b = 0; b < infos.length; b++) billsOut.push(infos[b].bill);
  var paymentsOut = [];
  for (var q = 0; q < payments.length; q++) paymentsOut.push(formatPayment(payments[q]));

  return {
    balance: balance,
    arrears: arrears,
    currentBillAmount: latest ? latest.bill.amount : null,
    currentBillPeriod: latest ? latest.bill.period : '',
    dueDate: null,
    lastPaymentDate: latestPayment ? formatDate(latestPayment.paidOn, 'yyyy-MM-dd') : null,
    lastPaymentAmount: latestPayment ? latestPayment.amount : null,
    yearUsage: yearUsage,
    note: noteParts.join(' · '),
    bills: billsOut,
    payments: paymentsOut,
    readings: includeReadings ? buildReadings(infos, acctId, now) : [],
    tariff: tariff
  };
}

// ---------- 插件导出 ----------

module.exports = {
  didPrefix: 'guizhou-gas:',

  service: {
    descriptor: function () {
      return {
        displayName: '贵州燃气',
        description: '复制授权链接到微信里完成授权，把跳转后的链接粘回来即可查询绑定的燃气户号、余额应缴、月度账单（含阶梯与表读数）和缴费记录。',
        kinds: ['gas'],
        regions: ['52', '贵州'],
        capabilities: ['balance', 'arrears', 'bills', 'paymentHistory', 'meterReading'],
        accountLabel: '燃气户号',
        accountPlaceholder: '登录后自动同步绑定户号，也可手动填写燃气户号',
        version: '1.1.0',
        blocks: [
          {
            type: 'metrics',
            items: [
              { field: 'currentBill' },
              { label: '账户余额', field: 'balance', format: 'money' },
              { label: '当前欠费', field: 'arrears', format: 'money' },
              { label: '今年用气', field: 'yearUsage', format: 'number', unit: 'm³' }
            ]
          },
          { type: 'notice' },
          {
            type: 'tabs',
            tabs: [
              { type: 'bills', title: '年度账单', field: 'bills' }
            ]
          },
          { type: 'tariff', title: '气价与阶梯计费', field: 'tariff' }
        ]
      };
    },

    authAction: function (action, fields) {
      if (String(action || '').toLowerCase() !== 'authorizelink')
        return { ok: false, deviceCount: 0, detail: '这个插件不支持该登录动作', link: '' };
      return {
        ok: true,
        deviceCount: 0,
        detail: '复制链接发送到微信「文件传输助手」打开并同意授权，完成后把跳转后的页面链接粘贴到回调链接框',
        link: buildAuthorizeUrl()
      };
    },

    authorize: function (fields) {
      var input = fields && fields.callback ? String(fields.callback).replace(/^\s+|\s+$/g, '') : '';
      if (!input) return { ok: false, detail: '请粘贴微信授权后跳转的页面链接' };
      if (!tryExtractAuthCode(input)) return { ok: false, detail: '没识别到授权码，请粘贴跳转后的完整页面链接' };
      try {
        var code = tryExtractAuthCode(input);
        if (!code) throw authError('没识别到授权码，请重新打开授权链接');
        var login = exchangeCode(code);
        var bound = queryBoundAccounts(login.token, login.openid);
        var creds = buildCreds(login);
        saveSession(creds);
        var loginKey = String(creds.openid || '').replace(/^\s+|\s+$/g, '') || 'wechat';
        var accounts = [];
        for (var i = 0; i < bound.length; i++) {
          accounts.push({
            accountNo: bound[i].accountNo,
            name: bound[i].userName ? bound[i].userName : '贵州燃气',
            region: bound[i].address,
            kind: 'gas',
            loginAccount: loginKey
          });
        }
        return {
          ok: true,
          detail: accounts.length === 0 ? '该微信账号下没有绑定贵州燃气户号' : '已找到 ' + accounts.length + ' 个燃气户号',
          accounts: accounts,
          credentials: creds
        };
      } catch (e) {
        throw e;
      }
    },

    fetch: function (request) {
      return buildSnapshot(request || {});
    },

    fetchBillYear: function (request, year) {
      request = request || {};
      var creds = resolveCreds(request);
      var acctId = requireAccountNo(request);
      var accountId = request.accountId ? String(request.accountId) : '';
      var y = parseInt(year, 10);
      if (!y || y < 2000 || y > 2100) throw transientError('年份参数不正确');
      var start = makeDate(y, 1, 1);
      var end = makeDate(y, 12, 31);
      var billData = queryBillList(creds.token, acctId, start, end);
      var infos = parseBills(billData, accountId);
      var payRows = queryPayments(creds.token, acctId, String(y) + '-01', String(y) + '-12');
      var payments = parsePayments(payRows, accountId, infos);
      var bills = [];
      for (var i = 0; i < infos.length; i++) {
        if (infos[i].billDate.getFullYear() === y) bills.push(infos[i].bill);
      }
      var paymentsOut = [];
      for (var p = 0; p < payments.length; p++) paymentsOut.push(formatPayment(payments[p]));
      return { bills: bills, payments: paymentsOut };
    },

    logout: function () {
      try { host.setCredential('session', ''); } catch (e) { /* 清凭据失败不影响本地会话被清掉 */ }
    }
  }
};