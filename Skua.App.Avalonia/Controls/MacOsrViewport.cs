#if !IS_WINDOWS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Skua.App.Avalonia.Controls;

/// <summary>
/// High-performance Avalonia OSR viewport for MacFlashHost.
/// Receives incremental dirty-rect BGRA8888 updates over localhost TCP and forwards
/// mouse/keyboard/resize events via a dedicated low-latency channel writer.
/// </summary>
public sealed class MacOsrViewport : Control, IDisposable
{
    private readonly object _bitmapLock = new();
    private WriteableBitmap? _bitmap;
    private int _bitmapWidth;
    private int _bitmapHeight;

    private TcpClient? _client;
    private NetworkStream? _stream;
    private Channel<byte[]>? _outbound;
    private CancellationTokenSource? _attachCts;
    private int _attachedPort;
    private bool _headless;
    private DateTime _lastMouseMoveUtc = DateTime.MinValue;
    private CancellationTokenSource? _resizeDebounceCts;

    public MacOsrViewport()
    {
        Focusable = true;
        ClipToBounds = true;
        SizeChanged += OnViewportSizeChanged;
    }

    public void Attach(int osrPort, bool headless)
    {
        Detach();

        _attachedPort = osrPort;
        _headless = headless;
        if (osrPort <= 0)
            return;

        _attachCts = new CancellationTokenSource();
        CancellationToken ct = _attachCts.Token;
        int targetW = Math.Max(100, (int)Math.Round(Bounds.Width > 0 ? Bounds.Width : 960));
        int targetH = Math.Max(100, (int)Math.Round(Bounds.Height > 0 ? Bounds.Height : 550));

        _ = Task.Run(() => ConnectAndRunAsync(osrPort, targetW, targetH, headless, ct), ct);
    }

    public void SetHeadless(bool headless)
    {
        _headless = headless;
        EnqueueJsonLine(new { type = "headless", enabled = headless });
    }

    public void Detach()
    {
        try
        {
            if (_stream is not null && _client?.Connected == true)
            {
                byte[] stopMsg = Encoding.UTF8.GetBytes("{\"type\":\"control\",\"painting\":false}\n");
                _stream.Write(stopMsg, 0, stopMsg.Length);
                _stream.Flush();
            }
        }
        catch { }

        try { _outbound?.Writer.TryComplete(); } catch { }
        _outbound = null;

        try { _attachCts?.Cancel(); } catch { }
        try { _attachCts?.Dispose(); } catch { }
        _attachCts = null;

        try { _stream?.Dispose(); } catch { }
        _stream = null;
        try { _client?.Close(); _client?.Dispose(); } catch { }
        _client = null;
        _attachedPort = 0;
    }

    private async Task ConnectAndRunAsync(int port, int initW, int initH, bool headless, CancellationToken ct)
    {
        TcpClient? tcp = null;
        for (int attempt = 0; attempt < 60 && !ct.IsCancellationRequested; attempt++)
        {
            try
            {
                tcp = new TcpClient { NoDelay = true, ReceiveBufferSize = 4 * 1024 * 1024, SendBufferSize = 256 * 1024 };
                await tcp.ConnectAsync("127.0.0.1", port, ct).ConfigureAwait(false);
                break;
            }
            catch
            {
                try { tcp?.Dispose(); } catch { }
                tcp = null;
                try { await Task.Delay(200, ct).ConfigureAwait(false); } catch { return; }
            }
        }

        if (tcp is null || !tcp.Connected || ct.IsCancellationRequested)
        {
            try { tcp?.Dispose(); } catch { }
            return;
        }

        _client = tcp;
        NetworkStream stream = tcp.GetStream();
        _stream = stream;

        Channel<byte[]> outbound = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
        _outbound = outbound;

        _ = Task.Run(() => WriteLoopAsync(stream, outbound.Reader, ct), ct);

        EnqueueJsonLine(new
        {
            type = "control",
            painting = !headless,
            headless,
            fps = 30,
            width = initW,
            height = initH
        });

        byte[] header = new byte[28];
        byte[] pixelBuffer = Array.Empty<byte>();

        try
        {
            while (!ct.IsCancellationRequested && tcp.Connected)
            {
                if (!await ReadExactAsync(stream, header, 28, ct).ConfigureAwait(false))
                    break;

                int payloadLen = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
                int fullW = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
                int fullH = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8, 4));
                int dirtyX = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(12, 4));
                int dirtyY = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(16, 4));
                int dirtyW = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(20, 4));
                int dirtyH = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(24, 4));
                int pixelBytes = payloadLen - 24;

                if (pixelBytes <= 0 || fullW <= 0 || fullH <= 0 || dirtyW <= 0 || dirtyH <= 0 || pixelBytes > 64 * 1024 * 1024)
                    break;

                if (pixelBuffer.Length < pixelBytes)
                    pixelBuffer = new byte[pixelBytes];

                if (!await ReadExactAsync(stream, pixelBuffer, pixelBytes, ct).ConfigureAwait(false))
                    break;

                UpdateBitmapRect(fullW, fullH, dirtyX, dirtyY, dirtyW, dirtyH, pixelBuffer, pixelBytes);
            }
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
        }
        catch
        {
        }
    }

    private static async Task WriteLoopAsync(NetworkStream stream, ChannelReader<byte[]> reader, CancellationToken ct)
    {
        try
        {
            await foreach (byte[] packet in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await stream.WriteAsync(packet, ct).ConfigureAwait(false);
            }
        }
        catch { }
    }

    private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buffer, int count, CancellationToken ct)
    {
        int offset = 0;
        while (offset < count)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), ct).ConfigureAwait(false);
            if (read <= 0)
                return false;
            offset += read;
        }
        return true;
    }

    private void UpdateBitmapRect(int fullW, int fullH, int dx, int dy, int dw, int dh, byte[] bgraPixels, int byteCount)
    {
        lock (_bitmapLock)
        {
            if (_bitmap is null || _bitmapWidth != fullW || _bitmapHeight != fullH)
            {
                _bitmap?.Dispose();
                _bitmap = new WriteableBitmap(
                    new PixelSize(fullW, fullH),
                    new Vector(96, 96),
                    PixelFormat.Bgra8888,
                    AlphaFormat.Premul);
                _bitmapWidth = fullW;
                _bitmapHeight = fullH;
            }

            using ILockedFramebuffer fb = _bitmap.Lock();
            int srcStride = dw * 4;
            if (dx == 0 && dy == 0 && dw == fullW && dh == fullH && fb.RowBytes == srcStride)
            {
                int copyLen = Math.Min(byteCount, fb.RowBytes * fullH);
                Marshal.Copy(bgraPixels, 0, fb.Address, copyLen);
            }
            else
            {
                int maxRows = Math.Min(dh, fullH - dy);
                int rowCopy = Math.Min(srcStride, Math.Max(0, (fullW - dx) * 4));
                int dstXBytes = dx * 4;
                for (int row = 0; row < maxRows; row++)
                {
                    int srcOffset = row * srcStride;
                    if (srcOffset + rowCopy > byteCount) break;
                    IntPtr dstPtr = fb.Address + (dy + row) * fb.RowBytes + dstXBytes;
                    Marshal.Copy(bgraPixels, srcOffset, dstPtr, rowCopy);
                }
            }
        }

        Dispatcher.UIThread.Post(InvalidateVisual, DispatcherPriority.Render);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(20, 20, 20)), new Rect(Bounds.Size));
        lock (_bitmapLock)
        {
            if (_bitmap is not null && Bounds.Width > 0 && Bounds.Height > 0)
            {
                context.DrawImage(_bitmap, new Rect(0, 0, _bitmapWidth, _bitmapHeight), new Rect(Bounds.Size));
            }
        }
    }

    private void OnViewportSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (_attachedPort <= 0 || e.NewSize.Width < 50 || e.NewSize.Height < 50)
            return;

        _resizeDebounceCts?.Cancel();
        _resizeDebounceCts = new CancellationTokenSource();
        CancellationToken ct = _resizeDebounceCts.Token;
        int w = (int)Math.Round(e.NewSize.Width);
        int h = (int)Math.Round(e.NewSize.Height);

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(60, ct).ConfigureAwait(false);
                EnqueueJsonLine(new { type = "resize", width = w, height = h });
            }
            catch { }
        }, ct);
    }

    private (int x, int y) MapPoint(Point p)
    {
        if (_bitmapWidth > 0 && _bitmapHeight > 0 && Bounds.Width > 0 && Bounds.Height > 0)
        {
            int x = (int)Math.Round(p.X * _bitmapWidth / Bounds.Width);
            int y = (int)Math.Round(p.Y * _bitmapHeight / Bounds.Height);
            return (Math.Clamp(x, 0, _bitmapWidth - 1), Math.Clamp(y, 0, _bitmapHeight - 1));
        }
        return ((int)Math.Round(p.X), (int)Math.Round(p.Y));
    }

    private static string MapButton(PointerUpdateKind kind) => kind switch
    {
        PointerUpdateKind.RightButtonPressed or PointerUpdateKind.RightButtonReleased => "right",
        PointerUpdateKind.MiddleButtonPressed or PointerUpdateKind.MiddleButtonReleased => "middle",
        _ => "left"
    };

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var pt = e.GetCurrentPoint(this);
        var (x, y) = MapPoint(pt.Position);
        EnqueueJsonLine(new
        {
            type = "input",
            @event = new
            {
                type = "mouseDown",
                x,
                y,
                button = MapButton(pt.Properties.PointerUpdateKind),
                clickCount = e.ClickCount,
                modifiers = GetModifiers(e.KeyModifiers)
            }
        });
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pt = e.GetCurrentPoint(this);
        var (x, y) = MapPoint(pt.Position);
        EnqueueJsonLine(new
        {
            type = "input",
            @event = new
            {
                type = "mouseUp",
                x,
                y,
                button = MapButton(pt.Properties.PointerUpdateKind),
                clickCount = 1,
                modifiers = GetModifiers(e.KeyModifiers)
            }
        });
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        DateTime now = DateTime.UtcNow;
        if ((now - _lastMouseMoveUtc).TotalMilliseconds < 12)
            return;
        _lastMouseMoveUtc = now;

        var (x, y) = MapPoint(e.GetPosition(this));
        EnqueueJsonLine(new
        {
            type = "input",
            @event = new
            {
                type = "mouseMove",
                x,
                y,
                modifiers = GetModifiers(e.KeyModifiers)
            }
        });
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var (x, y) = MapPoint(e.GetPosition(this));
        EnqueueJsonLine(new
        {
            type = "input",
            @event = new
            {
                type = "mouseWheel",
                x,
                y,
                deltaX = (int)Math.Round(e.Delta.X * 60),
                deltaY = (int)Math.Round(e.Delta.Y * 60)
            }
        });
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        string? code = MapKeyCode(e.Key);
        if (code is not null)
        {
            EnqueueJsonLine(new
            {
                type = "input",
                @event = new
                {
                    type = "keyDown",
                    keyCode = code,
                    modifiers = GetModifiers(e.KeyModifiers)
                }
            });
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        string? code = MapKeyCode(e.Key);
        if (code is not null)
        {
            EnqueueJsonLine(new
            {
                type = "input",
                @event = new
                {
                    type = "keyUp",
                    keyCode = code,
                    modifiers = GetModifiers(e.KeyModifiers)
                }
            });
        }
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (string.IsNullOrEmpty(e.Text))
            return;

        foreach (char ch in e.Text)
        {
            if (char.IsControl(ch)) continue;
            EnqueueJsonLine(new
            {
                type = "input",
                @event = new
                {
                    type = "char",
                    keyCode = ch.ToString()
                }
            });
        }
        e.Handled = true;
    }

    private static string[] GetModifiers(KeyModifiers mods)
    {
        var list = new List<string>(4);
        if (mods.HasFlag(KeyModifiers.Shift)) list.Add("shift");
        if (mods.HasFlag(KeyModifiers.Control)) list.Add("control");
        if (mods.HasFlag(KeyModifiers.Alt)) list.Add("alt");
        if (mods.HasFlag(KeyModifiers.Meta)) list.Add("meta");
        return list.ToArray();
    }

    private static string? MapKeyCode(Key key)
    {
        if (key is >= Key.A and <= Key.Z)
            return key.ToString();
        if (key is >= Key.D0 and <= Key.D9)
            return ((char)('0' + (key - Key.D0))).ToString();
        if (key is >= Key.NumPad0 and <= Key.NumPad9)
            return ((char)('0' + (key - Key.NumPad0))).ToString();
        if (key is >= Key.F1 and <= Key.F12)
            return key.ToString();

        return key switch
        {
            Key.Enter => "Enter",
            Key.Back => "Backspace",
            Key.Tab => "Tab",
            Key.Escape => "Escape",
            Key.Space => "Space",
            Key.Delete => "Delete",
            Key.Left => "Left",
            Key.Right => "Right",
            Key.Up => "Up",
            Key.Down => "Down",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.OemMinus => "-",
            Key.OemPlus => "=",
            Key.OemPeriod => ".",
            Key.OemComma => ",",
            Key.OemQuestion => "/",
            Key.OemSemicolon => ";",
            Key.OemQuotes => "'",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemPipe => "\\",
            Key.OemTilde => "`",
            _ => null
        };
    }

    private void EnqueueJsonLine(object obj)
    {
        Channel<byte[]>? ch = _outbound;
        if (ch is null)
            return;

        byte[] data = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(obj) + "\n");
        ch.Writer.TryWrite(data);
    }

    public void Dispose()
    {
        Detach();
        lock (_bitmapLock)
        {
            _bitmap?.Dispose();
            _bitmap = null;
        }
    }
}
#endif
