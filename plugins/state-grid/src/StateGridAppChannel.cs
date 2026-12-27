// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;

using MiHomeHub.Plugin.UtilityCompat;

namespace MiHomeHub.Plugin.StateGrid;

/// <summary>
/// 网上国网 App 网关（csc-service.sgcc.com.cn:28630）的信封与报文构造。
/// 与网页端 95598 协议同族（SM2/SM3/SM4）但字段名和编码不同：SM4 走 ECB、密钥取 32 位 hex 文本的
/// 前 16 个 ASCII 字符，签名是 skey+data+timestamp 的 SM3，登录报文另带按 Java HashMap 桶序算的 md5。
/// 协议细节移植自社区开源实现 tiejiang29/state_grid（MIT）。
/// </summary>
internal static class StateGridAppProtocol
{
    public const string DefaultBaseUrl = "https://csc-service.sgcc.com.cn:28630";
    public const string LoginPath = "emss-uia-center-front/member/c2/f01";
    public const string DeviceSmsPath = "emss-uia-center-front/member/c1/f01";
    public const string DailyPath = "emss-bia-bill-front/member/c11/f01";
    public const string MonthlyPath = "emss-bia-bill-front/member/c51/f04";
    public const string BalancePath = "emss-bia-balance-front/member/c16/f01";

    public const string ServerPublicKeyHex =
        "0409C10D38CF7B4E28097EAAA519E3157C9B4E72194CD13BD11932CE40ED5624A"
        + "FEFF27F78893E4C4FC2029DA147AB6CEAE0CDC8E3A547EFCDC5AB91757FE1CA60";
    public const string ClientPrivateKeyHex = "50C4AF48DF75808050729977AA6BC127DC21A404755C660B94222F9D50FA4A75";
    private const string CheckCodeAesKey = "LNPO+ISJ+QeqNemFK+3OMUdexSn2i6pB";
    public const string AppVersion = StateGridAppTuring.AppVersion;
    public const long TokenLifeSafetySeconds = 86400;
    public const long TokenCacheMs = 14_400_000;

    // ---------- 信封 ----------

    public static string Sm4EcbEncryptHex(string plain, string keyText)
    {
        var key = Encoding.ASCII.GetBytes(keyText[..16]);
        var input = Encoding.UTF8.GetBytes(plain);
        var pad = 16 - input.Length % 16;
        var padded = new byte[input.Length + pad];
        Buffer.BlockCopy(input, 0, padded, 0, input.Length);
        for (var i = input.Length; i < padded.Length; i++) padded[i] = (byte)pad;

        var engine = new SM4Engine();
        engine.Init(true, new KeyParameter(key));
        var output = new byte[padded.Length];
        for (var offset = 0; offset < padded.Length; offset += 16)
            engine.ProcessBlock(padded, offset, output, offset);
        return Convert.ToHexString(output);
    }

    public static string Sm4EcbDecryptToText(string cipherHex, string keyText)
    {
        var key = Encoding.ASCII.GetBytes(keyText[..16]);
        var input = Convert.FromHexString(cipherHex);
        if (input.Length == 0 || input.Length % 16 != 0) throw new CryptographicException("SM4 密文长度不合法");
        var engine = new SM4Engine();
        engine.Init(false, new KeyParameter(key));
        var output = new byte[input.Length];
        for (var offset = 0; offset < input.Length; offset += 16)
            engine.ProcessBlock(input, offset, output, offset);
        var pad = output[^1];
        if (pad is < 1 or > 16 || pad > output.Length) throw new CryptographicException("SM4 去填充失败");
        return Encoding.UTF8.GetString(output, 0, output.Length - pad);
    }

    public static string Sm2WrapKey(string keyText, string serverPublicKeyHex) =>
        StateGridCrypto.Sm2WrapHex(keyText, serverPublicKeyHex);

    public static string Sm2UnwrapKey(string wrappedHex, string clientPrivateKeyHex)
    {
        var wire = (wrappedHex ?? "").Trim();
        if (!wire.StartsWith("04", StringComparison.OrdinalIgnoreCase)) wire = "04" + wire;
        var plain = StateGridCrypto.Sm2Decrypt(Convert.FromHexString(clientPrivateKeyHex), Convert.FromHexString(wire));
        return Encoding.ASCII.GetString(plain);
    }

    public static Dictionary<string, object?> BuildEnvelope(object payload, long tsMs, string serverPublicKeyHex,
        string? keyText = null)
    {
        keyText ??= Guid.NewGuid().ToString("N");
        var data = Sm4EcbEncryptHex(StateGridAppJson.Compact(payload), keyText);
        var skey = Sm2WrapKey(keyText, serverPublicKeyHex);
        var ts = tsMs.ToString(CultureInfo.InvariantCulture);
        var sign = StateGridCrypto.Sm3Hex(skey + data + ts);
        return new Dictionary<string, object?>
        {
            ["data"] = data,
            ["sign"] = sign,
            ["skey"] = skey,
            ["timestamp"] = ts,
        };
    }

    public static JsonElement ParseEnvelope(JsonElement outer, string clientPrivateKeyHex)
    {
        var respKey = StateGridFields.Text(outer, "respKey");
        var encryptData = StateGridFields.Text(outer, "encryptData");
        if (respKey.Length == 0 || encryptData.Length == 0)
            throw new CryptographicException("响应缺少 respKey / encryptData");
        var keyText = Sm2UnwrapKey(respKey, clientPrivateKeyHex);
        var text = Sm4EcbDecryptToText(encryptData, keyText);
        return StateGridFields.FromJson(text) ?? throw new JsonException("解密后的响应不是 JSON");
    }

    // ---------- 登录报文 ----------

    public static Dictionary<string, object?> BuildLoginPayload(string account, string passwordMd5Lower,
        string model, string release, string code, string codeKey, long tsMs)
    {
        const string push = "000000,000000";
        return new Dictionary<string, object?>
        {
            ["quInfo"] = new Dictionary<string, object?>
            {
                ["code"] = code,
                ["codeKey"] = codeKey,
                ["account"] = account,
                ["password"] = passwordMd5Lower,
                ["optSys"] = "Android",
                ["pushId"] = push,
                ["addressCity"] = "",
                ["addressProvince"] = "",
                ["addressRegion"] = "",
            },
            ["uscInfo"] = new Dictionary<string, object?>
            {
                ["isEncrypt"] = "false",
                ["devciceIp"] = "127.0.0.1",
                ["devciceId"] = "000000",
                ["tenant"] = "state_grid",
                ["member"] = "2202",
                ["optSys"] = "Android " + release,
                ["operatorType"] = "",
                ["devciceName"] = model,
                ["pushId"] = push,
            },
            ["checkCode"] = BuildCheckCode(account, tsMs),
            ["avalonValidCode"] = "",
        };
    }

    public static Dictionary<string, object?> BuildDeviceSmsPayload(string account, string model, string release) =>
        new()
        {
            ["uscInfo"] = new Dictionary<string, object?>
            {
                ["tenant"] = "state_grid",
                ["member"] = "2202",
                ["devciceId"] = "000000",
                ["devciceName"] = model,
                ["devciceIp"] = "127.0.0.1",
            },
            ["quInfo"] = new Dictionary<string, object?>
            {
                ["voiceCodeFlag"] = false,
                ["account"] = account,
                ["sendType"] = 0,
                ["businessType"] = "logindevice",
            },
        };

    /// <summary>24 位随机数字 + AES-ECB(account + 毫秒时间戳) 的 hex（16/24/32 字节密钥直接取 ASCII）。</summary>
    public static string BuildCheckCode(string account, long tsMs)
    {
        using var aes = Aes.Create();
        aes.Key = Encoding.ASCII.GetBytes(CheckCodeAesKey);
        var cipher = aes.EncryptEcb(Encoding.UTF8.GetBytes(account + tsMs.ToString(CultureInfo.InvariantCulture)),
            PaddingMode.PKCS7);
        var random = RandomNumberGenerator.GetBytes(8);
        var rand = ((ulong)(random[0] & 0x7F) << 56 | (ulong)random[1] << 48 | (ulong)random[2] << 40
                    | (ulong)random[3] << 32 | (ulong)random[4] << 24 | (ulong)random[5] << 16
                    | (ulong)random[6] << 8 | random[7]).ToString("D24", CultureInfo.InvariantCulture);
        return rand + Convert.ToHexString(cipher).ToLowerInvariant();
    }

    // ---------- 业务报文 ----------

    public static Dictionary<string, object?> BuildDailyPayload(StateGridPowerUser user, DateOnly start, DateOnly end)
    {
        var consNo = user.ConsNoDst.Length > 0 ? user.ConsNoDst : user.ConsNo;
        var consType = AppConsType(user);
        return new Dictionary<string, object?>
        {
            ["serviceCode"] = "BCP_000026",
            ["source"] = "app",
            ["target"] = user.ProNo,
            ["data"] = new Dictionary<string, object?>
            {
                ["acctId"] = "acctid01",
                ["channelCode"] = "SGAPP",
                ["consNo"] = consNo,
                ["consNosrc"] = consNo,
                ["endTime"] = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["consType"] = consType,
                ["funcCode"] = "ALIPAY_01",
                ["orgNo"] = user.OrgNo,
                ["proCode"] = user.ProNo,
                ["promotCode"] = "1",
                ["promotType"] = "1",
                ["serialNo"] = "",
                ["srvCode"] = "",
                ["startTime"] = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["userName"] = "acctid01",
            },
        };
    }

    public static Dictionary<string, object?> BuildMonthlyPayload(StateGridPowerUser user, int year)
    {
        var consNo = user.ConsNoDst.Length > 0 ? user.ConsNoDst : user.ConsNo;
        return new Dictionary<string, object?>
        {
            ["serviceCode"] = "BCP_000026",
            ["source"] = "app",
            ["target"] = user.ProNo,
            ["data"] = new Dictionary<string, object?>
            {
                ["year"] = year,
                ["consNo"] = consNo,
                ["provinceCode"] = user.ProNo,
                ["startYm"] = year.ToString(CultureInfo.InvariantCulture) + "01",
                ["endYm"] = year.ToString(CultureInfo.InvariantCulture) + "12",
                ["funcCode"] = "ALIPAY_01",
            },
        };
    }

    public static Dictionary<string, object?> BuildBalancePayload(StateGridPowerUser user, string userId)
    {
        var consNo = user.ConsNoDst.Length > 0 ? user.ConsNoDst : user.ConsNo;
        var scene = user.AppSceneType.Length > 0 ? user.AppSceneType : user.ConsType;
        return new Dictionary<string, object?>
        {
            ["serviceCode"] = "0101143",
            ["source"] = "app",
            ["target"] = user.ProNo,
            ["data"] = new Dictionary<string, object?>
            {
                ["srvCode"] = "",
                ["serialNo"] = "",
                ["channelCode"] = "0902",
                ["funcCode"] = "A1007200",
                ["acctId"] = userId,
                ["userName"] = "acctid01",
                ["promotType"] = "1",
                ["promotCode"] = "1",
                ["userAccountId"] = userId,
                ["list"] = new[]
                {
                    new Dictionary<string, object?>
                    {
                        ["consNoSrc"] = consNo,
                        ["proCode"] = user.ProNo,
                        ["sceneType"] = scene,
                        ["consNo"] = user.ConsNo,
                        ["orgNo"] = user.OrgNo,
                    },
                },
            },
        };
    }

    /// <summary>App 日电量请求要用的 consType：上游只有 04 及北京 02 算 "02"，其余一律 "01"。</summary>
    public static string AppConsType(StateGridPowerUser user)
    {
        var type = user.AppSceneType.Length > 0 ? user.AppSceneType : user.ConsType;
        if (type == "04" || (type == "02" && user.ProNo == "11102")) return "02";
        return "01";
    }
}

/// <summary>
/// App 签名的紧凑 JSON：Gson 风格、非 ASCII 原样输出，并支持按 Java HashMap 桶序展开再算 md5。
/// 顺序错一位 md5 就对不上，所以这里不能直接交给 System.Text.Json。
/// </summary>
internal static class StateGridAppJson
{
    public static string Compact(object? value) => Write(value, javaMapOrder: false);

    public static string LoginMd5(IReadOnlyDictionary<string, object?> parameters)
    {
        var builder = new StringBuilder();
        foreach (var key in parameters.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            builder.Append(key);
            builder.Append(Write(parameters[key], javaMapOrder: true));
        }
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string Write(object? value, bool javaMapOrder)
    {
        var builder = new StringBuilder();
        WriteValue(builder, value, javaMapOrder);
        return builder.ToString();
    }

    private static void WriteValue(StringBuilder builder, object? value, bool javaMapOrder)
    {
        switch (value)
        {
            case null:
                builder.Append("null");
                return;
            case string text:
                WriteString(builder, text);
                return;
            case bool flag:
                builder.Append(flag ? "true" : "false");
                return;
            case int number:
                builder.Append(number.ToString(CultureInfo.InvariantCulture));
                return;
            case long longNumber:
                builder.Append(longNumber.ToString(CultureInfo.InvariantCulture));
                return;
            case double doubleNumber:
                builder.Append(doubleNumber.ToString("R", CultureInfo.InvariantCulture));
                return;
            case JsonElement element:
                WriteJsonElement(builder, element, javaMapOrder);
                return;
            case IDictionary<string, object?> map:
                WriteMap(builder, map.Select(kv => new KeyValuePair<string, object?>(kv.Key, kv.Value)), javaMapOrder);
                return;
            case IEnumerable<KeyValuePair<string, object?>> pairs:
                WriteMap(builder, pairs, javaMapOrder);
                return;
            case System.Collections.IEnumerable sequence:
                builder.Append('[');
                var first = true;
                foreach (var item in sequence)
                {
                    if (!first) builder.Append(',');
                    first = false;
                    WriteValue(builder, item, javaMapOrder);
                }
                builder.Append(']');
                return;
            default:
                WriteString(builder, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
                return;
        }
    }

    private static void WriteJsonElement(StringBuilder builder, JsonElement element, bool javaMapOrder)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteMap(builder, element.EnumerateObject()
                    .Select(p => new KeyValuePair<string, object?>(p.Name, p.Value)), javaMapOrder);
                return;
            case JsonValueKind.Array:
                builder.Append('[');
                var first = true;
                foreach (var item in element.EnumerateArray())
                {
                    if (!first) builder.Append(',');
                    first = false;
                    WriteJsonElement(builder, item, javaMapOrder);
                }
                builder.Append(']');
                return;
            case JsonValueKind.String:
                WriteString(builder, element.GetString() ?? "");
                return;
            case JsonValueKind.Number:
                builder.Append(element.GetRawText());
                return;
            case JsonValueKind.True:
                builder.Append("true");
                return;
            case JsonValueKind.False:
                builder.Append("false");
                return;
            default:
                builder.Append("null");
                return;
        }
    }

    private static void WriteMap(StringBuilder builder, IEnumerable<KeyValuePair<string, object?>> source,
        bool javaMapOrder)
    {
        var entries = source.ToList();
        if (javaMapOrder)
        {
            var buckets = new SortedDictionary<int, List<KeyValuePair<string, object?>>>();
            foreach (var entry in entries)
            {
                var hash = JavaStringHash(entry.Key);
                var bucket = (hash ^ ((int)((uint)hash >> 16))) & 15;
                if (!buckets.TryGetValue(bucket, out var list))
                {
                    list = new List<KeyValuePair<string, object?>>();
                    buckets[bucket] = list;
                }
                list.Add(entry);
            }
            entries = buckets.Values.SelectMany(list => list).ToList();
        }

        builder.Append('{');
        for (var i = 0; i < entries.Count; i++)
        {
            if (i > 0) builder.Append(',');
            WriteString(builder, entries[i].Key);
            builder.Append(':');
            WriteValue(builder, entries[i].Value, javaMapOrder);
        }
        builder.Append('}');
    }

    private static int JavaStringHash(string text)
    {
        var hash = 0;
        foreach (var ch in text) hash = unchecked(31 * hash + ch);
        return hash;
    }

    private static void WriteString(StringBuilder builder, string text)
    {
        builder.Append('"');
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (ch < 0x20) builder.Append("\\u").Append(((int)ch).ToString("x4"));
                    else builder.Append(ch);
                    break;
            }
        }
        builder.Append('"');
    }
}

/// <summary>App 通道会话（登录一次 15 天有效，存进加密会话文件的 credentials）。</summary>
public sealed class StateGridAppSession
{
    public string Account { get; set; } = "";
    public string Token { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Province { get; set; } = "";
    public long ExpiresAtUnix { get; set; }
    public string UserInfoJson { get; set; } = "{}";
    public string RawAccountsJson { get; set; } = "[]";
}

internal enum StateGridAppLoginError
{
    None,
    RateLimited,
    NewDevice,
    InvalidCode,
    CaptchaRequired,
    InvalidAuth,
    CannotConnect,
    Unknown,
}

internal sealed record StateGridAppLoginOutcome(
    StateGridAppLoginError Error,
    StateGridAppSession? Session,
    string Code,
    string ResultCode,
    string Message,
    string? FailureDetail = null)
{
    public bool Success => Error == StateGridAppLoginError.None && Session is not null;
}

/// <summary>
/// 合成安卓设备画像的本地持久化：种子、开机/安装时间、AppGuid 与 4 小时令牌缓存。
/// 换种子等于换设备，可能再次触发新设备短信验证，所以必须先落盘再登录。
/// </summary>
internal sealed class StateGridAppDeviceStore
{
    private readonly string? _file;
    private readonly object _gate = new();
    private StateGridAppDeviceDocument? _doc;
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    public StateGridAppDeviceStore(string? file)
    {
        _file = file;
    }

    public sealed class StateGridAppDeviceDocument
    {
        public string SeedB64 { get; set; } = "";
        public long BootEpochMs { get; set; }
        public long InstallEpochMs { get; set; }
        public string AppGuid { get; set; } = "";
        public string Token { get; set; } = "";
        public long TokenMs { get; set; }
    }

    public StateGridAppDeviceDocument LoadOrCreate(long nowMs)
    {
        lock (_gate)
        {
            if (_doc is not null) return _doc;
            _doc = LoadFile();
            if (_doc is null || _doc.SeedB64.Length == 0)
            {
                var seed = RandomNumberGenerator.GetBytes(32);
                var random = RandomNumberGenerator.GetBytes(8);
                var age = (long)(BitConverter.ToUInt64(random, 0) % (ulong)(86_400_000L * 13 - 86_400_000L)) + 86_400_000L;
                _doc = new StateGridAppDeviceDocument
                {
                    SeedB64 = Convert.ToBase64String(seed),
                    BootEpochMs = nowMs - age,
                };
                // 安装时间由画像派生并写死，之后不再变化
                var profile = new StateGridTuringProfile(seed, _doc.BootEpochMs, 0);
                _doc.InstallEpochMs = profile.InstallEpochMs;
                SaveLocked(_doc);
            }
            else if (_doc.InstallEpochMs <= 0)
            {
                var profile = new StateGridTuringProfile(Convert.FromBase64String(_doc.SeedB64), _doc.BootEpochMs, 0);
                _doc.InstallEpochMs = profile.InstallEpochMs;
                SaveLocked(_doc);
            }
            return _doc;
        }
    }

    public void Save(StateGridAppDeviceDocument doc)
    {
        lock (_gate)
        {
            _doc = doc;
            SaveLocked(doc);
        }
    }

    private StateGridAppDeviceDocument? LoadFile()
    {
        if (_file is null || !File.Exists(_file)) return null;
        try
        {
            return JsonSerializer.Deserialize<StateGridAppDeviceDocument>(File.ReadAllText(_file), _json);
        }
        catch
        {
            // 画像文件损坏就按首次使用重建（相当于换新设备）
            return null;
        }
    }

    private void SaveLocked(StateGridAppDeviceDocument doc)
    {
        if (_file is null) return;
        try
        {
            var dir = Path.GetDirectoryName(_file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(doc, _json));
            File.Move(tmp, _file, overwrite: true);
        }
        catch
        {
            // 写盘失败：本次仍可用内存画像，下次启动按新设备重建
        }
    }
}

/// <summary>
/// 网上国网 App 通道：纯 HTTP 登录与取数。一次登录令牌有效 15 天，不查滑块、不消耗 95598 网页按标识计的
/// 每日登录额度；首次新设备可能要求短信验证（4006），由上层界面收一次验证码。
/// </summary>
public sealed class StateGridAppChannel
{
    private static readonly string[] CaptchaCodes = { "RK007", "RK008", "RK1003" };
    private readonly HttpClient _http;
    private readonly Func<DateTimeOffset> _clock;
    private readonly string _baseUrl;
    private readonly string _serverPublicKeyHex;
    private readonly string _clientPrivateKeyHex;
    private readonly StateGridAppDeviceStore _device;
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(30) };

    internal StateGridAppChannel(HttpClient? http = null, Func<DateTimeOffset>? clock = null,
        string? baseUrl = null, string? serverPublicKeyHex = null, string? clientPrivateKeyHex = null,
        StateGridAppDeviceStore? deviceStore = null, string? deviceFile = null)
    {
        _http = http ?? SharedHttp;
        _clock = clock ?? (() => DateTimeOffset.Now);
        _baseUrl = (baseUrl ?? StateGridAppProtocol.DefaultBaseUrl).TrimEnd('/');
        _serverPublicKeyHex = string.IsNullOrWhiteSpace(serverPublicKeyHex)
            ? StateGridAppProtocol.ServerPublicKeyHex
            : serverPublicKeyHex;
        _clientPrivateKeyHex = string.IsNullOrWhiteSpace(clientPrivateKeyHex)
            ? StateGridAppProtocol.ClientPrivateKeyHex
            : clientPrivateKeyHex;
        _device = deviceStore ?? new StateGridAppDeviceStore(deviceFile);
    }

    private long NowMs() => _clock().ToUnixTimeMilliseconds();
    private long NowSeconds() => _clock().ToUnixTimeSeconds();

    private sealed record DeviceState(
        StateGridAppDeviceStore.StateGridAppDeviceDocument Document,
        StateGridTuringProfile Profile,
        StateGridAndroidIdentity Identity,
        string AppGuid,
        string Token,
        string TokenTime);

    private DeviceState PrepareDevice()
    {
        var nowMs = NowMs();
        var doc = _device.LoadOrCreate(nowMs);
        var profile = new StateGridTuringProfile(Convert.FromBase64String(doc.SeedB64), doc.BootEpochMs,
            doc.InstallEpochMs);
        var identity = profile.Identity();
        if (string.IsNullOrEmpty(doc.AppGuid))
        {
            const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            var bytes = profile.Bytes("app-guid", 60);
            doc.AppGuid = new string(bytes.Select(b => alphabet[b % alphabet.Length]).ToArray());
        }

        string token;
        long tokenMs;
        if (!string.IsNullOrEmpty(doc.Token) && doc.TokenMs > 0 && doc.TokenMs <= nowMs
            && nowMs - doc.TokenMs <= StateGridAppProtocol.TokenCacheMs)
        {
            token = doc.Token;
            tokenMs = doc.TokenMs;
        }
        else
        {
            token = StateGridAppTuring.GenerateDeviceToken(profile, nowMs, StateGridAppTuring.RandomNonce());
            tokenMs = nowMs;
            doc.Token = token;
            doc.TokenMs = tokenMs;
        }
        _device.Save(doc);
        return new DeviceState(doc, profile, identity, doc.AppGuid, token,
            (tokenMs / 1000).ToString(CultureInfo.InvariantCulture));
    }

    internal async Task<StateGridAppLoginOutcome> LoginAsync(string account, string password,
        string? smsCode = null, string? codeKey = null, CancellationToken ct = default)
    {
        var device = PrepareDevice();
        var tsMs = NowMs();
        var passwordMd5 = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(password))).ToLowerInvariant();
        var parameters = StateGridAppProtocol.BuildLoginPayload(account, passwordMd5, device.Identity.Model,
            device.Identity.Release, smsCode ?? "", codeKey ?? "", tsMs);
        var (plain, failure) = await PostAsync(StateGridAppProtocol.LoginPath, parameters, device,
            sessionToken: null, userId: null, province: null, loginParams: parameters, isLogin: true,
            ct: ct).ConfigureAwait(false);
        if (plain is null)
        {
            return new StateGridAppLoginOutcome(StateGridAppLoginError.CannotConnect, null, "", "", "",
                failure ?? "请求失败");
        }

        var root = plain.Value;
        var biz = StateGridFields.Prop(StateGridFields.Prop(root, "data"), "bizrt");
        var userInfo = StateGridFields.Prop(biz, "userInfo");
        if (userInfo is { ValueKind: JsonValueKind.Array } array && array.GetArrayLength() > 0)
            userInfo = array[0];
        var token = StateGridFields.Text(biz, "token");
        if (token.Length > 0)
        {
            var life = StateGridFields.Num(biz, "tokenExpireTime") is { } seconds && seconds > 0
                ? (long)seconds
                : 1296000;
            var accountsNode = StateGridFields.Prop(userInfo, "powerUserList");
            var session = new StateGridAppSession
            {
                Account = account,
                Token = token,
                UserId = StateGridFields.Text(userInfo, "userId"),
                Province = StateGridFields.Text(userInfo, "addressProvince"),
                ExpiresAtUnix = NowSeconds() + life,
                UserInfoJson = userInfo is { } info ? info.GetRawText() : "{}",
                RawAccountsJson = accountsNode is { ValueKind: JsonValueKind.Array } ? accountsNode.Value.GetRawText() : "[]",
            };
            return new StateGridAppLoginOutcome(StateGridAppLoginError.None, session, "1", "", "");
        }

        var code = StateGridFields.Text(root, "code");
        var srv = StateGridFields.Prop(StateGridFields.Prop(root, "data"), "srvrt");
        var resultCode = StateGridFields.Text(srv, "resultCode");
        var text = StateGridFields.Text(srv, "resultMessage");
        if (text.Length == 0) text = StateGridFields.Text(root, "message");
        var error = ClassifyLogin(code, resultCode, text);
        return new StateGridAppLoginOutcome(error, null, code, resultCode, text);
    }

    internal static StateGridAppLoginError ClassifyLogin(string code, string resultCode, string text)
    {
        if (code is "11401" or "RK001" || text.Contains("RK001", StringComparison.Ordinal)
            || text.Contains("日额度", StringComparison.Ordinal))
            return StateGridAppLoginError.RateLimited;
        if (resultCode == "4006" || text.Contains("新设备", StringComparison.Ordinal))
            return StateGridAppLoginError.NewDevice;
        if (text.Contains("验证码", StringComparison.Ordinal))
            return StateGridAppLoginError.InvalidCode;
        if (CaptchaCodes.Contains(code)) return StateGridAppLoginError.CaptchaRequired;
        if (text.Contains("密码", StringComparison.Ordinal) || text.Contains("账号", StringComparison.Ordinal)
            || resultCode is "0100" or "0101")
            return StateGridAppLoginError.InvalidAuth;
        return StateGridAppLoginError.Unknown;
    }

    /// <summary>让服务端给账号发一条新设备登录短信，返回短时效 codeKey。</summary>
    public async Task<string> SendDeviceSmsAsync(string account, CancellationToken ct = default)
    {
        var device = PrepareDevice();
        var payload = StateGridAppProtocol.BuildDeviceSmsPayload(account, device.Identity.Model,
            device.Identity.Release);
        var (plain, failure) = await PostAsync(StateGridAppProtocol.DeviceSmsPath, payload, device,
            sessionToken: null, userId: null, province: null, loginParams: null, isLogin: false, ct: ct)
            .ConfigureAwait(false);
        if (plain is null)
            throw new UtilityTransientException("国家电网新设备短信发送失败：" + (failure ?? "请求失败"));
        var biz = StateGridFields.Prop(StateGridFields.Prop(plain.Value, "data"), "bizrt");
        var key = StateGridFields.Text(biz, "codeKey");
        if (key.Length == 0)
        {
            var message = StateGridFields.Message(plain);
            throw new UtilityTransientException(
                $"国家电网新设备短信没发出去：{(message.Length > 0 ? message : "站点返回异常")}");
        }
        return key;
    }

    public async Task<JsonElement> FetchDailyAsync(StateGridAppSession session, StateGridPowerUser user,
        DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        var plain = await CallAsync(session, StateGridAppProtocol.DailyPath,
            StateGridAppProtocol.BuildDailyPayload(user, start, end), ct).ConfigureAwait(false);
        return StateGridAppResponseMapper.MapDaily(plain, end);
    }

    public async Task<JsonElement> FetchMonthlyAsync(StateGridAppSession session, StateGridPowerUser user,
        int year, CancellationToken ct = default)
    {
        var plain = await CallAsync(session, StateGridAppProtocol.MonthlyPath,
            StateGridAppProtocol.BuildMonthlyPayload(user, year), ct).ConfigureAwait(false);
        return StateGridAppResponseMapper.MapMonthly(plain, year);
    }

    public async Task<JsonElement> FetchBalanceAsync(StateGridAppSession session, StateGridPowerUser user,
        CancellationToken ct = default)
    {
        var plain = await CallAsync(session, StateGridAppProtocol.BalancePath,
            StateGridAppProtocol.BuildBalancePayload(user, session.UserId), ct).ConfigureAwait(false);
        return StateGridAppResponseMapper.MapBalance(plain);
    }

    private async Task<JsonElement> CallAsync(StateGridAppSession session, string path, object payload,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(session.Token)) throw new UtilityAuthException("国家电网登录已失效，请重新登录");
        var device = PrepareDevice();
        var (plain, failure) = await PostAsync(path, payload, device, sessionToken: session.Token,
            userId: session.UserId, province: session.Province, loginParams: null, isLogin: false, ct: ct)
            .ConfigureAwait(false);
        if (plain is null)
            throw new UtilityTransientException("国家电网 App 接口请求失败：" + (failure ?? "请求失败"));

        var root = plain.Value;
        var code = StateGridFields.Text(root, "code");
        var srv = StateGridFields.Prop(StateGridFields.Prop(root, "data"), "srvrt");
        var resultCode = StateGridFields.Text(srv, "resultCode");
        var text = StateGridFields.Text(srv, "resultMessage");
        if (text.Length == 0) text = StateGridFields.Text(root, "message");
        if (code is "-200" or "-201" || text.Contains("登录状态已失效", StringComparison.Ordinal))
            throw new UtilityAuthException($"国家电网登录已失效{(text.Length > 0 ? "（" + text + "）" : "")}，请重新登录");
        if (resultCode.Length > 0 && resultCode is not ("0" or "0000") && text.Length > 0
            && (text.Contains("失效", StringComparison.Ordinal) || text.Contains("重新登录", StringComparison.Ordinal)))
            throw new UtilityAuthException($"国家电网登录已失效（{text}），请重新登录");
        if (code is not ("" or "0" or "1" or "0000" or "000000")
            || (resultCode.Length > 0 && resultCode is not ("0" or "0000")))
        {
            var shownCode = resultCode.Length > 0 ? resultCode : code;
            throw new UtilitySchemaException(
                $"国家电网 App 接口返回错误（code={shownCode}）：{(text.Length > 0 ? text : "未知错误")}");
        }
        return root;
    }

    private async Task<(JsonElement? Plain, string? Failure)> PostAsync(string path, object payload,
        DeviceState device, string? sessionToken, string? userId, string? province,
        Dictionary<string, object?>? loginParams, bool isLogin, CancellationToken ct)
    {
        var tsMs = NowMs();
        var envelope = StateGridAppProtocol.BuildEnvelope(payload, tsMs, _serverPublicKeyHex);
        var body = StateGridAppJson.Compact(envelope);
        var chinaNow = _clock().ToOffset(TimeSpan.FromHours(8));
        var random = RandomNumberGenerator.GetBytes(64);
        string RandomDigits(int count, ref int offset)
        {
            var sb = new StringBuilder(count);
            for (var i = 0; i < count; i++) sb.Append((char)('0' + random[offset++ % random.Length] % 10));
            return sb.ToString();
        }

        const string alnum = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var appGuidNew = new string(Enumerable.Range(0, 40).Select(i => alnum[random[i] % alnum.Length]).ToArray())
            + chinaNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture)
            + (100 + random[57] % 900);
        var offset = 0;
        var headers = new Dictionary<string, string>
        {
            ["timeStamp"] = isLogin
                ? chinaNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
                : chinaNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + RandomDigits(6, ref offset),
            ["t"] = sessionToken ?? "",
            ["userid"] = sessionToken is not null ? (userId ?? "") : "0",
            ["AppGuid"] = device.AppGuid,
            ["AppGuidNew"] = appGuidNew,
            ["security"] = "android",
            ["appcode"] = "WSGW-SG1001-APP",
            ["datacenter"] = "99",
            ["AccessMethod"] = "App",
            ["deviceTokenTX"] = device.Token,
            ["deviceTokenTXTime"] = device.TokenTime,
            ["province"] = sessionToken is not null ? (province ?? "") : "",
            ["version"] = StateGridAppProtocol.AppVersion,
            ["wsgwType"] = "android",
            ["ip"] = "127.0.0.1",
            ["os"] = "android",
            ["User-Agent"] = "okhttp/3.14.9",
        };
        if (loginParams is not null) headers["md5"] = StateGridAppJson.LoginMd5(loginParams);

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/{path}")
        {
            Content = new StringContent(body, Encoding.UTF8),
        };
        request.Content.Headers.ContentType =
            System.Net.Http.Headers.MediaTypeHeaderValue.Parse("application/json; charset=UTF-8");
        foreach (var (key, value) in headers) request.Headers.TryAddWithoutValidation(key, value);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return (null, ex.Message);
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode) return (null, $"HTTP {status}");
            string text;
            try
            {
                text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return (null, ex.Message);
            }

            text = text.Trim();
            if (!text.StartsWith('{'))
                return (null, "国网 App 网关返回的不是 JSON（可能触发了限流或验证）");
            var outer = StateGridFields.FromJson(text);
            if (outer is null) return (null, "国网 App 网关返回的 JSON 解析失败");
            if (StateGridFields.Text(outer, "respKey").Length == 0) return (null, "国网 App 网关未返回加密信封");
            try
            {
                return (StateGridAppProtocol.ParseEnvelope(outer.Value, _clientPrivateKeyHex), null);
            }
            catch (Exception ex)
            {
                return (null, "响应解不开：" + ex.Message);
            }
        }
    }
}

/// <summary>把 App 网关的返回翻译成网页解析器认识的形状，不改动现有余额 / 月账单 / 日用电解析口径。</summary>
internal static class StateGridAppResponseMapper
{
    public static JsonElement WrapAccounts(string rawAccountsJson)
    {
        var array = StateGridFields.FromJson(rawAccountsJson) is { ValueKind: JsonValueKind.Array } existing
            ? existing.GetRawText()
            : "[]";
        var json = $"{{\"code\":\"1\",\"data\":{{\"bizrt\":{{\"powerUserList\":{array}}}}}}}";
        return StateGridFields.FromJson(json) ?? throw new UtilitySchemaException("国网户号列表格式异常");
    }

    public static JsonElement MapBalance(JsonElement plain)
    {
        var list = StateGridFields.Prop(StateGridFields.Prop(plain, "data"), "list");
        var rows = new JsonArray();
        if (list is { ValueKind: JsonValueKind.Array } array)
        {
            foreach (var row in array.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object) continue;
                var node = JsonNode.Parse(row.GetRawText());
                if (node is not JsonObject obj) continue;
                var consType = StateGridFields.Text(row, "consType");
                if (consType.Length == 0)
                {
                    var scene = StateGridFields.Text(row, "sceneType");
                    obj["consType"] = scene.Length > 0 ? scene : "01";
                }
                rows.Add(obj);
            }
        }
        var root = new JsonObject { ["code"] = "1", ["data"] = new JsonObject { ["list"] = rows } };
        return StateGridFields.FromJson(root.ToJsonString()) ?? throw new UtilitySchemaException("国网余额返回格式异常");
    }

    public static JsonElement MapMonthly(JsonElement plain, int year)
    {
        var data = StateGridFields.Prop(plain, "data");
        var rows = new List<(string Month, JsonObject Row)>();
        if (StateGridFields.Prop(data, "list") is { ValueKind: JsonValueKind.Array } array)
        {
            foreach (var item in array.EnumerateArray())
            {
                var ym = StateGridFields.Text(item, "ym");
                if (ym.Length == 0) continue;
                var row = new JsonObject
                {
                    ["month"] = ym,
                    ["monthEleNum"] = ToNode(StateGridFields.Prop(item, "monthPq")),
                    ["monthEleCost"] = ToNode(StateGridFields.Prop(item, "monthAmt")),
                };
                rows.Add((ym, row));
            }
        }
        rows.Sort((a, b) => string.CompareOrdinal(b.Month, a.Month));
        var list = new JsonArray();
        foreach (var (_, row) in rows) list.Add(row);
        var dataInfo = new JsonObject
        {
            ["totalEleNum"] = ToNode(StateGridFields.Prop(data, "yearPq")),
            ["totalEleCost"] = ToNode(StateGridFields.Prop(data, "yearAmt")),
            ["year"] = year,
        };
        var root = new JsonObject
        {
            ["code"] = "1",
            ["data"] = new JsonObject { ["dataInfo"] = dataInfo, ["mothEleList"] = list },
        };
        return StateGridFields.FromJson(root.ToJsonString()) ?? throw new UtilitySchemaException("国网月账单返回格式异常");
    }

    public static JsonElement MapDaily(JsonElement plain, DateOnly end)
    {
        var rows = new List<(DateOnly Date, JsonObject Row)>();
        if (StateGridFields.Prop(StateGridFields.Prop(plain, "data"), "sevenEleList") is
            { ValueKind: JsonValueKind.Array } array)
        {
            foreach (var item in array.EnumerateArray())
            {
                var day = StateGridFields.Text(item, "day");
                if (day.Length == 0) continue;
                var date = StateGridFields.FromDate(day);
                if (date is null || date.Value > end) continue;
                if (JsonNode.Parse(item.GetRawText()) is JsonObject obj) rows.Add((date.Value, obj));
            }
        }
        rows.Sort((a, b) => b.Date.CompareTo(a.Date));
        var list = new JsonArray();
        foreach (var (_, row) in rows) list.Add(row);
        var root = new JsonObject
        {
            ["code"] = "1",
            ["data"] = new JsonObject { ["sevenEleList"] = list },
        };
        return StateGridFields.FromJson(root.ToJsonString()) ?? throw new UtilitySchemaException("国网日用电返回格式异常");
    }

    private static JsonNode? ToNode(JsonElement? element)
    {
        if (element is not { } e) return null;
        return e.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => JsonNode.Parse(e.GetRawText()),
        };
    }
}