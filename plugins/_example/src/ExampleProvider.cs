// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MiHomeHub.Plugin.Sdk;

namespace MiHomeHub.Plugin.Example;

/// <summary>插件入口：manifest.json 的 <c>entry</c> 指向这里。</summary>
public sealed class ExamplePlugin : IBrandPlugin
{
    public IThirdPartyProvider CreateProvider(IPluginHost host) => new ExampleProvider(host);
}

/// <summary>
/// 演示用品牌客户端：一台内存里的示例空调，不访问任何网络。
/// 真实品牌插件照这个骨架把 Discover / Read / Write 换成自己的协议即可。
/// </summary>
public sealed class ExampleProvider : IThirdPartyProvider
{
    private const string DeviceId = "demo-001";

    private readonly IPluginHost _host;
    private readonly object _lock = new();
    private readonly ThirdPartyDevice _device = new()
    {
        Brand = "example",
        Id = DeviceId,
        Name = "示例空调",
        Model = "DEMO-AC",
        Category = "ac",
    };

    private bool _power;
    private int _mode = 1;
    private double _targetTemp = 26;
    private int _fan = 2;
    private double _currentTemp = 27.5;

    public ExampleProvider(IPluginHost host)
    {
        _host = host;
        _host.Log(PluginLogLevel.Info, "示例插件已创建");
    }

    public string DidPrefix => "example:";

    public IReadOnlyList<ThirdPartyDevice> Devices
    {
        get { lock (_lock) return new[] { _device }; }
    }

    public Task<int> DiscoverAsync(CancellationToken ct)
    {
        lock (_lock) _device.Ip = "127.0.0.1";
        return Task.FromResult(1);
    }

    public Task<DeviceSnapshot?> ReadAsync(string deviceId, CancellationToken ct)
    {
        if (!string.Equals(deviceId, DeviceId, System.StringComparison.OrdinalIgnoreCase))
            return Task.FromResult<DeviceSnapshot?>(null);
        lock (_lock)
        {
            return Task.FromResult<DeviceSnapshot?>(new DeviceSnapshot
            {
                Online = true,
                Power = _power,
                Mode = _mode,
                TargetTemp = _targetTemp,
                FanLevel = _fan,
                CurrentTemp = _currentTemp,
                Raw = new Dictionary<string, object?>
                {
                    ["mode"] = _mode,
                    ["targetTemp"] = _targetTemp,
                    ["fan"] = _fan,
                },
            });
        }
    }

    public Task WriteAsync(string deviceId, ThirdPartyCommand command, CancellationToken ct)
    {
        if (!string.Equals(deviceId, DeviceId, System.StringComparison.OrdinalIgnoreCase))
            throw new System.NotSupportedException($"未知设备 {deviceId}");
        lock (_lock)
        {
            switch (command.Kind)
            {
                case ThirdPartyCommandKind.Power:
                    _power = command.Value != 0;
                    break;
                case ThirdPartyCommandKind.Mode:
                    _mode = (int)command.Value;
                    break;
                case ThirdPartyCommandKind.TargetTemp:
                    _targetTemp = System.Math.Clamp(command.Value, 16, 30);
                    break;
                case ThirdPartyCommandKind.FanLevel:
                    _fan = (int)command.Value;
                    break;
                default:
                    throw new System.NotSupportedException($"示例插件不支持 {command.Kind}");
            }
        }
        return Task.CompletedTask;
    }
}