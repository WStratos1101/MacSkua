// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
#if !IS_WINDOWS
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Services;

public sealed class PersistentBackendClient : IDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _port;
    private string? _authToken;
    private TcpClient? _client;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private bool _disposed;

    public PersistentBackendClient(int port = 0, string? authToken = null)
    {
        _port = port;
        _authToken = authToken;
    }

    public string? AuthToken
    {
        get => Volatile.Read(ref _authToken);
        set
        {
            string? prev = Interlocked.Exchange(ref _authToken, value);
            if (!string.Equals(prev, value, StringComparison.Ordinal))
                ResetConnectionUnsafe();
        }
    }

    public int Port
    {
        get => Volatile.Read(ref _port);
        set
        {
            int prev = Interlocked.Exchange(ref _port, value);
            if (prev != value)
                ResetConnectionUnsafe();
        }
    }

    public async Task<string?> SendAsync(object payload, int timeoutMs = 2000)
    {
        int port = Volatile.Read(ref _port);
        if (_disposed || port <= 0)
            return null;

        string json = JsonSerializer.Serialize(payload);
        using CancellationTokenSource cts = new(timeoutMs);

        try
        {
            await _gate.WaitAsync(cts.Token).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }

        try
        {
            if (_disposed)
                return null;

            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    if (_client is null || !_client.Connected || _writer is null || _reader is null)
                    {
                        ResetConnectionUnsafe();
                        TcpClient tcp = new() { NoDelay = true };
                        await tcp.ConnectAsync(IPAddress.Loopback, port, cts.Token).ConfigureAwait(false);
                        NetworkStream ns = tcp.GetStream();
                        _client = tcp;
                        _writer = new StreamWriter(ns, Utf8NoBom, bufferSize: 4096, leaveOpen: true) { AutoFlush = true };
                        _reader = new StreamReader(ns, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 8192, leaveOpen: true);

                        string? token = Volatile.Read(ref _authToken);
                        if (!string.IsNullOrEmpty(token))
                        {
                            string authLine = JsonSerializer.Serialize(new { cmd = "auth", token });
                            await _writer.WriteLineAsync(authLine.AsMemory(), cts.Token).ConfigureAwait(false);
                            string? authReply = await _reader.ReadLineAsync(cts.Token).ConfigureAwait(false);
                            if (authReply is null || !authReply.Contains("\"ok\":true", StringComparison.Ordinal))
                                throw new UnauthorizedAccessException("Backend IPC authentication failed.");
                        }
                    }

                    await _writer.WriteLineAsync(json.AsMemory(), cts.Token).ConfigureAwait(false);
                    string? reply = await _reader.ReadLineAsync(cts.Token).ConfigureAwait(false);
                    if (reply is not null)
                        return reply;

                    ResetConnectionUnsafe();
                }
                catch
                {
                    ResetConnectionUnsafe();
                    if (attempt == 1 || cts.IsCancellationRequested)
                        return null;
                }
            }

            return null;
        }
        finally
        {
            try { _gate.Release(); } catch { }
        }
    }

    private void ResetConnectionUnsafe()
    {
        try { _writer?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }
        try { _client?.Close(); _client?.Dispose(); } catch { }
        _writer = null;
        _reader = null;
        _client = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ResetConnectionUnsafe();
    }
}
#endif
