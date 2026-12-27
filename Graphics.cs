using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

// DXGI adapter LUIDs keep performance counters associated with the right GPU,
// even when Windows assigns different indices to the driver and Task Manager.
partial class Scan
{
    sealed class Adapter
    {
        public string Name, Key;
        public uint Vendor;
        public ulong Luid, Video, Shared;
        public bool MainVendor
        {
            get {
                return Vendor == 0x10de || Vendor == 0x1002 || Vendor == 0x8086;
            }
        }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Description
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Name;
        public uint Vendor, Device, Subsystem, Revision;
        public ulong Video, SystemMemory, Shared, Luid;
        public uint Flags;
    }
    [DllImport("dxgi.dll")]
    static extern int CreateDXGIFactory1(ref Guid id, out IntPtr factory);
    delegate int NextAdapter(IntPtr self, uint index, out IntPtr adapter);
    delegate int GetDescription(IntPtr self, out Description desc);
    static T Method<T>(IntPtr obj, int index)
        where T : class
    {
        var fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), IntPtr.Size * index);
        return Marshal.GetDelegateForFunctionPointer(fn, typeof(T)) as T;
    }
    static Adapter[] Discover()
    {
        var found = new List<Adapter>();
        Guid iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        IntPtr factory;
        if (CreateDXGIFactory1(ref iid, out factory) != 0)
            return found.ToArray();
        try
        {
            var next = Method<NextAdapter>(factory, 12);
            for (uint i = 0; i < 64; i++)
            {
                IntPtr p;
                if (next(factory, i, out p) != 0)
                    break;
                try
                {
                    Description desc;
                    if (Method<GetDescription>(p, 10)(p, out desc) != 0 || (desc.Flags & 2) != 0)
                        continue;
                    found.Add(new Adapter { Name = Clean(desc.Name), Luid = desc.Luid, Video = desc.Video,
                                            Shared = desc.Shared, Vendor = desc.Vendor,
                                            Key = CounterKey(desc.Luid) });
                }
                finally
                {
                    Marshal.Release(p);
                }
            }
        }
        finally
        {
            Marshal.Release(factory);
        }
        // Remote and indirect displays can advertise the same GPU twice.
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Q("SELECT Name FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory",
          r => active.Add("" + r["Name"]));
        return Order(found
                         .Where(a => active.Contains(a.Key) ||
                                     !found.Any(b => b.Name == a.Name && active.Contains(b.Key)))
                         .GroupBy(a => a.Key)
                         .Select(group => group.First()));
    }
    static Adapter[] Order(IEnumerable<Adapter> cards)
    {
        return cards.OrderByDescending(a => a.MainVendor).ThenByDescending(a => a.Video).ToArray();
    }
    static string CounterKey(ulong id)
    {
        return string.Format("luid_0x{0:X8}_0x{1:X8}_phys_0", id >> 32, (uint)id);
    }
    [StructLayout(LayoutKind.Sequential)]
    struct OpenGpu
    {
        public ulong Luid;
        public uint Handle;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PerfQuery
    {
        public uint Handle, Kind;
        public IntPtr Buffer;
        public uint Size;
    }
    [DllImport("gdi32.dll")]
    static extern int D3DKMTOpenAdapterFromLuid(ref OpenGpu request);
    [DllImport("gdi32.dll")]
    static extern int D3DKMTQueryAdapterInfo(ref PerfQuery query);
    [DllImport("gdi32.dll")]
    static extern int D3DKMTCloseAdapter(ref uint handle);
    static void Temperatures(Adapter a, Data d)
    {
        var request = new OpenGpu { Luid = a.Luid };
        if (D3DKMTOpenAdapterFromLuid(ref request) != 0)
            return;
        IntPtr ptr = Marshal.AllocHGlobal(64);
        try
        {
            Marshal.Copy(new byte[64], 0, ptr, 64);
            // KMTQAITYPE_ADAPTERPERFDATA, Windows SDK d3dkmthk.h, WDDM 2.4+
            var q = new PerfQuery { Handle = request.Handle, Kind = 62, Buffer = ptr, Size = 64 };
            if (D3DKMTQueryAdapterInfo(ref q) != 0)
                return;
            int temp = Marshal.ReadInt32(ptr, 56), rpm = Marshal.ReadInt32(ptr, 48);
            if (temp > 0 && temp < 1500)
                d.heat = (temp + 5) / 10;
            if (rpm > 0 && rpm < 30000)
                d.rpm = rpm;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
            D3DKMTCloseAdapter(ref request.Handle);
        }
    }
    volatile Adapter[] cards = new Adapter[0];
    volatile string selected = "";
    void RefreshCards()
    {
        try
        {
            var next = Discover();
            if (next.Length > 0)
                cards = next;
        }
        catch
        {
        }
    }
    static void Engine(Dictionary<string, int> engines, string name, string key, int load)
    {
        int pos = name.IndexOf(key + "_eng_", StringComparison.OrdinalIgnoreCase);
        if (pos < 0)
            return;
        string engine = name.Substring(pos + key.Length);
        int prior;
        engines.TryGetValue(engine, out prior);
        engines[engine] = Math.Min(100, prior + Math.Max(0, load));
    }
    static int Peak(Dictionary<string, int> engines, string kind)
    {
        return engines.Where(p => p.Key.IndexOf(kind, StringComparison.OrdinalIgnoreCase) >= 0)
            .Select(p => p.Value)
            .DefaultIfEmpty(-1)
            .Max();
    }
    bool WindowsGpu(Data d, bool fallback = false)
    {
        Adapter[] list = cards;
        var card = list.FirstOrDefault(a => a.Key == selected) ?? list.FirstOrDefault();
        if (card == null)
            return false;
        d.gpuName = card.Name;
        d.key = card.Key;
        bool nv =
            card.Vendor == 0x10de && list.Count(a => a.Vendor == 0x10de) == 1 && gpuHandle != IntPtr.Zero;
        if (nv && !fallback)
            return true;
        try
        {
            Temperatures(card, d);
        }
        catch
        {
        }
        Q("SELECT Name,DedicatedUsage,SharedUsage FROM " +
          "Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory",
          r =>
          {
              if (!card.Key.Equals("" + r["Name"], StringComparison.OrdinalIgnoreCase))
                  return;
              d.shared = Convert.ToUInt64(r["SharedUsage"]) / G;
              d.vram = Convert.ToUInt64(r["DedicatedUsage"]) / G;
              d.vtotal = card.Video / G;
              d.sharedTotal = card.Shared / G;
          });
        var engines = new Dictionary<string, int>();
        Q("SELECT Name,UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine",
          r => Engine(engines, "" + r["Name"], card.Key, Convert.ToInt32(r["UtilizationPercentage"])));
        d.gpu = Peak(engines, "");
        d.enc = Peak(engines, "VideoEncode");
        d.dec = Peak(engines, "VideoDecode");
        return false;
    }
    static void VerifyAdapters()
    {
        var amd = new Adapter { Name = "AMD Radeon", Vendor = 0x1002, Video = 8, Key = CounterKey(37) };
        var intel = new Adapter { Name = "Intel", Vendor = 0x8086, Video = 1, Key = CounterKey(12) };
        var engines = new Dictionary<string, int>();
        Engine(engines, "pid_1_" + amd.Key + "_eng_0_engtype_3D", amd.Key, 35);
        Engine(engines, "pid_2_" + amd.Key + "_eng_0_engtype_3D", amd.Key, 32);
        Engine(engines, "pid_3_" + intel.Key + "_eng_0_engtype_3D", amd.Key, 98);
        Engine(engines, "pid_4_" + amd.Key + "_eng_1_engtype_VideoDecode", amd.Key, 17);
        if (Peak(engines, "") != 67 || Peak(engines, "VideoDecode") != 17 ||
            Order(new[] { intel, amd })[0] != amd)
            throw new Exception("GPU counter test failed");
    }
}
