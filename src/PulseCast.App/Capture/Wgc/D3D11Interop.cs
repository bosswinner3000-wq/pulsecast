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

    public static byte[] ReadBgra(
        IntPtr d3dDevice,
        IntPtr d3dContext,
        IDirect3DSurface surface,
        int width,
        int height,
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
                    return CopyTextureToBgra(d3dDevice, d3dContext, texture, width, height, copies);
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

    private static byte[] CopyTextureToBgra(
        IntPtr d3dDevice,
        IntPtr d3dContext,
        IntPtr sourceTexture,
        int contentWidth,
        int contentHeight,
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

        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = sourceDesc.Width,
            Height = sourceDesc.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = 87, // B8G8R8A8_UNORM
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
            Usage = 3, // STAGING
            CPUAccessFlags = 0x20000 // READ
        };

        var createTexture2D = (delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, IntPtr, IntPtr*, int>)(
            *(*(void***)d3dDevice + 5));
        IntPtr staging;
        var hr = createTexture2D(d3dDevice, &desc, IntPtr.Zero, &staging);
        if (hr < 0 || staging == IntPtr.Zero)
        {
            throw new InvalidOperationException($"CreateTexture2D(staging) failed: 0x{hr:X8}");
        }

        try
        {
            var copyResource = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)(
                *(*(void***)d3dContext + 47));
            copyResource(d3dContext, staging, sourceTexture);

            var map = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, int, uint, D3D11_MAPPED_SUBRESOURCE*, int>)(
                *(*(void***)d3dContext + 14));
            D3D11_MAPPED_SUBRESOURCE mapped;
            hr = map(d3dContext, staging, 0, 1, 0, &mapped);
            if (hr < 0)
            {
                throw new InvalidOperationException($"Map(staging) failed: 0x{hr:X8}");
            }

            try
            {
                // Crop to ContentSize within the surface when they differ after a resize.
                var copyWidth = Math.Clamp(contentWidth, 1, surfaceWidth);
                var copyHeight = Math.Clamp(contentHeight, 1, surfaceHeight);
                var dst = new byte[checked(copyWidth * copyHeight * 4)];
                var rowBytes = copyWidth * 4;
                for (var y = 0; y < copyHeight; y++)
                {
                    Marshal.Copy(IntPtr.Add(mapped.pData, y * (int)mapped.RowPitch), dst, y * rowBytes, rowBytes);
                }

                copies.AddGpuToCpu(dst.Length);
                return dst;
            }
            finally
            {
                var unmap = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, void>)(
                    *(*(void***)d3dContext + 15));
                unmap(d3dContext, staging, 0);
            }
        }
        finally
        {
            Marshal.Release(staging);
        }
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
    private struct D3D11_MAPPED_SUBRESOURCE
    {
        public IntPtr pData;
        public uint RowPitch;
        public uint DepthPitch;
    }
}
