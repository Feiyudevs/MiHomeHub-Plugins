// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MiHomeHub.Plugin.Sdk;
using MiHomeHub.Plugin.UtilityCompat;

namespace MiHomeHub.Plugin.GuizhouGas;

/// <summary>插件入口：manifest.json 的 entry 指向这里。</summary>
public sealed class GuizhouGasPlugin : IServicePlugin
{
    public IPluginServiceProvider CreateService(IPluginHost host) => new GuizhouGasServiceProvider(host);
}

/// <summary>贵州燃气生活服务插件：微信授权链接登录，查询绑定燃气户号的余额应缴、月度账单与缴费记录。</summary>
public sealed class GuizhouGasServiceProvider : IPluginServiceProvider, IPluginServiceAuthFlow,
    IPluginAuthActionFlow, IPluginServiceBillYearFlow, IPluginServiceLogout
{
    private readonly IPluginHost _host;
    private readonly GuizhouGasUtilityProvider _provider = new();
    private readonly object _gate = new();

    public GuizhouGasServiceProvider(IPluginHost host)
    {
        _host = host;
    }

    public PluginServiceDescriptor Descriptor { get; } = new()
    {
        DisplayName = "贵州燃气",
        Description = "复制授权链接到微信里完成授权，把跳转后的链接粘回来即可查询绑定的燃气户号、余额应缴、月度账单（含阶梯与表读数）和缴费记录。",
        Kinds = new List<string> { PluginServiceKinds.Gas },
        Regions = new List<string> { "52", "贵州" },
        Capabilities = new List<string>
        {
            PluginServiceCapabilities.Balance,
            PluginServiceCapabilities.Arrears,
            PluginServiceCapabilities.Bills,
            PluginServiceCapabilities.PaymentHistory,
            PluginServiceCapabilities.MeterReading,
        },
        AccountLabel = "燃气户号",
        AccountPlaceholder = "登录后自动同步绑定户号，也可手动填写燃气户号",
        Version = "1.0.1",
        Blocks = new List<PluginServiceBlock>
        {
            new()
            {
                Type = PluginServiceBlockTypes.Metrics,
                Items = new List<PluginServiceBlockItem>
                {
                    new() { Field = PluginServiceFields.CurrentBill },
                    new() { Label = "账户余额", Field = PluginServiceFields.Balance, Format = PluginServiceFormats.Money },
                    new() { Label = "当前欠费", Field = PluginServiceFields.Arrears, Format = PluginServiceFormats.Money },
                    new()
                    {
                        Label = "今年用气",
                        Field = PluginServiceFields.YearUsage,
                        Format = PluginServiceFormats.Number,
                        Unit = "m³",
                    },
                },
            },
            new() { Type = PluginServiceBlockTypes.Notice },
            new()
            {
                Type = PluginServiceBlockTypes.Tabs,
                Tabs = new List<PluginServiceBlock>
                {
                    new()
                    {
                        Type = PluginServiceBlockTypes.Bills,
                        Title = "年度账单",
                        Field = PluginServiceFields.Bills,
                    },
                },
            },
            new()
            {
                Type = PluginServiceBlockTypes.Tariff,
                Title = "气价与阶梯计费",
                Field = PluginServiceFields.Tariff,
            },
        },
    };

    public Task<PluginAuthResult> RunAuthActionAsync(string action, IReadOnlyDictionary<string, string> fields,
        CancellationToken ct)
    {
        if (!string.Equals(action, "authorizeLink", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(new PluginAuthResult(false, 0, "这个插件不支持该登录动作"));
        return Task.FromResult(new PluginAuthResult(true, 0,
            "复制链接发送到微信「文件传输助手」打开并同意授权，完成后把跳转后的页面链接粘贴到回调链接框")
        {
            Link = GuizhouGasUtilityProvider.BuildAuthorizeUrl(),
        });
    }

    public async Task<PluginServiceAuthResult> AuthorizeServiceAsync(
        IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        var input = (fields.TryGetValue("callback", out var raw) ? raw : "").Trim();
        if (input.Length == 0)
            return new PluginServiceAuthResult { Ok = false, Detail = "请粘贴微信授权后跳转的页面链接" };
        if (!GuizhouGasUtilityProvider.TryExtractAuthCode(input, out _))
            return new PluginServiceAuthResult { Ok = false, Detail = "没识别到授权码，请粘贴跳转后的完整页面链接" };
        try
        {
            var session = await _provider.LoginWithAuthCodeAsync(input, ct).ConfigureAwait(false);
            var bound = await _provider.DiscoverAccountsAsync(session, ct).ConfigureAwait(false);
            SaveSession(session.Credentials);
            var loginKey = session.Credentials.TryGetValue("openid", out var openid) ? (openid ?? "").Trim() : "";
            if (loginKey.Length == 0) loginKey = "wechat";
            var accounts = bound.Select(b => new PluginServiceAccount
            {
                AccountNo = b.AccountNumber,
                Name = b.UserName.Length > 0 ? b.UserName : "贵州燃气",
                Region = b.Address,
                Kind = PluginServiceKinds.Gas,
                LoginAccount = loginKey,
            }).ToList();
            return new PluginServiceAuthResult
            {
                Ok = true,
                Detail = accounts.Count == 0 ? "该微信账号下没有绑定贵州燃气户号" : $"已找到 {accounts.Count} 个燃气户号",
                Accounts = accounts,
                Credentials = session.Credentials.ToDictionary(kv => kv.Key, kv => kv.Value),
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw PluginSnapshotMapper.Translate(ex);
        }
    }

    public async Task<PluginServiceSnapshot?> FetchAsync(PluginServiceRequest request, CancellationToken ct)
    {
        try
        {
            var session = BuildSession(request);
            var account = BuildAccount(request);
            var snapshot = await _provider.FetchAsync(account, session,
                new FetchScope(request.IncludeReadings, request.IncludeBills), ct).ConfigureAwait(false);
            return PluginSnapshotMapper.ToSdk(snapshot);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw PluginSnapshotMapper.Translate(ex);
        }
    }

    public async Task<PluginServiceSnapshot?> FetchBillYearAsync(PluginServiceRequest request, int year,
        CancellationToken ct)
    {
        try
        {
            var session = BuildSession(request);
            var account = BuildAccount(request);
            var data = await _provider.FetchBillYearAsync(account, session, year, ct).ConfigureAwait(false);
            var shell = new ProviderSnapshot(account.Id, GuizhouGasUtilityProvider.ProviderId, DateTimeOffset.Now,
                null, null, null, null, null, null, Array.Empty<MeterReading>(),
                data.Bills, data.Payments);
            return PluginSnapshotMapper.ToSdk(shell);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw PluginSnapshotMapper.Translate(ex);
        }
    }

    public Task LogoutAsync(CancellationToken ct)
    {
        try { _host.SaveCredential("session", null); }
        catch { /* 清凭据失败不影响本地会话被清掉 */ }
        return Task.CompletedTask;
    }

    private static UtilityAccount BuildAccount(PluginServiceRequest request) =>
        new(request.AccountId, GuizhouGasUtilityProvider.ProviderId, UtilityKind.Gas,
            request.DisplayName, request.AccountNo, request.Region)
        {
            LoginAccount = request.LoginAccount,
        };

    private ProviderSession BuildSession(PluginServiceRequest request)
    {
        var creds = PluginSnapshotMapper.FromSdkCredentials(request.Credentials);
        if (!HasCreds(creds)) creds = LoadStoredSession();
        if (!HasCreds(creds))
            throw new PluginServiceAuthException("贵州燃气会话缺少参数，请重新授权");
        return new ProviderSession(request.AccountId, GuizhouGasUtilityProvider.ProviderId, UtilityAuthState.Valid,
            creds, DateTimeOffset.Now, null);
    }

    private static bool HasCreds(Dictionary<string, string> creds) =>
        creds.TryGetValue("token", out var token) && !string.IsNullOrWhiteSpace(token)
        && creds.TryGetValue("openid", out var openid) && !string.IsNullOrWhiteSpace(openid);

    private void SaveSession(IReadOnlyDictionary<string, string> credentials)
    {
        try
        {
            lock (_gate)
                _host.SaveCredential("session", JsonSerializer.Serialize(credentials));
        }
        catch
        {
            // 宿主凭据落盘失败时，本次登录仍靠返回给宿主的会话凭据工作
        }
    }

    private Dictionary<string, string> LoadStoredSession()
    {
        try
        {
            lock (_gate)
            {
                var raw = _host.GetCredential("session");
                if (string.IsNullOrWhiteSpace(raw)) return new Dictionary<string, string>();
                return JsonSerializer.Deserialize<Dictionary<string, string>>(raw)
                       ?? new Dictionary<string, string>();
            }
        }
        catch
        {
            // 凭据解析失败当作没存过，用户重新授权即可
            return new Dictionary<string, string>();
        }
    }
}
