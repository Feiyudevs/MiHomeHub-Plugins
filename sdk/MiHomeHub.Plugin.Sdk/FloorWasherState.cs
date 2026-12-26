// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;

namespace MiHomeHub.Plugin.Sdk;

/// <summary>洗地机类设备的状态快照（石头 A01 等带基座的洗地机）。</summary>
public sealed class FloorWasherState
{
    public bool ControlReady { get; init; }
    public bool NeedsRevalidation { get; init; }
    public IReadOnlyList<int>? Dps { get; init; }

    public int? CleanMode { get; init; }
    public int? Suction { get; init; }
    public int? WaterLevel { get; init; }
    public int? BrushSpeed { get; init; }
    public int? CleanserAmount { get; init; }
    public int? AssistPower { get; init; }

    public bool? AutoSelfClean { get; init; }
    public bool? AutoDry { get; init; }

    public int? SelfCleanMode { get; init; }
    public int? SelfCleanWaterTemp { get; init; }
    public int? DryingMode { get; init; }
}