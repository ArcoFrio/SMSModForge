using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace SMSModForge.Rendering.Gpu;

/// <summary>
/// A picture on the card that the editor's window shows as it is (after 1.10.1, the author: "what's so different
/// between full screen and normal previews that I get such an FPS drop on full screen, even with a powerful GPU?").
/// The window (WPF) draws with Direct3D 9 and takes a card's picture only as a Direct3D 9 surface
/// (<see cref="System.Windows.Interop.D3DImage"/>); the previews draw with Direct3D 11. So the picture is made on the
/// previews' device, shareable, and opened by a small Direct3D 9Ex device on the same card: one picture both see.
/// Without it each look was brought back to the processor, copied into a bitmap and sent up to the card again by the
/// window - about 15 MB each way at 2560x1440.
/// <para/>
/// Direct3D 9 is reached through its own COM interfaces (d3d9.dll is part of every Windows, so nothing is added to the
/// editor): the few calls this needs, by their place in each interface's table.
/// </summary>
internal sealed unsafe class GpuSharedPicture : IDisposable
{
    public int Width { get; }
    public int Height { get; }

    /// <summary>The picture on the previews' device: what the look is drawn into.</summary>
    public ID3D11Texture2D Texture { get; }

    public ID3D11RenderTargetView Target { get; }

    /// <summary>The same picture as Direct3D 9 sees it, an IDirect3DSurface9 - for the window's
    /// <see cref="System.Windows.Interop.D3DImage"/>.</summary>
    public IntPtr Surface9 { get; private set; }

    private IntPtr _texture9;

    private GpuSharedPicture(int w, int h, ID3D11Texture2D texture, ID3D11RenderTargetView target, IntPtr texture9, IntPtr surface9)
    {
        Width = w; Height = h; Texture = texture; Target = target; _texture9 = texture9; Surface9 = surface9;
    }

    /// <summary>A picture of <paramref name="w"/> x <paramref name="h"/> on <paramref name="gpu"/>'s card that the
    /// window can show, or null with <paramref name="why"/> (no Direct3D 9Ex, the card not one Direct3D 9 sees, a
    /// picture it would not open): the previews then hand their pictures over as before.</summary>
    public static GpuSharedPicture? TryCreate(GpuDevice gpu, int w, int h, out string? why)
    {
        IntPtr device9 = Device9For(gpu, out why);
        if (device9 == IntPtr.Zero) return null;
        ID3D11Texture2D? texture = null;
        ID3D11RenderTargetView? target = null;
        IntPtr texture9 = IntPtr.Zero, surface9 = IntPtr.Zero;
        bool made = false;
        try
        {
            // B8G8R8A8: the only kind of picture the window takes (Direct3D 9's A8R8G8B8, the same bytes).
            texture = gpu.Device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1,
                                                                          BindFlags.RenderTarget | BindFlags.ShaderResource, ResourceUsage.Default,
                                                                          CpuAccessFlags.None, 1, 0, ResourceOptionFlags.Shared));
            target = gpu.Device.CreateRenderTargetView(texture);
            IntPtr handle;
            using (var resource = texture.QueryInterface<IDXGIResource>()) handle = resource.SharedHandle;
            // IDirect3DDevice9::CreateTexture(w, h, 1 level, D3DUSAGE_RENDERTARGET, D3DFMT_A8R8G8B8, D3DPOOL_DEFAULT,
            // the texture, the shared handle): with a handle given, it opens that picture rather than making one.
            int hr = ((delegate* unmanaged<IntPtr, uint, uint, uint, uint, int, int, IntPtr*, IntPtr*, int>)Table(device9)[23])(
                device9, (uint)w, (uint)h, 1, 1, 21, 0, &texture9, &handle);
            if (hr < 0 || texture9 == IntPtr.Zero)
            {
                why = $"Direct3D 9 would not open the picture (0x{hr:X8})";   // English on purpose: a diagnostic for the record, never shown
                return null;
            }
            // IDirect3DTexture9::GetSurfaceLevel(0, the surface).
            hr = ((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Table(texture9)[18])(texture9, 0, &surface9);
            if (hr < 0 || surface9 == IntPtr.Zero)
            {
                why = $"Direct3D 9 gave no surface for the picture (0x{hr:X8})";   // English on purpose: a diagnostic for the record, never shown
                return null;
            }
            made = true;
            return new GpuSharedPicture(w, h, texture, target, texture9, surface9);
        }
        catch (SharpGen.Runtime.SharpGenException e)
        {
            why = e.Message;
            return null;
        }
        finally
        {
            if (!made)
            {
                if (surface9 != IntPtr.Zero) Release(surface9);
                if (texture9 != IntPtr.Zero) Release(texture9);
                target?.Dispose();
                texture?.Dispose();
            }
        }
    }

    public void Dispose()
    {
        if (Surface9 != IntPtr.Zero) { Release(Surface9); Surface9 = IntPtr.Zero; }
        if (_texture9 != IntPtr.Zero) { Release(_texture9); _texture9 = IntPtr.Zero; }
        Target.Dispose();
        Texture.Dispose();
    }

    // ── Which card a monitor is on ───────────────────────────────────────

    private static IntPtr _monitorAsked;
    private static bool _monitorOnCard;
    private static long _monitorReadAt = long.MinValue;
    private static Luid9 _monitorCard;

    /// <summary>
    /// Whether the window on <paramref name="monitor"/> (an HMONITOR) is drawn on <paramref name="gpu"/>'s card. WPF
    /// draws a window with the Direct3D 9 adapter of its monitor; one on another card cannot take the previews'
    /// picture from the card it is on, so there the look is handed over as before, through the processor, a way
    /// known to show it. Asked of Direct3D 9 itself, as WPF asks it: on the author's PC DXGI puts all three monitors
    /// on the graphics card, though two are plugged into the processor's own graphics (Windows draws for them on the
    /// card and copies). Read again every few seconds (a window moved to another monitor is picked up). True when it
    /// cannot be told: the window's own fallback copies it then.
    /// </summary>
    public static bool OnMonitor(GpuDevice gpu, IntPtr monitor)
    {
        if (monitor == IntPtr.Zero || gpu.AdapterLuid is not { } luid) return true;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        lock (Gate)
        {
            if (monitor == _monitorAsked && _monitorCard.LowPart == luid.LowPart && _monitorCard.HighPart == luid.HighPart
                && now - _monitorReadAt < System.Diagnostics.Stopwatch.Frequency * 3)
                return _monitorOnCard;
        }
        bool? on = null;
        // A monitor Direct3D 9 had not seen (plugged in since): asked again of a Direct3D 9 made anew.
        for (int pass = 0; on == null && pass < 2; pass++)
            foreach (var (_, low, high, at) in Adapters9(fresh: pass == 1))
                if (at == monitor) { on = low == luid.LowPart && high == luid.HighPart; break; }
        lock (Gate)
        {
            _monitorAsked = monitor;
            _monitorCard = new Luid9 { LowPart = luid.LowPart, HighPart = luid.HighPart };
            _monitorOnCard = on ?? true;
            _monitorReadAt = now;
        }
        return on ?? true;
    }

    /// <summary>Direct3D 9 itself (IDirect3D9Ex), kept: made anew for each question it took 9 ms of the interface's
    /// thread every few seconds (51 the first time); kept, a question is a few calls.</summary>
    private static IntPtr _direct3D;
    private static bool _direct3DTried;

    /// <summary>Direct3D 9's adapters - one a monitor - each with its card's id and its monitor; none when there is
    /// no Direct3D 9Ex. <paramref name="fresh"/>: from a Direct3D 9 made anew, which sees monitors plugged in since.</summary>
    internal static System.Collections.Generic.List<(uint Ordinal, uint CardLow, int CardHigh, IntPtr Monitor)> Adapters9(bool fresh = false)
    {
        var found = new System.Collections.Generic.List<(uint, uint, int, IntPtr)>();
        lock (Direct3DGate)
        {
            try
            {
                if (fresh && _direct3D != IntPtr.Zero) { Release(_direct3D); _direct3D = IntPtr.Zero; _direct3DTried = false; }
                if (!_direct3DTried)
                {
                    _direct3DTried = true;
                    if (Direct3DCreate9Ex(32 /* D3D_SDK_VERSION */, out var made) >= 0) _direct3D = made;
                }
                IntPtr d3d = _direct3D;
                if (d3d == IntPtr.Zero) return found;
                // IDirect3D9::GetAdapterCount, ::GetAdapterMonitor, IDirect3D9Ex::GetAdapterLUID.
                uint count = ((delegate* unmanaged<IntPtr, uint>)Table(d3d)[4])(d3d);
                for (uint i = 0; i < count; i++)
                {
                    IntPtr at = ((delegate* unmanaged<IntPtr, uint, IntPtr>)Table(d3d)[15])(d3d, i);
                    Luid9 id;
                    if (((delegate* unmanaged<IntPtr, uint, Luid9*, int>)Table(d3d)[21])(d3d, i, &id) >= 0)
                        found.Add((i, id.LowPart, id.HighPart, at));
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { /* none */ }
        }
        return found;
    }

    private static readonly ConditionalWeakTable<GpuDevice, object> Preparing = new();

    /// <summary>
    /// Whether the Direct3D 9 device for <paramref name="gpu"/>'s card has been made (or found impossible). The first
    /// time not, it is made on a thread of its own - 112 ms on the interface's thread, the preview standing still -
    /// and the previews hand their looks over as before meanwhile.
    /// </summary>
    public static bool Prepared(GpuDevice gpu)
    {
        lock (Gate)
        {
            if (Devices.TryGetValue(gpu, out _)) return true;
            if (Preparing.TryGetValue(gpu, out _)) return false;
            Preparing.Add(gpu, new object());
        }
        System.Threading.Tasks.Task.Run(() =>
        {
            Device9For(gpu, out _);
            Adapters9();
        });
        return false;
    }

    // ── Direct3D 9Ex, one device per card the previews draw on ──────────

    private sealed class Device9
    {
        public IntPtr Device;
        public string? Why;

        // Let go with the previews' device it was made for (the editor's lives as long as the editor).
        ~Device9() { if (Device != IntPtr.Zero) Release(Device); }
    }

    /// <summary>The tables' gate: held only to read or write them, never while Direct3D 9 makes something (the
    /// interface's thread asks it about every look).</summary>
    private static readonly object Gate = new();
    /// <summary>Direct3D 9 itself's: held while it is asked or made.</summary>
    private static readonly object Direct3DGate = new();
    private static readonly ConditionalWeakTable<GpuDevice, Device9> Devices = new();

    /// <summary>The Direct3D 9Ex device on <paramref name="gpu"/>'s card, made the first time it is asked for;
    /// zero with <paramref name="why"/> when there is none.</summary>
    private static IntPtr Device9For(GpuDevice gpu, out string? why)
    {
        lock (Gate)
        {
            if (Devices.TryGetValue(gpu, out var had)) { why = had.Why; return had.Device; }
        }
        var made = new Device9();
        lock (Direct3DGate) made.Device = CreateDevice9(gpu, out made.Why);
        lock (Gate)
        {
            if (Devices.TryGetValue(gpu, out var other))
            {
                // Made twice at once: the one kept first stays.
                if (made.Device != IntPtr.Zero) Release(made.Device);
                made.Device = IntPtr.Zero;
                why = other.Why;
                return other.Device;
            }
            Devices.Add(gpu, made);
        }
        why = made.Why;
        return made.Device;
    }

    [DllImport("d3d9.dll")]
    private static extern int Direct3DCreate9Ex(uint sdkVersion, out IntPtr direct3D);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid9
    {
        public uint LowPart;
        public int HighPart;
    }

    /// <summary>D3DPRESENT_PARAMETERS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PresentParameters
    {
        public uint BackBufferWidth, BackBufferHeight;
        public int BackBufferFormat;
        public uint BackBufferCount;
        public int MultiSampleType;
        public uint MultiSampleQuality;
        public int SwapEffect;
        public IntPtr DeviceWindow;
        public int Windowed, EnableAutoDepthStencil, AutoDepthStencilFormat;
        public uint Flags, FullScreenRefreshRateInHz, PresentationInterval;
    }

    private static IntPtr CreateDevice9(GpuDevice gpu, out string? why)
    {
        why = null;
        if (gpu.AdapterLuid is not { } luid)
        {
            why = "the previews' card has no id to find it by";   // English on purpose: a diagnostic for the record, never shown
            return IntPtr.Zero;
        }
        IntPtr d3d = IntPtr.Zero;
        try
        {
            int hr = Direct3DCreate9Ex(32 /* D3D_SDK_VERSION */, out d3d);
            if (hr < 0 || d3d == IntPtr.Zero)
            {
                why = $"Direct3D 9Ex is not available (0x{hr:X8})";   // English on purpose: a diagnostic for the record, never shown
                return IntPtr.Zero;
            }
            // IDirect3D9::GetAdapterCount, IDirect3D9Ex::GetAdapterLUID: the previews' card among Direct3D 9's.
            uint count = ((delegate* unmanaged<IntPtr, uint>)Table(d3d)[4])(d3d);
            int adapter = -1;
            for (uint i = 0; i < count && adapter < 0; i++)
            {
                Luid9 id;
                if (((delegate* unmanaged<IntPtr, uint, Luid9*, int>)Table(d3d)[21])(d3d, i, &id) >= 0
                    && id.LowPart == luid.LowPart && id.HighPart == luid.HighPart)
                    adapter = (int)i;
            }
            if (adapter < 0)
            {
                why = "Direct3D 9 does not see the previews' card";   // English on purpose: a diagnostic for the record, never shown
                return IntPtr.Zero;
            }
            // A device that never shows anything itself: windowed, a back buffer of one pixel, its pictures used by
            // several threads (D3DCREATE_MULTITHREADED), the processor's floating point left as it is (FPU_PRESERVE).
            IntPtr window = GetDesktopWindow();
            var pp = new PresentParameters
            {
                BackBufferWidth = 1, BackBufferHeight = 1, BackBufferCount = 1,
                SwapEffect = 1 /* D3DSWAPEFFECT_DISCARD */, DeviceWindow = window, Windowed = 1,
                PresentationInterval = 0x80000000 /* D3DPRESENT_INTERVAL_IMMEDIATE */,
            };
            const uint Flags = 0x40 /* HARDWARE_VERTEXPROCESSING */ | 0x4 /* MULTITHREADED */ | 0x2 /* FPU_PRESERVE */;
            IntPtr device = IntPtr.Zero;
            // IDirect3D9Ex::CreateDeviceEx(adapter, D3DDEVTYPE_HAL, focus window, flags, parameters, no full screen mode, the device).
            hr = ((delegate* unmanaged<IntPtr, uint, int, IntPtr, uint, PresentParameters*, void*, IntPtr*, int>)Table(d3d)[20])(
                d3d, (uint)adapter, 1, window, Flags, &pp, null, &device);
            if (hr < 0 || device == IntPtr.Zero)
            {
                why = $"Direct3D 9Ex made no device (0x{hr:X8})";   // English on purpose: a diagnostic for the record, never shown
                return IntPtr.Zero;
            }
            return device;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            why = e.Message;
            return IntPtr.Zero;
        }
        finally
        {
            if (d3d != IntPtr.Zero) Release(d3d);
        }
    }

    /// <summary>A COM object's table of functions.</summary>
    private static void** Table(IntPtr com) => *(void***)com;

    /// <summary>IUnknown::Release.</summary>
    private static uint Release(IntPtr com) => ((delegate* unmanaged<IntPtr, uint>)Table(com)[2])(com);
}
