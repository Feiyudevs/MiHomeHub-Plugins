// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;

namespace MiHomeHub.Plugin.Sdk;

/// <summary>空调面板的一项模式 / 风速选项。</summary>
public sealed class AcOptionItem
{
    public required int Value { get; init; }
    public required string Label { get; init; }
}

/// <summary>
/// 空调标准卡片需要的控制模式表：宿主只按这份通用表渲染，不再按品牌判断。
/// </summary>
public sealed class AcControlSchema
{
    public bool Valid { get; set; }

    public int ModeSiid { get; set; } = 2;
    public int ModePiid { get; set; } = 2;

    public int TempSiid { get; set; } = 2;
    public int TempPiid { get; set; } = 4;
    public double TempMin { get; set; } = 16;
    public double TempMax { get; set; } = 30;
    public double TempStep { get; set; } = 1;

    public int FanSiid { get; set; } = 3;
    public int FanPiid { get; set; } = 2;

    /// <summary>风速只有升 / 降动作（没有档位属性）时为 true。</summary>
    public bool HasFanActions { get; set; }
    public int FanUpSiid { get; set; }
    public int FanUpAiid { get; set; }
    public int FanDownSiid { get; set; }
    public int FanDownAiid { get; set; }

    public List<AcOptionItem> Modes { get; set; } = new();
    public List<AcOptionItem> Fans { get; set; } = new();

    public bool HasFanLevels => Fans.Count > 0;
}

/// <summary>插件为空调设备提供模式 / 风速表；宿主投影设备时统一取用。</summary>
public interface IPluginAcSchemaSource
{
    AcControlSchema? GetAcSchema(string deviceId);
}