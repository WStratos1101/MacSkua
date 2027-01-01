// © 2026 Wstratos & Nguyen Gia Bao. All rights reserved.
#if !IS_WINDOWS
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Skua.App.Avalonia.Controls;

/// <summary>
/// True single-window macOS zero-copy Metal IOSurface viewport hosted inside MacTabbedHostWindow.
/// Uses a pass-through NSView subclass (hitTest: -> nil) backed by a CALayer whose contents are
/// updated directly from IOSurfaceLookup(surfaceId) on each frameReady signal from MacSkuaPlayer.
/// All mouse, wheel, keyboard, and IME events remain in Avalonia's ViewportContainer for 1:1
/// coordinate fidelity and native menu/dialog/hotkey compatibility.
/// </summary>
public sealed class MacGameSurfaceHost : NativeControlHost
{
    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjC_GetClass(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_allocateClassPair")]
    private static extern IntPtr ObjC_AllocateClassPair(IntPtr superclass, string name, nuint extraBytes);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_registerClassPair")]
    private static extern void ObjC_RegisterClassPair(IntPtr cls);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "class_addMethod")]
    private static extern bool ObjC_ClassAddMethod(IntPtr cls, IntPtr sel, IntPtr imp, string types);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static extern IntPtr ObjC_RegisterName(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr ObjC_MsgSend(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjC_MsgSend_Void(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjC_MsgSend_Bool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjC_MsgSend_Ptr(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern void ObjC_MsgSend_Double(IntPtr receiver, IntPtr selector, double arg);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr ObjC_MsgSend_Utf8(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string arg);

    [DllImport("/System/Library/Frameworks/IOSurface.framework/IOSurface")]
    private static extern IntPtr IOSurfaceLookup(uint csid);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern void CFRelease(IntPtr cf);

    [StructLayout(LayoutKind.Sequential)]
    private struct NSPoint
    {
        public double X;
        public double Y;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr HitTestDelegate(IntPtr self, IntPtr cmd, NSPoint point);

    // Keep delegate rooted for the process lifetime so native ObjC IMP pointer never gets GC'd.
    private static readonly HitTestDelegate PassThroughHitTest = static (_, _, _) => IntPtr.Zero;
    private static readonly object ClassInitLock = new();
    private static IntPtr _surfaceViewClass;

    private static IntPtr _selAlloc;
    private static IntPtr _selInit;
    private static IntPtr _selRelease;
    private static IntPtr _selSetWantsLayer;
    private static IntPtr _selLayer;
    private static IntPtr _selSetContents;
    private static IntPtr _selSetContentsGravity;
    private static IntPtr _selSetContentsScale;
    private static IntPtr _selSetOpaque;
    private static IntPtr _selBegin;
    private static IntPtr _selCommit;
    private static IntPtr _selSetDisableActions;
    private static IntPtr _selStringWithUtf8;
    private static IntPtr _clsCaTransaction;
    private static IntPtr _clsNsString;
    private static IntPtr _gravityResizeStr;

    private IntPtr _nsView;
    private IntPtr _caLayer;
    private readonly Dictionary<uint, IntPtr> _surfaceCache = new();
    private uint _lastPresentedId;
    private double _lastScaleFactor;
    private int _pendingSurfaceId;
    private double _pendingScale = 2.0;
    private int _presentScheduled;
    private int _layoutRefreshScheduled;

    protected override void OnPropertyChanged(global::Avalonia.AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (OperatingSystem.IsMacOS() && (change.Property == IsVisibleProperty || change.Property == BoundsProperty))
        {
            ForceRefreshNativeLayout();
        }
    }

    /// <summary>
    /// Forces Avalonia.Native's NativeControlHost to re-sync the backing NSView frame with
    /// ViewportContainer after visibility toggles, SKADI dock changes, or macOS Full Screen transitions.
    /// </summary>
    public void ForceRefreshNativeLayout()
    {
        if (!OperatingSystem.IsMacOS() || _nsView == IntPtr.Zero)
            return;
        if (System.Threading.Interlocked.Exchange(ref _layoutRefreshScheduled, 1) != 0)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            System.Threading.Interlocked.Exchange(ref _layoutRefreshScheduled, 0);
            try
            {
                InvalidateArrange();
                InvalidateVisual();
                TryUpdateNativeControlPosition();
            }
            catch { }
        }, DispatcherPriority.Render);
    }

    private static void EnsureObjCInitialized()
    {
        if (_surfaceViewClass != IntPtr.Zero)
            return;

        lock (ClassInitLock)
        {
            if (_surfaceViewClass != IntPtr.Zero)
                return;

            _selAlloc = ObjC_RegisterName("alloc");
            _selInit = ObjC_RegisterName("init");
            _selRelease = ObjC_RegisterName("release");
            _selSetWantsLayer = ObjC_RegisterName("setWantsLayer:");
            _selLayer = ObjC_RegisterName("layer");
            _selSetContents = ObjC_RegisterName("setContents:");
            _selSetContentsGravity = ObjC_RegisterName("setContentsGravity:");
            _selSetContentsScale = ObjC_RegisterName("setContentsScale:");
            _selSetOpaque = ObjC_RegisterName("setOpaque:");
            _selBegin = ObjC_RegisterName("begin");
            _selCommit = ObjC_RegisterName("commit");
            _selSetDisableActions = ObjC_RegisterName("setDisableActions:");
            _selStringWithUtf8 = ObjC_RegisterName("stringWithUTF8String:");
            _clsCaTransaction = ObjC_GetClass("CATransaction");
            _clsNsString = ObjC_GetClass("NSString");

            IntPtr existing = ObjC_GetClass("MacSkuaSurfaceView");
            if (existing != IntPtr.Zero)
            {
                _surfaceViewClass = existing;
            }
            else
            {
                IntPtr nsViewCls = ObjC_GetClass("NSView");
                IntPtr pair = ObjC_AllocateClassPair(nsViewCls, "MacSkuaSurfaceView", 0);
                if (pair != IntPtr.Zero)
                {
                    IntPtr imp = Marshal.GetFunctionPointerForDelegate(PassThroughHitTest);
                    ObjC_ClassAddMethod(pair, ObjC_RegisterName("hitTest:"), imp, "@@:{CGPoint=dd}");
                    ObjC_RegisterClassPair(pair);
                    _surfaceViewClass = pair;
                }
                else
                {
                    _surfaceViewClass = nsViewCls;
                }
            }

            if (_clsNsString != IntPtr.Zero)
            {
                IntPtr s = ObjC_MsgSend_Utf8(_clsNsString, _selStringWithUtf8, "resize");
                if (s != IntPtr.Zero)
                    _gravityResizeStr = ObjC_MsgSend(s, ObjC_RegisterName("retain"));
            }
        }
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (!OperatingSystem.IsMacOS())
            return base.CreateNativeControlCore(parent);

        EnsureObjCInitialized();
        IntPtr view = ObjC_MsgSend(ObjC_MsgSend(_surfaceViewClass, _selAlloc), _selInit);
        if (view != IntPtr.Zero)
        {
            ObjC_MsgSend_Bool(view, _selSetWantsLayer, true);
            IntPtr layer = ObjC_MsgSend(view, _selLayer);
            if (layer != IntPtr.Zero)
            {
                ObjC_MsgSend_Bool(layer, _selSetOpaque, true);
                if (_gravityResizeStr != IntPtr.Zero)
                    ObjC_MsgSend_Ptr(layer, _selSetContentsGravity, _gravityResizeStr);
            }
            _nsView = view;
            _caLayer = layer;
            return new PlatformHandle(_nsView, "NSView");
        }

        return base.CreateNativeControlCore(parent);
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        ClearCacheAndLayer();
        if (_nsView != IntPtr.Zero)
        {
            try { ObjC_MsgSend_Void(_nsView, _selRelease); } catch { }
            _nsView = IntPtr.Zero;
            _caLayer = IntPtr.Zero;
        }
        base.DestroyNativeControlCore(control);
    }

    public void PresentSurface(uint surfaceId, double scaleFactor)
    {
        if (!OperatingSystem.IsMacOS() || surfaceId == 0)
            return;

        // Always keep only the latest surfaceId (coalesces back-to-back frames with zero UI backlog).
        System.Threading.Volatile.Write(ref _pendingScale, scaleFactor);
        System.Threading.Interlocked.Exchange(ref _pendingSurfaceId, unchecked((int)surfaceId));

        if (!Dispatcher.UIThread.CheckAccess())
        {
            if (System.Threading.Interlocked.Exchange(ref _presentScheduled, 1) == 0)
            {
                Dispatcher.UIThread.Post(FlushPendingSurfaceOnUiThread, DispatcherPriority.Render);
            }
            return;
        }

        FlushPendingSurfaceOnUiThread();
    }

    private void FlushPendingSurfaceOnUiThread()
    {
        System.Threading.Interlocked.Exchange(ref _presentScheduled, 0);
        uint surfaceId = unchecked((uint)System.Threading.Interlocked.Exchange(ref _pendingSurfaceId, 0));
        if (surfaceId == 0)
            return;
        double scaleFactor = System.Threading.Volatile.Read(ref _pendingScale);

        if (_nsView == IntPtr.Zero)
            return;

        if (_caLayer == IntPtr.Zero)
            _caLayer = ObjC_MsgSend(_nsView, _selLayer);
        if (_caLayer == IntPtr.Zero)
            return;

        if (!_surfaceCache.TryGetValue(surfaceId, out IntPtr ioSurface) || ioSurface == IntPtr.Zero)
        {
            ioSurface = IOSurfaceLookup(surfaceId);
            if (ioSurface == IntPtr.Zero)
                return;

            // Keep cache tiny (3 triple-buffer surfaces per active tab, max 9 across resizes).
            if (_surfaceCache.Count >= 9)
            {
                foreach (IntPtr old in _surfaceCache.Values)
                {
                    if (old != IntPtr.Zero)
                        CFRelease(old);
                }
                _surfaceCache.Clear();
            }
            _surfaceCache[surfaceId] = ioSurface;
        }

        ObjC_MsgSend_Void(_clsCaTransaction, _selBegin);
        ObjC_MsgSend_Bool(_clsCaTransaction, _selSetDisableActions, true);
        if (scaleFactor >= 1.0 && scaleFactor <= 4.0 && Math.Abs(scaleFactor - _lastScaleFactor) > 0.001)
        {
            ObjC_MsgSend_Double(_caLayer, _selSetContentsScale, scaleFactor);
            _lastScaleFactor = scaleFactor;
        }
        if (_lastPresentedId == surfaceId)
            ObjC_MsgSend_Ptr(_caLayer, _selSetContents, IntPtr.Zero);
        ObjC_MsgSend_Ptr(_caLayer, _selSetContents, ioSurface);
        ObjC_MsgSend_Void(_clsCaTransaction, _selCommit);
        _lastPresentedId = surfaceId;
    }

    /// <summary>
    /// Discards any queued frame from the previous tab without blanking the visible CALayer,
    /// avoiding a ~200ms black flash when switching between two loaded tabs.
    /// </summary>
    public void PrepareTabSwitch()
    {
        System.Threading.Interlocked.Exchange(ref _pendingSurfaceId, 0);
        _lastPresentedId = 0;
        _lastScaleFactor = 0;
    }

    public void ClearSurface()
    {
        System.Threading.Interlocked.Exchange(ref _pendingSurfaceId, 0);
        if (!OperatingSystem.IsMacOS())
            return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(ClearSurface, DispatcherPriority.Render);
            return;
        }
        ClearCacheAndLayer();
    }

    private void ClearCacheAndLayer()
    {
        System.Threading.Interlocked.Exchange(ref _pendingSurfaceId, 0);
        System.Threading.Interlocked.Exchange(ref _presentScheduled, 0);
        if (_caLayer != IntPtr.Zero)
        {
            try
            {
                ObjC_MsgSend_Void(_clsCaTransaction, _selBegin);
                ObjC_MsgSend_Bool(_clsCaTransaction, _selSetDisableActions, true);
                ObjC_MsgSend_Ptr(_caLayer, _selSetContents, IntPtr.Zero);
                ObjC_MsgSend_Void(_clsCaTransaction, _selCommit);
            }
            catch { }
        }
        _lastPresentedId = 0;
        _lastScaleFactor = 0;
        foreach (IntPtr surf in _surfaceCache.Values)
        {
            if (surf != IntPtr.Zero)
            {
                try { CFRelease(surf); } catch { }
            }
        }
        _surfaceCache.Clear();
    }
}
#endif
