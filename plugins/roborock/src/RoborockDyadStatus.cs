// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using MiHomeHub.Plugin.Sdk;
using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace MiHomeHub.Services.ThirdParty.Roborock;

/// <summary>
/// 石头洗地机（A01 协议，<c>roborock.wetdryvac</c>，如 A30 Pro / A30 Pro Steam 3.0）的状态快照。
/// <para>
/// 洗地机不走扫地机的本地 58867：云端 <c>deviceStatus</c> 只带状态 / 电量 / 故障几项（老路径），
/// 完整状态与全部档位通过 MQTT 批量查询拿到（见 <see cref="RoborockDyadApi"/>），
/// DP 定义与 python-roborock 的 <c>RoborockDyadDataProtocol</c> 一致。
/// </para>
/// </summary>
internal static class RoborockDyadStatus
{
    /// <summary>工作状态码（<c>RoborockDyadStateCode</c>）。</summary>
    internal const int DpStatus = 201;

    /// <summary>电量百分比（<c>POWER</c>）。</summary>
    internal const int DpPower = 209;

    /// <summary>故障码（<c>DyadError</c>，0 表示正常）。</summary>
    internal const int DpError = 216;

    internal const int DpDryingStatus = 134;
    internal const int DpStart = 200;
    internal const int DpSelfCleanMode = 202;
    internal const int DpSelfCleanLevel = 203;
    internal const int DpWarmLevel = 204;
    internal const int DpCleanMode = 205;
    internal const int DpSuction = 206;
    internal const int DpWaterLevel = 207;
    internal const int DpBrushSpeed = 208;
    internal const int DpAutoSelfClean = 212;
    internal const int DpAutoDry = 213;
    internal const int DpDryCountdown = 237;
    internal const int DpCleanserAmount = 238;
    internal const int DpAssistPower = 241;
    internal const int DpSelfCleanWaterTemp = 242;

    /// <summary>
    /// schema 里没给 DP 表时默认查询的核心集合。只放新一代洗地机都有的编号：
    /// 设备遇到整批里夹着不支持的编号会整包不回，238 / 241 这类后加的只在 schema 明确给了时才查。
    /// </summary>
    internal static readonly int[] CoreQueryDps =
    {
        DpDryingStatus, DpStart, DpStatus, DpSelfCleanMode, DpSelfCleanLevel, DpWarmLevel,
        DpCleanMode, DpSuction, DpWaterLevel, DpBrushSpeed, DpPower, DpAutoSelfClean, DpAutoDry, DpError,
        DpDryCountdown, DpSelfCleanWaterTemp,
    };

    /// <summary>
    /// 云端 <c>deviceStatus</c> → 快照：状态文案、运行位、电量与故障。离线设备直接返回离线快照。
    /// </summary>
    public static DeviceSnapshot FromCloudStatus(JsonObject? status, bool online = true)
    {
        if (!online) return new DeviceSnapshot { Online = false };
        if (status == null) return new DeviceSnapshot { Online = true };

        var raw = new Dictionary<string, object?>(StringComparer.Ordinal);
        int? state = null, battery = null, error = null;
        foreach (var (key, node) in status)
        {
            if (!int.TryParse(key, out var dp)) continue;
            var value = DpInt(node);
            if (value == null) continue;
            raw[$"dp{dp}"] = value.Value;
            switch (dp)
            {
                case DpStatus: state = value; break;
                case DpPower: battery = value; break;
                case DpError: error = value; break;
            }
        }

        string? text = null;
        bool? running = null;
        if (error is > 0)
        {
            text = $"故障：{DescribeError(error.Value)}";
            running = false;
        }
        else if (state != null)
        {
            text = DescribeState(state.Value);
            running = IsRunning(state.Value);
        }
        else if (battery != null)
        {
            text = "未知状态";
        }

        return new DeviceSnapshot
        {
            Online = true,
            Running = running,
            Status = text,
            BatteryPercent = battery is >= 0 and <= 100 ? battery : null,
            Raw = raw,
        };
    }

    /// <summary>
    /// MQTT 读到的 DP 表 → 快照：状态 / 电量与全部可调档位一次带出。
    /// <paramref name="supportedDps"/> 是云端 schema 的编号表（没有就传 null）。
    /// </summary>
    public static DeviceSnapshot FromDatapoints(
        IReadOnlyDictionary<int, int> values, IReadOnlyList<int>? supportedDps, bool controlReady = true)
    {
        int? state = null, battery = null, error = null;
        var raw = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (dp, value) in values)
        {
            raw[$"dp{dp}"] = value;
            switch (dp)
            {
                case DpStatus: state = value; break;
                case DpPower: battery = value; break;
                case DpError: error = value; break;
            }
        }

        string? text = null;
        bool? running = null;
        if (error is > 0)
        {
            text = $"故障：{DescribeError(error.Value)}";
            running = false;
        }
        else if (state != null)
        {
            text = DescribeState(state.Value);
            running = IsRunning(state.Value);
        }
        else if (battery != null)
        {
            text = "未知状态";
        }

        return new DeviceSnapshot
        {
            Online = true,
            Running = running,
            Status = text,
            BatteryPercent = battery is >= 0 and <= 100 ? battery : null,
            Raw = raw,
            FloorWasher = new FloorWasherState
            {
                ControlReady = controlReady,
                Dps = supportedDps,
                CleanMode = Get(values, DpCleanMode),
                Suction = Get(values, DpSuction),
                WaterLevel = Get(values, DpWaterLevel),
                BrushSpeed = Get(values, DpBrushSpeed),
                CleanserAmount = Get(values, DpCleanserAmount),
                AssistPower = Get(values, DpAssistPower),
                AutoSelfClean = GetSwitch(values, DpAutoSelfClean),
                AutoDry = GetSwitch(values, DpAutoDry),
                SelfCleanMode = Get(values, DpSelfCleanMode),
                SelfCleanWaterTemp = Get(values, DpSelfCleanWaterTemp),
                DryingMode = Get(values, DpWarmLevel),
            },
        };
    }

    /// <summary>需要重新验证石头账号（老登录没存 MQTT 密钥）：保留云端状态，控制区提示重新验证。</summary>
    public static DeviceSnapshot WithRevalidation(DeviceSnapshot cloud) => new()
    {
        Online = cloud.Online,
        Running = cloud.Running,
        Status = cloud.Status,
        BatteryPercent = cloud.BatteryPercent,
        Raw = cloud.Raw,
        FloorWasher = new FloorWasherState { ControlReady = false, NeedsRevalidation = true },
    };

    /// <summary>MQTT 暂时没回值：控制区照常出现（档位表在），状态先用云端快照。</summary>
    public static DeviceSnapshot WithControl(DeviceSnapshot cloud, IReadOnlyList<int>? supportedDps) => new()
    {
        Online = cloud.Online,
        Running = cloud.Running,
        Status = cloud.Status,
        BatteryPercent = cloud.BatteryPercent,
        Raw = cloud.Raw,
        FloorWasher = new FloorWasherState { ControlReady = true, Dps = supportedDps },
    };

    /// <summary>云端 deviceStatus 里全是数字 DP：转成编号 → 整数表。</summary>
    internal static Dictionary<int, int> ReadCloudValues(JsonObject? status)
    {
        var result = new Dictionary<int, int>();
        if (status == null) return result;
        foreach (var (key, node) in status)
        {
            if (!int.TryParse(key, out var dp)) continue;
            var value = DpInt(node);
            if (value != null) result[dp] = value.Value;
        }
        return result;
    }

    private static int? Get(IReadOnlyDictionary<int, int> values, int dp) =>
        values.TryGetValue(dp, out var value) && value >= 0 ? value : null;

    private static bool? GetSwitch(IReadOnlyDictionary<int, int> values, int dp) =>
        values.TryGetValue(dp, out var value) ? value != 0 : null;

    /// <summary>状态码 → 界面文案；认不出的码不猜，统一写「未知状态」。</summary>
    internal static string DescribeState(int state) => state switch
    {
        -998 => "读取状态中",
        -997 => "获取状态失败",
        -996 => "升级中",
        1 => "洗地中",
        2 => "待机",
        3 => "充电中",
        4 or 5 => "自清洁中",
        6 => "深度自清洁中",
        7 => "漂洗中",
        8 => "自清洁脱水中",
        9 => "烘干中",
        10 => "风干中",
        12 => "预约中",
        13 => "自清洁暂停",
        14 => "除尘中",
        15 => "洗烘中",
        _ => "未知状态",
    };

    /// <summary>正在干活的状态（洗地 / 自清洁 / 烘干 / 风干）：抽屉状态点据此点亮。</summary>
    internal static bool IsRunning(int state) =>
        state is 1 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or 14 or 15;

    /// <summary>故障码 → 一句中文（<c>DyadError</c> 枚举）。</summary>
    internal static string DescribeError(int code) => code switch
    {
        20000 => "污水箱已满，请倒掉",
        20001 => "水位传感器异常，请清理",
        20002 => "清水箱缺水，请加水",
        20003 => "滚刷卡住异物，请清理",
        20004 => "清洁头温度过高，请稍后再用",
        20005 => "清洁头或管道堵塞，请清理",
        20006 => "温度保护中，请稍后再用",
        20007 or 20008 => "电池温度保护中，请稍后再用",
        20009 => "电源适配器异常，请检查",
        20010 => "污水箱或滤芯未装好，请检查",
        20011 => "刮条移位，请检查",
        20017 or 20018 => "电量太低，请先充电",
        10000 => "电池温度保护中，请稍后再用",
        10004 => "风机保护（E4）",
        10005 => "风机保护（E5）",
        10007 => "充电触点接触不良，请擦干充电触点",
        10009 => "风机保护（E9）",
        _ => $"错误码 {code}",
    };

    private static int? DpInt(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        if (value.TryGetValue<int>(out var number)) return number;
        if (value.TryGetValue<long>(out var big)) return big > int.MaxValue || big < int.MinValue ? null : (int)big;
        if (value.TryGetValue<double>(out var real)) return (int)Math.Round(real);
        if (value.TryGetValue<string>(out var text) && int.TryParse(text, out var parsed)) return parsed;
        return null;
    }
}