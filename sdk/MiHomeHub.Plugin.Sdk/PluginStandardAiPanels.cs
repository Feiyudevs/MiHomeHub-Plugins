// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MiHomeHub.Plugin.Sdk;

/// <summary>
/// 给已有本地控制面板的品牌准备一份真实字段表：AI 优化只围绕这些字段排布 / 命名，
/// 每个字段都有真实的读路径与下发命令。
/// </summary>
public static class PluginStandardAiPanels
{
    private const int PowerSiid = 2;
    private const int PowerPiid = 1;
    private const int ModeSiid = 2;
    private const int ModePiid = 2;
    private const int TempSiid = 2;
    private const int TempPiid = 4;
    private const int FanSiid = 3;
    private const int FanPiid = 2;
    private const int AcExtraSiid = 30;
    private const int IndoorTempPiid = 10;

    public static PluginProtocolSheet Ac(
        ThirdPartyDevice device,
        string brand,
        string brandLabel,
        AcControlSchema schema,
        bool includeIndoorTemp,
        bool includeMideaExtras,
        DeviceSnapshot? snapshot)
    {
        var sheet = BaseSheet(device, brand, brandLabel, "air-conditioner",
            device.TypeName is { Length: > 0 } t ? t : "空调");
        sheet.Fields.Add(Bool("power", "开关", PowerSiid, PowerPiid, true, snapshot?.Power));
        sheet.Fields.Add(Enum("mode", "模式", ModeSiid, ModePiid, true,
            schema.Modes.Select(m => m.Value.ToString(CultureInfo.InvariantCulture)), snapshot?.Mode));
        sheet.Fields.Add(new PluginFieldInfo
        {
            Key = "target-temperature",
            Name = "目标温度",
            Kind = "number",
            Readable = true,
            Writable = true,
            Siid = TempSiid,
            Piid = TempPiid,
            Min = schema.TempMin,
            Max = schema.TempMax,
            Step = schema.TempStep,
            Unit = "°C",
            CurrentValue = NumberText(snapshot?.TargetTemp),
        });
        sheet.Fields.Add(Enum("fan-level", "风速", FanSiid, FanPiid, true,
            schema.Fans.Select(f => f.Value.ToString(CultureInfo.InvariantCulture)), snapshot?.FanLevel));

        if (includeIndoorTemp)
        {
            sheet.Fields.Add(new PluginFieldInfo
            {
                Key = "indoor-temperature",
                Name = "室内温度",
                Kind = "number",
                Readable = true,
                Siid = AcExtraSiid,
                Piid = IndoorTempPiid,
                Unit = "°C",
                CurrentValue = NumberText(snapshot?.CurrentTemp),
            });
        }

        if (!includeMideaExtras) return sheet;

        var raw = snapshot?.Raw;
        sheet.Fields.Add(Bool("eco", "节能", AcExtraSiid, 1, true, RawBool(raw, "eco")));
        sheet.Fields.Add(Bool("turbo", "强劲", AcExtraSiid, 2, true, RawBool(raw, "turbo")));
        sheet.Fields.Add(Bool("sleep", "睡眠", AcExtraSiid, 3, true, RawBool(raw, "sleep")));
        sheet.Fields.Add(Bool("follow-me", "随身感", AcExtraSiid, 5, true, RawBool(raw, "followMe")));
        sheet.Fields.Add(new PluginFieldInfo
        {
            Key = "outdoor-temperature",
            Name = "室外温度",
            Kind = "number",
            Readable = true,
            Siid = AcExtraSiid,
            Piid = 11,
            Unit = "°C",
            CurrentValue = NumberText(RawNumber(raw, "outdoor")),
        });
        return sheet;
    }

    private static PluginProtocolSheet BaseSheet(
        ThirdPartyDevice device, string brand, string brandLabel, string category, string typeName) => new()
    {
        Brand = brand,
        BrandLabel = brandLabel,
        Category = category,
        TypeName = typeName,
        Model = !string.IsNullOrWhiteSpace(device.Model) ? device.Model
            : !string.IsNullOrWhiteSpace(device.MarketModel) ? device.MarketModel : category,
        DeviceName = device.Name,
    };

    private static PluginFieldInfo Bool(
        string key, string name, int siid, int piid, bool writable, bool? current) => new()
    {
        Key = key,
        Name = name,
        Kind = "bool",
        Readable = true,
        Writable = writable,
        Siid = siid,
        Piid = piid,
        CurrentValue = current is null ? "" : current.Value ? "true" : "false",
    };

    private static PluginFieldInfo Enum(
        string key, string name, int siid, int piid, bool writable,
        IEnumerable<string> options, int? current) => new()
    {
        Key = key,
        Name = name,
        Kind = "enum",
        Readable = true,
        Writable = writable,
        Siid = siid,
        Piid = piid,
        Options = options.Where(o => o.Length > 0).ToList(),
        CurrentValue = current?.ToString(CultureInfo.InvariantCulture) ?? "",
    };

    private static bool? RawBool(IReadOnlyDictionary<string, object?>? raw, string key) =>
        raw != null && raw.TryGetValue(key, out var value) && value is bool b ? b : null;

    private static double? RawNumber(IReadOnlyDictionary<string, object?>? raw, string key) =>
        raw != null && raw.TryGetValue(key, out var value) && value != null
            ? System.Convert.ToDouble(value, CultureInfo.InvariantCulture)
            : null;

    private static string NumberText(double? value) =>
        value.HasValue ? value.Value.ToString("0.##", CultureInfo.InvariantCulture) : "";
}
