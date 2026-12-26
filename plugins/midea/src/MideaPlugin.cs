// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using MiHomeHub.Plugin.Sdk;

namespace MiHomeHub.Services.ThirdParty.Midea;

/// <summary>插件入口：manifest.json 的 <c>entry</c> 指向这里。</summary>
public sealed class MideaPlugin : IBrandPlugin
{
    public IThirdPartyProvider CreateProvider(IPluginHost host) => new MideaProvider(host);
}