// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MiHomeHub.Plugin.Sdk;
using MiHomeHub.Plugin.UtilityCompat;

namespace MiHomeHub.Plugin.StateGrid;

/// <summary>插件入口：manifest.json 的 entry 指向这里。</summary>
public sealed class StateGridPlugin : IServicePlugin
{
    public IPluginServiceProvider CreateService(IPluginHost host) => new StateGridServiceProvider(host);
}

/// <summary>国家电网（95598 / 网上国网 App）生活服务插件：账号密码登录，查询绑定户号的电费余额、逐日用电与年度账单。</summary>
public sealed class StateGridServiceProvider : IPluginServiceProvider, IPluginServiceAuthFlow,
    IPluginServiceBillYearFlow, IPluginServiceAutoReauth, IPluginServiceLogout
{
    private readonly IPluginHost _host;
    private readonly StateGridUtilityProvider _provider;
    private readonly object _gate = new();

    public StateGridServiceProvider(IPluginHost host)
    {
        _host = host;
        var deviceFile = Path.Combine(host.DataDirectory, "state-grid-device.json");
        _provider = new StateGridUtilityProvider(appDeviceFile: deviceFile);
    }

    public PluginServiceDescriptor Descriptor { get; } = new()
    {
        DisplayName = "国家电网（95598）",
        Description = "用网上国网账号密码登录（优先走 App 通道，首次新设备可能需要短信验证），自动同步该账号下绑定的缴费户号，查询余额欠费、逐日用电与年度账单。",
        Kinds = new List<string> { PluginServiceKinds.Electricity },
        Regions = new List<string>
        {
            "11", "12", "13", "14", "15", "21", "22", "23", "31", "32", "33", "34", "35", "36", "37",
            "41", "42", "43", "50", "51", "54", "61", "62", "63", "64", "65",
            "北京", "天津", "河北", "山西", "山东", "上海", "江苏", "浙江", "安徽", "福建",
            "湖北", "湖南", "河南", "江西", "四川", "重庆", "辽宁", "吉林", "黑龙江", "内蒙古",
            "陕西", "甘肃", "青海", "宁夏", "新疆", "西藏",
        },
        Capabilities = new List<string>
        {
            PluginServiceCapabilities.Balance,
            PluginServiceCapabilities.Arrears,
            PluginServiceCapabilities.Bills,
            PluginServiceCapabilities.DailyUsage,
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

    public async Task<PluginServiceAuthResult> AuthorizeServiceAsync(
        IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        var account = (fields.TryGetValue("account", out var a) ? a : "").Trim();
        var password = fields.TryGetValue("password", out var p) ? p ?? "" : "";
        var smsCode = (fields.TryGetValue("smsCode", out var c) ? c : "").Trim();
        if (account.Length == 0) return new PluginServiceAuthResult { Ok = false, Detail = "请先填写国网账号（手机号）" };
        if (password.Length == 0) return new PluginServiceAuthResult { Ok = false, Detail = "请先填写国网密码" };

        StateGridSession session;
        try
        {
            session = await _provider.LoginAsync(account, password, smsCode.Length > 0 ? smsCode : null,
                allowDeviceSms: true, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (UtilityDeviceVerifyException)
        {
            return new PluginServiceAuthResult
            {
                Ok = false,
                Detail = "首次登录需要短信验证，验证码已发到账号手机；把验证码填到「短信验证码」后再点一次登录（清空验证码再点可重新发送）",
            };
        }
        catch (UtilityRateLimitException ex)
        {
            SaveQuotaDay();
            return new PluginServiceAuthResult { Ok = false, Detail = ex.Message };
        }
        catch (Exception ex)
        {
            throw PluginSnapshotMapper.Translate(ex);
        }

        try
        {
            var users = await _provider.DiscoverAccountsAsync(session, ct).ConfigureAwait(false);
            SaveSession(account, session);
            SavePassword(account, password);
            ClearQuotaDay();
            var accounts = users.Select(u => new PluginServiceAccount
            {
                AccountNo = u.ConsNoDst.Length > 0 ? u.ConsNoDst : u.ConsNo,
                Name = u.Name.Length > 0 ? u.Name : "国网电费",
                Region = u.ProNo,
                Kind = PluginServiceKinds.Electricity,
                LoginAccount = account,
            }).Where(a => a.AccountNo.Length > 0).ToList();
            return new PluginServiceAuthResult
            {
                Ok = true,
                Detail = accounts.Count == 0 ? "该国家电网账号下没有绑定户号" : $"已找到 {accounts.Count} 个户号",
                Accounts = accounts,
                Credentials = session.ToCredentials(),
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

    /// <summary>会话过期但本机记住了密码时静默重登（不触发新设备短信验证；遇到今日额度用完当天不再试）。</summary>
    public async Task<PluginServiceAuthResult> ReauthorizeAsync(string loginAccount, CancellationToken ct)
    {
        if (IsQuotaUsedToday())
            return new PluginServiceAuthResult { Ok = false, Detail = "国家电网登录今日尝试次数已达上限（RK001），请明天再试" };
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(loginAccount)) candidates.Add(loginAccount.Trim());
        else candidates.AddRange(LoadKnownAccounts());
        foreach (var account in candidates)
        {
            var password = LoadPassword(account);
            if (string.IsNullOrWhiteSpace(password)) continue;
            try
            {
                var session = await _provider.LoginAsync(account, password!, smsCode: null,
                    allowDeviceSms: false, ct).ConfigureAwait(false);
                SaveSession(account, session);
                ClearQuotaDay();
                return new PluginServiceAuthResult
                {
                    Ok = true,
                    Detail = "已自动重新登录",
                    Credentials = session.ToCredentials(),
                };
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (UtilityRateLimitException ex)
            {
                SaveQuotaDay();
                return new PluginServiceAuthResult { Ok = false, Detail = ex.Message };
            }
            catch (UtilityDeviceVerifyException)
            {
                return new PluginServiceAuthResult { Ok = false, Detail = "国家电网需要新设备短信验证，请重新登录" };
            }
            catch (Exception)
            {
                // 网络 / 密码错误等：保留已存密码等下次再试，本次返回需要手动登录
            }
        }
        return new PluginServiceAuthResult { Ok = false, Detail = "国网会话已失效，请重新登录" };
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
            SaveSessionBestEffort(request.LoginAccount, session.Credentials);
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
            var shell = new ProviderSnapshot(account.Id, StateGridUtilityProvider.ProviderId, DateTimeOffset.Now,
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
        lock (_gate)
        {
            foreach (var account in LoadKnownAccounts())
            {
                TrySaveCredential("pw:" + account, null);
                TrySaveCredential("session:" + account, null);
            }
            TrySaveCredential("session:last", null);
            TrySaveCredential("accounts", null);
        }
        return Task.CompletedTask;
    }

    // ===== 内部 =====

    private static UtilityAccount BuildAccount(PluginServiceRequest request) =>
        new(request.AccountId, StateGridUtilityProvider.ProviderId, UtilityKind.Electricity,
            request.DisplayName, request.AccountNo, request.Region)
        {
            LoginAccount = request.LoginAccount,
        };

    private ProviderSession BuildSession(PluginServiceRequest request)
    {
        var creds = PluginSnapshotMapper.FromSdkCredentials(request.Credentials);
        var state = ParseSession(creds);
        if (state is null)
        {
            state = ParseSession(LoadSession(request.LoginAccount));
            if (state is null) state = ParseSession(LoadLastSession());
        }
        if (state is null || string.IsNullOrWhiteSpace(state.Token))
            throw new PluginServiceAuthException("国网会话已失效，请重新登录");
        return new ProviderSession(request.AccountId, StateGridUtilityProvider.ProviderId, UtilityAuthState.Valid,
            state.ToCredentials(), DateTimeOffset.Now, null);
    }

    private static StateGridSession? ParseSession(Dictionary<string, string> creds)
    {
        if (creds.Count == 0) return null;
        try
        {
            var session = StateGridSession.FromCredentials(creds);
            return string.IsNullOrWhiteSpace(session.Token) ? null : session;
        }
        catch
        {
            // 旧缓存 / 坏数据解析失败当作没有会话，让用户重新登录
            return null;
        }
    }

    private void SaveSession(string account, StateGridSession session)
    {
        var creds = session.ToCredentials();
        lock (_gate)
        {
            SaveSessionBestEffortLocked(account, creds);
        }
    }

    private void SaveSessionBestEffort(string? account, IReadOnlyDictionary<string, string> creds)
    {
        if (creds.Count == 0) return;
        lock (_gate)
            SaveSessionBestEffortLocked(account ?? "", creds);
    }

    private void SaveSessionBestEffortLocked(string account, IReadOnlyDictionary<string, string> creds)
    {
        var json = JsonSerializer.Serialize(creds);
        try { _host.SaveCredential("session:last", json); }
        catch { /* 备份写盘失败不影响宿主会话里的凭据 */ }
        if (string.IsNullOrWhiteSpace(account)) return;
        try { _host.SaveCredential("session:" + account, json); }
        catch { /* 同上 */ }
    }

    private Dictionary<string, string> LoadSession(string? account)
    {
        if (string.IsNullOrWhiteSpace(account)) return new Dictionary<string, string>();
        try
        {
            lock (_gate)
                return ParseJson(_host.GetCredential("session:" + account.Trim()));
        }
        catch
        {
            // 凭据读取失败当作没存过
            return new Dictionary<string, string>();
        }
    }

    private Dictionary<string, string> LoadLastSession()
    {
        try
        {
            lock (_gate)
                return ParseJson(_host.GetCredential("session:last"));
        }
        catch
        {
            // 凭据读取失败当作没存过
            return new Dictionary<string, string>();
        }
    }

    private static Dictionary<string, string> ParseJson(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new Dictionary<string, string>();
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(raw)
                   ?? new Dictionary<string, string>();
        }
        catch
        {
            // 凭据 JSON 损坏当作没存过
            return new Dictionary<string, string>();
        }
    }

    private void SavePassword(string account, string password)
    {
        lock (_gate)
        {
            TrySaveCredential("pw:" + account, password);
            var known = LoadKnownAccounts();
            if (!known.Contains(account, StringComparer.OrdinalIgnoreCase))
            {
                known.Add(account);
                TrySaveCredential("accounts", string.Join("\n", known));
            }
        }
    }

    private string? LoadPassword(string account)
    {
        try
        {
            lock (_gate)
            {
                var value = _host.GetCredential("pw:" + account);
                return string.IsNullOrEmpty(value) ? null : value;
            }
        }
        catch
        {
            // 凭据读取失败当作没保存
            return null;
        }
    }

    private List<string> LoadKnownAccounts()
    {
        try
        {
            var raw = _host.GetCredential("accounts");
            if (string.IsNullOrWhiteSpace(raw)) return new List<string>();
            return raw.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch
        {
            // 账号清单读取失败当作空
            return new List<string>();
        }
    }

    private void SaveQuotaDay()
    {
        lock (_gate)
            TrySaveCredential("quota_day", DateTime.Now.ToString("yyyy-MM-dd"));
    }

    private void ClearQuotaDay()
    {
        lock (_gate)
            TrySaveCredential("quota_day", null);
    }

    private bool IsQuotaUsedToday()
    {
        try
        {
            lock (_gate)
            {
                var day = _host.GetCredential("quota_day");
                return !string.IsNullOrWhiteSpace(day) && day == DateTime.Now.ToString("yyyy-MM-dd");
            }
        }
        catch
        {
            // 读取失败当作没限额，尝试自动重登看看
            return false;
        }
    }

    private void TrySaveCredential(string key, string? value)
    {
        try { _host.SaveCredential(key, value); }
        catch { /* 插件凭据存储失败不影响当前会话 */ }
    }
}
