using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace PulseCast.App.Capture.Wgc;

/// <summary>Minimal unsafe D3D11 helpers for WGC texture → CPU BGRA readback (explicit copy bridge).</summary>
[SupportedOSPlatform("windows10.0.19041")]
internal static unsafe class D3D11Interop
{
    private const uint D3D11SdkVersion = 7;
    private const uint CreateDeviceBgraSupport = 0x20;
    private const int DriverTypeHardware = 1;
    private const int DriverTypeWarp = 5;
    private static readonly Guid IidIdxgiDevice = new("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
    private static readonly Guid IidId3d11Texture2D = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
    private static readonly Guid IidDxgiAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");

    public static void CreateDevices(out IntPtr d3dDevice, out IntPtr d3dContext, out IDirect3DDevice winrtDevice)
    {
        // D3D_FEATURE_LEVEL_11_1 / 11_0 / 10_1 / 10_0
        var levels = stackalloc int[] { 0xB100, 0xB000, 0xA100, 0xA000 };
        var hr = D3D11CreateDevice(
            IntPtr.Zero, DriverTypeHardware, IntPtr.Zero, CreateDeviceBgraSupport,
            levels, 4, D3D11SdkVersion, out d3dDevice, out _, out d3dContext);
        if (hr < 0 || d3dDevice == IntPtr.Zero)
        {
            hr = D3D11CreateDevice(
                IntPtr.Zero, DriverTypeWarp, IntPtr.Zero, CreateDeviceBgraSupport,
                levels, 4, D3D11SdkVersion, out d3dDevice, out _, out d3dContext);
        }

        if (hr < 0 || d3dDevice == IntPtr.Zero)
        {
            throw new InvalidOperationException($"D3D11CreateDevice failed: 0x{hr:X8}");
        }

        winrtDevice = CreateWinrtDevice(d3dDevice);
    }

    public static IDirect3DDevice CreateWinrtDevice(IntPtr d3dDevice)
    {
        var dxgiIid = IidIdxgiDevice;
        var hr = Marshal.QueryInterface(d3dDevice, in dxgiIid, out var dxgiDevice);
        if (hr < 0 || dxgiDevice == IntPtr.Zero)
        {
            throw new InvalidOperationException($"QI IDXGIDevice failed: 0x{hr:X8}");
        }

        try
        {
            hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out var inspectable);
            if (hr < 0 || inspectable == IntPtr.Zero)
            {
                throw new InvalidOperationException($"CreateDirect3D11DeviceFromDXGIDevice failed: 0x{hr:X8}");
            }

            return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            Marshal.Release(dxgiDevice);
        }
    }

    /// <summary>
    /// Reads frames back through one staging texture, recreated only when the surface size changes,
    /// into pooled CPU buffers. Callers must serialize access.
    /// </summary>
    internal sealed class Readback : IDisposable
    {
        private readonly IntPtr _device;
        private readonly IntPtr _context;
        private readonly FrameBufferPool _buffers = new();
        private IntPtr _staging;
        private uint _stagingWidth;
        private uint _stagingHeight;

        public Readback(IntPtr d3dDevice, IntPtr d3dContext)
        {
            _device = d3dDevice;
            _context = d3dContext;
        }

        internal int StagingTexturesCreated { get; private set; }

        public VideoFrameSample Read(
            IDirect3DSurface surface,
            int width,
            int height,
            long timestamp100Ns,
            int generation,
            CopyAccounting copies)
        {
            var unknown = MarshalInspectable<IDirect3DSurface>.FromManaged(surface);
            try
            {
                var accessIid = IidDxgiAccess;
                var hr = Marshal.QueryInterface(unknown, in accessIid, out var access);
                if (hr < 0)
                {
                    throw new InvalidOperationException($"QI IDirect3DDxgiInterfaceAccess failed: 0x{hr:X8}");
                }

                try
                {
                    var getInterface = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)(*(*(void***)access + 3));
                    var textureIid = IidId3d11Texture2D;
                    IntPtr texture;
                    hr = getInterface(access, &textureIid, &texture);
                    if (hr < 0 || texture == IntPtr.Zero)
                    {
                        throw new InvalidOperationException($"GetInterface(ID3D11Texture2D) failed: 0x{hr:X8}");
                    }

                    try
                    {
                        return ReadTexture(texture, width, height, timestamp100Ns, generation, copies);
                    }
                    finally
                    {
                        Marshal.Release(texture);
                    }
                }
                finally
                {
                    Marshal.Release(access);
                }
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }

        internal VideoFrameSample ReadTexture(
            IntPtr sourceTexture,
            int contentWidth,
            int contentHeight,
            long timestamp100Ns,
            int generation,
            CopyAccounting copies)
        {
            // Staging must match the source surface (frame-pool size), not ContentSize alone.
            // ID3D11Texture2D vtable: IUnknown 0-2, DeviceChild 3-6, Resource GetType/Set/GetEviction 7-9, GetDesc 10.
            var getDesc = (delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, void>)(
                *(*(void***)sourceTexture + 10)); // ID3D11Texture2D::GetDesc
            D3D11_TEXTURE2D_DESC sourceDesc;
            getDesc(sourceTexture, &sourceDesc);
            var surfaceWidth = (int)sourceDesc.Width;
            var surfaceHeight = (int)sourceDesc.Height;
            if (surfaceWidth <= 0 || surfaceHeight <= 0)
            {
                throw new InvalidOperationException("Source texture has invalid dimensions.");
            }

            if (contentWidth <= 0 || contentHeight <= 0 || contentWidth > surfaceWidth || contentHeight > surfaceHeight)
            {
                // The surface predates a resize; a later frame carries the new size.
                throw new InvalidOperationException("Source texture is smaller than the content size.");
            }

            EnsureStaging(sourceDesc.Width, sourceDesc.Height);
            var copyResource = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)(
                *(*(void***)_context + 47));
            copyResource(_context, _staging, sourceTexture);

            var map = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, D3D11_MAPPED_SUBRESOURCE*, int>)(
                *(*(void***)_context + 14));
            D3D11_MAPPED_SUBRESOURCE mapped;
            var hr = map(_context, _staging, 0, 1, 0, &mapped);
            if (hr < 0)
            {
                throw new InvalidOperationException($"Map(staging) failed: 0x{hr:X8}");
            }

            byte[] dst;
            try
            {
                // Crop to ContentSize within the surface when they differ after a resize.
                dst = _buffers.Rent(checked(contentWidth * contentHeight * 4));
                var rowBytes = contentWidth * 4;
                for (var y = 0; y < contentHeight; y++)
                {
                    Marshal.Copy(IntPtr.Add(mapped.pData, y * (int)mapped.RowPitch), dst, y * rowBytes, rowBytes);
                }
            }
            finally
            {
                var unmap = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)(
                    *(*(void***)_context + 15));
                unmap(_context, _staging, 0);
            }

            copies.AddGpuToCpu(dst.Length);
            var sample = new VideoFrameSample(contentWidth, contentHeight, timestamp100Ns, generation, dst);
            sample.ReleaseOnDispose(_buffers.Return);
            return sample;
        }

        public void Dispose()
        {
            ReleaseStaging();
            _buffers.Close();
        }

        private void EnsureStaging(uint width, uint height)
        {
            if (_staging != IntPtr.Zero && _stagingWidth == width && _stagingHeight == height)
            {
                return;
            }

            ReleaseStaging();
            _staging = CreateTexture(_device, width, height, usage: 3, cpuAccess: 0x20000, IntPtr.Zero); // STAGING, READ
            _stagingWidth = width;
            _stagingHeight = height;
            StagingTexturesCreated++;
        }

        private void ReleaseStaging()
        {
            if (_staging != IntPtr.Zero)
            {
                Marshal.Release(_staging);
                _staging = IntPtr.Zero;
            }
        }
    }

    /// <summary>Solid-filled texture so readback can be tested without capturing a display.</summary>
    internal static IntPtr CreateTestTexture(IntPtr d3dDevice, int width, int height, byte fill)
    {
        var pixels = new byte[width * height * 4];
        Array.Fill(pixels, fill);
        fixed (byte* data = pixels)
        {
            var init = new D3D11_SUBRESOURCE_DATA { pSysMem = (IntPtr)data, SysMemPitch = (uint)(width * 4) };
            return CreateTexture(d3dDevice, (uint)width, (uint)height, usage: 0, cpuAccess: 0, (IntPtr)(&init));
        }
    }

    private static IntPtr CreateTexture(IntPtr d3dDevice, uint width, uint height, int usage, uint cpuAccess, IntPtr initialData)
    {
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = width,
            Height = height,
            MipLevels = 1,
            ArraySize = 1,
            Format = 87, // B8G8R8A8_UNORM
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
            Usage = usage,
            CPUAccessFlags = cpuAccess
        };

        var createTexture2D = (delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, IntPtr, IntPtr*, int>)(
            *(*(void***)d3dDevice + 5));
        IntPtr texture;
        var hr = createTexture2D(d3dDevice, &desc, initialData, &texture);
        if (hr < 0 || texture == IntPtr.Zero)
        {
            throw new InvalidOperationException($"CreateTexture2D failed: 0x{hr:X8}");
        }

        return texture;
    }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(
        IntPtr adapter,
        int driverType,
        IntPtr software,
        uint flags,
        int* featureLevels,
        uint featureLevelsCount,
        uint sdkVersion,
        out IntPtr device,
        out int featureLevel,
        out IntPtr immediateContext);

    [DllImport("d3d11.dll")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_SAMPLE_DESC
    {
        public uint Count;
        public uint Quality;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_TEXTURE2D_DESC
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public int Format;
        public DXGI_SAMPLE_DESC SampleDesc;
        public int Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_SUBRESOURCE_DATA
    {
        public IntPtr pSysMem;
        public uint SysMemPitch;
        public uint SysMemSlicePitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_MAPPED_SUBRESOURCE
    {
        public IntPtr pData;
        public uint RowPitch;
        public uint DepthPitch;
    }
}
