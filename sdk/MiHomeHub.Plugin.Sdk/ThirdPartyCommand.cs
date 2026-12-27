// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.Generic;

namespace MiHomeHub.Plugin.Sdk;

/// <summary>标准化的设备动作；插件内部翻译成品牌自己的报文。</summary>
public enum ThirdPartyCommandKind
{
    Power,
    Mode,
    TargetTemp,
    FanLevel,

    /// <summary>空调扩展位：节能 / 强劲 / 睡眠 / 随身感（值 1 开、0 关）。</summary>
    AcEco,
    AcTurbo,
    AcSleep,
    AcFollowMe,

    /// <summary>启动 / 暂停（洗衣机、干衣机、扫地机开始清扫）：值 1 启动、0 暂停。</summary>
    Start,

    /// <summary>暂停（扫地机）：与 Start 的 0 分开，避免「暂停」被理解成关机。</summary>
    Pause,

    /// <summary>回充。</summary>
    Charge,

    /// <summary>找机（让设备响一声）。</summary>
    FindMe,

    /// <summary>扫地机吸力档：值是设备原始档位码。</summary>
    VacuumFan,

    /// <summary>扫地机水量档：值是设备原始档位码。</summary>
    VacuumWater,

    /// <summary>扫地机拖布模式：值是设备原始档位码。</summary>
    VacuumMop,

    /// <summary>扫地机勿扰：1 开启、0 关闭。</summary>
    VacuumDnd,

    /// <summary>扫地机清洁模式（0 边扫边拖 / 1 拖地 / 2 扫地），由插件翻译成吸力 + 水量。</summary>
    VacuumCleanMode,

    /// <summary>扫地机基站集尘：值 1 启动、0 停止。</summary>
    VacuumDustCollect,

    /// <summary>扫地机基站洗拖布：值 1 启动、0 停止。</summary>
    VacuumWashMop,

    /// <summary>扫地机基站烘干：值 1 启动、0 停止。</summary>
    VacuumDryMop,

    /// <summary>扫地机选区清洁：要扫的房间号放在 <see cref="ThirdPartyCommand.Segments"/>，可多选。</summary>
    VacuumSegmentClean,

    /// <summary>蒸烤箱开火：模式 + 温度 + 时长一次下发。</summary>
    Cook,

    /// <summary>洗衣机 / 干衣机面板上先选好的参数（程序号 / 水温或干衣强度 / 脱水或干燥度 / 水位）。</summary>
    ApplianceProgram,
    ApplianceParam1,
    ApplianceParam2,
    ApplianceWaterLevel,

    /// <summary>洗衣机 / 干衣机一次改一组参数但不启动（Mode=程序、Temperature=水温/干燥度、Minutes=脱水、WaterLevel=水位）。</summary>
    ApplianceParams,

    /// <summary>洗衣机 / 干衣机按自定义参数启动：<see cref="ThirdPartyCommand.Mode"/> 程序号、Temperature 水温、Minutes 脱水。</summary>
    StartParams,

    /// <summary>复式洗衣机切换当前作用桶（值即桶号：1 主桶 / 2 小筒 / 3 干衣筒）。</summary>
    SelectDuplexBucket,

    /// <summary>燃气热水器：零冷水总开关（值 1 开 / 0 关）。</summary>
    HeaterZeroColdWater,

    /// <summary>燃气热水器：单次零冷水（值 1 开 / 0 关）。</summary>
    HeaterZeroColdPulse,

    /// <summary>燃气热水器：水量增压（值 1 开 / 0 关）。</summary>
    HeaterSmartVolume,

    /// <summary>净饮设备（净水器 / 管线机 / 茶吧机）的童锁、冲洗、加热、保温与目标水温。</summary>
    WaterChildLock,
    WaterWash,
    WaterHeat,
    WaterKeepWarm,
    WaterTargetTemp,

    /// <summary>洗地机：停止当前作业（DP 200 = 0）。</summary>
    FloorWasherStop,

    /// <summary>洗地机：启动自清洁（DP 200 = 1，值带当前自清洁模式码 202）。</summary>
    FloorWasherSelfClean,

    /// <summary>洗地机：启动烘干（DP 200 = 1，值带当前烘干强度码 204）。</summary>
    FloorWasherDry,

    /// <summary>洗地机档位（值就是协议原始码）。</summary>
    FloorWasherCleanMode,
    FloorWasherSuction,
    FloorWasherWater,
    FloorWasherBrush,
    FloorWasherCleanser,
    FloorWasherAssist,

    /// <summary>洗地机开关（值 1 开 / 0 关）：自动自清洁 212 / 自动烘干 213。</summary>
    FloorWasherAutoSelfClean,
    FloorWasherAutoDry,

    /// <summary>洗地机基座设置（值就是协议原始码）。</summary>
    FloorWasherSelfCleanMode,
    FloorWasherSelfCleanTemp,
    FloorWasherDryingMode,

    /// <summary>窗帘电机指令：1 打开 / 2 关闭 / 0 暂停。</summary>
    CurtainMotor,

    /// <summary>窗帘设定开合度（0–100）。</summary>
    CurtainTarget,
}

/// <summary>一条写指令；值统一用 double，布尔按 0/1 解释。</summary>
public readonly record struct ThirdPartyCommand(
    ThirdPartyCommandKind Kind,
    double Value,
    int? Mode = null,
    int? Temperature = null,
    int? Minutes = null,
    int? WaterLevel = null,
    IReadOnlyList<int>? Segments = null);