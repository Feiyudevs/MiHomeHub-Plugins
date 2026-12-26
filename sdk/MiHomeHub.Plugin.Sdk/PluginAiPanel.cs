// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;

namespace MiHomeHub.Plugin.Sdk;

/// <summary>
/// 插件提供给 AI 的一条协议字段：只描述设备真实上报/可下发的键位与形态，
/// 不包含任何「猜出来的」控制语义。涂鸦的 DP、其他品牌解码后的字段都走这一份结构。
/// </summary>
public sealed class PluginFieldInfo
{
    /// <summary>设备协议里的原始键，如涂鸦 DP 的 <c>temp_set</c>；AI 输出只能引用它。</summary>
    public string Key { get; set; } = "";

    /// <summary>本地语义键位（非涂鸦品牌用来把面板属性翻译回品牌命令）；涂鸦用 0。</summary>
    public int Siid { get; set; }
    public int Piid { get; set; }

    /// <summary>原始名（可空的说明），默认同 <see cref="Key"/>。</summary>
    public string Name { get; set; } = "";

    /// <summary>bool / enum / number / text / raw。</summary>
    public string Kind { get; set; } = "raw";

    public bool Readable { get; set; } = true;
    public bool Writable { get; set; }

    public double Min { get; set; }
    public double Max { get; set; }
    public double Step { get; set; } = 1;

    /// <summary>档位 / 数字模式（如洗涤程序 0–31）：用 − 数值 + 的步进器，不铺滑杆。</summary>
    public bool PreferStepper { get; set; }

    /// <summary>小数倍率指数（0 = 原值，1 = 0.1，2 = 0.01），与涂鸦 DP 的 scale 一致。</summary>
    public int Scale { get; set; }

    public string Unit { get; set; } = "";

    /// <summary>枚举字段的原始取值列表。</summary>
    public List<string> Options { get; set; } = new();

    /// <summary>最近一次上报值，只作为 AI 判断字段用途的提示，不参与缓存签名。</summary>
    public string CurrentValue { get; set; } = "";
}

/// <summary>一台设备的完整协议字段表，是所有第三方品牌共用的 AI 输入格式。</summary>
public sealed class PluginProtocolSheet
{
    public string Brand { get; set; } = "";
    public string BrandLabel { get; set; } = "";
    public string Category { get; set; } = "";
    public string TypeName { get; set; } = "";
    public string Model { get; set; } = "";
    public string DeviceName { get; set; } = "";
    public List<PluginFieldInfo> Fields { get; set; } = new();
}

/// <summary>AI 生成的设备面板方案：每一条都必须绑定到协议字段表里真实存在的字段。</summary>
public sealed class PluginAiPanelPlan
{
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<PluginAiPanelItem> Items { get; set; } = new();
}

public sealed class PluginAiPanelItem
{
    public string Field { get; set; } = "";
    public string Label { get; set; } = "";
    public string Group { get; set; } = "";

    /// <summary>switch / segmented / slider / readout，最终由校验层按字段形态归一。</summary>
    public string Widget { get; set; } = "readout";

    public string Unit { get; set; } = "";
    public List<PluginAiPanelOption> Options { get; set; } = new();
}

public sealed class PluginAiPanelOption
{
    public string Value { get; set; } = "";
    public string Label { get; set; } = "";
}

/// <summary>
/// 插件接入 AI 面板的扩展口：谁有「真实字段清单 + 按方案重建合成规格」的能力，
/// 谁就实现它；宿主发现后统一调用。
/// </summary>
public interface IPluginAiPanelSource
{
    /// <summary>这台设备是否适合走 AI 生成面板（已手工适配的品类返回 false）。</summary>
    bool WantsAiPanel(ThirdPartyDevice device);

    /// <summary>不适合 AI 优化时给用户看的原因；可以优化返回 null。</summary>
    string? AiPanelUnavailableReason(ThirdPartyDevice device) => null;

    /// <summary>取协议字段表（含当前值）；协议还没拉到返回 null。</summary>
    PluginProtocolSheet? BuildAiSheet(ThirdPartyDevice device);

    /// <summary>把校验过的面板方案应用回设备（重建合成规格并替换绑定表），失败返回 null。</summary>
    DeviceSpec? ApplyAiPanel(ThirdPartyDevice device, PluginAiPanelPlan plan);

    /// <summary>这台设备当前应用的 AI 面板规格（未应用返回 null）；详情页用它直接刷新。</summary>
    DeviceSpec? AiSpecFor(string deviceId) => null;

    /// <summary>这台设备当前是否已经套用 AI 生成的面板。</summary>
    bool HasAiPanel(ThirdPartyDevice device);

    /// <summary>把所有设备退回规则生成的面板（关掉功能开关时调用）。</summary>
    void ResetAiPanels();
}
