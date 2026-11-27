using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SinaisDoPC.Core.Native
{
    /// <summary>Enumeração de adaptadores gráficos via DXGI (API oficial do DirectX).</summary>
    public static class Dxgi
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DXGI_ADAPTER_DESC1
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
            public uint VendorId;
            public uint DeviceId;
            public uint SubSysId;
            public uint Revision;
            public UIntPtr DedicatedVideoMemory;
            public UIntPtr DedicatedSystemMemory;
            public UIntPtr SharedSystemMemory;
            public uint LuidLow;
            public int LuidHigh;
            public uint Flags;
        }

        [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIFactory1
        {
            [PreserveSig] int SetPrivateData(IntPtr a, uint b, IntPtr c);
            [PreserveSig] int SetPrivateDataInterface(IntPtr a, IntPtr b);
            [PreserveSig] int GetPrivateData(IntPtr a, IntPtr b, IntPtr c);
            [PreserveSig] int GetParent(IntPtr a, IntPtr b);
            [PreserveSig] int EnumAdapters(uint index, out IntPtr adapter);
            [PreserveSig] int MakeWindowAssociation(IntPtr hwnd, uint flags);
            [PreserveSig] int GetWindowAssociation(out IntPtr hwnd);
            [PreserveSig] int CreateSwapChain(IntPtr a, IntPtr b, IntPtr c);
            [PreserveSig] int CreateSoftwareAdapter(IntPtr a, IntPtr b);
            [PreserveSig] int EnumAdapters1(uint index, [MarshalAs(UnmanagedType.Interface)] out IDXGIAdapter1 adapter);
            [PreserveSig] int IsCurrent();
        }

        [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDXGIAdapter1
        {
            [PreserveSig] int SetPrivateData(IntPtr a, uint b, IntPtr c);
            [PreserveSig] int SetPrivateDataInterface(IntPtr a, IntPtr b);
            [PreserveSig] int GetPrivateData(IntPtr a, IntPtr b, IntPtr c);
            [PreserveSig] int GetParent(IntPtr a, IntPtr b);
            [PreserveSig] int EnumOutputs(uint index, out IntPtr output);
            [PreserveSig] int GetDesc(IntPtr desc);
            [PreserveSig] int CheckInterfaceSupport(IntPtr guid, out long version);
            [PreserveSig] int GetDesc1(out DXGI_ADAPTER_DESC1 desc);
        }

        [DllImport("dxgi.dll")]
        static extern int CreateDXGIFactory1([MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IDXGIFactory1 factory);

        public sealed class Adapter
        {
            public string Name;
            public uint VendorId;
            public ulong DedicatedVideoMemory;
            public ulong SharedSystemMemory;
            public string LuidKey; // formato usado nas instâncias PDH: luid_0xHHHHHHHH_0xLLLLLLLL
            public bool Software;
        }

        public static List<Adapter> Enumerate()
        {
            var list = new List<Adapter>();
            IDXGIFactory1 f;
            try
            {
                if (CreateDXGIFactory1(typeof(IDXGIFactory1).GUID, out f) != 0 || f == null) return list;
            }
            catch { return list; }
            try
            {
                for (uint i = 0; i < 16; i++)
                {
                    IDXGIAdapter1 a;
                    if (f.EnumAdapters1(i, out a) != 0 || a == null) break;
                    try
                    {
                        DXGI_ADAPTER_DESC1 d;
                        if (a.GetDesc1(out d) == 0)
                        {
                            list.Add(new Adapter
                            {
                                Name = d.Description,
                                VendorId = d.VendorId,
                                DedicatedVideoMemory = d.DedicatedVideoMemory.ToUInt64(),
                                SharedSystemMemory = d.SharedSystemMemory.ToUInt64(),
                                LuidKey = string.Format("luid_0x{0:X8}_0x{1:X8}", unchecked((uint)d.LuidHigh), d.LuidLow),
                                Software = (d.Flags & 2) != 0,
                            });
                        }
                    }
                    finally { Marshal.ReleaseComObject(a); }
                }
            }
            finally { Marshal.ReleaseComObject(f); }
            return list;
        }
    }

    /// <summary>NVIDIA Management Library (nvml.dll, instalada pelo driver NVIDIA). Usada só para temperatura e VRAM.</summary>
    public static class Nvml
    {
        [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] static extern int Init();
        [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")] static extern int Shutdown();
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")] static extern int GetCount(out uint count);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] static extern int GetHandle(uint index, out IntPtr device);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetName")] static extern int GetName(IntPtr device, byte[] name, uint length);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")] static extern int GetTemperature(IntPtr device, int sensor, out uint temp);
        [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetMemoryInfo")] static extern int GetMemoryInfo(IntPtr device, out NvmlMemory mem);

        [StructLayout(LayoutKind.Sequential)]
        public struct NvmlMemory { public ulong Total, Free, Used; }

        public sealed class Device
        {
            public IntPtr Handle;
            public string Name;
        }

        static bool _initialized;
        static bool _failed;
        static List<Device> _devices;

        public static List<Device> Devices()
        {
            if (_failed) return new List<Device>();
            if (_initialized) return _devices;
            try
            {
                if (Init() != 0) { _failed = true; return new List<Device>(); }
                _initialized = true;
                _devices = new List<Device>();
                uint n;
                if (GetCount(out n) == 0)
                {
                    for (uint i = 0; i < n; i++)
                    {
                        IntPtr h;
                        if (GetHandle(i, out h) != 0) continue;
                        var buf = new byte[96];
                        string name = GetName(h, buf, (uint)buf.Length) == 0 ? Encoding.ASCII.GetString(buf).TrimEnd('\0') : "NVIDIA";
                        _devices.Add(new Device { Handle = h, Name = name });
                    }
                }
                return _devices;
            }
            catch (DllNotFoundException) { _failed = true; return new List<Device>(); }
            catch (EntryPointNotFoundException) { _failed = true; return new List<Device>(); }
            catch (BadImageFormatException) { _failed = true; return new List<Device>(); }
        }

        public static int? Temperature(Device d)
        {
            try { uint t; return GetTemperature(d.Handle, 0, out t) == 0 ? (int?)t : null; }
            catch { return null; }
        }

        public static NvmlMemory? Memory(Device d)
        {
            try { NvmlMemory m; return GetMemoryInfo(d.Handle, out m) == 0 ? (NvmlMemory?)m : null; }
            catch { return null; }
        }

        public static void Close()
        {
            try { if (_initialized) Shutdown(); } catch { }
            _initialized = false;
        }
    }
}
