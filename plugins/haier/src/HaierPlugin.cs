// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using MiHomeHub.Plugin.Sdk;

namespace MiHomeHub.Services.ThirdParty.Haier;

/// <summary>插件入口：manifest.json 的 <c>entry</c> 指向这里。</summary>
public sealed class HaierPlugin : IBrandPlugin
{
    public IThirdPartyProvider CreateProvider(IPluginHost host) => new HaierProvider(host);
}
