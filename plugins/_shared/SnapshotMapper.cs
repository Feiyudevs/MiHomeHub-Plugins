// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MiHomeHub.Plugin.Sdk;

namespace MiHomeHub.Plugin.UtilityCompat;

/// <summary>把插件内部沿用的统一快照转成 SDK 的 PluginServiceSnapshot，并统一异常口径。</summary>
public static class PluginSnapshotMapper
{
    public static PluginServiceSnapshot ToSdk(ProviderSnapshot s) => new()
    {
        Balance = s.Balance,
        Arrears = s.Arrears,
        CurrentBillAmount = s.CurrentBillAmount,
        CurrentBillPeriod = s.CurrentBillPeriod ?? "",
        DueDate = s.DueDate,
        LastPaymentDate = s.LastPaymentDate,
        LastPaymentAmount = s.LastPaymentAmount,
        YearUsage = s.YearUsageKwh,
        Note = s.Note ?? "",
        Bills = (s.Bills ?? Array.Empty<UtilityBill>()).Select(b => new PluginServiceBill
        {
            Id = b.Id,
            Period = b.Period,
            Amount = b.Amount,
            DueDate = b.DueDate,
            IsPaid = b.IsPaid,
            PaidOn = b.PaidOn,
            PaidAmount = b.PaidAmount,
            Penalty = b.Penalty,
            Note = b.Note ?? "",
        }).ToList(),
        Payments = (s.Payments ?? Array.Empty<UtilityPayment>()).Select(p => new PluginServicePayment
        {
            Id = p.Id,
            PaidOn = p.PaidOn,
            Amount = p.Amount,
            Period = p.Period ?? "",
            Method = p.Method ?? "",
        }).ToList(),
        DailyUsages = (s.DailyUsages ?? Array.Empty<UtilityDailyUsage>()).Select(d => new PluginServiceDailyUsage
        {
            Date = d.Date,
            Value = d.Kwh,
            Charge = d.Charge,
            AvgTemperature = d.AvgTemperature,
        }).ToList(),
        Readings = (s.Readings ?? Array.Empty<MeterReading>()).Select(r => new PluginServiceReading
        {
            MeterId = r.MeterId,
            At = r.At,
            Value = r.Value,
            Unit = r.Unit,
            Kind = r.Kind switch
            {
                ReadingKind.Power => "power",
                ReadingKind.Water => "water",
                ReadingKind.Gas => "gas",
                ReadingKind.Money => "money",
                _ => "energy",
            },
            Aggregation = r.Aggregation switch
            {
                ReadingAggregation.Total => "total",
                ReadingAggregation.TotalIncreasing => "totalIncreasing",
                _ => "measurement",
            },
        }).ToList(),
        Tariff = s.Tariff is null ? null : new PluginServiceTariff
        {
            Tier = s.Tariff.Tier,
            UnitPrice = s.Tariff.UnitPrice,
            TierRemaining = s.Tariff.TierRemainingKwh,
            AveragePrice = s.Tariff.AveragePrice,
            Tiers = s.Tariff.Tiers?.Select(t => new PluginServiceTierRate
            {
                Name = t.Name,
                FromValue = t.FromKwh,
                ToValue = t.ToKwh,
                UnitPrice = t.PricePerKwh,
            }).ToList(),
        },
    };

    public static Dictionary<string, string> FromSdkCredentials(IReadOnlyDictionary<string, string>? raw)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (raw is null) return map;
        foreach (var kv in raw)
            if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value is not null)
                map[kv.Key] = kv.Value;
        return map;
    }

    /// <summary>把插件内部异常翻译成 SDK 约定的异常类型，宿主据它决定重新授权 / 退避重试。</summary>
    public static Exception Translate(Exception ex) => ex switch
    {
        PluginServiceException => ex,
        UtilityAuthException auth => new PluginServiceAuthException(auth.Message, auth),
        UtilityTransientException transient => new PluginServiceTransientException(transient.Message, transient),
        _ => new PluginServiceException(ex.Message, ex),
    };

    /// <summary>账号期间统一成 yyyy-MM（接口可能给 202611 / 2026-11 / 2026/11）。</summary>
    public static string NormalizePeriod(string? raw)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0) return "";
        var digits = new string(text.Where(char.IsDigit).ToArray());
        if (digits.Length < 6) return text;
        return digits[..4] + "-" + digits.Substring(4, 2);
    }

    public static int ParseYear(string? period, int fallback)
    {
        var key = NormalizePeriod(period);
        return key.Length >= 4 && int.TryParse(key.AsSpan(0, 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out var year)
               && year is >= 2000 and <= 2100
            ? year
            : fallback;
    }

    public static Task<T> Guard<T>(Func<Task<T>> action, CancellationToken ct) => RunAsync(action, ct);

    private static async Task<T> RunAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw Translate(ex);
        }
    }
}
