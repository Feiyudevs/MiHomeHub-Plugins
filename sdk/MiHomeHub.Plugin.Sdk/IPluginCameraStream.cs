// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Threading;
using System.Threading.Tasks;

namespace MiHomeHub.Plugin.Sdk;

/// <summary>
/// 摄像头取流结果：给 go2rtc（内置画面源）直接拉流的地址。
/// 支持 rtsp / rtsps / rtmp / rtmps / http / https 等 go2rtc 能识别的源。
/// </summary>
public sealed class PluginCameraStream
{
    /// <summary>取流地址；为空表示失败，失败原因写 <see cref="Error"/>。</summary>
    public string Url { get; set; } = "";

    /// <summary>失败时给用户看的原因。</summary>
    public string Error { get; set; } = "";
}

/// <summary>
/// 可选能力：品牌摄像头插件实现这个接口，宿主复用米家摄像头的监控画面 UI 与播放链路，
/// 由插件负责按需向云端换取一条可拉流的地址。
/// </summary>
public interface IPluginCameraStream
{
    /// <summary>
    /// 取某台摄像头的直播地址。<paramref name="deviceId"/> 不带 did 前缀；
    /// <paramref name="highQuality"/> 为 true 时优先高清，否则优先标清。
    /// </summary>
    Task<PluginCameraStream?> GetCameraStreamAsync(string deviceId, bool highQuality, CancellationToken ct);
}