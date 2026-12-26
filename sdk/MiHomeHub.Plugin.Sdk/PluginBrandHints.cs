// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

namespace MiHomeHub.Plugin.Sdk;

/// <summary>插件给「协议能力（调试）」区的一行摘要：支持项 + 当前值。</summary>
public interface IPluginProtocolDebugSource
{
    /// <summary>返回（能力摘要, 当前值明细）；还没拉到协议表时返回两个空串。</summary>
    (string Feature, string Detail) ProtocolDebugFor(string deviceId);
}

/// <summary>品牌自己维护在线位的设备（海尔云端推送在线位）：宿主投影在线状态以它为准。</summary>
public interface IPluginOnlineSource
{
    bool IsOnlineFor(string deviceId);
}

/// <summary>家电一行运行状态摘要（如冰箱的冷藏 / 冷冻温度）；没有摘要返回 null。</summary>
public sealed record PluginApplianceSummary(bool Running, string Status, int? RemainingMinutes);

/// <summary>能按属性算出一行家电状态摘要的品牌（海尔冰箱）。</summary>
public interface IPluginApplianceSummarySource
{
    PluginApplianceSummary? ApplianceSummaryFor(string deviceId);
}
