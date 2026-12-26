// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;

namespace MiHomeHub.Services.ThirdParty.Midea;

/// <summary>
/// 空调状态（品牌原始值）。字段名照 msmart-ng 的解析顺序，方便对照协议文档排障。
/// </summary>
internal sealed class MideaAcState
{
    public bool Power { get; set; }

    /// <summary>模式原始码：1 自动 / 2 制冷 / 3 除湿 / 4 制热 / 5 送风。</summary>
    public int Mode { get; set; } = 2;

    public double TargetTemp { get; set; } = 25;

    /// <summary>风速原始值：102 自动，20 / 40 / 60 / 80 / 100 五档。</summary>
    public int FanRaw { get; set; } = 102;

    public int SwingMode { get; set; }
    public bool Eco { get; set; }
    public bool Turbo { get; set; }
    public bool Sleep { get; set; }
    public bool Fahrenheit { get; set; }
    public bool FollowMe { get; set; }
    public bool Purifier { get; set; }
    public bool AuxHeat { get; set; }
    public bool IndependentAuxHeat { get; set; }
    public bool FreezeProtection { get; set; }
    public bool DisplayOn { get; set; } = true;
    public int TargetHumidity { get; set; } = 40;

    /// <summary>0xBB 子协议状态里的除湿标记（独立于模式）。</summary>
    public bool Dry { get; set; }

    /// <summary>0xBB 子协议状态里的定时 / 睡眠曲线标记（设置报文要原样带回）。</summary>
    public bool Timer { get; set; }
    public bool Sn8Flag { get; set; }

    /// <summary>这台空调的状态回包走 0xBB 子协议（0xC0 老协议的扩展，中央空调 / 新风等新固件机型）。</summary>
    public bool SubProtocol { get; set; }

    public double? IndoorTemp { get; set; }
    public double? OutdoorTemp { get; set; }
    public int? IndoorHumidity { get; set; }
    public int? ErrorCode { get; set; }
}

/// <summary>
/// 空调命令体（调研文档 2.4）：查询用 0x41 开头的定长模板，
/// 控制用 0x40 开头、把「当前全部状态」重新拼一遍——设备不做差量更新，
/// 少带一个字段就会被当成 0，所以写之前必须先读一次。
/// </summary>
internal static class MideaAcCommand
{
    /// <summary>查询基础状态：0x41 + 固定参数 + 室内温度请求 + 保留位。</summary>
    public static byte[] QueryBody()
    {
        var body = new byte[21];
        body[0] = 0x41;
        body[1] = 0x81;
        body[2] = 0x00;
        body[3] = 0xFF;
        body[4] = 0x03;
        body[5] = 0xFF;
        body[6] = 0x00;
        body[7] = 0x02; // 请求室内温度
        body[20] = 0x03;
        return body;
    }

    /// <summary>按状态拼控制报文；<paramref name="beep"/> 默认响一声，和遥控器一致。</summary>
    public static byte[] ControlBody(MideaAcState state, bool beep = true)
    {
        var integral = (int)Math.Floor(state.TargetTemp);
        int tempCode, tempAlt;
        if (integral is >= 17 and <= 30)
        {
            tempCode = (integral - 16) & 0xF;
            tempAlt = 0;
        }
        else
        {
            tempCode = 0;
            tempAlt = (integral - 12) & 0x1F;
        }
        if (state.TargetTemp - integral >= 0.5) tempCode |= 0x10;

        var body = new byte[24];
        body[0] = 0x40;
        body[1] = (byte)(0x02 | (beep ? 0x40 : 0) | (state.Power ? 0x01 : 0));
        body[2] = (byte)(tempCode | ((state.Mode & 0x7) << 5));
        body[3] = (byte)(state.FanRaw & 0x7F);
        body[4] = 0x7F;
        body[5] = 0x7F;
        body[6] = 0x00;
        body[7] = (byte)(0x30 | (state.SwingMode & 0x3F));
        body[8] = (byte)((state.FollowMe ? 0x80 : 0) | (state.Turbo ? 0x20 : 0));
        body[9] = (byte)((state.Eco ? 0x80 : 0) | (state.Purifier ? 0x20 : 0)
                         | (state.AuxHeat ? 0x08 : 0));
        body[10] = (byte)((state.Sleep ? 0x01 : 0) | (state.Turbo ? 0x02 : 0)
                          | (state.Fahrenheit ? 0x04 : 0));
        body[18] = (byte)tempAlt;
        body[19] = (byte)(state.TargetHumidity & 0x7F);
        body[21] = (byte)(state.FreezeProtection ? 0x80 : 0);
        body[22] = (byte)(state.IndependentAuxHeat ? 0x08 : 0);
        return body;
    }

    /// <summary>解析状态回包（报文 id = 0xC0）；字段不够长就只填读得到的部分，不猜。</summary>
    public static bool TryParseState(ReadOnlySpan<byte> payload, out MideaAcState state)
    {
        state = new MideaAcState();
        if (payload.Length < 20 || payload[0] != 0xC0) return false;

        state.Power = (payload[1] & 0x01) != 0;
        state.TargetTemp = (payload[2] & 0x0F) + 16.0;
        if ((payload[2] & 0x10) != 0) state.TargetTemp += 0.5;
        state.Mode = (payload[2] >> 5) & 0x7;
        state.FanRaw = payload[3] & 0x7F;
        state.SwingMode = payload[7] & 0x0F;

        state.Turbo = (payload[8] & 0x20) != 0;
        state.IndependentAuxHeat = (payload[8] & 0x40) != 0;
        state.FollowMe = (payload[8] & 0x80) != 0;

        state.Eco = (payload[9] & 0x10) != 0;
        state.Purifier = (payload[9] & 0x20) != 0;
        state.AuxHeat = (payload[9] & 0x08) != 0;

        state.Sleep = (payload[10] & 0x01) != 0;
        state.Turbo |= (payload[10] & 0x02) != 0;
        state.Fahrenheit = (payload[10] & 0x04) != 0;

        state.IndoorTemp = ParseTemperature(payload[11], (payload[15] & 0x0F) / 10.0, state.Fahrenheit);
        state.OutdoorTemp = ParseTemperature(payload[12], (payload[15] >> 4) / 10.0, state.Fahrenheit);

        var alt = payload[13] & 0x1F;
        if (alt != 0) state.TargetTemp = alt + 12 + ((payload[2] & 0x10) != 0 ? 0.5 : 0);

        state.DisplayOn = payload[14] != 0x70;
        state.ErrorCode = payload[16];

        if (payload.Length >= 20) state.TargetHumidity = payload[19] & 0x7F;
        if (payload.Length >= 22) state.FreezeProtection = (payload[21] & 0x80) != 0;
        return true;
    }

    /// <summary>0xBB 子协议查询类型：房间温湿度。</summary>
    public const byte SubProtocolQueryIndoor = 0x10;

    /// <summary>0xBB 子协议查询类型：主状态（电源 / 模式 / 温度 / 风速 / 节能 / 睡眠 / 强劲）。</summary>
    public const byte SubProtocolQueryState = 0x11;

    /// <summary>0xBB 子协议控制 / 状态类型：主状态（设置回包也用这个类型）。</summary>
    public const byte SubProtocolSet = 0x20;

    /// <summary>0xBB 子协议查询类型：室外温度。</summary>
    public const byte SubProtocolQueryOutdoor = 0x30;

    /// <summary>
    /// 组一帧 0xBB 子协议查询报文：正文自带 body_type 0xAA + 长度 / 类型头 + CRC8 + 和校验，
    /// 没有消息号，结构对照 midea-local 的 MessageSubProtocolQuery。
    /// </summary>
    public static byte[] BuildSubProtocolQueryFrame(byte protocolVersion, byte queryType) =>
        MideaFrame.BuildSubProtocol(MideaDeviceType.AirConditioner, MideaFrameType.Query,
            protocolVersion, queryType, ReadOnlySpan<byte>.Empty);

    /// <summary>
    /// 组一帧 0xBB 子协议控制报文：把当前状态摊成 37 字节子协议正文，对照 midea-local 的 MessageSubProtocolSet。
    /// </summary>
    public static byte[] BuildSubProtocolSetFrame(byte protocolVersion, MideaAcState state) =>
        MideaFrame.BuildSubProtocol(MideaDeviceType.AirConditioner, MideaFrameType.Control,
            protocolVersion, SubProtocolSet, SubProtocolSetBody(state));

    public static byte[] SubProtocolSetBody(MideaAcState state)
    {
        var temperature = (int)Math.Round(state.TargetTemp * 2 + 30);
        var waterModelTemperature = (int)Math.Round((state.TargetTemp - 1) * 2 + 50);
        var body = new byte[37];
        body[0] = (byte)(0x02 | (state.Turbo ? 0x20 : 0) | (state.Power ? 0x01 : 0)
                         | (state.Power && state.Dry ? 0x10 : 0));
        body[1] = (byte)(state.AuxHeat ? 0x40 : 0x80);   // 电辅热关也带固定位 0x80
        body[2] = (byte)(state.Sleep ? 0x80 : 0);
        body[5] = (byte)SubProtocolModeCode(state.Mode);
        body[6] = (byte)Math.Clamp(temperature, 0, 255);
        body[7] = (byte)(state.FanRaw & 0xFF);
        body[8] = 0x32;
        body[15] = 0x01;
        body[16] = 0x01;
        body[17] = 0x00;
        body[18] = 0x01;
        body[19] = (byte)Math.Clamp(waterModelTemperature, 0, 255);
        body[20] = 0x01;                                 // 提示音
        body[21] = (byte)Math.Clamp(temperature, 0, 255);
        body[22] = 0x32;
        body[23] = 0x66;
        body[25] = (byte)((state.Eco ? 0x40 : 0) | (state.Sn8Flag && state.Timer ? 0x04 : 0));
        body[36] = 0x08;
        return body;
    }

    /// <summary>
    /// 把一帧 0xBB 子协议回包合并进状态：0x11 / 0x20 是主状态，0x10 带室内温湿度，0x30 带室外温度。
    /// 子协议把一次状态拆成多帧，调用方要把同一台设备的多帧依次并进同一个 <paramref name="state"/>。
    /// </summary>
    public static bool TryApplySubProtocol(ReadOnlySpan<byte> payload, MideaAcState state, out bool hasCoreState)
    {
        hasCoreState = false;
        // 0x30 室外温度帧可能只有十几个字节，只要带得下子协议头就认
        if (payload.Length < 7 || payload[0] != 0xBB) return false;
        state.SubProtocol = true;

        switch (payload[5])
        {
            case SubProtocolSet:
            case SubProtocolQueryState:
                if (payload.Length < 14) return true;
                state.Power = (payload[6] & 0x01) != 0;
                state.Dry = (payload[6] & 0x10) != 0;
                state.Turbo = (payload[6] & 0x20) != 0;
                state.AuxHeat = (payload[7] & 0x40) != 0;
                state.Sleep = (payload[8] & 0x80) != 0;
                state.Mode = SubProtocolModeOf(payload[11]);
                state.TargetTemp = (payload[12] - 30) / 2.0;
                state.FanRaw = payload[13];
                if (payload.Length > 33)
                {
                    state.Timer = (payload[31] & 0x04) != 0;
                    state.Eco = (payload[31] & 0x40) != 0;
                }
                hasCoreState = true;
                break;
            case SubProtocolQueryIndoor:
                if (payload.Length >= 15)
                    state.IndoorTemp = ReadInt16(payload[13], payload[14]) / 100.0;
                if (payload.Length > 36) state.IndoorHumidity = payload[36];
                if (payload.Length > 86) state.Sn8Flag = payload[86] == 0x31;
                break;
            case SubProtocolQueryOutdoor:
                if (payload.Length >= 13)
                    state.OutdoorTemp = ReadInt16(payload[11], payload[12]) / 100.0;
                break;
        }
        return true;
    }

    /// <summary>标准模式码 → 子协议模式值（+1 后查表得标准模式码，与 midea-local 的 BB_AC_MODES 一致）。</summary>
    private static int SubProtocolModeCode(int mode) => mode switch
    {
        0 => 0,
        1 => 2,     // 自动
        2 => 0,     // 制冷
        3 => 1,     // 除湿
        4 => 3,     // 制热
        5 => 4,     // 送风
        _ => 2,     // 异常模式按自动处理
    };

    private static int SubProtocolModeOf(byte raw)
    {
        var value = raw + 1;
        return value switch
        {
            1 => 2,     // 制冷
            2 => 3,     // 除湿
            3 => 1,     // 自动
            4 => 4,     // 制热
            5 => 5,     // 送风
            _ => 0,
        };
    }

    private static double ReadInt16(byte low, byte high) => (short)(low | (high << 8));

    /// <summary>设备温度字段是 (T - 50) / 2 的定标，0xFF 表示没有这个探头。</summary>
    private static double? ParseTemperature(byte data, double decimals, bool fahrenheit)
    {
        if (data == 0xFF) return null;

        var value = (data - 50) / 2.0;
        if (!fahrenheit && decimals > 0)
            return (int)value + (value >= 0 ? decimals : -decimals);
        if (decimals >= 0.5)
            return (int)value + (value >= 0 ? 0.5 : -0.5);
        return value;
    }
}
