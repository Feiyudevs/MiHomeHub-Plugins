// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MiHomeHub.Plugin.Sdk;

/// <summary>自定义面板里下拉选项的一项（值必须是整数，协议是字符串码时插件自己做码表）。</summary>
public sealed class PluginPanelOption
{
    public required int Value { get; init; }
    public required string Label { get; init; }
}

/// <summary>自定义面板里的一个通用控件；宿主统一渲染成开关 / 下拉 / 滑杆 / 步进器 / 文本。</summary>
public sealed class PluginPanelItem
{
    public required string Key { get; init; }
    public required string Label { get; init; }

    /// <summary>控件类型：bool / enum / number / text。</summary>
    public string Type { get; init; } = "text";

    /// <summary>是否可写；text 始终只读。</summary>
    public bool Writable { get; init; }

    /// <summary>分组标题（同组控件排在一起）；为空时归到面板标题下。</summary>
    public string Group { get; init; } = "";

    /// <summary>enum 的选项；其他类型忽略。</summary>
    public IReadOnlyList<PluginPanelOption> Options { get; init; } = Array.Empty<PluginPanelOption>();

    /// <summary>number 的最小 / 最大值与步长；缺省 0~100、步长 1。</summary>
    public double? Min { get; init; }
    public double? Max { get; init; }
    public double Step { get; init; } = 1;

    /// <summary>number 用加减步进器而不是滑杆。</summary>
    public bool Stepper { get; init; }

    public string Unit { get; init; } = "";
}

/// <summary>插件返回的通用面板定义：一串控件（字段）列表，宿主不关心品牌与协议。</summary>
public sealed class PluginPanelDefinition
{
    public string Title { get; init; } = "";
    public required IReadOnlyList<PluginPanelItem> Items { get; init; }
}

/// <summary>插件提供自定义面板：宿主按 <see cref="PluginPanelDefinition"/> 通用渲染，当前值来自 <see cref="DeviceSnapshot.Props"/>。</summary>
public interface IPluginPanelSource
{
    /// <summary>取这台设备的面板定义，返回 null 表示没有自定义面板；不要在这里发网络请求。</summary>
    PluginPanelDefinition? GetPanel(string deviceId);
}

/// <summary>自定义面板的写入通道：宿主把控件改动按字段 key 交回插件（bool 为 1/0，enum/number 为数值）。</summary>
public interface IPluginPropControl
{
    Task SetPropAsync(string deviceId, string key, double value, CancellationToken ct);
}