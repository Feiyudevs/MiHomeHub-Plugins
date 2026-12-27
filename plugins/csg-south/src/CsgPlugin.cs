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

namespace MiHomeHub.Plugin.Csg;

/// <summary>插件入口：manifest.json 的 entry 指向这里。</summary>
public sealed class CsgPlugin : IServicePlugin
{
    public IPluginServiceProvider CreateService(IPluginHost host) => new CsgServiceProvider(host);
}

/// <summary>南方电网（南网在线）生活服务插件：短信验证码登录，查询绑定缴费号的电费账单与逐日用电。</summary>
public sealed class CsgServiceProvider : IPluginServiceProvider, IPluginServiceAuthFlow, IPluginAuthActionFlow,
    IPluginServiceDailyHistoryFlow, IPluginServiceLogout
{
    private readonly IPluginHost _host;
    private readonly CsgUtilityProvider _provider = new();
    private readonly object _gate = new();

    public CsgServiceProvider(IPluginHost host)
    {
        _host = host;
    }

    public PluginServiceDescriptor Descriptor { get; } = new()
    {
        DisplayName = "南方电网（南网在线）",
        Description = "用手机号 + 短信验证码登录南网在线，自动同步该手机号下绑定的缴费户号，查询余额欠费、逐日电量、年度账单与缴费记录。",
        Kinds = new List<string> { PluginServiceKinds.Electricity },
        Regions = new List<string> { "44", "45", "46", "52", "53", "广东", "广西", "海南", "贵州", "云南" },
        Capabilities = new List<string>
        {
            PluginServiceCapabilities.Balance,
            PluginServiceCapabilities.Arrears,
            PluginServiceCapabilities.Bills,
            PluginServiceCapabilities.PaymentHistory,
            PluginServiceCapabilities.DailyUsage,
            PluginServiceCapabilities.MeterReading,
        },
        AccountLabel = "缴费户号",
        AccountPlaceholder = "登录后自动同步绑定户号，也可手动填写缴费户号",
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
                        Label = "今年用电",
                        Field = PluginServiceFields.YearUsage,
                        Format = PluginServiceFormats.Number,
                        Unit = "kWh",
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
                        Type = PluginServiceBlockTypes.Calendar,
                        Title = "逐日用电",
                        Field = PluginServiceFields.DailyUsages,
                        Unit = "kWh",
                    },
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
                Title = "电价与阶梯计费",
                Field = PluginServiceFields.Tariff,
            },
        },
    };

    // ===== 登录 =====

    public async Task<PluginAuthResult> RunAuthActionAsync(string action, IReadOnlyDictionary<string, string> fields,
        CancellationToken ct)
    {
        if (!string.Equals(action, "sendCode", StringComparison.OrdinalIgnoreCase))
            return new PluginAuthResult(false, 0, "这个插件不支持该登录动作");
        var phone = (fields.TryGetValue("phone", out var p) ? p : "").Trim();
        if (phone.Length == 0) return new PluginAuthResult(false, 0, "请先填写手机号");
        try
        {
            await _provider.SendLoginCodeAsync(phone, ct).ConfigureAwait(false);
            return new PluginAuthResult(true, 0, "验证码已发送，请查收短信后填入验证码框");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new PluginAuthResult(false, 0, ex.Message);
        }
    }

    public async Task<PluginServiceAuthResult> AuthorizeServiceAsync(
        IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        var phone = (fields.TryGetValue("phone", out var p) ? p : "").Trim();
        var smsCode = (fields.TryGetValue("smsCode", out var c) ? c : "").Trim();
        if (phone.Length == 0) return new PluginServiceAuthResult { Ok = false, Detail = "请先填写手机号" };
        if (smsCode.Length == 0) return new PluginServiceAuthResult { Ok = false, Detail = "请先获取并填写短信验证码" };
        try
        {
            var session = await _provider.LoginWithSmsAsync(phone, smsCode, ct).ConfigureAwait(false);
            var bound = await _provider.DiscoverAccountsAsync(session, ct).ConfigureAwait(false);
            SaveSession(session.Credentials);
            var accounts = bound.Select(b => new PluginServiceAccount
            {
                AccountNo = b.AccountNumber,
                Name = b.UserName.Length > 0 ? b.UserName : "南网电费",
                Region = b.Address.Length > 0 ? b.Address : b.AreaCode,
                Kind = PluginServiceKinds.Electricity,
                LoginAccount = phone,
            }).ToList();
            return new PluginServiceAuthResult
            {
                Ok = true,
                Detail = accounts.Count == 0
                    ? "该手机号下还没有绑定缴费号，请先到南方电网官网（95598.csg.cn）绑定户号后再试"
                    : $"已找到 {accounts.Count} 个缴费户号",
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

    // ===== 抓取 =====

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

    public async Task<List<PluginServiceDailyUsage>> FetchDailyMonthAsync(PluginServiceRequest request, int year,
        int month, CancellationToken ct)
    {
        try
        {
            var session = BuildSession(request);
            var account = BuildAccount(request);
            var rows = await _provider.FetchDailyMonthAsync(account, session, new DateOnly(year, month, 1), ct)
                .ConfigureAwait(false);
            return rows.Select(d => new PluginServiceDailyUsage
            {
                Date = d.Date,
                Value = d.Kwh,
                Charge = d.Charge,
                AvgTemperature = d.AvgTemperature,
            }).ToList();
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

    // ===== 退出 =====

    public Task LogoutAsync(CancellationToken ct)
    {
        try { _host.SaveCredential("session", null); }
        catch { /* 清凭据失败不影响本地会话被清掉 */ }
        return Task.CompletedTask;
    }

    // ===== 内部 =====

    private static UtilityAccount BuildAccount(PluginServiceRequest request) =>
        new(request.AccountId, CsgUtilityProvider.ProviderId, UtilityKind.Electricity,
            request.DisplayName, request.AccountNo, request.Region)
        {
            LoginAccount = request.LoginAccount,
        };

    private ProviderSession BuildSession(PluginServiceRequest request)
    {
        var creds = PluginSnapshotMapper.FromSdkCredentials(request.Credentials);
        if (!HasCreds(creds)) creds = LoadStoredSession();
        if (!HasCreds(creds))
            throw new PluginServiceAuthException("南网会话缺少参数，请重新登录");
        return new ProviderSession(request.AccountId, CsgUtilityProvider.ProviderId, UtilityAuthState.Valid,
            creds, DateTimeOffset.Now, null);
    }

    private static bool HasCreds(Dictionary<string, string> creds) =>
        creds.TryGetValue("authToken", out var token) && !string.IsNullOrWhiteSpace(token)
        && creds.TryGetValue("custNumber", out var cust) && !string.IsNullOrWhiteSpace(cust);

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
            // 凭据解析失败当作没存过，用户重新登录即可
            return new Dictionary<string, string>();
        }
    }
}
