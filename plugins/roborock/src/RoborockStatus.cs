// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using MiHomeHub.Plugin.Sdk;

namespace MiHomeHub.Services.ThirdParty.Roborock;

/// <summary>
/// <c>get_status</c> 回包 → 界面快照。
/// <para>
/// 状态码与错误码来自 python-roborock 的 <c>RoborockStateCode</c>（机型间是超集，认不出的码不猜，
/// 直接显示「未知状态」）。扫地机没有「电源」语义：开始 / 暂停 / 回充都是独立动作，
/// 所以这里只给 <see cref="DeviceSnapshot.Running"/>、状态文案与电量。
/// </para>
/// </summary>
internal static class RoborockStatus
{
    /// <summary>正在干活的状态码：清扫 / 定点 / 选区 / 分房间 / 手动 / 遥控 / 集尘 / 洗拖布 / 建图。</summary>
    private static readonly HashSet<int> WorkingStates = new()
    {
        4, 5, 7, 11, 17, 18, 22, 23, 25, 26, 29,
    };

    private static readonly Dictionary<int, string> StateNames = new()
    {
        [0] = "未知状态",
        [1] = "启动中",
        [2] = "已离座",
        [3] = "待机",
        [4] = "遥控中",
        [5] = "清扫中",
        [6] = "回充中",
        [7] = "手动清扫",
        [8] = "充电中",
        [9] = "充电异常",
        [10] = "已暂停",
        [11] = "定点清扫",
        [12] = "故障",
        [13] = "关机中",
        [14] = "升级中",
        [15] = "回座中",
        [16] = "前往目标点",
        [17] = "选区清扫",
        [18] = "分房间清扫",
        [22] = "集尘中",
        [23] = "洗拖布中",
        [25] = "洗拖布中",
        [26] = "回洗拖布",
        [28] = "通话中",
        [29] = "建图中",
        [100] = "充电完成",
        [101] = "设备离线",
        [103] = "已锁定",
    };

    /// <summary>把 <c>get_status</c> 的 result 数组解成快照；结果不是预期形状时返回离线快照。</summary>
    public static DeviceSnapshot FromGetStatus(JsonNode? result)
    {
        if (result is not JsonArray array || array.Count == 0 || array[0] is not JsonObject status)
            return new DeviceSnapshot { Online = false };

        var state = Int(status, "state");
        var error = Int(status, "error_code") ?? 0;
        var inCleaning = Int(status, "in_cleaning") ?? 0;
        var battery = Int(status, "battery");

        var statusText = error > 0 && state != 8 && state != 100
            ? $"故障（错误码 {error}）"
            : StateName(state);

        var raw = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in status)
        {
            raw[key] = value is JsonValue v
                ? v.TryGetValue<long>(out var l) ? l : v.ToString()
                : value?.ToJsonString();
        }

        // 能力表先按状态回包里出现过的字段认：这几项能读就有得写，
        // 勿扰 / 耗材 / 固件能力位还要额外命令，由品牌客户端补齐
        var dockCapabilities = DetectDockFunctions(status);
        var capability = new VacuumCapability
        {
            HasFan = status.ContainsKey("fan_power"),
            HasWater = status.ContainsKey("water_box_mode"),
            HasMop = status.ContainsKey("mop_mode"),
            HasDock = dockCapabilities.HasDock,
            HasDustCollect = dockCapabilities.DustCollect,
            HasMopWash = dockCapabilities.MopWash,
            HasDry = dockCapabilities.Dry,
        };
        Describe(capability);

        return new DeviceSnapshot
        {
            Online = true,
            Running = state.HasValue ? WorkingStates.Contains(state.Value) || inCleaning == 1 : null,
            Status = statusText,
            BatteryPercent = battery is >= 0 and <= 100 ? battery : null,
            FanLevel = Int(status, "fan_power"),
            WaterLevel = Int(status, "water_box_mode"),
            MopMode = Int(status, "mop_mode"),
            // 基站运行态：状态字段非 0 就算在跑；字段缺省时集尘 / 洗拖布用状态码兜底。
            // 支持的功能在空闲时必须给 false（不能留 null），否则跑完一次后磁贴会一直停在运行中
            DustCollecting = capability.HasDustCollect
                ? RunningFlag(status, "dust_collection_status") ?? (state == 22)
                : null,
            MopWashing = capability.HasMopWash
                ? RunningFlag(status, "wash_status") ?? (state is 23 or 25)
                : null,
            MopDrying = capability.HasDry
                ? RunningFlag(status, "dry_status") ?? false
                : null,
            Vacuum = capability,
            Raw = raw,
        };
    }

    /// <summary>
    /// 基站支持哪几项功能。优先按 <c>dock_type</c> 归类（官方 App 的基站能力模型）：
    /// 状态回包里不一定每拍都带集尘 / 洗拖布字段，只靠「字段出现」会漏成只剩烘干。
    /// 分类：1/5 纯集尘；2 纯洗拖布；3/6 集尘 + 洗拖布；其余带基站的型号都是集尘 + 洗拖布 + 烘干。
    /// 没报 dock_type（或为 0）的老设备退回按字段是否出现判断。
    /// </summary>
    private static (bool HasDock, bool DustCollect, bool MopWash, bool Dry) DetectDockFunctions(JsonObject status)
    {
        var dockCode = Int(status, "dock_type") ?? 0;
        if (dockCode > 0)
        {
            var pureCollect = dockCode is 1 or 5;
            var pureWash = dockCode is 2;
            var collectWash = dockCode is 3 or 6;
            var collectWashDry = !pureCollect && !pureWash && !collectWash;
            return (true,
                pureCollect || collectWash || collectWashDry,
                pureWash || collectWash || collectWashDry,
                collectWashDry);
        }

        var dust = status.ContainsKey("dust_collection_status") || status.ContainsKey("auto_dust_collection");
        var wash = status.ContainsKey("wash_status") || status.ContainsKey("wash_phase") || status.ContainsKey("wash_ready");
        var dry = status.ContainsKey("dry_status");
        return (dust || wash || dry, dust, wash, dry);
    }

    /// <summary>
    /// 把云端家庭清单里的 <c>deviceStatus</c> 解成快照。
    /// 键与 <c>get_status</c> 的 dps 同一套（120 错误码 / 121 状态 / 122 电量），
    /// 没有局域网 IP 时先用它把卡片撑起来，连上后再用本地数据覆盖。
    /// </summary>
    public static DeviceSnapshot FromCloudStatus(JsonObject? dps)
    {
        if (dps == null) return new DeviceSnapshot { Online = false };

        int? Get(int key) =>
            dps[key.ToString(System.Globalization.CultureInfo.InvariantCulture)] switch
            {
                JsonValue v when v.TryGetValue<int>(out var number) => number,
                // 个别机型把 deviceStatus 的数值写成字符串，和数字一样认
                JsonValue v when v.TryGetValue<string>(out var text)
                                 && int.TryParse(text, System.Globalization.NumberStyles.Integer,
                                     System.Globalization.CultureInfo.InvariantCulture, out var parsed) => parsed,
                _ => null,
            };

        var state = Get(121);
        var error = Get(120) ?? 0;
        var battery = Get(122);
        // 云端状态码 101 就是「设备离线」：别把一台真的关机的扫地机画成在线
        if (state == 101)
            return new DeviceSnapshot { Online = false, Running = false, Status = "设备离线" };
        var statusText = error > 0 && state != 8 && state != 100
            ? $"故障（错误码 {error}）"
            : StateName(state);

        var raw = new Dictionary<string, object?>(StringComparer.Ordinal) { ["fromCloud"] = true };
        foreach (var (key, value) in dps)
            raw[key] = value is JsonValue v && v.TryGetValue<long>(out var l) ? l : value?.ToJsonString();

        return new DeviceSnapshot
        {
            Online = true,
            Running = state.HasValue && WorkingStates.Contains(state.Value),
            Status = statusText,
            BatteryPercent = battery is >= 0 and <= 100 ? battery : null,
            Raw = raw,
        };
    }

    public static string StateName(int? state) =>
        state.HasValue && StateNames.TryGetValue(state.Value, out var name) ? name : "未知状态";

    /// <summary>
    /// 耗材标称寿命（小时）。石头 App 的百分比就是按这几个数折算的；
    /// 只列按时间计的四件，集尘 / 洗拖布的「次数」不是寿命，混进来会被当成耗材不足。
    /// </summary>
    private static readonly (string Key, string Name, double MaxHours)[] ConsumableLimits =
    {
        ("main_brush_work_time", "主刷", 300),
        ("side_brush_work_time", "边刷", 200),
        ("filter_work_time", "滤芯", 150),
        ("filter_element_work_time", "滤网", 150),
        ("sensor_dirty_time", "传感器", 30),
    };

    /// <summary>
    /// <c>get_consumable</c> 的 result → 剩余寿命。回包里各件是「已用秒数」，
    /// 按标称寿命折成剩余百分比；超出寿命的夹到 0，不显示负数。
    /// </summary>
    public static IReadOnlyList<DeviceConsumable> ParseConsumables(JsonNode? result)
    {
        if (result is not JsonArray array || array.Count == 0 || array[0] is not JsonObject used)
            return Array.Empty<DeviceConsumable>();

        var items = new List<DeviceConsumable>();
        foreach (var (key, name, maxHours) in ConsumableLimits)
        {
            if (Int(used, key) is not { } seconds || seconds < 0) continue;
            var remaining = 100 - seconds / (maxHours * 3600) * 100;
            items.Add(new DeviceConsumable { Name = name, Percent = Math.Clamp((int)Math.Round(remaining), 0, 100) });
        }
        return items;
    }

    /// <summary>
    /// <c>get_dnd_timer</c> 的 result → 勿扰开关与时段。回包里没有 <c>enabled</c> 就认为不支持，
    /// 保持 <see cref="VacuumCapability.HasDnd"/> 为假，界面不会冒出一行点不动的开关。
    /// </summary>
    public static void ApplyDndTimer(VacuumCapability capability, JsonNode? result)
    {
        if (result is not JsonArray array || array.Count == 0 || array[0] is not JsonObject timer) return;
        if (Int(timer, "enabled") is not { } enabled) return;

        capability.HasDnd = true;
        capability.DndEnabled = enabled == 1;
        capability.DndStartHour = Int(timer, "start_hour") ?? capability.DndStartHour;
        capability.DndStartMinute = Int(timer, "start_minute") ?? capability.DndStartMinute;
        capability.DndEndHour = Int(timer, "end_hour") ?? capability.DndEndHour;
        capability.DndEndMinute = Int(timer, "end_minute") ?? capability.DndEndMinute;
    }

    /// <summary>
    /// <c>app_get_init_status</c> → 固件版本 / 能力位摘要（只读，排障用）。
    /// 位图本身不逐位翻译：机型之间的含义差异太大，猜错比不显示更糟。
    /// </summary>
    public static void ApplyInitStatus(VacuumCapability capability, JsonNode? result)
    {
        if (result is not JsonArray array || array.Count == 0 || array[0] is not JsonObject info) return;

        var parts = new List<string>();
        if (Str(info, "fw_ver") is { Length: > 0 } firmware) parts.Add($"固件 {firmware}");
        if (Str(info, "new_feature_info_str") is { Length: > 0 } bits) parts.Add($"能力位 {bits}");
        if (info["feature_info"] is JsonArray features && features.Count > 0)
            parts.Add($"功能表 {features.Count} 项");
        if (parts.Count > 0) capability.Detail = string.Join(" · ", parts);
    }

    /// <summary>把能力表拼成一行给人看的清单；界面就显示这一行，不做二次解释。</summary>
    public static void Describe(VacuumCapability capability)
    {
        var items = new List<string> { "开始 / 暂停 / 回充 / 找机" };
        if (capability.HasFan) items.Add("吸力档");
        if (capability.HasWater) items.Add("水量档");
        if (capability.HasMop) items.Add("拖布模式");
        if (capability.HasDustCollect) items.Add("集尘");
        if (capability.HasMopWash) items.Add("洗拖布");
        if (capability.HasDry) items.Add("拖布烘干");
        if (capability.HasDock) items.Add("基座状态");
        if (capability.HasDnd) items.Add("勿扰时段");
        if (capability.Consumables.Count > 0) items.Add($"耗材寿命（{capability.Consumables.Count} 项）");
        capability.FeatureText = $"支持：{string.Join(" · ", items)}";
    }

    private static string? Str(JsonObject obj, string key) =>
        obj[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static int? Int(JsonObject obj, string key) =>
        obj[key] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    /// <summary>状态字段非 0 视为正在运行；字段缺省返回 null，交给状态码兜底。</summary>
    private static bool? RunningFlag(JsonObject obj, string key) =>
        Int(obj, key) is { } value ? value > 0 : null;
}
