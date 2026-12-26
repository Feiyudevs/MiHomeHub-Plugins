// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MiHomeHub.Plugin.Sdk;

/// <summary>
/// 按键位表读写设备的品牌（涂鸦这类「siid/piid 是本地按功能点表合成的」设备）：
/// 塞不进 <see cref="ThirdPartyCommandKind"/> 固定动作的读写都走这条桥。
/// <para>
/// 规格仍由 <see cref="IPluginSpecSource.SpecFor"/> 提供（宿主统一挂到设备面板上），
/// 这里只负责按合成键位回读状态与下发写入。
/// </para>
/// </summary>
public interface IPluginMiotBridge
{
    /// <summary>把一批本地键回填进状态 map；<b>只写读得到的项</b>，读不到就留空。</summary>
    Task FillStateMapAsync(
        Dictionary<(string Did, int Siid, int Piid), object?> map,
        IReadOnlyList<(string Did, int Siid, int Piid)> keys,
        CancellationToken ct);

    /// <summary>按本地键下发一次写入；不支持时抛 <see cref="NotSupportedException"/>。</summary>
    Task WritePropAsync(string deviceId, int siid, int piid, object? value, CancellationToken ct);
}

/// <summary>
/// 云端设备清单即权威（涂鸦）：扫描成功就以云端清单为准，账号里删掉的设备同步消失，
/// 不沿用本机缓存里的旧设备。不实现本接口的品牌按「本地发现 + 缓存保留」处理。
/// </summary>
public interface IPluginCloudDeviceList
{
    bool AuthoritativeDeviceList { get; }
}
