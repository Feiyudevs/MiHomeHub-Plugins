// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace MiHomeHub.Plugin.StateGrid;

/// <summary>
/// 网上国网 App 网关（csc-service.sgcc.com.cn:28630）的设备令牌 deviceTokenTX 生成。
/// 算法移植自社区开源实现 tiejiang29/state_grid 的 turing/（MIT，上游 stevenjoezhang/hass-state-grid）：
/// 本地用随机种子合成一台稳定的安卓设备画像，再按 App 的 JCE/Tars 结构序列化并包成 v3: 令牌，
/// 全程纯计算、不依赖设备。种子一旦生成必须持久化，换种子等于换新设备，可能再次触发短信验证。
/// </summary>
internal static class StateGridAppTuring
{
    public const string Channel = "10000191";
    public const string PackageName = "com.sgcc.wsgw.cn";
    public const string BuildMarker = "77F2B17A00A92C71";
    public const int FallbackStatusCode = -22056;
    public const string AppVersion = "3.2.3";

    private const ulong Multiplier = 0xC6A4A7935BD1E995;
    private const long LcgMultiplier = 214013;
    private const long LcgIncrement = 2531011;

    internal static readonly Dictionary<int, string> StableFeatures = new()
    {
        [21] = "0",
        [108] = "5",
        [7] = "",
        [10] = "5939.59,5939.59",
        [105] = "100",
        [14] = "1080*2154",
        [101] = "0",
        [152] = "0",
        [103] = "0",
        [104] = "2",
        [33] = "33",
        [11] = "type=1:name=Goldfish 3-axis Accelerometer:vendor=The Android Open Source Project:resolution=2.480159E-4:,type=4:name=Goldfish 3-axis Gyroscope:vendor=The Android Open Source Project:resolution=0.001:,type=2:name=Goldfish 3-axis Magnetic field sensor:vendor=The Android Open Source Project:resolution=0.5:,type=5:name=Goldfish Light sensor:vendor=The Android Open Source Project:resolution=1.0:,type=6:name=Goldfish Pressure sensor:vendor=The Android Open Source Project:resolution=1.0:,",
        [24] = "sdk_gphone64_arm64",
        [12] = "",
        [23] = "google",
        [8] = "google/sdk_gphone64_arm64/emu64a:13/TE1A.240213.009/12342917:userdebug/dev-keys",
        [13] = "1000.0",
        [25] = "13",
        [20] = "0",
        [100] = "",
        [22] = "",
        [102] = "0",
        [106] = "",
        [115] = "",
        [113] = "0",
        [114] = "0",
        [44] = "",
        [35] = "",
        [42] = "Google",
        [107] = "com.sgcc.wsgw.cn_DAB5608ECD1ABEF80E5FA277CF3B8D50",
        [200] = "32,2,3,4,36,5,6,40,136,43,45,143,144,10002,19,10003",
        [116] = "",
        [117] = "1",
        [45] = "",
        [118] = "v4;-1_v6;-1",
        [120] = "rwxp;/apex/com.android.art/lib64/libart.so,rwxp;/apex/com.android.runtime/lib64/bionic/libdl.so,rwxp;/system/lib64/libz.so",
        [121] = "",
        [122] = "",
        [135] = "tmpfs:/dev:tmpfs:rw&seclabel&nosuid&relatime&mode=755,tmpfs:/mnt:tmpfs:rw&seclabel&nosuid&nodev&noexec&relatime&mode=755&gid=1000,/dev/fuse:/mnt/installer/0/emulated:fuse:rw&lazytime&nosuid&nodev&noexec&noatime&user_id=0&group_id=0&allow_other,/dev/block/platform/a003c00.virtio_mmio/by-name/metadata:/metadata:ext4:rw&seclabel&nosuid&nodev&noatime,tmpfs:/apex:tmpfs:rw&seclabel&nosuid&nodev&noexec&relatime&mode=755,tmpfs:/apex/apex-info-list.xml:tmpfs:rw&seclabel&nosuid&nodev&noexec&relatime&mode=755,/dev/fuse:/storage/emulated:fuse:rw&lazytime&nosuid&nodev&noexec&noatime&user_id=0&group_id=0&allow_other,tmpfs:/data/data:tmpfs:rw&seclabel&nosuid&nodev&noexec&relatime&mode=751,tmpfs:/data/user:tmpfs:rw&seclabel&nosuid&nodev&noexec&relatime&mode=751,tmpfs:/data/user_de:tmpfs:rw&seclabel&nosuid&nodev&noexec&relatime&mode=751,tmpfs:/data/misc/profiles/cur:tmpfs:rw&seclabel&nosuid&nodev&noexec&relatime&mode=751,tmpfs:/data/misc/profiles/ref:tmpfs:rw&seclabel&nosuid&nodev&noexec&relatime&mode=751,/dev/block/loop::13,/dev/block/dm::71",
        [124] = "",
        [131] = "0,0,Built-in Screen,1080x2220,131,1,0,",
        [137] = "-8233870966039513836:enforcing,7247450386580705748:0,3920320800439300925:T-Mobile",
        [133] = "android.content.pm.IPackageManager$Stub$Proxy,,",
        [140] = "0,0,,0,,",
        [138] = "5,1",
        [149] = "en-US",
        [150] = "Asia/Shanghai",
        [151] = "310260",
        [9] = "/dev/block/dm-0:802660,tmpfs:1006268,tmpfs:1006268,/dev/block/dm-4:98620,/dev/block/dm-3:2122372,/dev/block/dm-2:175392,tmpfs:1006268,/dev/block/loop4:784,",
        [15] = "Ring_Synth_04.ogg",
        [46] = "0",
        [51] = "",
    };

    internal static readonly Dictionary<int, string> JavaSdkConstants = new()
    {
        [2013] = "/dev/qemu_pipe,/dev/vboxguest,/dev/vboxuser,/system/framework/org.lineageos.platform-res.apk,/system/lib/ccc,/dev/socket/baseband_genyd,/sys/class/misc/vboxguest,/system/priv-app/CMSettingsProvider,/system/lib64/ccc,/ueventd.ttVM_x86.rc,/init.ttVM_x86.rc,/system/lib/hw/sensors.vbox86.so,/hmdocker,/system/lib/libnemuVMprop.so,/system/bin/magiskpolicy,/system/bin/qemud,/ueventd.vbox86.rc,/system/bin/androVM_setprop,/dev/socket/genyd,/sys/module/vboxguest,/system/priv-app/LineageSettingsProvider,/system/lib/hw/gps.vbox86.so,/system/etc/init.buildroid.sh,/system/lib/hw/audio.primary.vbox86.so,/sys/qemu_trace,/sys/class/misc/vboxuser,/system/bin/mount.nemusf,/ueventd.andy.rc,/system/priv-app/vmos-pro-intent,/sys/module/vboxvideo,/system/lib/hw/gralloc.vbox86.so,/proc/device-tree/goldfish_pipe@a060000,/system/addon.d/50-lineage.sh,/system/priv-app/romex,/system/lib64/arm64/nb/libc.so,/dev/socket/qemud,/data/.bluestacks.prop,/ueventd.android_x86.rc,/.dockerenv,/system/bin/magisk,/system/lib64/libc.so,/system/lib64/.aa,/fstab.andy,/dev/apksafe_pipe,/fstab.vbox86,/ueventd.nox.rc,/init.nox.rc,/system/app/DotPapers,/system/lib/.aa,/init.goldfish.rc,/x86.prop,/dev/mumuvmmguest,/dev/mumuvmmuser,/proc/device-tree/virtio_mmio@a000000,/system/bin/nemuVM-nemu-service,/sys/module/vboxsf,/dev/goldfish_pipe,/system/lib/hw/camera.vbox86.so,/system/priv-app/MuMuAudio,/sys/devices/virtual/misc/vboxguest,/system/bin/androVM-prop,/sys/devices/virtual/misc/vboxuser,/system/addon.d/99-magisk.sh,/fstab.nox,/system/lib64/libriruloader.so,/fstab.ttVM_x86,/system/etc/mumu-configs,/init.vbox86.rc",
        [2016] = "com/wind/xpatch/proxy/XpatchProxyApplication,de/robv/android/xposed/XposedHelpers,com/wind/xposed/entry/XposedModuleEntry,com/bug/fuck/fuck",
        [2017] = "ro.boot.flash.locked,ro.boot.vbmeta.device_state,ro.boot.verifiedbootstate,ro.boot.veritymode,ro.boot.warranty_bit,ro.debuggable,ro.secure,ro.secureboot.lockstate,ro.vendor.boot.warranty_bit,ro.vendor.warranty_bit,ro.warranty_bit,vendor.boot.vbmeta.device_state,ro.lineage.device,ro.dotOS.device,ro.dalvik.vm.native.bridge,nemud.player_package,init.svc.nemuinit",
    };

    public static string GenerateDeviceToken(StateGridTuringProfile profile, long timestampMs,
        string tokenNonce, byte[]? randomKey = null)
    {
        var m90 = BuildM90(profile, timestampMs, tokenNonce);
        return EncodeMode1(m90, randomKey);
    }

    internal static byte[] BuildM90(StateGridTuringProfile profile, long timestampMs, string tokenNonce)
    {
        var identity = profile.Identity();
        var features = profile.FeatureMap(timestampMs, FallbackStatusCode, tokenNonce);
        var nestedFeatures = profile.NativeFeatureMap(timestampMs)
            .OrderBy(kv => kv.Key)
            .Select(kv => (kv.Key, kv.Value))
            .ToList();
        var (tag10, tag12) = GenerateFeatureHashTags(nestedFeatures, timestampMs);

        var uid = features.GetValueOrDefault(2018, "");
        var processContext = $"{PackageName}:tools,{uid},untrusted_app,{uid},,init";
        var directValues = new List<(int, string)>
        {
            (3, features.GetValueOrDefault(303, "")),
            (8, features.GetValueOrDefault(308, "")),
            (9, features.GetValueOrDefault(309, "")),
            (7, processContext),
            (10, tag10),
            (12, tag12),
            (4, profile.DirectPerformanceContext(timestampMs)),
        };
        var nested = SerializeTuringNested(
            timestampMs,
            featureValues: nestedFeatures,
            network: ("3.2.3,113", PackageName),
            directValues: directValues,
            extraMapValues: new[] { (2, "") },
            type8Values: new[]
            {
                (1, features.GetValueOrDefault(405, "")),
                (2, features.GetValueOrDefault(402, "")),
                (3, features.GetValueOrDefault(403, "0")),
                (4, features.GetValueOrDefault(404, "")),
                (5, features.GetValueOrDefault(401, "")),
            });
        return SerializeM90Full(
            channel: identity.Channel,
            brand: identity.Brand,
            model: identity.Model,
            timestampMs: timestampMs,
            cacheFlag: 1,
            nestedFields: nested,
            contextValue: PackageName,
            statusCode: FallbackStatusCode,
            statusText: FallbackStatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture),
            extraField: tokenNonce);
    }

    /// <summary>用指定随机数生成 32 位 token 用的 fallback nonce（与源码 _fallback_nonce 一致）。</summary>
    public static string RandomNonce()
    {
        const string alphabet = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
        var chars = new char[32];
        Span<byte> buffer = stackalloc byte[32];
        RandomNumberGenerator.Fill(buffer);
        for (var i = 0; i < chars.Length; i++) chars[i] = alphabet[buffer[i] % alphabet.Length];
        return new string(chars);
    }

    public static string GenerateRandomKey(out byte[] key)
    {
        const string alphabet = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";
        key = new byte[16];
        Span<byte> buffer = stackalloc byte[16];
        RandomNumberGenerator.Fill(buffer);
        for (var i = 0; i < key.Length; i++) key[i] = (byte)alphabet[buffer[i] % alphabet.Length];
        return Encoding.ASCII.GetString(key);
    }

    // ---------- 序列化与加密 ----------

    private static byte[] SerializeTuringNested(long timestampMs,
        IReadOnlyList<(int Key, string Value)> featureValues,
        (string, string) network,
        IReadOnlyList<(int Key, string Value)> directValues,
        IReadOnlyList<(int Key, string Value)> extraMapValues,
        IReadOnlyList<(int Key, string Value)> type8Values)
    {
        var output = new JceWriter();
        output.Int64(0, timestampMs);

        var meta = new JceWriter();
        meta.Int32(0, 90);
        meta.String(1, "90");
        meta.String(2, BuildMarker);
        meta.String(3, Channel);
        meta.Int32(4, 2);
        output.RawStruct(1, meta.Finish());

        output.MapIntString(2, featureValues);

        var net = new JceWriter();
        net.String(0, network.Item1);
        net.String(1, network.Item2);
        output.RawStruct(3, net.Finish());

        if (directValues.Count > 0) output.MapIntString(5, directValues);
        if (extraMapValues.Count > 0) output.MapIntString(6, extraMapValues);

        var values = type8Values.ToDictionary(kv => kv.Key, kv => kv.Value);
        var tail = new JceWriter();
        tail.String(0, "");
        if (values.GetValueOrDefault(1, "").Length > 0) tail.String(1, values[1]);
        tail.String(2, values.GetValueOrDefault(2, ""));
        tail.Int32(3, int.TryParse(values.GetValueOrDefault(3, "0"), out var code) ? code : 0);
        tail.String(4, values.GetValueOrDefault(4, ""));
        tail.String(5, values.GetValueOrDefault(5, ""));
        if (values.GetValueOrDefault(6, "").Length > 0) tail.String(6, values[6]);
        if (values.GetValueOrDefault(7, "").Length > 0) tail.String(7, values[7]);
        output.RawStruct(8, tail.Finish());
        return output.Finish();
    }

    private static byte[] SerializeM90Full(string channel, string brand, string model, long timestampMs,
        int cacheFlag, byte[] nestedFields, string contextValue, int statusCode, string statusText,
        string extraField)
    {
        var writer = new JceWriter();
        var entries = new List<(int, string)> { (2, model), (1, brand), (3, channel) };
        if (!string.IsNullOrEmpty(contextValue)) entries.Add((4, contextValue));
        writer.MapIntString(0, entries);
        writer.Int64(1, timestampMs);
        if (cacheFlag != 0) writer.Int32(2, cacheFlag);
        writer.RawStruct(4, nestedFields);
        if (statusCode != 0) writer.Int32(5, statusCode);
        if (!string.IsNullOrEmpty(statusText)) writer.String(6, statusText);
        if (!string.IsNullOrEmpty(extraField)) writer.String(7, extraField);
        return writer.Finish();
    }

    private static string EncodeMode1(byte[] nativeBlob, byte[]? randomKey)
    {
        var key = randomKey ?? GenerateRandomKeyBytes();
        if (key.Length != 16) throw new ArgumentException("mode-1 key must be exactly 16 bytes", nameof(randomKey));
        var compressed = ZlibCompress(ConcatByte(nativeBlob));
        var cipher = XxteaEncrypt(compressed, key);
        var rsaPart = RsaPkcs1Encrypt(key);
        var packed = new byte[1 + rsaPart.Length + cipher.Length];
        packed[0] = 0x01;
        Buffer.BlockCopy(rsaPart, 0, packed, 1, rsaPart.Length);
        Buffer.BlockCopy(cipher, 0, packed, 1 + rsaPart.Length, cipher.Length);
        return "v3:" + Convert.ToBase64String(packed);
    }

    private static byte[] GenerateRandomKeyBytes()
    {
        GenerateRandomKey(out var key);
        return key;
    }

    private static byte[] ConcatByte(byte[] data)
    {
        var result = new byte[data.Length + 1];
        result[0] = 0x02;
        Buffer.BlockCopy(data, 0, result, 1, data.Length);
        return result;
    }

    private static byte[] ZlibCompress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(data, 0, data.Length);
        return output.ToArray();
    }

    private const string TuringRsaPublicKeyBase64 =
        "MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAtZX4OooO48FiYa3fwzU+"
        + "fhPHO3YsMBP1MiV1Kp+osNDDPtf4EPCjuzI75ea+8Dbq8uQeCXWszSpWUWH1c2F"
        + "0khl5BOCzDLyd166i4Hnh3jWW3PNu9ETh81aZh9c353U+c2fok/nPcepmGm3jl3"
        + "GZrcxpN9/2wYcCl+t0TWRz+PuTNn0X8/Uf4inmxUJDWclZhao8oYKZM09rH6LRY"
        + "ZiszAV9HpO3b9OFd0+/BARTqd+qUbfObMh3jGvIQUjsbpIT+ttPlqS4RyiVPUVG1"
        + "gyYuS+/XNXbB59MkMlorIzj7esvC96F5OY5nKl7hvruFfHvEpbo4OL4jmveAMUgu"
        + "4cSJQIDAQAB";

    private static byte[] RsaPkcs1Encrypt(byte[] plain)
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(TuringRsaPublicKeyBase64), out _);
        return rsa.Encrypt(plain, RSAEncryptionPadding.Pkcs1);
    }

    private const uint XxteaDelta = 0x9E3779B9;

    private static uint[] XxteaKeyWords(byte[] keyBytes)
    {
        byte[] material = keyBytes;
        if (material.Length > 16) material = MD5.HashData(material);
        var padded = new byte[16];
        Buffer.BlockCopy(material, 0, padded, 0, Math.Min(16, material.Length));
        var key = new uint[4];
        for (var i = 0; i < 4; i++)
            key[i] = BinaryPrimitives.ReadUInt32LittleEndian(padded.AsSpan(i * 4, 4));
        return key;
    }

    private static uint XxteaMx(uint sum, uint y, uint z, int p, uint e, uint[] key) => unchecked(
        (((z >> 5) ^ (y << 2)) + ((y >> 3) ^ (z << 4)))
        ^ ((y ^ sum) + (z ^ key[((uint)p & 3) ^ e])));

    private static byte[] XxteaEncrypt(byte[] plain, byte[] keyBytes)
    {
        if (plain.Length == 0) return plain;
        var count = plain.Length / 4 + (plain.Length % 4 == 0 ? 1 : 2);
        var values = new uint[count];
        for (var i = 0; i < plain.Length; i++)
            values[i / 4] |= (uint)plain[i] << ((i % 4) * 8);
        values[count - 1] = (uint)plain.Length;
        var n = count - 1;
        var key = XxteaKeyWords(keyBytes);
        var rounds = 6 + 52 / (n + 1);
        uint total = 0;
        var z = values[n];
        while (rounds-- > 0)
        {
            total = unchecked(total + XxteaDelta);
            var e = (total >> 2) & 3;
            for (var p = 0; p < n; p++)
            {
                var y = values[p + 1];
                values[p] = unchecked(values[p] + XxteaMx(total, y, z, p, e, key));
                z = values[p];
            }
            var y0 = values[0];
            values[n] = unchecked(values[n] + XxteaMx(total, y0, z, n, e, key));
            z = values[n];
        }
        var result = new byte[count * 4];
        for (var i = 0; i < count; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(i * 4, 4), values[i]);
        return result;
    }

    // ---------- 特征哈希 ----------

    private static (string Tag10, string Tag12) GenerateFeatureHashTags(
        IReadOnlyList<(int Key, string Value)> features, long timestampMs)
    {
        var buffer = BuildFeatureHashBuffer(features, timestampMs);
        var digest = TuringHash64(buffer, 0).ToString("x");
        return ("01" + digest, digest);
    }

    private static byte[] BuildFeatureHashBuffer(IReadOnlyList<(int Key, string Value)> features, long timestampMs)
    {
        var ordered = features.OrderBy(kv => kv.Key).ToList();
        var builder = new StringBuilder();
        foreach (var entry in ordered) builder.Append(entry.Value);
        long state = timestampMs;
        var groups = (ordered.Count + 3) / 4;
        for (var i = 0; i < groups; i++)
        {
            state = ((state * LcgMultiplier + LcgIncrement) >> 16) & 0x7FFF;
            builder.Append(Convert.ToString(state, 16));
        }
        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    private static ulong Mix47(ulong value) => unchecked(value ^ (value >> 47));

    private static ulong TuringHash64(byte[] data, ulong seed)
    {
        unchecked
        {
            var length = data.Length;
            var state = ((ulong)length * Multiplier) ^ seed;
            var blocks = length / 8;
            for (var i = 0; i < blocks; i++)
            {
                var word = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(i * 8, 8));
                word = Mix47(word * Multiplier) * Multiplier;
                state = (word ^ state) * Multiplier;
            }
            var tailOffset = blocks * 8;
            var tailLength = length - tailOffset;
            if (tailLength >= 7) state ^= (ulong)data[tailOffset + 6] << 48;
            if (tailLength >= 6) state ^= (ulong)data[tailOffset + 5] << 40;
            if (tailLength >= 5) state ^= (ulong)data[tailOffset + 4] << 32;
            if (tailLength >= 4) state ^= (ulong)data[tailOffset + 3] << 24;
            if (tailLength >= 3) state ^= (ulong)data[tailOffset + 2] << 16;
            if (tailLength >= 2) state ^= 0x118727C03FB9FFC6UL & ((ulong)data[tailOffset + 1] << 8);
            if (tailLength >= 1)
            {
                state ^= data[tailOffset];
                state *= Multiplier;
            }
            state = Mix47(state);
            state *= Multiplier;
            return Mix47(state);
        }
    }

    // ---------- JCE/Tars 写入器 ----------

    private sealed class JceWriter
    {
        private readonly List<byte> _buffer = new();
        private const int TypeByte = 0, TypeShort = 1, TypeInt = 2, TypeLong = 3;
        private const int TypeString1 = 6, TypeString4 = 7, TypeMap = 8;
        private const int TypeStructBegin = 10, TypeStructEnd = 11, TypeZero = 12;

        private void Head(int tag, int type)
        {
            if (tag < 15) _buffer.Add((byte)((tag << 4) | type));
            else
            {
                _buffer.Add((byte)(0xF0 | type));
                _buffer.Add((byte)tag);
            }
        }

        private void Zero(int tag) => Head(tag, TypeZero);

        private void Byte(int tag, int value)
        {
            if (value == 0) Zero(tag);
            else
            {
                Head(tag, TypeByte);
                _buffer.Add(unchecked((byte)value));
            }
        }

        private void Short(int tag, int value)
        {
            if (value is >= -128 and <= 127) Byte(tag, value);
            else
            {
                Head(tag, TypeShort);
                _buffer.Add((byte)(value >> 8));
                _buffer.Add((byte)value);
            }
        }

        public void Int32(int tag, int value)
        {
            if (value is >= -32768 and <= 32767) Short(tag, value);
            else
            {
                Head(tag, TypeInt);
                _buffer.Add((byte)(value >> 24));
                _buffer.Add((byte)(value >> 16));
                _buffer.Add((byte)(value >> 8));
                _buffer.Add((byte)value);
            }
        }

        public void Int64(int tag, long value)
        {
            if (value is >= int.MinValue and <= int.MaxValue)
            {
                Int32(tag, (int)value);
                return;
            }
            Head(tag, TypeLong);
            for (var shift = 56; shift >= 0; shift -= 8) _buffer.Add((byte)(value >> shift));
        }

        public void String(int tag, string value)
        {
            var raw = Encoding.UTF8.GetBytes(value ?? "");
            if (raw.Length <= 255)
            {
                Head(tag, TypeString1);
                _buffer.Add((byte)raw.Length);
            }
            else
            {
                Head(tag, TypeString4);
                var length = raw.Length;
                for (var shift = 24; shift >= 0; shift -= 8) _buffer.Add((byte)(length >> shift));
            }
            _buffer.AddRange(raw);
        }

        public void MapIntString(int tag, IEnumerable<(int, string)> entries)
        {
            var items = entries.ToList();
            Head(tag, TypeMap);
            Int32(0, items.Count);
            foreach (var (key, value) in items)
            {
                Int32(0, key);
                String(1, value);
            }
        }

        public void RawStruct(int tag, byte[] fields)
        {
            Head(tag, TypeStructBegin);
            _buffer.AddRange(fields);
            Head(0, TypeStructEnd);
        }

        public byte[] Finish() => _buffer.ToArray();
    }
}

/// <summary>一台本地合成的安卓设备画像：同一份种子永远算出同一组设备标识。</summary>
internal sealed class StateGridTuringProfile
{
    private readonly byte[] _seed;
    private readonly long _bootEpochMs;
    private readonly long _installEpochMs;

    public StateGridTuringProfile(byte[] seed, long bootEpochMs, long installEpochMs)
    {
        if (seed.Length != 32) throw new ArgumentException("Turing profile seed must be 32 bytes", nameof(seed));
        if (bootEpochMs <= 0) throw new ArgumentException("Turing profile boot time must be positive", nameof(bootEpochMs));
        _seed = seed;
        _bootEpochMs = bootEpochMs;
        _installEpochMs = installEpochMs > 0
            ? installEpochMs
            : bootEpochMs - Integer("install-age-ms", 86_400_000L, 86_400_000L * 180);
    }

    public long InstallEpochMs => _installEpochMs;

    public byte[] Bytes(string label, int size = 32)
    {
        var output = new byte[((size + 31) / 32) * 32];
        var written = 0;
        var counter = 0;
        var labelBytes = Encoding.UTF8.GetBytes("wsgw-turing-profile-v1\0" + label);
        using var hmac = new HMACSHA256(_seed);
        while (written < size)
        {
            var input = new byte[labelBytes.Length + 4];
            Buffer.BlockCopy(labelBytes, 0, input, 0, labelBytes.Length);
            BinaryPrimitives.WriteInt32BigEndian(input.AsSpan(labelBytes.Length), counter);
            var digest = hmac.ComputeHash(input);
            Buffer.BlockCopy(digest, 0, output, written, digest.Length);
            written += digest.Length;
            counter++;
        }
        return output.AsSpan(0, size).ToArray();
    }

    public string Hex(string label, int size = 16) => Convert.ToHexString(Bytes(label, size)).ToLowerInvariant();

    public long Integer(string label, long lower, long upper)
    {
        var bytes = Bytes(label, 8);
        var value = BinaryPrimitives.ReadUInt64BigEndian(bytes);
        return lower + (long)(value % (ulong)(upper - lower + 1));
    }

    public long RequestInteger(string label, long timestampMs, long lower, long upper) =>
        Integer($"request:{timestampMs}:{label}", lower, upper);

    public string Uuid(string label)
    {
        var value = Bytes(label, 16);
        value[6] = (byte)((value[6] & 0x0F) | 0x40);
        value[8] = (byte)((value[8] & 0x3F) | 0x80);
        var hex = Convert.ToHexString(value).ToLowerInvariant();
        return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
    }

    public StateGridAndroidIdentity Identity()
    {
        var mac = Bytes("wifi-mac", 6);
        mac[0] = (byte)((mac[0] & 0xFE) | 0x02);
        return new StateGridAndroidIdentity(
            ProfileId: Uuid("profile-id"),
            AndroidId: Hex("android-id", 8),
            Oaid: Uuid("oaid"),
            WifiMac: string.Join(":", mac.Select(b => b.ToString("x2"))),
            Serial: "TUR" + Hex("serial", 7).ToUpperInvariant(),
            Brand: "google",
            Manufacturer: "Google",
            Model: "sdk_gphone64_arm64",
            Device: "emu64a",
            Product: "sdk_gphone64_arm64",
            Board: "goldfish_arm64",
            Hardware: "ranchu",
            Release: "13",
            SdkInt: 33,
            PackageName: StateGridAppTuring.PackageName,
            Channel: StateGridAppTuring.Channel);
    }

    private long TimingValue(string label, long timestampMs, long reference)
    {
        if (reference <= 0) return 0;
        var radius = Math.Max(1, reference / 4);
        var digits = reference.ToString(System.Globalization.CultureInfo.InvariantCulture).Length;
        var sameWidthLower = digits > 1 ? (long)Math.Pow(10, digits - 1) : 0;
        var sameWidthUpper = (long)Math.Pow(10, digits) - 1;
        return RequestInteger($"timing:{label}", timestampMs,
            Math.Max(sameWidthLower, reference - radius),
            Math.Min(sameWidthUpper, reference + radius));
    }

    public string JavaPerformanceContext(long timestampMs)
    {
        var parts = new List<string>(StateGridAppTuringJavaTables.PerformanceCount);
        foreach (var item in StateGridAppTuringJavaTables.PerformanceEntries)
        {
            var label = item.IsString ? "s9" : item.Key.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var elapsed = TimingValue(label, timestampMs, item.Reference);
            parts.Add($"{label}_{elapsed}");
        }
        return string.Join(",", parts);
    }

    public string DirectPerformanceContext(long timestampMs)
    {
        var parts = new List<string>();
        foreach (var (feature, reference) in StateGridAppTuringNativeTables.PerformanceEntries)
        {
            var elapsed = TimingValue($"native-{feature}", timestampMs, reference);
            parts.Add($"{feature}_{elapsed}");
        }
        return JavaPerformanceContext(timestampMs) + "," + string.Join(",", parts);
    }

    public Dictionary<int, string> NativeFeatureMap(long nowMs)
    {
        var identity = Identity();
        var uid = Integer("uid", 10000, 19999);
        var installA = Base64Url(Bytes("install-a", 16));
        var installB = Base64Url(Bytes("install-b", 16)).TrimEnd('=') + "=";
        var installContext = $"1:1:{uid}:{_installEpochMs}:{identity.PackageName}::"
                             + $"{Integer("install-slot", 100_000_000, 999_999_999)}:"
                             + $"app/~~{installA}/-{installB},";

        var processEntries = new List<string>();
        for (var index = 0; index < StateGridAppTuringProcessTemplates.Entries.Length; index++)
        {
            var template = StateGridAppTuringProcessTemplates.Entries[index];
            var magnitude = Integer($"process-hash-{index}", 1_000_000_000_000_000_000, 9_000_000_000_000_000_000);
            var processHash = magnitude * template.Sign;
            var owner = template.Owner ?? uid;
            var min = (long)Math.Pow(10, template.MetricDigits - 1);
            var max = (long)Math.Pow(10, template.MetricDigits) - 1;
            var metric = RequestInteger($"process-metric-{index}", nowMs, min, max);
            processEntries.Add($"{processHash}:{template.Kind}:{owner}_{template.A}_{template.B}_{template.C}_{metric}");
        }

        var interfaceId = Hex("interface-id", 3);
        var networkInterfaces =
            $"8,eth0;69699;3;fe80::5054:ff:fe{interfaceId[..2]}:{interfaceId[2..]};"
            + $"fec0::5054:ff:fe{interfaceId[..2]}:{interfaceId[2..]};10.0.2.15,"
            + "dummy0;65731;1;fe80::8c95:a4ff:fe59:322";
        var collectionLatency = RequestInteger("collection-latency", nowMs, 8000, 16000);

        var values = new Dictionary<int, string>(StateGridAppTuring.StableFeatures);
        values[16] = identity.AndroidId;
        values[17] = installContext;
        values[26] = Hex("native-device-id", 16);
        values[34] = $"C:1,T:{nowMs},LT:{collectionLatency}";
        values[125] = string.Join(",", processEntries);
        values[126] = _bootEpochMs.ToString(System.Globalization.CultureInfo.InvariantCulture);
        values[129] = networkInterfaces;
        values[141] = Integer("native-property-141", 1_000_000, 9_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        values[146] = "1,272494655,eth0,10.0.2.15,10.0.2.3";
        values[148] = identity.Oaid;
        return values;
    }

    public Dictionary<int, string> FeatureMap(long nowMs, int fallbackStatusCode, string tokenNonce)
    {
        var identity = Identity();
        var native = NativeFeatureMap(nowMs);
        var stageValues = Enumerable.Range(0, 3)
            .Select(i => RequestInteger($"stage-{i}", nowMs, 1000, 2200))
            .ToList();
        return new Dictionary<int, string>
        {
            [1] = identity.Channel,
            [4] = JavaPerformanceContext(nowMs),
            [205] = native[22],
            [210] = native[34],
            [240] = native[44],
            [250] = native[100],
            [251] = native[101],
            [252] = native[102],
            [253] = native[103],
            [254] = native[104],
            [255] = native[105],
            [256] = native[106],
            [257] = native[107],
            [258] = native[113],
            [259] = native[114],
            [264] = native[24],
            [266] = native[45],
            [267] = native[17],
            [268] = native[115],
            [269] = native[116],
            [270] = native[117],
            [271] = native[46],
            [272] = native[118],
            [273] = "",
            [279] = native[120],
            [280] = native[122],
            [281] = native[126],
            [282] = native[138],
            [284] = native[146],
            [285] = native[149],
            [286] = native[150],
            [287] = native[151],
            [288] = native[152],
            [303] = $"5_1_{fallbackStatusCode}_{string.Join("_", stageValues)}",
            [308] = "1",
            [309] = "",
            [402] = "",
            [406] = "",
            [2001] = native[200],
            [2005] = "0",
            [2013] = StateGridAppTuring.JavaSdkConstants[2013],
            [2016] = StateGridAppTuring.JavaSdkConstants[2016],
            [2017] = StateGridAppTuring.JavaSdkConstants[2017],
            [2018] = Integer("uid", 10000, 19999).ToString(System.Globalization.CultureInfo.InvariantCulture),
            [2019] = native[133],
            [2021] = native[140],
            [2029] = "0",
            [3001] = fallbackStatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [3002] = "1",
            [3004] = tokenNonce,
            [3005] = "1",
        };
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_');
}

internal sealed record StateGridAndroidIdentity(
    string ProfileId, string AndroidId, string Oaid, string WifiMac, string Serial,
    string Brand, string Manufacturer, string Model, string Device, string Product,
    string Board, string Hardware, string Release, int SdkInt, string PackageName, string Channel);

/// <summary>从 StateGridAppTuring 拆出来的常量与模板（避免嵌套类引用过长）。</summary>
internal static class StateGridAppTuringProcessTemplates
{
    public static readonly (int Sign, int Kind, long? Owner, long A, long B, long C, int MetricDigits)[] Entries =
    {
        (-1, 3, 1000, 17, 0, 438, 3),
        (-1, 1, 0, 20, 0, 493, 3),
        (1, 1, 1000, 1864, 1036632, 420, 2),
        (-1, 1, 0, 20, 0, 493, 2),
        (1, 3, 1000, 17, 0, 438, 3),
        (1, 1, null, 19, 0, 292, 6),
        (-1, 1, null, 19, 0, 292, 6),
    };
}

internal static class StateGridAppTuringJavaTables
{
    public const int PerformanceCount = 30;
    public static readonly (int Key, int Reference, bool IsString)[] PerformanceEntries =
    {
        (133, 0, false), (138, 1, false), (140, 0, false), (-17, 0, false), (17, 1, false),
        (145, 0, false), (146, 0, false), (149, 0, false), (22, 1, false), (150, 0, false),
        (151, 0, false), (24, 0, false), (100, 6, false), (101, 114, false), (102, 0, false),
        (103, 0, false), (104, 0, false), (105, 0, false), (106, 3, false), (107, 0, false),
        (44, 0, false), (113, 2, false), (114, 1, false), (115, 1, false), (116, 0, false),
        (117, 0, false), (118, 0, false), (120, 8, false), (122, 0, false), (0, 1, true),
    };
}

internal static class StateGridAppTuringNativeTables
{
    public static readonly (int Key, int Reference)[] PerformanceEntries =
    {
        (21, 1), (7, 0), (10, 3), (14, 0), (33, 0), (11, 0), (24, 0), (12, 0), (23, 0),
        (8, 0), (13, 0), (25, 0), (20, 0), (35, 0), (42, 0), (121, 1), (135, 2), (124, 0),
        (125, 0), (129, 0), (131, 0), (134, 0), (132, 0), (137, 1), (142, 0), (141, 0),
        (9, 16), (15, 0), (16, 0),
    };
}