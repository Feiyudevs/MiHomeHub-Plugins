// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using MiHomeHub.Plugin.Sdk;

namespace MiHomeHub.Services.ThirdParty.Roborock;

/// <summary>
/// 石头扫地机房间表解析。三段数据拼起来：
/// <list type="number">
/// <item><c>get_room_mapping</c>：当前地图的 [segment_id, 云端房间 id] 对照（下发选区清洁用的就是 segment_id）。</item>
/// <item><c>get_multi_maps_list</c>：新固件在 map_info[].rooms 里直接带房间名（iot_name）；按当前地图筛。</item>
/// <item>云端家庭房间表：云端房间 id → 房间名（老固件没带名字时兜底）。</item>
/// </list>
/// 名字都拿不到时退回「房间 N」（N 是 segment_id，和 Home Assistant 的兜底一致）。
/// </summary>
internal static class RoborockRooms
{
    /// <summary>回包可能是 JSON 数组，也可能是被包成字符串的 JSON；统一拆回节点。</summary>
    public static JsonNode? Unwrap(JsonNode? node)
    {
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
        {
            var trimmed = text.Trim();
            if (trimmed.Length > 0 && (trimmed[0] == '[' || trimmed[0] == '{'))
            {
                try { return JsonNode.Parse(trimmed); }
                catch (System.Text.Json.JsonException) { return null; }
            }
        }
        return node;
    }

    /// <summary>当前地图号：状态里的 <c>map_status &gt;&gt; 2</c>；没有地图（63）或读不到返回 -1。</summary>
    public static int CurrentMapFlag(IReadOnlyDictionary<string, object?>? raw)
    {
        if (raw == null || !raw.TryGetValue("map_status", out var value) || value == null) return -1;
        int mapStatus;
        switch (value)
        {
            case long number: mapStatus = (int)number; break;
            case int number: mapStatus = number; break;
            case string text when int.TryParse(text, out var parsed): mapStatus = parsed; break;
            default: return -1;
        }
        var flag = mapStatus >> 2;
        return flag == 63 ? -1 : flag;
    }

    /// <summary>把 get_room_mapping 的 result 拆成 [segment_id, 云端房间 id] 对照表（保持设备给的顺序）。</summary>
    public static List<(int SegmentId, string IotId, string ExplicitName)> ParseRoomMapping(JsonNode? mappingResult)
    {
        var list = new List<(int, string, string)>();
        if (Unwrap(mappingResult) is not JsonArray mapping) return list;
        foreach (var entry in mapping)
        {
            if (entry is not JsonArray pair || pair.Count < 2) continue;
            if (SegId(pair[0]) is not { } segmentId || segmentId <= 0) continue;
            var iotId = IdText(pair[1]);
            // 第三个元素个别固件直接放房间名；多数固件是序号数字，数字忽略
            var explicitName = pair.Count >= 3
                               && pair[2] is JsonValue third
                               && third.TryGetValue<string>(out var name)
                               && !int.TryParse(name, out _)
                ? name.Trim()
                : "";
            list.Add((segmentId, iotId, explicitName));
        }
        return list;
    }

    /// <summary>
    /// 拼出当前地图的房间表：<paramref name="mappingResult"/> 是 get_room_mapping 的 result，
    /// <paramref name="mapsResult"/> 是 get_multi_maps_list 的 result，<paramref name="cloudNames"/> 是云端房间 id → 名字。
    /// </summary>
    public static IReadOnlyList<VacuumRoom> Build(
        JsonNode? mappingResult, JsonNode? mapsResult, int currentMapFlag,
        IReadOnlyDictionary<string, string>? cloudNames = null)
    {
        var maps = MapInfos(Unwrap(mapsResult));
        var namesByIotId = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var map in maps)
        foreach (var room in RoomNodes(map))
        {
            var name = Text(room, "iot_name");
            var iot = IdText(room["iot_name_id"]);
            if (iot.Length > 0 && name.Length > 0) namesByIotId[iot] = name;
        }

        // 当前地图的房间（map_info[].rooms）：新固件直接带 id + iot_name，能独立于 get_room_mapping 工作
        var currentMap = maps.FirstOrDefault(m => Int(m, "mapFlag") == currentMapFlag)
                         ?? (maps.Count == 1 ? maps[0] : null);
        var mapRooms = new List<VacuumRoom>();
        var mapSeen = new HashSet<int>();
        if (currentMap != null)
        {
            foreach (var room in RoomNodes(currentMap))
            {
                if (Int(room, "id") is not { } segmentId || segmentId <= 0) continue;
                if (!mapSeen.Add(segmentId)) continue;
                var iot = IdText(room["iot_name_id"]);
                mapRooms.Add(new VacuumRoom(segmentId, FirstNonEmpty(
                    Text(room, "iot_name"),
                    LookupIot(namesByIotId, iot),
                    LookupIot(cloudNames, iot))));
            }
        }

        var rooms = new List<VacuumRoom>();
        var seen = new HashSet<int>();
        foreach (var (segmentId, iotId, explicitName) in ParseRoomMapping(mappingResult))
        {
            if (!seen.Add(segmentId)) continue;
            var roomName = FirstNonEmpty(
                explicitName,
                Lookup(mapRooms, segmentId),
                LookupIot(namesByIotId, iotId),
                LookupIot(cloudNames, iotId),
                $"房间 {segmentId}");
            rooms.Add(new VacuumRoom(segmentId, roomName));
        }

        // 老固件 get_room_mapping 被拒、或只有多地图接口带房间表时：直接用 map_info[].rooms
        if (rooms.Count == 0)
        {
            foreach (var room in mapRooms)
                rooms.Add(new VacuumRoom(room.SegmentId, FirstNonEmpty(room.Name, $"房间 {room.SegmentId}")));
        }
        return rooms;
    }

    private static List<JsonObject> MapInfos(JsonNode? node)
    {
        var list = new List<JsonObject>();
        if (node is JsonArray outer && outer.Count > 0) node = outer[0];
        if (node is JsonObject root && root["map_info"] is JsonArray maps)
        {
            foreach (var map in maps.OfType<JsonObject>()) list.Add(map);
        }
        return list;
    }

    private static IEnumerable<JsonObject> RoomNodes(JsonObject map) =>
        map["rooms"] is JsonArray rooms ? rooms.OfType<JsonObject>() : Enumerable.Empty<JsonObject>();

    private static int? SegId(JsonNode? node) => node switch
    {
        JsonValue value when value.TryGetValue<int>(out var number) => number,
        JsonValue value when value.TryGetValue<long>(out var big) && big is > 0 and <= int.MaxValue => (int)big,
        JsonValue value when value.TryGetValue<string>(out var text) && int.TryParse(text, out var parsed) => parsed,
        _ => null,
    };

    private static string IdText(JsonNode? node) => node switch
    {
        JsonValue value when value.TryGetValue<string>(out var text) => text.Trim(),
        JsonValue value when value.TryGetValue<int>(out var number) => number.ToString(),
        JsonValue value when value.TryGetValue<long>(out var big) => big.ToString(),
        _ => "",
    };

    private static int? Int(JsonObject? obj, string key) => SegId(obj?[key]);

    private static string Text(JsonObject? obj, string key) =>
        obj?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : "";

    private static string Lookup(IReadOnlyList<VacuumRoom> rooms, int segmentId) =>
        rooms.FirstOrDefault(r => r.SegmentId == segmentId)?.Name ?? "";

    private static string LookupIot(IReadOnlyDictionary<string, string>? names, string iotId) =>
        names != null && iotId.Length > 0 && names.TryGetValue(iotId, out var name) ? name : "";

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
}