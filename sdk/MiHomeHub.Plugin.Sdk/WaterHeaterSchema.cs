// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;

namespace MiHomeHub.Plugin.Sdk;

/// <summary>热水器首屏面板：目标水温量程 + 洗浴模式表（值用品牌原始码）。</summary>
public sealed class PluginWaterHeaterSchema
{
    public bool HasTargetTemp { get; init; } = true;
    public double TempMin { get; init; } = 35;
    public double TempMax { get; init; } = 60;
    public double TempStep { get; init; } = 1;

    /// <summary>洗浴模式（自定义 / 儿童洗 / 厨房用…），超过 4 档宿主自动改用下拉。</summary>
    public IReadOnlyList<PluginPanelOption> Modes { get; init; } = System.Array.Empty<PluginPanelOption>();
}

/// <summary>
/// 插件为热水器设备提供首屏温控面板；状态走 <see cref="DeviceSnapshot.TargetTemp"/> / <see cref="DeviceSnapshot.Mode"/>，
/// 写入走普通的 TargetTemp / Mode 命令。
/// </summary>
public interface IPluginWaterHeaterSchemaSource
{
    PluginWaterHeaterSchema? GetWaterHeaterSchema(string deviceId);
}