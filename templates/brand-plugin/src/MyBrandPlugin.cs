// Copyright (C) 2026 <author>
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MiHomeHub.Plugin.Sdk;

namespace MiHomeHub.Plugin.MyBrand;

/// <summary>插件入口：manifest.json 的 <c>entry</c> 指向这里，必须是 public 且有公共无参构造函数。</summary>
public sealed class MyBrandPlugin : IBrandPlugin
{
    public IThirdPartyProvider CreateProvider(IPluginHost host) => new MyBrandProvider(host);
}

/// <summary>品牌客户端骨架：按注释把三个方法换成真实协议。</summary>
public sealed class MyBrandProvider : IThirdPartyProvider
{
    private readonly IPluginHost _host;
    private readonly List<ThirdPartyDevice> _devices = new();

    public MyBrandProvider(IPluginHost host)
    {
        _host = host;
    }

    // 必须与 manifest.json 的 didPrefix 一致
    public string DidPrefix => "mybrand:";

    public IReadOnlyList<ThirdPartyDevice> Devices
    {
        get { lock (_devices) return _devices.ToArray(); }
    }

    public Task<int> DiscoverAsync(CancellationToken ct)
    {
        // TODO: 局域网扫描或云端拉清单，把设备填进 _devices
        // 每台设备：Brand = manifest 的 id；Id = 品牌内唯一标识（不含前缀）
        lock (_devices) return Task.FromResult(_devices.Count);
    }

    public Task<DeviceSnapshot?> ReadAsync(string deviceId, CancellationToken ct)
    {
        // TODO: 读设备状态；读不到返回 Online = false 的快照
        // 不认识的能力字段留 null，不要猜；原始字段写进 Raw 方便排障
        return Task.FromResult<DeviceSnapshot?>(new DeviceSnapshot { Online = false });
    }

    public Task WriteAsync(string deviceId, ThirdPartyCommand command, CancellationToken ct)
    {
        // TODO: 把标准动作翻译成品牌自己的报文
        // 不支持的能力抛 NotSupportedException，不要静默成功
        switch (command.Kind)
        {
            case ThirdPartyCommandKind.Power:
                return Task.CompletedTask;
            default:
                throw new NotSupportedException($"不支持 {command.Kind}");
        }
    }
}