// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MiHomeHub.Services.ThirdParty.Roborock;

/// <summary>
/// 极简 MQTT 5 客户端（TLS）：只实现石头洗地机（A01）用得到的几件事——
/// 用账号密码连上、订阅设备主题、发二进制载荷（QoS 0）、收二进制载荷、空闲 ping。
/// <para>
/// 对齐 python-roborock 的 aiomqtt 用法：协议版本 5、clean start、keepalive 60 秒、
/// 不带 session expiry。CONNECT / SUBSCRIBE / PUBLISH 的 MQTT 5 属性段都写长度 0。
/// </para>
/// </summary>
internal sealed class RoborockMqttConnection : IDisposable
{
    private const int KeepAliveSeconds = 60;
    private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan SubscribeTimeout = TimeSpan.FromSeconds(10);

    private readonly TcpClient _tcp;
    private readonly Stream _stream;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<bool>> _subAcks = new();
    private readonly Task _readLoop;
    private readonly Task _pingLoop;
    private int _nextPacketId;
    private volatile bool _closed;
    private int _closedRaised;

    /// <summary>收到设备上行：主题名 + MQTT 载荷（未解密的 A01 帧字节）。在读取循环线程触发。</summary>
    public event Action<string, byte[]>? MessageReceived;

    /// <summary>连接断开（服务端断、读写出错或本地 Dispose），只触发一次。</summary>
    public event Action? Closed;

    public bool IsConnected => !_closed;

    private RoborockMqttConnection(TcpClient tcp, Stream stream)
    {
        _tcp = tcp;
        _stream = stream;
        _readLoop = Task.Run(ReadLoopAsync);
        _pingLoop = Task.Run(PingLoopAsync);
    }

    /// <summary>连接石头 MQTT 并完成 CONNECT / CONNACK 握手。</summary>
    public static async Task<RoborockMqttConnection> ConnectAsync(
        string host, int port, bool tls, string username, string password, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        var tcp = new TcpClient { NoDelay = true };
        try
        {
            await tcp.ConnectAsync(host, port, timeoutCts.Token).ConfigureAwait(false);
            Stream stream = tcp.GetStream();
            if (tls)
            {
                var ssl = new SslStream(stream, leaveInnerStreamOpen: false);
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = host,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                }, timeoutCts.Token).ConfigureAwait(false);
                stream = ssl;
            }

            var clientId = "mihomehub-" + RoborockCloudClient.NewClientId();
            var body = BuildConnectBody(clientId, username, password);
            await WritePacketAsync(stream, 0x10, body, timeoutCts.Token).ConfigureAwait(false);

            var (header, payload) = await ReadPacketAsync(stream, timeoutCts.Token).ConfigureAwait(false);
            if ((header >> 4) != 2 || payload.Length < 2)
                throw new InvalidOperationException("石头 MQTT 握手无响应");
            var reason = payload[1];
            if (reason != 0)
                throw new InvalidOperationException($"石头 MQTT 拒绝连接（原因码 {reason}）");

            // 握手要在启动读取循环之前完成：构造里直接跑循环，CONNACK 已经读掉了
            return new RoborockMqttConnection(tcp, stream);
        }
        catch
        {
            tcp.Dispose();
            throw;
        }
    }

    /// <summary>订阅一个设备上行主题（QoS 0），等 SUBACK 再返回。</summary>
    public async Task SubscribeAsync(string topic, CancellationToken ct)
    {
        var packetId = NextPacketId();
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _subAcks[packetId] = tcs;
        try
        {
            var body = new ByteWriter();
            body.WriteUInt16(packetId);
            body.WriteByte(0);            // MQTT 5 属性长度 0
            body.WriteUtf8(topic);
            body.WriteByte(0);            // 订阅选项：QoS 0
            await SendAsync(0x82, body.ToArray(), ct).ConfigureAwait(false);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
            timeout.CancelAfter(SubscribeTimeout);
            var done = await Task.WhenAny(tcs.Task, Task.Delay(Timeout.Infinite, timeout.Token)).ConfigureAwait(false);
            if (done != tcs.Task) throw new TimeoutException("石头 MQTT 订阅超时");
            if (!await tcs.Task.ConfigureAwait(false))
                throw new InvalidOperationException("石头 MQTT 订阅被拒绝");
        }
        finally
        {
            _subAcks.TryRemove(packetId, out _);
        }
    }

    /// <summary>发一条二进制 PUBLISH（QoS 0）。</summary>
    public async Task PublishAsync(string topic, byte[] payload, CancellationToken ct)
    {
        var body = new ByteWriter();
        body.WriteUtf8(topic);
        body.WriteByte(0);                // MQTT 5 属性长度 0
        body.WriteBytes(payload);
        await SendAsync(0x30, body.ToArray(), ct).ConfigureAwait(false);
    }

    private int NextPacketId()
    {
        var id = Interlocked.Increment(ref _nextPacketId) & 0xFFFF;
        return id == 0 ? NextPacketId() : id;
    }

    private async Task SendAsync(byte header, byte[] body, CancellationToken ct)
    {
        if (_closed) throw new InvalidOperationException("石头 MQTT 连接已断开");
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await WritePacketAsync(_stream, header, body, ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var (header, payload) = await ReadPacketAsync(_stream, _cts.Token).ConfigureAwait(false);
                var type = header >> 4;
                switch (type)
                {
                    case 3: // PUBLISH
                        HandlePublish(header, payload);
                        break;
                    case 9: // SUBACK
                        if (payload.Length >= 3)
                        {
                            var packetId = (payload[0] << 8) | payload[1];
                            var pos = 2;
                            SkipVarInt(payload, ref pos);      // 属性
                            var ok = pos >= payload.Length || payload[pos] != 0x80;
                            if (_subAcks.TryRemove(packetId, out var tcs)) tcs.TrySetResult(ok);
                        }
                        break;
                    case 13: // PINGRESP
                        break;
                    case 14: // DISCONNECT
                        return;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException
                                       or SocketException or InvalidOperationException)
        {
            /* 对端断开 / 本地关闭：统一走收尾，由 Closed 通知上层重连 */
        }
        finally
        {
            MarkClosed();
        }
    }

    private void HandlePublish(byte header, byte[] body)
    {
        var qos = (header >> 1) & 0x03;
        var pos = 0;
        if (body.Length < 2) return;
        var topicLen = (body[0] << 8) | body[1];
        pos = 2;
        if (body.Length < pos + topicLen) return;
        var topic = Encoding.UTF8.GetString(body, pos, topicLen);
        pos += topicLen;

        var packetId = 0;
        if (qos > 0 && body.Length >= pos + 2)
        {
            packetId = (body[pos] << 8) | body[pos + 1];
            pos += 2;
        }
        SkipVarInt(body, ref pos);   // MQTT 5 属性
        if (pos > body.Length) return;
        var payload = new byte[body.Length - pos];
        Buffer.BlockCopy(body, pos, payload, 0, payload.Length);

        if (qos == 1 && packetId != 0)
        {
            // QoS 1 回 PUBACK（v5 只带 packet id 也合法）
            _ = SendAsync(0x40, new[] { (byte)(packetId >> 8), (byte)(packetId & 0xFF) }, _cts.Token);
        }
        MessageReceived?.Invoke(topic, payload);
    }

    private async Task PingLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                await Task.Delay(PingInterval, _cts.Token).ConfigureAwait(false);
                await SendAsync(0xC0, Array.Empty<byte>(), _cts.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException
                                       or IOException or SocketException or InvalidOperationException)
        {
            /* 连接已断开或正在关闭：读取循环会负责收尾 */
        }
    }

    private void MarkClosed()
    {
        _closed = true;
        foreach (var pending in _subAcks.Values) pending.TrySetResult(false);
        _subAcks.Clear();
        if (Interlocked.Exchange(ref _closedRaised, 1) == 0)
        {
            try { Closed?.Invoke(); }
            catch
            {
                /* 订阅方自己吞错：收尾阶段不能因为回调抛异常漏掉资源释放 */
            }
        }
    }

    private static byte[] BuildConnectBody(string clientId, string username, string password)
    {
        var body = new ByteWriter();
        body.WriteUtf8("MQTT");
        body.WriteByte(5);                                  // 协议版本 5
        body.WriteByte(0xC2);                               // clean start + username + password
        body.WriteUInt16(KeepAliveSeconds);
        body.WriteByte(0);                                  // 属性长度 0
        body.WriteUtf8(clientId);
        body.WriteUtf8(username);
        body.WriteUtf8(password);
        return body.ToArray();
    }

    private static async Task WritePacketAsync(Stream stream, byte header, byte[] body, CancellationToken ct)
    {
        var remaining = new ByteWriter();
        remaining.WriteVarInt(body.Length);
        var rem = remaining.ToArray();
        var packet = new byte[1 + rem.Length + body.Length];
        packet[0] = header;
        Buffer.BlockCopy(rem, 0, packet, 1, rem.Length);
        Buffer.BlockCopy(body, 0, packet, 1 + rem.Length, body.Length);
        await stream.WriteAsync(packet, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task<(byte Header, byte[] Body)> ReadPacketAsync(Stream stream, CancellationToken ct)
    {
        var head = new byte[1];
        await ReadExactlyAsync(stream, head, ct).ConfigureAwait(false);

        var multiplier = 1;
        var length = 0;
        for (var i = 0; i < 4; i++)
        {
            var b = new byte[1];
            await ReadExactlyAsync(stream, b, ct).ConfigureAwait(false);
            length += (b[0] & 0x7F) * multiplier;
            if ((b[0] & 0x80) == 0) break;
            multiplier *= 128;
        }

        var body = new byte[length];
        if (length > 0) await ReadExactlyAsync(stream, body, ct).ConfigureAwait(false);
        return (head[0], body);
    }

    private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), ct).ConfigureAwait(false);
            if (n <= 0) throw new IOException("石头 MQTT 连接已关闭");
            read += n;
        }
    }

    private static void SkipVarInt(byte[] buffer, ref int pos)
    {
        for (var i = 0; i < 4 && pos < buffer.Length; i++)
        {
            var b = buffer[pos++];
            if ((b & 0x80) == 0) break;
        }
    }

    public void Dispose()
    {
        if (_cts.IsCancellationRequested) return;
        _cts.Cancel();
        MarkClosed();
        try { _stream.Dispose(); }
        catch
        {
            /* 关闭流失败不影响后续释放 */
        }
        try { _tcp.Dispose(); }
        catch
        {
            /* 同上 */
        }
        _cts.Dispose();
    }

    /// <summary>小端序写入辅助：MQTT 的整数和字符串都是网络字节序。</summary>
    private sealed class ByteWriter
    {
        private readonly MemoryStream _buffer = new();

        public void WriteByte(byte value) => _buffer.WriteByte(value);

        public void WriteUInt16(int value)
        {
            _buffer.WriteByte((byte)(value >> 8));
            _buffer.WriteByte((byte)(value & 0xFF));
        }

        public void WriteVarInt(int value)
        {
            do
            {
                var digit = (byte)(value % 128);
                value /= 128;
                if (value > 0) digit |= 0x80;
                _buffer.WriteByte(digit);
            } while (value > 0);
        }

        public void WriteUtf8(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            WriteUInt16(bytes.Length);
            _buffer.Write(bytes, 0, bytes.Length);
        }

        public void WriteBytes(byte[] bytes) => _buffer.Write(bytes, 0, bytes.Length);

        public byte[] ToArray() => _buffer.ToArray();
    }
}