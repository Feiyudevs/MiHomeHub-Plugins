// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MiHomeHub.Plugin.Sdk;

/// <summary>
/// 生活服务类插件（水电燃气、话费、宽带、快递……）的通用契约。
/// <para>
/// 插件在 manifest 的 <c>capabilities</c> 里声明 <c>service</c>，并实现 <see cref="IServicePlugin"/>；
/// JS 插件则在 <c>module.exports.service</c> 里导出 <c>descriptor()</c> 与 <c>fetch(request)</c>。
/// 新增一类服务只需要插件自己声明 <see cref="PluginServiceDescriptor.Kinds"/>，宿主不用为每个行业改代码。
/// </para>
/// </summary>
public static class PluginServiceKinds
{
    /// <summary>电费。</summary>
    public const string Electricity = "electricity";
    /// <summary>水费。</summary>
    public const string Water = "water";
    /// <summary>燃气费。</summary>
    public const string Gas = "gas";
    /// <summary>宽带 / 固话。</summary>
    public const string Broadband = "broadband";
    /// <summary>话费 / 流量。</summary>
    public const string Mobile = "mobile";
    /// <summary>快递 / 物流。</summary>
    public const string Express = "express";
}

/// <summary>能力位名称（与宿主 ProviderCapability 对应，不区分大小写）。</summary>
public static class PluginServiceCapabilities
{
    public const string Balance = "balance";
    public const string Arrears = "arrears";
    public const string Bills = "bills";
    public const string PaymentHistory = "paymentHistory";
    public const string DailyUsage = "dailyUsage";
    public const string MeterReading = "meterReading";
}

/// <summary>
/// 服务自述：宿主据此在「水电燃气 / 更多服务」里展示名称、类型、账号口径与支持的能力。
/// 所有字段都可缺省，宿主会按插件 manifest 兜底。
/// </summary>
public sealed class PluginServiceDescriptor
{
    /// <summary>可选的服务 id；缺省用 manifest.id。</summary>
    public string Id { get; set; } = "";

    /// <summary>展示名，例如「南方电网」。</summary>
    public string DisplayName { get; set; } = "";

    /// <summary>一句话说明（可选）。</summary>
    public string Description { get; set; } = "";

    /// <summary>覆盖的服务类型，取值见 <see cref="PluginServiceKinds"/>（可扩展自定义值）。</summary>
    public List<string> Kinds { get; set; } = new();

    /// <summary>覆盖地区；<c>*</c> 或空表示不限。</summary>
    public List<string> Regions { get; set; } = new();

    /// <summary>具备的能力，取值见 <see cref="PluginServiceCapabilities"/>；为空按全量能力处理。</summary>
    public List<string> Capabilities { get; set; } = new();

    /// <summary>账号字段称呼，例如「缴费户号」「手机号」「运单号」。</summary>
    public string AccountLabel { get; set; } = "";

    /// <summary>账号输入框占位提示。</summary>
    public string AccountPlaceholder { get; set; } = "";

    /// <summary>服务版本（可选）。</summary>
    public string Version { get; set; } = "";

    /// <summary>
    /// 明细页的声明式区块（可选）：按顺序描述这一页由哪些块组成（指标卡、提示条、页签、月历、账单、明细、阶梯价……）。
    /// 留空时宿主按类型走默认布局；这里只描述「摆哪些块、叫什么标题、绑定哪个字段」，样式与布局由宿主统一渲染。
    /// </summary>
    public List<PluginServiceBlock>? Blocks { get; set; }
}

/// <summary>明细页可用的声明式区块类型（<see cref="PluginServiceBlock.Type"/>）。</summary>
public static class PluginServiceBlockTypes
{
    /// <summary>指标卡行：由 <see cref="PluginServiceBlock.Items"/> 逐项声明标签与绑定字段。</summary>
    public const string Metrics = "metrics";
    /// <summary>提示条：显示运行时错误或快照的 note；登录失效时宿主自动带「重新登录」按钮。</summary>
    public const string Notice = "notice";
    /// <summary>通用条目列表：快递包裹、话费明细等，绑定快照的 entries。</summary>
    public const string Entries = "entries";
    /// <summary>页签容器：子页签写在 <see cref="PluginServiceBlock.Tabs"/>，每个页签自身又是一个区块。</summary>
    public const string Tabs = "tabs";
    /// <summary>逐日用量月历：绑定快照的 dailyUsages，带月合计与翻月。</summary>
    public const string Calendar = "calendar";
    /// <summary>月度账单与缴费记录：绑定快照的 bills / payments，带按年翻看。</summary>
    public const string Bills = "bills";
    /// <summary>电价 / 气价 / 水价与阶梯计费：绑定快照的 tariff。</summary>
    public const string Tariff = "tariff";
}

/// <summary>指标卡 / 区块里数值的展示格式（<see cref="PluginServiceBlockItem.Format"/>）。</summary>
public static class PluginServiceFormats
{
    /// <summary>金额：¥12.34（默认用于 balance / arrears / currentBill / lastPayment）。</summary>
    public const string Money = "money";
    /// <summary>数字：最多两位小数，可再拼 <see cref="PluginServiceBlockItem.Unit"/>。</summary>
    public const string Number = "number";
    /// <summary>原样文本。</summary>
    public const string Text = "text";
    /// <summary>日期：yyyy-MM-dd。</summary>
    public const string Date = "date";
}

/// <summary>区块可以绑定的快照字段名（<see cref="PluginServiceBlock.Field"/> / <see cref="PluginServiceBlockItem.Field"/>）。</summary>
public static class PluginServiceFields
{
    public const string Balance = "balance";
    public const string Arrears = "arrears";
    public const string CurrentBill = "currentBill";
    public const string YearUsage = "yearUsage";
    public const string LastPayment = "lastPayment";
    public const string LastPaymentDate = "lastPaymentDate";
    public const string LastPaymentAmount = "lastPaymentAmount";
    public const string DueDate = "dueDate";
    public const string Note = "note";
    public const string DailyUsages = "dailyUsages";
    public const string Bills = "bills";
    public const string Payments = "payments";
    public const string Entries = "entries";
    public const string Tariff = "tariff";
    public const string Readings = "readings";
}

/// <summary>指标卡行里的一张卡：标签 + 绑定的快照字段（或直接给 <see cref="Value"/>）。</summary>
public sealed class PluginServiceBlockItem
{
    /// <summary>卡片标题；留空时宿主按字段生成（如 balance →「账户余额」、currentBill →「上月账单（11月）」）。</summary>
    public string Label { get; set; } = "";
    /// <summary>绑定的快照字段，取值见 <see cref="PluginServiceFields"/>。</summary>
    public string Field { get; set; } = "";
    /// <summary>展示格式，取值见 <see cref="PluginServiceFormats"/>；留空时按字段推断。</summary>
    public string Format { get; set; } = "";
    /// <summary>数值单位（如 kWh、m³），追加在数字后面。</summary>
    public string Unit { get; set; } = "";
    /// <summary>不绑定字段时直接展示的固定文本（优先级低于 <see cref="Field"/>）。</summary>
    public string Value { get; set; } = "";
}

/// <summary>
/// 明细页里一个声明式区块。不同的 <see cref="Type"/> 只读取自己用到的字段：
/// metrics 用 Items；notice 用 Text / 快照 note；tabs 用 Tabs；calendar / bills / entries / tariff 用 Field、Title、EmptyText、Unit。
/// 宿主会忽略未知的 Type 声明，插件可以逐步扩展。
/// </summary>
public sealed class PluginServiceBlock
{
    /// <summary>区块类型，取值见 <see cref="PluginServiceBlockTypes"/>。</summary>
    public string Type { get; set; } = "";
    /// <summary>区块或页签标题（如「年度账单」「明细记录」「电价与阶梯计费」）。</summary>
    public string Title { get; set; } = "";
    /// <summary>绑定的快照字段，取值见 <see cref="PluginServiceFields"/>；留空用该类型的默认绑定。</summary>
    public string Field { get; set; } = "";
    /// <summary>提示条的固定文本（notice 用；留空时优先显示运行时错误、其次显示快照的 note）。</summary>
    public string Text { get; set; } = "";
    /// <summary>没有数据时的占位文案（calendar / bills / entries 用）。</summary>
    public string EmptyText { get; set; } = "";
    /// <summary>数值单位（calendar 的用量单位等，留空按服务类型推断）。</summary>
    public string Unit { get; set; } = "";
    /// <summary>指标卡行的卡片列表（metrics 用）。</summary>
    public List<PluginServiceBlockItem>? Items { get; set; }
    /// <summary>子页签列表（tabs 用）：每个元素都是一个完整的区块声明，Title 作为页签标题。</summary>
    public List<PluginServiceBlock>? Tabs { get; set; }
}

/// <summary>一次抓取请求：插件用 <see cref="AccountNo"/> 与 <see cref="Credentials"/> 里的登录凭据查询，凭据由插件通过 host 读写。</summary>
public sealed class PluginServiceRequest
{
    public string AccountId { get; set; } = "";
    public string AccountNo { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Region { get; set; } = "";
    /// <summary>该账号所属的登录账号（登录表单里填的第一个值，可能为空）。</summary>
    public string LoginAccount { get; set; } = "";
    /// <summary>宿主保存的登录会话凭据（登录成功时插件返回的那份）；迁移旧内置供应商时也会带进来。</summary>
    public Dictionary<string, string> Credentials { get; set; } = new();
    public bool IncludeBills { get; set; } = true;
    public bool IncludeReadings { get; set; } = true;
}

/// <summary>服务登录返回的账号信息（用于登录后自动绑定户号，可选）。</summary>
public sealed class PluginServiceAccount
{
    public string AccountNo { get; set; } = "";
    public string Name { get; set; } = "";
    public string Region { get; set; } = "";
    /// <summary>服务类型（见 <see cref="PluginServiceKinds"/>）；缺省取描述里的第一个类型。</summary>
    public string Kind { get; set; } = "";
    /// <summary>所属登录账号（手机号 / 国网账号等）；缺省取登录表单第一个字段。</summary>
    public string LoginAccount { get; set; } = "";
}

/// <summary>服务登录 / 辅助动作结果。</summary>
public sealed class PluginServiceAuthResult
{
    public bool Ok { get; set; }
    public string Detail { get; set; } = "";
    /// <summary>登录后发现的账号列表；可为空，用户仍可手动添加账号。</summary>
    public List<PluginServiceAccount> Accounts { get; set; } = new();
    /// <summary>登录成功后返回的会话凭据，由宿主加密保存并在每次抓取时带回来。</summary>
    public Dictionary<string, string> Credentials { get; set; } = new();
    /// <summary>辅助动作要展示给用户的一段文本链接（例如微信授权链接）；为空表示没有。</summary>
    public string Link { get; set; } = "";
}

/// <summary>通用条目：快递包裹、话费明细、充值记录等非账单类列表。</summary>
public sealed class PluginServiceEntry
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    /// <summary>状态短词，例如「运输中」「已签收」；宿主显示成小胶囊。</summary>
    public string Status { get; set; } = "";
    /// <summary>时间文本（yyyy-MM-dd 或 yyyy-MM-dd HH:mm），原样展示。</summary>
    public string Time { get; set; } = "";
    public string Detail { get; set; } = "";
    public string AmountText { get; set; } = "";
    public bool Warning { get; set; }
}

/// <summary>一期账单（缺的字段留空即可）。</summary>
public sealed class PluginServiceBill
{
    public string Id { get; set; } = "";
    /// <summary>账期，推荐 yyyy-MM。</summary>
    public string Period { get; set; } = "";
    public double Amount { get; set; }
    public DateOnly? DueDate { get; set; }
    public bool IsPaid { get; set; }
    public DateOnly? PaidOn { get; set; }
    public double? PaidAmount { get; set; }
    public double? Penalty { get; set; }
    public string Note { get; set; } = "";
}

/// <summary>一笔缴费 / 充值流水。</summary>
public sealed class PluginServicePayment
{
    public string Id { get; set; } = "";
    public DateOnly PaidOn { get; set; }
    public double Amount { get; set; }
    public string Period { get; set; } = "";
    public string Method { get; set; } = "";
}

/// <summary>某一天的用量 / 费用 / 温度。</summary>
public sealed class PluginServiceDailyUsage
{
    public DateOnly Date { get; set; }
    public double Value { get; set; }
    public double? Charge { get; set; }
    public double? AvgTemperature { get; set; }
}

/// <summary>读数（电表、水表、气表等）；<see cref="Kind"/> 取 energy / power / water / gas / money，<see cref="Aggregation"/> 取 measurement / total / totalIncreasing。</summary>
public sealed class PluginServiceReading
{
    public string MeterId { get; set; } = "";
    public DateTimeOffset At { get; set; }
    public double Value { get; set; }
    public string Unit { get; set; } = "";
    public string Kind { get; set; } = "energy";
    public string Aggregation { get; set; } = "measurement";
}

/// <summary>阶梯计价的一档。</summary>
public sealed class PluginServiceTierRate
{
    public string Name { get; set; } = "";
    public double? FromValue { get; set; }
    public double? ToValue { get; set; }
    public double? UnitPrice { get; set; }
}

/// <summary>阶梯 / 单价信息。</summary>
public sealed class PluginServiceTariff
{
    public int? Tier { get; set; }
    public double? UnitPrice { get; set; }
    public double? TierRemaining { get; set; }
    public double? AveragePrice { get; set; }
    public List<PluginServiceTierRate>? Tiers { get; set; }
}

/// <summary>
/// 一次抓取的结果。宿主把这里映射成统一的账单快照：
/// 余额 / 欠费 / 当期账单 / 账单 / 缴费流水 / 逐日用量 / 读数 / 通用条目 / 阶梯价。
/// </summary>
public sealed class PluginServiceSnapshot
{
    public double? Balance { get; set; }
    public double? Arrears { get; set; }
    public double? CurrentBillAmount { get; set; }
    public string CurrentBillPeriod { get; set; } = "";
    public DateOnly? DueDate { get; set; }
    public DateOnly? LastPaymentDate { get; set; }
    public double? LastPaymentAmount { get; set; }
    public double? YearUsage { get; set; }
    public string Note { get; set; } = "";
    public List<PluginServiceBill>? Bills { get; set; }
    public List<PluginServicePayment>? Payments { get; set; }
    public List<PluginServiceDailyUsage>? DailyUsages { get; set; }
    public List<PluginServiceReading>? Readings { get; set; }
    public List<PluginServiceEntry>? Entries { get; set; }
    public PluginServiceTariff? Tariff { get; set; }
}

/// <summary>
/// 服务提供方：描述自己 + 按户号抓取快照。
/// <para>
/// 抓取时登录态失效请抛 <see cref="PluginServiceAuthException"/>，网络 / 限流请抛
/// <see cref="PluginServiceTransientException"/>（JS 插件在异常消息前加 <c>AUTH:</c> / <c>TRANSIENT:</c>）。
/// </para>
/// </summary>
public interface IPluginServiceProvider
{
    PluginServiceDescriptor Descriptor { get; }

    Task<PluginServiceSnapshot?> FetchAsync(PluginServiceRequest request, CancellationToken ct);
}

/// <summary>
/// 可选：服务专用登录。与 <see cref="IPluginAuthFlow"/> 的区别是可以返回登录后发现的账号列表。
/// 未实现时宿主回退调用 <see cref="IPluginAuthFlow"/>。
/// </summary>
public interface IPluginServiceAuthFlow
{
    Task<PluginServiceAuthResult> AuthorizeServiceAsync(
        IReadOnlyDictionary<string, string> fields, CancellationToken ct);
}

/// <summary>可选：退出登录时清理插件自己保存的凭据。</summary>
public interface IPluginServiceLogout
{
    Task LogoutAsync(CancellationToken ct);
}

/// <summary>可选：按月补拉逐日用量（日历翻月时宿主按需调用），只返回该月数据，宿主会和已有快照合并。</summary>
public interface IPluginServiceDailyHistoryFlow
{
    /// <summary>补拉某年某月的逐日用量；不支持或没有数据时返回空列表。</summary>
    Task<List<PluginServiceDailyUsage>> FetchDailyMonthAsync(PluginServiceRequest request, int year, int month,
        CancellationToken ct);
}

/// <summary>可选：按年补拉月度账单与缴费流水（账单翻年时宿主按需调用），只返回该年数据，宿主会和已有快照合并。</summary>
public interface IPluginServiceBillYearFlow
{
    /// <summary>补拉某一年的月度账单与缴费流水；返回空结果表示该年没有数据。</summary>
    Task<PluginServiceSnapshot?> FetchBillYearAsync(PluginServiceRequest request, int year, CancellationToken ct);
}

/// <summary>
/// 可选：会话过期但插件保存了可静默重登的凭据（如国网记住的账号密码）时，宿主在需要重新授权前调用一次。
/// 成功时返回新的会话凭据，宿主会保存并继续抓取；失败（需要短信验证 / 今日额度用完 / 没存密码）返回 Ok=false。
/// </summary>
public interface IPluginServiceAutoReauth
{
    Task<PluginServiceAuthResult> ReauthorizeAsync(string loginAccount, CancellationToken ct);
}

/// <summary>
/// 服务插件入口（manifest 的 <c>entry</c> 指向实现本接口的公共类型，带公共无参构造函数）。
/// 同一个入口类型可以同时实现 <see cref="IBrandPlugin"/> 和本接口。
/// </summary>
public interface IServicePlugin
{
    /// <summary>创建服务提供方；宿主保证整个进程只调一次。</summary>
    IPluginServiceProvider CreateService(IPluginHost host);
}

/// <summary>服务插件异常基类。</summary>
public class PluginServiceException : Exception
{
    public PluginServiceException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>登录态失效或被拒绝：宿主会把该账户标记为需要重新授权。</summary>
public sealed class PluginServiceAuthException : PluginServiceException
{
    public PluginServiceAuthException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>网络 / 限流 / 服务端错误：保留会话，退避重试。</summary>
public sealed class PluginServiceTransientException : PluginServiceException
{
    public PluginServiceTransientException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}