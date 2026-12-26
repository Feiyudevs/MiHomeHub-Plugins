// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Threading.Tasks;

namespace MiHomeHub.Plugin.Sdk;

/// <summary>一次喂食记录查询的结果：云端能查到的条目（新 → 旧）。</summary>
/// <param name="Time">出粮时间（本地时间）。</param>
/// <param name="Text">给用户看的一行说明，如「喂食 2 份」。</param>
/// <param name="Portion">实际份数。</param>
/// <param name="Manual">是否来自手动「立即喂食」。</param>
public sealed record PluginFeedHistoryItem(DateTime Time, string Text, int Portion, bool Manual);

/// <summary>喂食记录查询结果。</summary>
public sealed class PluginFeedHistoryResult
{
    public PluginFeedHistoryResult(bool ok, string message, System.Collections.Generic.List<PluginFeedHistoryItem> items)
    {
        Ok = ok;
        Message = message ?? "";
        Items = items ?? new();
    }

    public bool Ok { get; }
    public string Message { get; }
    public System.Collections.Generic.List<PluginFeedHistoryItem> Items { get; }
}

/// <summary>
/// 宠物喂食器喂食计划能力（涂鸦类 meal_plan 原始 DP）：
/// 计划本身由宿主编码 / 解码成结构化条目，插件只负责按原始串读写。
/// </summary>
public interface IPluginFeederPlanSource
{
    /// <summary>最近一次状态里的 meal_plan 原始值（base64 串）；还没有时返回空串。</summary>
    string MealPlanFor(string deviceId);

    /// <summary>这台设备的功能点表里有没有可写的 meal_plan。</summary>
    bool CanEditMealPlan(string deviceId);

    /// <summary>下发一份 meal_plan 原始值（base64 串）；不支持的设备抛 <see cref="NotSupportedException"/>。</summary>
    Task WriteMealPlanAsync(string deviceId, string rawBase64, System.Threading.CancellationToken ct);

    /// <summary>强制回读一次状态，返回最新的 meal_plan 原始值（保存后核对用）。</summary>
    Task<string> RefreshMealPlanAsync(string deviceId, System.Threading.CancellationToken ct);

    /// <summary>读取近几天的喂食记录（新 → 旧）。</summary>
    Task<PluginFeedHistoryResult> ReadFeedHistoryAsync(string deviceId, System.Threading.CancellationToken ct);
}
