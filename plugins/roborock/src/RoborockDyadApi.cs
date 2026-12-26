// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace MiHomeHub.Services.ThirdParty.Roborock;

/// <summary>洗地机（A01）链路错误：给界面看的一句话，不混进扫地机的本地 58867 错误。</summary>
internal sealed class RoborockDyadException : Exception
{
    public RoborockDyadException(string message) : base(message) { }
}

/// <summary>
/// 石头洗地机（A01）的云端 MQTT 通道：登录后拿到的 rriot（u / s / k / m）算出 MQTT 账号密码，
/// 走 TLS 连石头 MQTT，按设备 duid 订阅上行主题、发 A01 加密帧。
/// <para>
/// 协议细节对齐 python-roborock：主题 <c>rr/m/i|o/{u}/{mqttUser}/{duid}</c>，
/// 查询是 <c>{"dps":{"10000":"[201, 209]"}}</c>（DP 10000 的值是 JSON 字符串），
/// 下发是 <c>{"dps":{"200":1}}</c>；帧版本 A01、协议号 101（请求）/ 102（应答）。
/// </para>
/// </summary>
internal sealed class RoborockDyadApi : IDisposable
{
    /// <summary>DP 10000：批量查询已点数据的伪 DP，值是待查询编号的 JSON 数组字符串。</summary>
    internal const int DpQuery = 10000;

    private const int ProtocolRpcRequest = 101;
    private const int ProtocolRpcResponse = 102;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan QueryTotalTimeout = TimeSpan.FromSeconds(5);
    // 设备把回包拆成多帧、帧间隔偶尔超过 1 秒：静默窗口给足，别拿到第一帧就收口导致一半档位没选中
    private static readonly TimeSpan QueryQuietWindow = TimeSpan.FromMilliseconds(1200);

    private readonly string _u;
    private readonly string _s;
    private readonly string _k;
    private readonly string _mqttUrl;
    private readonly string _mqttUser;
    private readonly string _mqttPassword;
    private readonly string _host;
    private readonly int _port;
    private readonly bool _tls;

    private readonly SemaphoreSlim _connectGate = new(1, 1);
    private readonly object _subLock = new();
    private readonly Dictionary<string, string> _subscribeTopics = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _publishTopics = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _localKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _topicToDuid = new(StringComparer.Ordinal);
    private readonly HashSet<string> _subscribed = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<int, int>> _latest = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, PendingQuery> _queries = new(StringComparer.OrdinalIgnoreCase);

    private RoborockMqttConnection? _connection;
    private volatile bool _disposed;

    private sealed class PendingQuery
    {
        public required HashSet<int> Wanted { get; init; }
        public Dictionary<int, int> Results { get; } = new();
        public TaskCompletionSource<bool> Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public long LastActivityAt;
    }

    private RoborockDyadApi(string u, string s, string k, string mqttUrl)
    {
        _u = u;
        _s = s;
        _k = k;
        _mqttUrl = mqttUrl;
        _mqttUser = ComputeUsername(u, k);
        _mqttPassword = ComputePassword(s, k);
        if (!TryParseMqttUrl(mqttUrl, out _host, out _port, out _tls))
            throw new RoborockDyadException("石头云端返回的 MQTT 地址格式不认识");
    }

    /// <summary>用凭据库里的字段建通道；缺任意一项返回 null（界面提示重新验证账号）。</summary>
    public static RoborockDyadApi? TryCreate(IDictionary<string, string> map)
    {
        var u = map.TryGetValue("u", out var uu) ? uu : "";
        var s = map.TryGetValue("s", out var ss) ? ss : "";
        var k = map.TryGetValue("k", out var kk) ? kk : "";
        var mqtt = map.TryGetValue("mqtt", out var mm) ? mm : "";
        if (u.Length == 0 || s.Length == 0 || k.Length == 0 || mqtt.Length == 0) return null;
        try { return new RoborockDyadApi(u, s, k, mqtt); }
        catch (RoborockDyadException) { return null; }
    }

    /// <summary>MQTT 账号：md5(u:k) 的十六进制第 2–9 位（对齐 python-roborock 的 create_mqtt_params）。</summary>
    internal static string ComputeUsername(string u, string k) =>
        Md5Hex(u + ":" + k).Substring(2, 8);

    /// <summary>MQTT 密码：md5(s:k) 的十六进制第 16 位到末尾。</summary>
    internal static string ComputePassword(string s, string k) =>
        Md5Hex(s + ":" + k).Substring(16);

    private static string Md5Hex(string text) =>
        Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    /// <summary>rriot.r.m 形如 <c>ssl://mqtt-us.roborock.com:8883</c>。</summary>
    internal static bool TryParseMqttUrl(string url, out string host, out int port, out bool tls)
    {
        host = "";
        port = 8883;
        tls = true;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)) return false;
        host = uri.Host;
        tls = uri.Scheme.Equals("ssl", StringComparison.OrdinalIgnoreCase)
              || uri.Scheme.Equals("tls", StringComparison.OrdinalIgnoreCase)
              || uri.Scheme.Equals("mqtts", StringComparison.OrdinalIgnoreCase);
        if (uri.Port > 0) port = uri.Port;
        else if (!tls) port = 1883;
        return true;
    }

    /// <summary>最近一次读到 / 下发的 DP 值（写指令本地意图也一起记，连接抖动时界面不至于闪空）。</summary>
    public IReadOnlyDictionary<int, int> Latest(string duid) =>
        _latest.TryGetValue(duid, out var values) ? values : new Dictionary<int, int>();

    /// <summary>
    /// 批量查询这台洗地机的若干 DP。收到部分回包后静默 <see cref="QueryQuietWindow"/> 就收口，
    /// 不要求每个请求的编号都有值——设备不支持的 DP 不会回，别为此死等超时。
    /// </summary>
    public async Task<Dictionary<int, int>> QueryAsync(
        string duid, string localKey, IReadOnlyList<int> wanted, CancellationToken ct)
    {
        if (wanted.Count == 0) return new Dictionary<int, int>();
        await EnsureSubscribedAsync(duid, localKey, ct).ConfigureAwait(false);

        var pending = new PendingQuery { Wanted = wanted.ToHashSet() };
        _queries[duid] = pending;
        try
        {
            var queryText = "[" + string.Join(", ", wanted) + "]";
            var payload = new JsonObject
            {
                ["dps"] = new JsonObject { [DpQuery.ToString()] = queryText },
                ["t"] = RoborockProtocol.Now(),
            };
            await PublishAsync(duid, localKey, payload, ct).ConfigureAwait(false);

            var started = Environment.TickCount64;
            pending.LastActivityAt = started;
            while (!ct.IsCancellationRequested)
            {
                if (pending.Completed.Task.IsCompleted) break;
                var now = Environment.TickCount64;
                if (now - started >= (long)QueryTotalTimeout.TotalMilliseconds) break;
                var hasSome = pending.Results.Count > 0;
                if (hasSome && now - pending.LastActivityAt >= (long)QueryQuietWindow.TotalMilliseconds) break;
                try
                {
                    await Task.Delay(80, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }

            if (pending.Results.Count == 0)
            {
                if (!_connectionRunning())
                    throw new RoborockDyadException("石头洗地机没有响应，稍后再试");
                return new Dictionary<int, int>();
            }
            // 迟到 / 上一拍缓存的 DP 一起带上，界面上的档位不会因为一两条没来得及回就变成未选中
            var merged = _latest.TryGetValue(duid, out var cached)
                ? new Dictionary<int, int>(cached)
                : new Dictionary<int, int>();
            foreach (var (dp, value) in pending.Results) merged[dp] = value;
            return merged;
        }
        finally
        {
            _queries.TryRemove(new KeyValuePair<string, PendingQuery>(duid, pending));
        }
    }

    /// <summary>下发一组 DP（值就是协议原始码），不等设备回包；本地缓存先记下意图值。</summary>
    public async Task SetAsync(string duid, string localKey, IReadOnlyDictionary<int, int> dps, CancellationToken ct)
    {
        if (dps.Count == 0) return;
        await EnsureSubscribedAsync(duid, localKey, ct).ConfigureAwait(false);

        var node = new JsonObject();
        foreach (var (dp, value) in dps) node[dp.ToString()] = value;
        var payload = new JsonObject { ["dps"] = node, ["t"] = RoborockProtocol.Now() };
        await PublishAsync(duid, localKey, payload, ct).ConfigureAwait(false);

        var cache = _latest.GetOrAdd(duid, _ => new ConcurrentDictionary<int, int>());
        foreach (var (dp, value) in dps) cache[dp] = value;
    }

    private bool _connectionRunning() => _connection is { IsConnected: true };

    private async Task PublishAsync(string duid, string localKey, JsonObject payload, CancellationToken ct)
    {
        var connection = await EnsureConnectedAsync(ct).ConfigureAwait(false);
        var topic = PublishTopicFor(duid);
        var frame = BuildFrame(payload, localKey, ProtocolRpcRequest);
        try
        {
            await connection.PublishAsync(topic, frame, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or InvalidOperationException
                                       or ObjectDisposedException)
        {
            throw new RoborockDyadException("石头洗地机连接断开，稍后再试");
        }
    }

    private string PublishTopicFor(string duid)
    {
        lock (_subLock)
        {
            if (_publishTopics.TryGetValue(duid, out var topic)) return topic;
            topic = $"rr/m/i/{_u}/{_mqttUser}/{duid}";
            _publishTopics[duid] = topic;
            return topic;
        }
    }

    private string SubscribeTopicFor(string duid)
    {
        lock (_subLock)
        {
            if (_subscribeTopics.TryGetValue(duid, out var topic)) return topic;
            topic = $"rr/m/o/{_u}/{_mqttUser}/{duid}";
            _subscribeTopics[duid] = topic;
            _topicToDuid[topic] = duid;
            return topic;
        }
    }

    internal byte[] BuildFrame(JsonObject payload, string localKey, int protocol)
    {
        var message = new RoborockMessage
        {
            Version = RoborockProtocol.VersionA01,
            Seq = Random.Shared.Next(100000, 1000000),
            Random = Random.Shared.Next(10000, 99999),
            Timestamp = RoborockProtocol.Now(),
            Protocol = protocol,
            Payload = Encoding.UTF8.GetBytes(payload.ToJsonString()),
        };
        return RoborockProtocol.BuildFrame(message, localKey, prefixed: false);
    }

    private async Task EnsureSubscribedAsync(string duid, string localKey, CancellationToken ct)
    {
        var connection = await EnsureConnectedAsync(ct).ConfigureAwait(false);
        lock (_subLock) _localKeys[duid] = localKey;

        var topic = SubscribeTopicFor(duid);
        lock (_subLock)
        {
            if (_subscribed.Contains(duid)) return;
        }
        try
        {
            await connection.SubscribeAsync(topic, ct).ConfigureAwait(false);
            lock (_subLock) _subscribed.Add(duid);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or InvalidOperationException
                                       or SocketException or ObjectDisposedException)
        {
            throw new RoborockDyadException($"订阅石头洗地机消息失败：{ex.Message}");
        }
    }

    private async Task<RoborockMqttConnection> EnsureConnectedAsync(CancellationToken ct)
    {
        if (_disposed) throw new RoborockDyadException("石头洗地机通道已关闭");
        if (_connection is { IsConnected: true } alive) return alive;

        await _connectGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_disposed) throw new RoborockDyadException("石头洗地机通道已关闭");
            if (_connection is { IsConnected: true } existing) return existing;

            _connection?.Dispose();
            _connection = null;
            lock (_subLock) _subscribed.Clear();

            var connection = await RoborockMqttConnection.ConnectAsync(
                _host, _port, _tls, _mqttUser, _mqttPassword, ConnectTimeout, ct).ConfigureAwait(false);
            connection.MessageReceived += OnMqttMessage;
            connection.Closed += OnConnectionClosed;
            _connection = connection;
            return connection;
        }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException
                                       or InvalidOperationException or ObjectDisposedException)
        {
            throw new RoborockDyadException($"连接石头 MQTT 失败：{ex.Message}");
        }
        finally
        {
            _connectGate.Release();
        }
    }

    private void OnConnectionClosed()
    {
        lock (_subLock) _subscribed.Clear();
    }

    private void OnMqttMessage(string topic, byte[] payload)
    {
        string? duid;
        string? localKey;
        lock (_subLock)
        {
            _topicToDuid.TryGetValue(topic, out duid);
            if (duid == null || !_localKeys.TryGetValue(duid, out localKey)) return;
        }

        List<RoborockMessage> messages;
        try
        {
            messages = RoborockProtocol.Parse(payload, localKey, 0, 0, out _);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or IndexOutOfRangeException)
        {
            return;
        }

        foreach (var message in messages)
        {
            if (message.Protocol != ProtocolRpcResponse || message.Payload.Length == 0) continue;
            Dictionary<int, int> values;
            try
            {
                values = DecodeDps(message.Payload);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
            {
                continue;
            }
            if (values.Count == 0) continue;

            var cache = _latest.GetOrAdd(duid, _ => new ConcurrentDictionary<int, int>());
            foreach (var (dp, value) in values) cache[dp] = value;

            if (_queries.TryGetValue(duid, out var pending))
            {
                foreach (var (dp, value) in values)
                {
                    if (pending.Wanted.Contains(dp)) pending.Results[dp] = value;
                }
                pending.LastActivityAt = Environment.TickCount64;
                if (pending.Results.Count >= pending.Wanted.Count) pending.Completed.TrySetResult(true);
            }
        }
    }

    /// <summary>A01 应答载荷：<c>{"dps":{"201":1,...}}</c>，解成 编号 → 整数（字符串字段忽略）。</summary>
    internal static Dictionary<int, int> DecodeDps(byte[] payload)
    {
        var result = new Dictionary<int, int>();
        var text = Encoding.UTF8.GetString(payload).TrimEnd('\0');
        var json = JsonNode.Parse(text) as JsonObject;
        if (json?["dps"] is not JsonObject dps) return result;
        foreach (var (key, node) in dps)
        {
            if (!int.TryParse(key, out var dp) || node is not JsonValue value) continue;
            if (value.TryGetValue<int>(out var number)) result[dp] = number;
            else if (value.TryGetValue<long>(out var big) && big is >= int.MinValue and <= int.MaxValue)
                result[dp] = (int)big;
            else if (value.TryGetValue<double>(out var real)) result[dp] = (int)Math.Round(real);
            else if (value.TryGetValue<string>(out var str) && int.TryParse(str, out var parsed)) result[dp] = parsed;
        }
        return result;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _connection?.Dispose();
        _connection = null;
        _connectGate.Dispose();
    }
}