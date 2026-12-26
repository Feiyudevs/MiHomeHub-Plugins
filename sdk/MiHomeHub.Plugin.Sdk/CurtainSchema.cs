// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

namespace MiHomeHub.Plugin.Sdk;

/// <summary>
/// 窗帘首屏面板：宿主按通用布局渲染打开 / 暂停 / 关闭与开合度滑杆。
/// 状态走 <see cref="DeviceSnapshot.CurtainPosition"/>，写入走 CurtainMotor / CurtainTarget 命令。
/// </summary>
public sealed class PluginCurtainSchema
{
    /// <summary>能读当前开合度（0–100）。</summary>
    public bool HasPosition { get; init; } = true;

    /// <summary>能设定开合度（0–100）；只支持全开 / 全关的窗帘填 false。</summary>
    public bool HasTarget { get; init; } = true;

    public double TargetMin { get; init; }
    public double TargetMax { get; init; } = 100;
}

/// <summary>插件为窗帘设备提供首屏面板。</summary>
public interface IPluginCurtainSchemaSource
{
    PluginCurtainSchema? GetCurtainSchema(string deviceId);
}