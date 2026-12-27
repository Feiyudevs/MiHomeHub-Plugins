// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using MiHomeHub.Plugin.Sdk;

namespace MiHomeHub.Services.ThirdParty.Roborock;

/// <summary>石头品牌插件：邮箱验证码登录 + 云端设备清单 + 局域网扫地机 / MQTT 洗地机控制。</summary>
public sealed class RoborockProvider : IThirdPartyProvider, IPluginAuthFlow, IPluginAuthActionFlow, IDisposable
{
    private const int SweepMop = 0;
    private const int Mop = 1;
    private const int Sweep = 2;
    private const int FanMopOnly = 105;
    private const int WaterOff = 200;
    private const int FanStandard = 102;
    private const int WaterMedium = 202;
    public const string Brand = "roborock";
    public const string Prefix = "roborock:";

    private const int MinReadIntervalMs = 5_000;
    /// <summary>本地连不上时改看云端状态：云端清单的兜底刷新最短间隔，别每拍都打石头云。</summary>
    private const int CloudFallbackRefreshMs = 30_000;
    /// <summary>连接失败后后台重找 IP 的窗口与最短间隔（与内置实现同口径）。</summary>
    private static readonly TimeSpan RediscoverWindow = TimeSpan.FromSeconds(8);
    private const long RediscoverMinIntervalMs = 30_000;
    private const int DefaultDndStartHour = 22;
    private const int DefaultDndEndHour = 8;
    private const long RoomsRefreshIntervalMs = 5 * 60 * 1000;
    private const long RoomsRetryIntervalMs = 60 * 1000;

    private readonly IPluginHost _host;
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private readonly object _mapLock = new();
    private long _lastRediscoveryAt = -RediscoverMinIntervalMs;
    private int _rediscoveryRunning;
    private long _lastCloudFallbackAt = -CloudFallbackRefreshMs;
    private int _cloudFallbackRunning;
    private RoborockDyadApi? _dyad;
    private bool _disposed;
    private volatile bool _authExpired;
    private volatile string _authMessage = "";

    private sealed class Entry
    {
        public required RoborockCloudDevice Info;
        public string Ip = "";
        public RoborockLocalClient? Client;
        public DeviceSnapshot? Snapshot;
        public VacuumCapability? Capability;
        public long CapabilityAt;
        public IReadOnlyList<VacuumRoom> Rooms = Array.Empty<VacuumRoom>();
        public long RoomsAt;
        public int RoomsMapFlag = -1;
        public long RoomsFailAt;
        public long RoomsFailMapFlag = -1;
        public IReadOnlyDictionary<string, string> CloudRoomNames =
            new Dictionary<string, string>(StringComparer.Ordinal);
        public long CloudRoomNamesAt;
        public long LastReadAt;
        public int Failures;
        public string LastError = "";
        public int DyadFailures;
        public long DyadRetryAt;
        public SemaphoreSlim Gate { get; } = new(1, 1);
    }

    public RoborockProvider(IPluginHost host)
    {
        _host = host;
        LoadStoredDevices();
    }

    public string DidPrefix => Prefix;

    private bool AuthExpired => _authExpired;
    private string AuthMessage => _authMessage;

    private void SetAuthState(bool expired, string message)
    {
        _authExpired = expired;
        _authMessage = message;
    }

    public IReadOnlyList<ThirdPartyDevice> Devices =>
        _entries.Values
            .OrderBy(e => e.Info.Name, StringComparer.Ordinal)
            .Select(e =>
            {
                var semantic = RoborockCategories.Semantic(e.Info.Category, e.Info.Model);
                var wetDry = semantic == RoborockCategories.FloorWasher;
                var vacuum = semantic == "vacuum";
                var supported = vacuum || wetDry;
                return new ThirdPartyDevice
                {
                    Brand = Brand,
                    Id = e.Info.Duid,
                    Name = BrandName(e.Info.Name, RoborockCategories.DisplayNameOf(semantic)),
                    Model = ModelName(e.Info.Model, semantic),
                    Category = semantic,
                    TypeName = RoborockCategories.TypeNameOf(semantic),
                    Ip = vacuum ? e.Ip : "",
                    Port = vacuum ? RoborockProtocol.Port : 0,
                    Firmware = string.IsNullOrWhiteSpace(e.Info.Pv)
                        ? (vacuum ? "本地协议" : wetDry ? "A01" : "云端")
                        : e.Info.Pv,
                    Cipher = wetDry
                        ? "A01 云端"
                        : !supported
                            ? "云端"
                            : e.Info.Pv == RoborockProtocol.VersionL01 ? "L01(AES-256-GCM)" : "1.0(AES-128-ECB)",
                    Controllable = true,
                    CloudOwned = true,
                    CloudName = e.Info.Name,
                    Note = AuthExpired
                        ? AuthMessage
                        : !supported
                            ? "仅识别品类"
                            : wetDry || e.Ip.Length > 0
                                ? (e.Failures >= 2 && e.LastError.Length > 0 ? $"本地连接失败：{e.LastError}（已按云端状态显示）" : "")
                                : "等局域网发现 IP",
                };
            })
            .ToList();

    // ===== 凭据 / 持久化（宿主加密凭据内保存整份状态 JSON） =====

    private Dictionary<string, string> LoadMap()
    {
        var raw = _host.GetCredential("state");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                return JsonSerializer.Deserialize<Dictionary<string, string>>(raw)
                       ?? new Dictionary<string, string>(StringComparer.Ordinal);
            }
            catch (JsonException)
            {
                // state 损坏：继续按旧版扁平凭据试着恢复
            }
        }
        // 旧版内置石头迁到插件时，宿主把扁平键（devices / key:duid / token …）原样搬进了插件凭据；
        // 这里按已知键名拼回一份完整状态并落成 state，用户升级后不用重新登录
        var legacy = LoadLegacyMap();
        if (legacy.Count > 0) SaveMap(legacy);
        return legacy;
    }

    private Dictionary<string, string> LoadLegacyMap()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in new[] { "email", "token", "u", "s", "h", "a", "k", "mqtt", "home_id", "base", "hosts" })
        {
            var value = _host.GetCredential(key);
            if (!string.IsNullOrEmpty(value)) map[key] = value;
        }
        var devices = _host.GetCredential("devices") ?? "";
        if (devices.Length == 0) return map;
        map["devices"] = devices;
        foreach (var duid in devices.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var prefix in new[] { "key", "name", "model", "pv", "ip", "cat", "dps", "status", "online" })
            {
                var value = _host.GetCredential($"{prefix}:{duid}");
                if (!string.IsNullOrEmpty(value)) map[$"{prefix}:{duid}"] = value;
            }
        }
        return map;
    }

    private void SaveMap(Dictionary<string, string> map) =>
        _host.SaveCredential("state", JsonSerializer.Serialize(map));

    private void LoadStoredDevices()
    {
        var map = LoadMap();
        if (!map.TryGetValue("devices", out var raw) || string.IsNullOrWhiteSpace(raw)) return;
        foreach (var duid in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!map.TryGetValue($"key:{duid}", out var localKey) || localKey.Length == 0) continue;
            var model = map.TryGetValue($"model:{duid}", out var savedModel) ? savedModel : "";
            var category = RoborockCategories.Normalize(
                map.TryGetValue($"cat:{duid}", out var savedCat) ? savedCat : "", model);
            var savedDps = ParseDps(map.TryGetValue($"dps:{duid}", out var dpsText) ? dpsText : "");
            _entries[duid] = new Entry
            {
                Info = new RoborockCloudDevice(
                    duid,
                    map.TryGetValue($"name:{duid}", out var name) ? name : "",
                    localKey,
                    model,
                    map.TryGetValue($"pv:{duid}", out var pv) ? pv : "",
                    map.TryGetValue($"online:{duid}", out var savedOnline) ? savedOnline != "0" : true,
                    ParseStatus(map.TryGetValue($"status:{duid}", out var statusJson) ? statusJson : ""),
                    category,
                    savedDps),
                Ip = map.TryGetValue($"ip:{duid}", out var savedIp) ? savedIp : "",
            };
        }
    }

    private static JsonObject? ParseStatus(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static IReadOnlyList<int>? ParseDps(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var ids = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out var n) ? n : 0).Where(n => n > 0).Distinct().ToList();
        return ids.Count > 0 ? ids : null;
    }

    // ===== 登录 =====

    public async Task<PluginAuthResult> AuthorizeAsync(IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        fields.TryGetValue("email", out var email);
        fields.TryGetValue("code", out var code);
        email = (email ?? "").Trim();
        code = (code ?? "").Trim();
        if (email.Length == 0) return new PluginAuthResult(false, 0, "请填写石头账号邮箱");
        if (code.Length == 0) return new PluginAuthResult(false, 0, "请先点「发送验证码」再填写邮箱验证码");
        try
        {
            var region = await RoborockCloudClient.GetRegionAsync(email, ct).ConfigureAwait(false);
            var user = await RoborockCloudClient.LoginWithCodeAsync(region, email, code, ct).ConfigureAwait(false);
            var count = await CompleteLoginAsync(email, user, ct).ConfigureAwait(false);
            return new PluginAuthResult(true, count, count == 0
                ? "登录成功；账号下暂时没有已支持的石头设备"
                : $"登录成功，已同步 {count} 台石头设备");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new PluginAuthResult(false, 0, ex.Message);
        }
    }

    public async Task<PluginAuthResult> RunAuthActionAsync(
        string action, IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        if (!string.Equals(action, "send_code", StringComparison.OrdinalIgnoreCase))
            return new PluginAuthResult(false, 0, $"不支持的登录动作：{action}");
        fields.TryGetValue("email", out var email);
        email = (email ?? "").Trim();
        if (email.Length == 0 || !email.Contains('@'))
            return new PluginAuthResult(false, 0, "请先填写正确的邮箱地址");
        try
        {
            await RoborockCloudClient.SendEmailCodeAsync(email, ct).ConfigureAwait(false);
            return new PluginAuthResult(true, 0, "验证码已发送，请查收邮箱");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new PluginAuthResult(false, 0, ex.Message);
        }
    }

    private async Task<int> CompleteLoginAsync(string account, RoborockUserData user, CancellationToken ct)
    {
        var baseUrl = user.BaseUrl;
        if (string.IsNullOrEmpty(baseUrl))
            baseUrl = (await RoborockCloudClient.GetRegionAsync(account, ct).ConfigureAwait(false)).BaseUrl;
        var homeId = await RoborockCloudClient.GetHomeIdAsync(baseUrl, user.Token, account, ct).ConfigureAwait(false);
        var devices = await RoborockCloudClient.GetDevicesAsync(user, homeId, ct).ConfigureAwait(false);

        var map = LoadMap();
        map["email"] = account;
        map.Remove("password");
        map["token"] = user.Token;
        map["u"] = user.U;
        map["s"] = user.S;
        map["h"] = user.H;
        map["a"] = user.A;
        map["k"] = user.K;
        map["mqtt"] = user.MqttUrl;
        map["home_id"] = homeId.ToString();
        map["base"] = baseUrl;
        SaveDevices(map, devices);
        SaveMap(map);

        ResetDyadApi();
        ReplaceEntries(devices);
        SetAuthState(false, "");
        return devices.Count;
    }

    public async Task<int> SyncDevicesAsync(CancellationToken ct)
    {
        var map = LoadMap();
        if (!map.TryGetValue("token", out var token) || token.Length == 0) return 0;
        if (!int.TryParse(map.GetValueOrDefault("home_id"), out var homeId) || homeId <= 0) return 0;
        var baseUrl = map.TryGetValue("base", out var savedBase) && savedBase.Length > 0
            ? savedBase
            : "https://cniot.roborock.com";
        var user = new RoborockUserData
        {
            Token = token,
            U = map.GetValueOrDefault("u", ""),
            S = map.GetValueOrDefault("s", ""),
            H = map.GetValueOrDefault("h", ""),
            A = map.GetValueOrDefault("a", ""),
            K = map.GetValueOrDefault("k", ""),
            MqttUrl = map.GetValueOrDefault("mqtt", ""),
            BaseUrl = baseUrl,
        };
        if (!user.IsComplete) return 0;

        List<RoborockCloudDevice> devices;
        try
        {
            devices = await RoborockCloudClient.GetDevicesAsync(user, homeId, ct).ConfigureAwait(false);
        }
        catch (RoborockCloudException ex) when (ex.IsAuthExpired)
        {
            SetAuthState(true, "石头登录已过期，重新登录后恢复");
            throw;
        }

        SaveDevices(map, devices);
        SaveMap(map);
        ReplaceEntries(devices);
        SetAuthState(false, "");
        return devices.Count;
    }

    private void ResetDyadApi()
    {
        lock (_entries)
        {
            _dyad?.Dispose();
            _dyad = null;
        }
    }

    private RoborockDyadApi? DyadApi
    {
        get
        {
            if (_dyad != null) return _dyad;
            var map = LoadMap();
            return _dyad = RoborockDyadApi.TryCreate(map);
        }
    }

    // ===== 发现 =====

    public async Task<int> DiscoverAsync(CancellationToken ct)
    {
        await _scanGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var map = LoadMap();
            if (!map.ContainsKey("devices") || string.IsNullOrWhiteSpace(map.GetValueOrDefault("devices")))
            {
                try { await SyncDevicesAsync(ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OperationCanceledException) { _host.Log(PluginLogLevel.Warn, $"同步石头设备失败：{ex.Message}"); }
            }

            if (_entries.Values.Any(e => RoborockCategories.Semantic(e.Info.Category, e.Info.Model) == "vacuum"))
            {
                var found = await ListenAsync(TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
                if (found.Count > 0) ApplyFoundIps(found);
            }
            return _entries.Count;
        }
        finally
        {
            _scanGate.Release();
        }
    }

    private void ApplyFoundIps(Dictionary<string, string> found)
    {
        var map = LoadMap();
        var changed = false;
        foreach (var (duid, ip) in found)
        {
            if (!_entries.TryGetValue(duid, out var entry)) continue;
            if (RoborockCategories.Semantic(entry.Info.Category, entry.Info.Model) != "vacuum") continue;
            if (entry.Ip == ip) continue;
            entry.Ip = ip;
            entry.Client?.Dispose();
            entry.Client = null;
            entry.LastReadAt = 0;
            entry.Failures = 0;
            map[$"ip:{duid}"] = ip;
            changed = true;
        }
        if (changed) SaveMap(map);
    }

    private static async Task<Dictionary<string, string>> ListenAsync(TimeSpan window, CancellationToken ct)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, RoborockProtocol.BroadcastPort));
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(window);
            while (!cts.IsCancellationRequested)
            {
                UdpReceiveResult result;
                try { result = await udp.ReceiveAsync(cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
                catch (SocketException) { continue; }

                var plain = RoborockProtocol.TryDecryptBroadcast(result.Buffer);
                if (plain == null || plain.Length == 0) continue;
                try
                {
                    var json = JsonNode.Parse(Encoding.UTF8.GetString(plain)) as JsonObject;
                    var duid = Str(json, "duid");
                    var ip = Str(json, "ip");
                    if (duid.Length > 0 && IPAddress.TryParse(ip, out _)) found[duid] = ip;
                }
                catch (JsonException)
                {
                    // 混入的其它 UDP 包
                }
            }
        }
        catch (SocketException)
        {
            // 58866 被占用：沿用上次保存的 IP
        }
        return found;
    }

    // ===== 读状态 =====

    public async Task<DeviceSnapshot?> ReadAsync(string deviceId, CancellationToken ct)
    {
        if (!TryGetEntry(deviceId, out var entry)) return null;
        if (!RoborockCategories.IsSupported(entry.Info.Category, entry.Info.Model))
            return new DeviceSnapshot { Online = true };

        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = Environment.TickCount64;
            if (entry.Snapshot != null && now - entry.LastReadAt < MinReadIntervalMs) return entry.Snapshot;

            if (IsWetDryVac(entry))
            {
                var dyad = await ReadDyadAsync(entry, ct).ConfigureAwait(false);
                entry.Snapshot = dyad;
                entry.LastReadAt = now;
                return dyad;
            }

            if (entry.Ip.Length == 0)
            {
                RequestRediscovery();
                entry.Snapshot = CloudFallback(entry);
                entry.LastReadAt = now;
                return entry.Snapshot;
            }

            entry.Client ??= new RoborockLocalClient(entry.Ip, entry.Info.LocalKey, entry.Info.Pv);
            try
            {
                var result = await entry.Client.GetStatusAsync(ct).ConfigureAwait(false);
                var snapshot = RoborockStatus.FromGetStatus(result);
                await AttachCapabilityAsync(entry, snapshot, ct).ConfigureAwait(false);
                entry.Snapshot = snapshot;
                entry.LastReadAt = now;
                entry.Failures = 0;
                entry.LastError = "";
                return snapshot;
            }
            catch (Exception ex) when (ex is RoborockLocalException or TimeoutException or System.IO.IOException
                                           or SocketException or ObjectDisposedException or InvalidOperationException)
            {
                entry.Client.Dispose();
                entry.Client = null;
                entry.Failures++;
                entry.LastError = ex.Message;
                entry.LastReadAt = now;
                RequestRediscovery();
                if (entry.Failures < 2)
                {
                    if (entry.Snapshot != null) return entry.Snapshot;
                    entry.Snapshot = new DeviceSnapshot { Online = true };
                    return entry.Snapshot;
                }
                // 本地连着失败两次不代表设备离线：改以云端清单的在线状态 + deviceStatus 兜底，
                // 云端明确说离线才显示离线；局域网重发现在后台继续，网络恢复后下一拍就切回本地实时状态
                entry.Snapshot = CloudFallback(entry);
                return entry.Snapshot;
            }
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    private async Task AttachCapabilityAsync(Entry entry, DeviceSnapshot snapshot, CancellationToken ct)
    {
        if (snapshot.Vacuum is not { } detected) return;
        var capability = entry.Capability ?? detected;
        capability.HasFan = detected.HasFan;
        capability.HasWater = detected.HasWater;
        capability.HasMop = detected.HasMop;
        capability.HasDock = detected.HasDock;
        capability.HasDustCollect = detected.HasDustCollect;
        capability.HasMopWash = detected.HasMopWash;
        capability.HasDry = detected.HasDry;

        var now = Environment.TickCount64;
        if (entry.Capability == null || now - entry.CapabilityAt >= RoborockCapabilityReader.RefreshIntervalMs)
        {
            if (entry.Client != null)
                await RoborockCapabilityReader.FillAsync(entry.Client, capability, ct).ConfigureAwait(false);
            entry.Capability = capability;
            entry.CapabilityAt = now;
        }
        RoborockStatus.Describe(capability);
        await AttachRoomsAsync(entry, capability, snapshot, ct).ConfigureAwait(false);
        snapshot.Vacuum = capability;
    }

    /// <summary>
    /// 把当前地图的房间表挂到能力表上（选区清洁用）：5 分钟或换地图才重读 get_room_mapping / get_multi_maps_list。
    /// 两条命令各自容错、任一失败只少一份数据，不拖垮 get_status；名字缺了用云端房间名兜底，再没有就「房间 N」。
    /// </summary>
    private async Task AttachRoomsAsync(Entry entry, VacuumCapability capability, DeviceSnapshot snapshot, CancellationToken ct)
    {
        if (entry.Client == null) return;
        var now = Environment.TickCount64;
        var mapFlag = RoborockRooms.CurrentMapFlag(snapshot.Raw);
        if (entry.Rooms.Count > 0 && entry.RoomsMapFlag == mapFlag
            && now - entry.RoomsAt < RoomsRefreshIntervalMs)
        {
            capability.Rooms = entry.Rooms;
            return;
        }
        if (entry.RoomsFailMapFlag == mapFlag && now - entry.RoomsFailAt < RoomsRetryIntervalMs)
        {
            capability.Rooms = entry.Rooms;
            return;
        }

        JsonNode? mapping = null;
        JsonNode? maps = null;
        var mappingFailed = false;
        var mapsFailed = false;
        try { mapping = await entry.Client.GetRoomMappingAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) when (IsRoomReadFailure(ex)) { mappingFailed = true; }
        try { maps = await entry.Client.GetMultiMapsListAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) when (IsRoomReadFailure(ex)) { mapsFailed = true; }

        if (mappingFailed && mapsFailed)
        {
            entry.RoomsFailAt = now;
            entry.RoomsFailMapFlag = mapFlag;
            capability.Rooms = entry.Rooms;
            return;
        }

        var cloudNames = await CloudRoomNamesAsync(entry, now, ct).ConfigureAwait(false);
        var rooms = RoborockRooms.Build(mapping, maps, mapFlag, cloudNames);
        entry.Rooms = rooms;
        entry.RoomsAt = now;
        entry.RoomsMapFlag = mapFlag;
        capability.Rooms = rooms;
    }

    private static bool IsRoomReadFailure(Exception ex) =>
        ex is RoborockLocalException or TimeoutException or System.IO.IOException
            or SocketException or ObjectDisposedException or InvalidOperationException;

    /// <summary>云端房间名（云端房间 id → 名字）：没登录态或取不到就返回空表，一小时内不重复请求。</summary>
    private async Task<IReadOnlyDictionary<string, string>> CloudRoomNamesAsync(Entry entry, long now, CancellationToken ct)
    {
        if (entry.CloudRoomNames.Count > 0 && now - entry.CloudRoomNamesAt < 60 * 60 * 1000)
            return entry.CloudRoomNames;
        try
        {
            var map = LoadMap();
            if (!map.TryGetValue("token", out var token) || token.Length == 0) return entry.CloudRoomNames;
            var baseUrl = map.TryGetValue("base", out var savedBase) && savedBase.Length > 0
                ? savedBase
                : "https://cniot.roborock.com";
            var names = await RoborockCloudClient.GetRoomNamesAsync(
                baseUrl, token, map.GetValueOrDefault("email", ""), ct).ConfigureAwait(false);
            entry.CloudRoomNamesAt = now;
            if (names.Count > 0) entry.CloudRoomNames = names;
        }
        catch (Exception ex) when (ex is RoborockCloudException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            // 房间名只是锦上添花：取不到就用「房间 N」，不影响选区清洁下发
        }
        return entry.CloudRoomNames;
    }

    // ===== 控制 =====

    public async Task WriteAsync(string deviceId, ThirdPartyCommand command, CancellationToken ct)
    {
        if (!TryGetEntry(deviceId, out var entry))
            throw new RoborockLocalException($"未知的石头设备：{deviceId}");
        if (!RoborockCategories.IsSupported(entry.Info.Category, entry.Info.Model))
            throw new NotSupportedException(
                $"{RoborockCategories.TypeNameOf(RoborockCategories.Semantic(entry.Info.Category, entry.Info.Model))}暂不支持远程控制，当前仅识别设备类型");
        if (IsWetDryVac(entry))
        {
            await WriteDyadAsync(entry, command, ct).ConfigureAwait(false);
            return;
        }
        if (entry.Ip.Length == 0)
            throw new RoborockLocalException("还没发现这台扫地机的局域网 IP（确认与电脑同网段）");

        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            entry.Client ??= new RoborockLocalClient(entry.Ip, entry.Info.LocalKey, entry.Info.Pv);
            try
            {
                switch (command.Kind)
                {
                    case ThirdPartyCommandKind.Start when command.Value >= 0.5:
                        await entry.Client.StartAsync(ct).ConfigureAwait(false);
                        ApplyOptimistic(entry, true, "清扫中");
                        break;
                    case ThirdPartyCommandKind.Start:
                    case ThirdPartyCommandKind.Pause:
                        await entry.Client.PauseAsync(ct).ConfigureAwait(false);
                        ApplyOptimistic(entry, false, "已暂停");
                        break;
                    case ThirdPartyCommandKind.Charge:
                        await entry.Client.ChargeAsync(ct).ConfigureAwait(false);
                        ApplyOptimistic(entry, false, "回充中");
                        break;
                    case ThirdPartyCommandKind.FindMe:
                        await entry.Client.FindMeAsync(ct).ConfigureAwait(false);
                        break;
                    case ThirdPartyCommandKind.VacuumFan:
                        await entry.Client.SetFanPowerAsync((int)command.Value, ct).ConfigureAwait(false);
                        ApplyLevelOptimistic(entry, fan: (int)command.Value);
                        break;
                    case ThirdPartyCommandKind.VacuumWater:
                        await entry.Client.SetWaterBoxModeAsync((int)command.Value, ct).ConfigureAwait(false);
                        ApplyLevelOptimistic(entry, water: (int)command.Value);
                        break;
                    case ThirdPartyCommandKind.VacuumMop:
                        await entry.Client.SetMopModeAsync((int)command.Value, ct).ConfigureAwait(false);
                        ApplyLevelOptimistic(entry, mop: (int)command.Value);
                        break;
                    case ThirdPartyCommandKind.VacuumDnd when command.Value >= 0.5:
                        await entry.Client.SetDndTimerAsync(
                            entry.Capability?.DndStartHour ?? DefaultDndStartHour,
                            entry.Capability?.DndStartMinute ?? 0,
                            entry.Capability?.DndEndHour ?? DefaultDndEndHour,
                            entry.Capability?.DndEndMinute ?? 0, ct).ConfigureAwait(false);
                        ApplyDndOptimistic(entry, true);
                        break;
                    case ThirdPartyCommandKind.VacuumDnd:
                        await entry.Client.CloseDndTimerAsync(ct).ConfigureAwait(false);
                        ApplyDndOptimistic(entry, false);
                        break;
                    case ThirdPartyCommandKind.VacuumCleanMode:
                        await ApplyCleanModeAsync(entry, (int)command.Value, ct).ConfigureAwait(false);
                        break;
                    case ThirdPartyCommandKind.VacuumDustCollect when command.Value >= 0.5:
                        await entry.Client.StartCollectDustAsync(ct).ConfigureAwait(false);
                        ApplyDockOptimistic(entry, dust: true);
                        break;
                    case ThirdPartyCommandKind.VacuumDustCollect:
                        await entry.Client.StopCollectDustAsync(ct).ConfigureAwait(false);
                        ApplyDockOptimistic(entry, dust: false);
                        break;
                    case ThirdPartyCommandKind.VacuumWashMop when command.Value >= 0.5:
                        await entry.Client.StartWashAsync(ct).ConfigureAwait(false);
                        ApplyDockOptimistic(entry, wash: true);
                        break;
                    case ThirdPartyCommandKind.VacuumWashMop:
                        await entry.Client.StopWashAsync(ct).ConfigureAwait(false);
                        ApplyDockOptimistic(entry, wash: false);
                        break;
                    case ThirdPartyCommandKind.VacuumDryMop when command.Value >= 0.5:
                        await entry.Client.StartDryAsync(ct).ConfigureAwait(false);
                        ApplyDockOptimistic(entry, dry: true);
                        break;
                    case ThirdPartyCommandKind.VacuumDryMop:
                        await entry.Client.StopDryAsync(ct).ConfigureAwait(false);
                        ApplyDockOptimistic(entry, dry: false);
                        break;
                    case ThirdPartyCommandKind.VacuumSegmentClean:
                        if (command.Segments is not { Count: > 0 } segments)
                            throw new RoborockLocalException("选区清洁没有选中任何房间");
                        await entry.Client.StartSegmentCleanAsync(segments, ct).ConfigureAwait(false);
                        ApplyOptimistic(entry, true, "清扫中");
                        break;
                    default:
                        throw new RoborockLocalException($"扫地机不支持的命令：{command.Kind}");
                }
                entry.Failures = 0;
                entry.LastError = "";
                entry.LastReadAt = 0;
            }
            catch (Exception ex) when (ex is RoborockLocalException or TimeoutException or System.IO.IOException
                                           or SocketException or ObjectDisposedException or InvalidOperationException)
            {
                entry.Client.Dispose();
                entry.Client = null;
                entry.Failures++;
                entry.LastError = ex.Message;
                throw;
            }
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    private static async Task ApplyCleanModeAsync(Entry entry, int mode, CancellationToken ct)
    {
        var client = entry.Client!;
        var fan = entry.Snapshot?.FanLevel ?? FanStandard;
        var water = entry.Snapshot?.WaterLevel ?? WaterMedium;
        var canFan = entry.Capability?.HasFan ?? true;
        var canWater = entry.Capability?.HasWater ?? true;

        if (mode == Mop)
        {
            if (canFan && fan != FanMopOnly)
            {
                await client.SetFanPowerAsync(FanMopOnly, ct).ConfigureAwait(false);
                fan = FanMopOnly;
            }
            if (canWater && water == WaterOff)
            {
                await client.SetWaterBoxModeAsync(WaterMedium, ct).ConfigureAwait(false);
                water = WaterMedium;
            }
        }
        else if (mode == Sweep)
        {
            if (canFan && fan == FanMopOnly)
            {
                await client.SetFanPowerAsync(FanStandard, ct).ConfigureAwait(false);
                fan = FanStandard;
            }
            if (canWater && water != WaterOff)
            {
                await client.SetWaterBoxModeAsync(WaterOff, ct).ConfigureAwait(false);
                water = WaterOff;
            }
        }
        else
        {
            if (canFan && fan == FanMopOnly)
            {
                await client.SetFanPowerAsync(FanStandard, ct).ConfigureAwait(false);
                fan = FanStandard;
            }
            if (canWater && water == WaterOff)
            {
                await client.SetWaterBoxModeAsync(WaterMedium, ct).ConfigureAwait(false);
                water = WaterMedium;
            }
        }
        ApplyLevelOptimistic(entry, fan, water);
    }

    private static void ApplyOptimistic(Entry entry, bool running, string status)
    {
        var current = entry.Snapshot;
        entry.Snapshot = current == null
            ? new DeviceSnapshot
            {
                Online = true,
                Running = running,
                Status = status,
                Raw = new Dictionary<string, object?>(StringComparer.Ordinal),
            }
            : CopyWith(current, running, status, current.FanLevel, current.WaterLevel, current.MopMode);
        entry.LastReadAt = Environment.TickCount64;
    }

    private static void ApplyLevelOptimistic(Entry entry, int? fan = null, int? water = null, int? mop = null)
    {
        var current = entry.Snapshot;
        if (current == null) return;
        entry.Snapshot = CopyWith(current, current.Running, current.Status,
            fan ?? current.FanLevel, water ?? current.WaterLevel, mop ?? current.MopMode);
        entry.LastReadAt = Environment.TickCount64;
    }

    private static void ApplyDndOptimistic(Entry entry, bool enabled)
    {
        if (entry.Capability is { } capability) capability.DndEnabled = enabled;
        entry.CapabilityAt = 0;
        entry.LastReadAt = Environment.TickCount64;
    }

    /// <summary>基站功能（集尘 / 洗拖布 / 烘干）下发成功后先翻对应的运行态，下一拍以设备回包校正。</summary>
    private static void ApplyDockOptimistic(Entry entry, bool? dust = null, bool? wash = null, bool? dry = null)
    {
        var current = entry.Snapshot;
        if (current == null) return;
        entry.Snapshot = CopyWith(current, current.Running, current.Status,
            current.FanLevel, current.WaterLevel, current.MopMode,
            dust ?? current.DustCollecting, wash ?? current.MopWashing, dry ?? current.MopDrying);
        entry.LastReadAt = Environment.TickCount64;
    }

    private static DeviceSnapshot CopyWith(DeviceSnapshot source, bool? running, string? status,
        int? fan, int? water, int? mop,
        bool? dustCollecting = null, bool? mopWashing = null, bool? mopDrying = null) => new()
    {
        Online = source.Online,
        Running = running,
        Status = status,
        BatteryPercent = source.BatteryPercent,
        FanLevel = fan,
        WaterLevel = water,
        MopMode = mop,
        DustCollecting = dustCollecting ?? source.DustCollecting,
        MopWashing = mopWashing ?? source.MopWashing,
        MopDrying = mopDrying ?? source.MopDrying,
        Vacuum = source.Vacuum,
        FloorWasher = source.FloorWasher,
        Raw = source.Raw,
    };

    // ===== 洗地机（A01，MQTT） =====

    private static bool IsWetDryVac(Entry entry) =>
        RoborockCategories.IsWetDryVac(entry.Info.Category, entry.Info.Model);

    private async Task<DeviceSnapshot> ReadDyadAsync(Entry entry, CancellationToken ct)
    {
        var cloud = RoborockDyadStatus.FromCloudStatus(entry.Info.Status, entry.Info.Online);
        if (!entry.Info.Online) return cloud;
        var api = DyadApi;
        if (api == null) return RoborockDyadStatus.WithRevalidation(cloud);

        DeviceSnapshot Fallback()
        {
            var latest = api.Latest(entry.Info.Duid);
            return latest.Count > 0
                ? RoborockDyadStatus.FromDatapoints(new Dictionary<int, int>(latest), entry.Info.Dps)
                : RoborockDyadStatus.WithControl(cloud, entry.Info.Dps);
        }

        if (Environment.TickCount64 < entry.DyadRetryAt) return Fallback();

        var supported = entry.Info.Dps;
        var wanted = supported is { Count: > 0 }
            ? supported.Where(static dp => dp is > 0 and < RoborockDyadApi.DpQuery).ToArray()
            : RoborockDyadStatus.CoreQueryDps;
        if (wanted.Length == 0) wanted = RoborockDyadStatus.CoreQueryDps;
        try
        {
            var values = await api.QueryAsync(entry.Info.Duid, entry.Info.LocalKey, wanted, ct).ConfigureAwait(false);
            if (values.Count > 0)
            {
                entry.DyadFailures = 0;
                entry.DyadRetryAt = 0;
                return RoborockDyadStatus.FromDatapoints(values, supported);
            }
            MarkDyadFailure(entry, "石头洗地机没有响应");
            return Fallback();
        }
        catch (Exception ex) when (ex is RoborockDyadException or TimeoutException
                                       or System.IO.IOException or InvalidOperationException)
        {
            MarkDyadFailure(entry, ex.Message);
            return Fallback();
        }
    }

    private static void MarkDyadFailure(Entry entry, string message)
    {
        entry.LastError = message;
        entry.DyadFailures = Math.Min(entry.DyadFailures + 1, 5);
        var backoff = Math.Min(60_000L, 5_000L << entry.DyadFailures);
        entry.DyadRetryAt = Environment.TickCount64 + backoff;
    }

    private async Task WriteDyadAsync(Entry entry, ThirdPartyCommand command, CancellationToken ct)
    {
        var api = DyadApi ?? throw new RoborockLocalException("石头洗地机需要重新验证石头账号后才能控制");
        var set = BuildDyadCommand(command);
        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            try
            {
                await api.SetAsync(entry.Info.Duid, entry.Info.LocalKey, set, ct).ConfigureAwait(false);
            }
            catch (RoborockDyadException ex)
            {
                entry.LastError = ex.Message;
                throw new RoborockLocalException(ex.Message);
            }
            entry.Failures = 0;
            entry.DyadFailures = 0;
            entry.DyadRetryAt = 0;
            entry.LastError = "";
            entry.Snapshot = BuildDyadOptimistic(entry, api, command, set);
            entry.LastReadAt = Environment.TickCount64;
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    private static Dictionary<int, int> BuildDyadCommand(ThirdPartyCommand command) => command.Kind switch
    {
        ThirdPartyCommandKind.FloorWasherStop => new() { [RoborockDyadStatus.DpStart] = 0 },
        ThirdPartyCommandKind.FloorWasherSelfClean => new()
        {
            [RoborockDyadStatus.DpStart] = 1,
            [RoborockDyadStatus.DpSelfCleanMode] = command.Value is >= 1 and <= 3 ? (int)Math.Round(command.Value) : 1,
        },
        ThirdPartyCommandKind.FloorWasherDry => new()
        {
            [RoborockDyadStatus.DpStart] = 1,
            [RoborockDyadStatus.DpWarmLevel] = command.Value is >= 1 and <= 3 ? (int)Math.Round(command.Value) : 1,
        },
        ThirdPartyCommandKind.FloorWasherCleanMode => new() { [RoborockDyadStatus.DpCleanMode] = (int)Math.Round(command.Value) },
        ThirdPartyCommandKind.FloorWasherSuction => new() { [RoborockDyadStatus.DpSuction] = (int)Math.Round(command.Value) },
        ThirdPartyCommandKind.FloorWasherWater => new() { [RoborockDyadStatus.DpWaterLevel] = (int)Math.Round(command.Value) },
        ThirdPartyCommandKind.FloorWasherBrush => new() { [RoborockDyadStatus.DpBrushSpeed] = (int)Math.Round(command.Value) },
        ThirdPartyCommandKind.FloorWasherCleanser => new() { [RoborockDyadStatus.DpCleanserAmount] = (int)Math.Round(command.Value) },
        ThirdPartyCommandKind.FloorWasherAssist => new() { [RoborockDyadStatus.DpAssistPower] = (int)Math.Round(command.Value) },
        ThirdPartyCommandKind.FloorWasherAutoSelfClean => new() { [RoborockDyadStatus.DpAutoSelfClean] = command.Value >= 0.5 ? 1 : 0 },
        ThirdPartyCommandKind.FloorWasherAutoDry => new() { [RoborockDyadStatus.DpAutoDry] = command.Value >= 0.5 ? 1 : 0 },
        ThirdPartyCommandKind.FloorWasherSelfCleanMode => new() { [RoborockDyadStatus.DpSelfCleanMode] = (int)Math.Round(command.Value) },
        ThirdPartyCommandKind.FloorWasherSelfCleanTemp => new() { [RoborockDyadStatus.DpSelfCleanWaterTemp] = (int)Math.Round(command.Value) },
        ThirdPartyCommandKind.FloorWasherDryingMode => new() { [RoborockDyadStatus.DpWarmLevel] = (int)Math.Round(command.Value) },
        _ => throw new RoborockLocalException($"洗地机不支持的命令：{command.Kind}"),
    };

    private static DeviceSnapshot BuildDyadOptimistic(
        Entry entry, RoborockDyadApi api, ThirdPartyCommand command, Dictionary<int, int> set)
    {
        var values = new Dictionary<int, int>(RoborockDyadStatus.ReadCloudValues(entry.Info.Status));
        foreach (var (dp, value) in api.Latest(entry.Info.Duid)) values[dp] = value;
        foreach (var (dp, value) in set) values[dp] = value;
        switch (command.Kind)
        {
            case ThirdPartyCommandKind.FloorWasherStop:
                values[RoborockDyadStatus.DpStatus] = 2;
                break;
            case ThirdPartyCommandKind.FloorWasherSelfClean:
                values[RoborockDyadStatus.DpStatus] = 4;
                break;
            case ThirdPartyCommandKind.FloorWasherDry:
                values[RoborockDyadStatus.DpStatus] = 9;
                break;
        }
        return RoborockDyadStatus.FromDatapoints(values, entry.Info.Dps);
    }

    /// <summary>
    /// 本地读不到时的云端兜底快照：云端清单标了离线的才显示「设备离线」，
    /// 在线就按 deviceStatus 给出电量与运行状态；顺手触发一拍节流的云端状态刷新。
    /// </summary>
    private DeviceSnapshot CloudFallback(Entry entry)
    {
        RequestCloudRefresh();
        if (!entry.Info.Online)
            return new DeviceSnapshot { Online = false, Running = false, Status = "设备离线" };
        if (entry.Info.Status != null) return RoborockStatus.FromCloudStatus(entry.Info.Status);
        return new DeviceSnapshot { Online = true, Status = "在线" };
    }

    /// <summary>后台刷新云端设备清单（只更新在线状态与 deviceStatus，不动本地 IP / 连接与已有快照）。</summary>
    private void RequestCloudRefresh()
    {
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastCloudFallbackAt) < CloudFallbackRefreshMs) return;
        if (Interlocked.Exchange(ref _cloudFallbackRunning, 1) == 1) return;
        Interlocked.Exchange(ref _lastCloudFallbackAt, now);
        _ = Task.Run(async () =>
        {
            try
            {
                await RefreshCloudStatusAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (RoborockCloudException ex) when (ex.IsAuthExpired)
            {
                SetAuthState(true, "石头登录已过期，重新登录后恢复");
            }
            catch (Exception ex) when (ex is RoborockCloudException or System.Net.Http.HttpRequestException
                                           or TaskCanceledException or OperationCanceledException)
            {
                // 云端暂时不可达：保留上次落盘的在线状态与 deviceStatus，下一拍本地照常重连
                _ = ex;
            }
            finally
            {
                Interlocked.Exchange(ref _cloudFallbackRunning, 0);
            }
        });
    }

    private async Task RefreshCloudStatusAsync(CancellationToken ct)
    {
        var snapshot = LoadMap();
        if (!snapshot.TryGetValue("token", out var token) || token.Length == 0) return;
        if (!int.TryParse(snapshot.GetValueOrDefault("home_id"), out var homeId) || homeId <= 0) return;
        var baseUrl = snapshot.TryGetValue("base", out var savedBase) && savedBase.Length > 0
            ? savedBase
            : "https://cniot.roborock.com";
        var user = new RoborockUserData
        {
            Token = token,
            U = snapshot.GetValueOrDefault("u", ""),
            S = snapshot.GetValueOrDefault("s", ""),
            H = snapshot.GetValueOrDefault("h", ""),
            A = snapshot.GetValueOrDefault("a", ""),
            K = snapshot.GetValueOrDefault("k", ""),
            MqttUrl = snapshot.GetValueOrDefault("mqtt", ""),
            BaseUrl = baseUrl,
        };
        if (!user.IsComplete) return;

        var devices = await RoborockCloudClient.GetDevicesAsync(user, homeId, ct).ConfigureAwait(false);
        lock (_mapLock)
        {
            var map = LoadMap();
            SaveDevices(map, devices);
            SaveMap(map);
        }
        foreach (var device in devices)
        {
            if (_entries.TryGetValue(device.Duid, out var entry))
            {
                entry.Info = device;
            }
            else
            {
                _entries[device.Duid] = new Entry
                {
                    Info = device,
                    Ip = snapshot.TryGetValue($"ip:{device.Duid}", out var ip) ? ip ?? "" : "",
                };
            }
        }
        SetAuthState(false, "");
    }

    /// <summary>连接失败 / 没拿到 IP 时后台再听一轮 UDP 广播，换到新地址后下一拍就能接上（30 秒最多一次）。</summary>
    private void RequestRediscovery()
    {
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastRediscoveryAt) < RediscoverMinIntervalMs) return;
        if (Interlocked.Exchange(ref _rediscoveryRunning, 1) == 1) return;
        Interlocked.Exchange(ref _lastRediscoveryAt, now);
        _ = Task.Run(async () =>
        {
            try
            {
                if (_disposed) return;
                var found = await ListenAsync(RediscoverWindow, CancellationToken.None).ConfigureAwait(false);
                if (found.Count > 0) ApplyFoundIps(found);
            }
            catch (Exception)
            {
                // 后台重发现失败不抛给读取方：下一拍照常重连
            }
            finally
            {
                Interlocked.Exchange(ref _rediscoveryRunning, 0);
            }
        });
    }

    private void ReplaceEntries(IReadOnlyList<RoborockCloudDevice> devices)
    {
        foreach (var entry in _entries.Values)
        {
            entry.Client?.Dispose();
            entry.Client = null;
            entry.Gate.Dispose();
        }
        _entries.Clear();
        var map = LoadMap();
        foreach (var device in devices)
        {
            var ip = map.TryGetValue($"ip:{device.Duid}", out var savedIp) ? savedIp : "";
            _entries[device.Duid] = new Entry { Info = device, Ip = ip };
        }
    }

    private static void SaveDevices(Dictionary<string, string> map, IReadOnlyList<RoborockCloudDevice> devices)
    {
        map["devices"] = string.Join(",", devices.Select(d => d.Duid));
        foreach (var device in devices)
        {
            map[$"key:{device.Duid}"] = device.LocalKey;
            map[$"name:{device.Duid}"] = device.Name;
            map[$"model:{device.Duid}"] = device.Model;
            map[$"pv:{device.Duid}"] = device.Pv;
            map[$"cat:{device.Duid}"] = device.Category;
            map[$"dps:{device.Duid}"] = device.Dps is { Count: > 0 } ? string.Join(",", device.Dps) : "";
            map[$"status:{device.Duid}"] = device.Status?.ToJsonString() ?? "";
            map[$"online:{device.Duid}"] = device.Online ? "1" : "0";
        }
        var keep = devices.Select(d => d.Duid).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var key in map.Keys.ToList())
        {
            var colon = key.IndexOf(':');
            if (colon <= 0) continue;
            var duid = key[(colon + 1)..];
            if (key.StartsWith("key:", StringComparison.Ordinal) || key.StartsWith("name:", StringComparison.Ordinal)
                || key.StartsWith("model:", StringComparison.Ordinal) || key.StartsWith("pv:", StringComparison.Ordinal)
                || key.StartsWith("ip:", StringComparison.Ordinal) || key.StartsWith("cat:", StringComparison.Ordinal)
                || key.StartsWith("dps:", StringComparison.Ordinal)
                || key.StartsWith("status:", StringComparison.Ordinal)
                || key.StartsWith("online:", StringComparison.Ordinal))
            {
                if (!keep.Contains(duid)) map.Remove(key);
            }
        }
    }

    private bool TryGetEntry(string deviceId, out Entry entry)
    {
        entry = null!;
        var duid = deviceId.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            ? deviceId[Prefix.Length..]
            : deviceId;
        return duid.Length > 0 && _entries.TryGetValue(duid, out entry);
    }

    private static string Str(JsonObject? obj, string key) =>
        obj?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

    private static string BrandName(string? name, string fallback) =>
        string.IsNullOrWhiteSpace(name) ? fallback
            : name.StartsWith("石头", StringComparison.Ordinal) || name.Contains("石头", StringComparison.Ordinal)
                ? name : $"石头 {name}";

    private static string ModelName(string? model, string semantic) =>
        string.IsNullOrWhiteSpace(model) ? RoborockCategories.TypeNameOf(semantic) : model;

    public void Dispose()
    {
        _disposed = true;
        ResetDyadApi();
        foreach (var entry in _entries.Values)
        {
            entry.Client?.Dispose();
            entry.Client = null;
            entry.Gate.Dispose();
        }
        _scanGate.Dispose();
    }
}