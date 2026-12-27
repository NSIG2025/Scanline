using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
partial class Scan : Form
{
    [DllImport("scan.dll")]
    static extern ulong hud_rate(ulong now, ulong prev, ulong ms);
    [DllImport("scan.dll")]
    static extern ulong hud_load(ulong idle, ulong total);
    [DllImport("scan.dll")]
    static extern ulong hud_slide(ulong t);
    [DllImport("scan.dll")]
    static extern ulong hud_flag(ulong used, ulong temp);
    [DllImport("kernel32")]
    static extern ulong GetTickCount64();
    [DllImport("kernel32")]
    static extern bool GlobalMemoryStatusEx([In, Out] ulong[] m);
    [DllImport("ntdll")]
    static extern int NtQuerySystemInformation(int code, [Out] long[] buf, int len, out int size);
    [DllImport("psapi")]
    static extern bool GetPerformanceInfo([Out] ulong[] buf, int size);
    [DllImport("nvml.dll")]
    static extern int nvmlInit_v2();
    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetHandleByIndex_v2(int id, out IntPtr handle);
    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetUtilizationRates(IntPtr h, out ulong value);
    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetTemperature(IntPtr h, int type, out int value);
    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetPowerUsage(IntPtr h, out int value);
    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetClockInfo(IntPtr h, int type, out int value);
    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetMemoryInfo(IntPtr h, [Out] ulong[] mem);
    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetFanSpeed(IntPtr h, out int value);
    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetEncoderUtilization(IntPtr h, out int value, out int interval);
    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetDecoderUtilization(IntPtr h, out int value, out int interval);
    [DllImport("nvml.dll")]
    static extern int nvmlShutdown();
    [DllImport("user32.dll")]
    static extern bool UpdateLayeredWindow(IntPtr h, IntPtr d, ref Point p, ref Size s, IntPtr src,
                                           ref Point zero, int key, ref int blend, int flags);
    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr h);
    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr h, IntPtr o);
    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr h);
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();
    protected override CreateParams CreateParams
    {
        get {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80800A0;
            return cp;
        }
    }
    protected override bool ShowWithoutActivation
    {
        get {
            return true;
        }
    }
    const double G = 1073741824;
    class Disk
    {
        public string name, label, model = "", health = "";
        public ulong free, size;
        public double read = -1, write = -1;
        public int id = -1;
    }
    class Data
    {
        public int[] cores = new int[Environment.ProcessorCount], sensor = new int[22];
        public int rpm = -1;
        public double shared = -1, sharedTotal;
        public string key = "";
        public int cpu = -1, gpu = -1, heat = -1, power = -1, mhz = -1, fan = -1, enc = -1, dec = -1, ram,
                   process, threads;
        public double clock, used, total, cache, commit, limit, vram, vtotal, down, up;
        public List<Disk> disks = new List<Disk>();
        public string adapter = "OFFLINE", cpuName = "CPU", gpuName = "GPU", ramSpec = "", heavy = "---";
        public long speed;
        public double heavySize;
        public List<double>[] trace = { new List<double>(), new List<double>(), new List<double>(),
                                        new List<double>() };
    }
    volatile Data data;
    volatile bool stop;
    IntPtr gpuHandle;
    long[] prior;
    Dictionary<string, ulong[]> traffic = new Dictionary<string, ulong[]>();
    Dictionary<string, string[]> volumes = new Dictionary<string, string[]>();
    string cpuName = "CPU", gpuName = "GPU", ramSpec = "", heavy = "---";
    double heavySize;
    int pid = Process.GetCurrentProcess().Id;
    static string Clean(string s)
    {
        return s.Replace("(R)", "")
            .Replace("(TM)", "")
            .Replace("Processor", "")
            .Replace(" Laptop GPU", "")
            .Replace("GeForce ", "")
            .Trim();
    }
    static void Query(string scope, string sql, Action<ManagementObject> visit)
    {
        try
        {
            using (var search = new ManagementObjectSearcher(scope, sql)) using (var rows = search.Get())
            {
                foreach (ManagementObject row in rows)
                    using (row) visit(row);
            }
        }
        catch
        {
        }
    }
    static void Q(string sql, Action<ManagementObject> visit)
    {
        Query(@"root\cimv2", sql, visit);
    }
    void Hardware()
    {
        Q("SELECT Name FROM Win32_Processor", r => cpuName = Clean("" + r["Name"]));
        Q("SELECT Name FROM Win32_VideoController", r =>
                                                    {
                                                        if (gpuName == "GPU")
                                                            gpuName = Clean("" + r["Name"]);
                                                    });
        int slots = 0;
        Q("SELECT ConfiguredClockSpeed FROM Win32_PhysicalMemory",
          r => ramSpec = (++slots) + " DIMMs / " + r["ConfiguredClockSpeed"] + " MT/s");
        RefreshCards();
        try
        {
            if (cards.Any(a => a.Vendor == 0x10de) && nvmlInit_v2() == 0)
                nvmlDeviceGetHandleByIndex_v2(0, out gpuHandle);
        }
        catch
        {
        }
        Drives();
    }
    void Drives()
    {
        var phys = new Dictionary<string, string[]>();
        Query(@"root\Microsoft\Windows\Storage", "SELECT Number,FriendlyName,HealthStatus FROM MSFT_Disk",
              r => phys["" + r["Number"]] = new[] { "" + r["FriendlyName"], new[] {
                                                       "OK", "WARN", "FAULT", "N/A"
                                                   }[Math.Min(3, Convert.ToInt32(r["HealthStatus"]))] });
        volumes.Clear();
        Query(@"root\Microsoft\Windows\Storage", "SELECT DiskNumber,DriveLetter FROM MSFT_Partition",
              r =>
              {
                  string id = "" + r["DiskNumber"];
                  if (phys.ContainsKey(id))
                      volumes["" + r["DriveLetter"] + ":"] = new[] { id, phys[id][0], phys[id][1] };
              });
    }
    void Sample(int n)
    {
        Data d = new Data(), old = data;
        d.cpuName = cpuName;
        d.gpuName = gpuName;
        d.ramSpec = ramSpec;
        long[] ticks = new long[d.cores.Length * 6];
        int size;
        if (NtQuerySystemInformation(8, ticks, ticks.Length * 8, out size) == 0)
        {
            if (prior != null)
            {
                long idle = 0, total = 0;
                for (int i = 0; i < d.cores.Length; i++)
                {
                    int j = i * 6;
                    long a = ticks[j] - prior[j],
                         b = ticks[j + 1] - prior[j + 1] + ticks[j + 2] - prior[j + 2];
                    idle += a;
                    total += b;
                    d.cores[i] = (int)hud_load((ulong)a, (ulong)b);
                }
                d.cpu = (int)hud_load((ulong)idle, (ulong)total);
            }
            prior = ticks;
        }
        else
        {
            Q("SELECT PercentProcessorTime FROM Win32_PerfFormattedData_PerfOS_Processor WHERE Name='_Total'",
              r => d.cpu = Convert.ToInt32(r["PercentProcessorTime"]));
        }
        ulong[] m = new ulong[8];
        m[0] = 64;
        if (GlobalMemoryStatusEx(m))
        {
            d.total = m[1] / G;
            d.used = (m[1] - m[2]) / G;
            d.ram = (int)hud_load(m[2], m[1]);
        }
        ulong[] perf = new ulong[14];
        if (GetPerformanceInfo(perf, 112))
        {
            d.cache = perf[6] * perf[10] / G;
            d.commit = perf[1] * perf[10] / G;
            d.limit = perf[2] * perf[10] / G;
            d.process = (int)(perf[11] >> 32);
            d.threads = (int)perf[12];
        }
        if (n > 0 && n % 30 == 0)
            RefreshCards();
        if (WindowsGpu(d))
            try
            {
                IntPtr h = gpuHandle;
                ulong util;
                int v, t;
                ulong[] mem = new ulong[3];
                if (nvmlDeviceGetUtilizationRates(h, out util) == 0)
                    d.gpu = (int)util;
                if (nvmlDeviceGetTemperature(h, 0, out v) == 0)
                    d.heat = v;
                if (nvmlDeviceGetPowerUsage(h, out v) == 0)
                    d.power = v / 1000;
                if (nvmlDeviceGetClockInfo(h, 0, out v) == 0)
                    d.mhz = v;
                if (nvmlDeviceGetFanSpeed(h, out v) == 0)
                    d.fan = v;
                if (nvmlDeviceGetMemoryInfo(h, mem) == 0)
                {
                    d.vram = mem[2] / G;
                    d.vtotal = mem[0] / G;
                }
                if (nvmlDeviceGetEncoderUtilization(h, out v, out t) == 0)
                    d.enc = v;
                if (nvmlDeviceGetDecoderUtilization(h, out v, out t) == 0)
                    d.dec = v;
                if (d.gpu < 0)
                    WindowsGpu(d, true);
            }
            catch
            {
                WindowsGpu(d, true);
            }
        try
        {
            using (var map = MemoryMappedFile.OpenExisting(
                       "Local\\ScanlineProbe" + pid,
                       MemoryMappedFileRights.Read)) using (var view =
                                                                map.CreateViewAccessor(
                                                                    0, 128,
                                                                    MemoryMappedFileAccess
                                                                        .Read)) if (DateTime.UtcNow.Ticks -
                                                                                        view.ReadInt64(96) <
                                                                                    150000000)
                view.ReadArray(0, d.sensor, 0, 22);
        }
        catch
        {
        }
        try
        {
            double best = -1;
            foreach (var net in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (net.OperationalStatus != OperationalStatus.Up ||
                    net.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    net.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    continue;
                var stats = net.GetIPStatistics();
                ulong[] cur = { (ulong)stats.BytesReceived, (ulong)stats.BytesSent, GetTickCount64() }, prev;
                double a = 0, b = 0;
                if (traffic.TryGetValue(net.Id, out prev))
                {
                    a = hud_rate(cur[0], prev[0], cur[2] - prev[2]);
                    b = hud_rate(cur[1], prev[1], cur[2] - prev[2]);
                }
                traffic[net.Id] = cur;
                if (net.GetIPProperties().GatewayAddresses.Count == 0)
                    continue;
                if (a + b > best)
                {
                    best = a + b;
                    d.down = a;
                    d.up = b;
                    d.adapter = net.Name;
                    d.speed = net.Speed;
                }
            }
        }
        catch
        {
        }
        if (n > 0 && n % 45 == 0)
            Drives();
        foreach (var drive in DriveInfo.GetDrives())
            try
            {
                if (drive.DriveType == DriveType.Network || !drive.IsReady || drive.TotalSize <= 0)
                    continue;
                Disk disk = new Disk { name = drive.Name.Substring(0, 2), label = drive.VolumeLabel,
                                       free = (ulong)drive.TotalFreeSpace, size = (ulong)drive.TotalSize };
                string[] info;
                if (volumes.TryGetValue(disk.name, out info))
                {
                    disk.id = int.Parse(info[0]);
                    disk.model = info[1];
                    disk.health = info[2];
                }
                d.disks.Add(disk);
            }
            catch
            {
            }
        Q("SELECT DiskReadBytesPersec,DiskWriteBytesPersec,Name FROM " +
          "Win32_PerfFormattedData_PerfDisk_LogicalDisk",
          r =>
          {
              var disk = d.disks.Find(x => x.name == "" + r["Name"]);
              if (disk != null)
              {
                  disk.read = Convert.ToDouble(r["DiskReadBytesPersec"]);
                  disk.write = Convert.ToDouble(r["DiskWriteBytesPersec"]);
              }
          });
        Q("SELECT ProcessorFrequency,PercentProcessorPerformance FROM " +
          "Win32_PerfFormattedData_Counters_ProcessorInformation WHERE Name='_Total'",
          r => d.clock = Convert.ToDouble(r["ProcessorFrequency"]) *
                         Convert.ToDouble(r["PercentProcessorPerformance"]) / 100000);
        if (n % 5 == 0)
        {
            heavySize = 0;
            foreach (var p in Process.GetProcesses())
                using (p)
                try
                {
                    double z = p.WorkingSet64 / G;
                    if (z > heavySize)
                    {
                        heavy = p.ProcessName;
                        heavySize = z;
                    }
                }
                catch
                {
                }
        }
        d.heavy = heavy;
        d.heavySize = heavySize;
        double[] values = { d.cpu, d.gpu, d.ram, d.down + d.up };
        for (int i = 0; i < 4; i++)
        {
            if (old != null && (i != 1 || old.key == d.key))
                d.trace[i].AddRange(old.trace[i]);
            d.trace[i].Add(values[i]);
            if (d.trace[i].Count > 60)
                d.trace[i].RemoveAt(0);
        }
        data = d;
    }
    void Collect()
    {
        Hardware();
        for (int n = 0; !stop; n++)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                Sample(n);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
            Thread.Sleep(Math.Max(100, 1000 - (int)sw.ElapsedMilliseconds));
        }
        if (gpuHandle != IntPtr.Zero)
            nvmlShutdown();
    }
    const int W = 1440;
    int H = 524;
    const string Aqua = "52F7DE", Blue = "6ABEFF", Pink = "FF86CD", Gold = "FFCF63", White = "E6F6FF",
                 Grey = "96B2C8", Dim = "284354", Dark = "0B1726";
    Graphics g;
    static Color C(string s, int alpha = 255)
    {
        return Color.FromArgb(alpha, ColorTranslator.FromHtml("#" + s));
    }
    void B(int x, int y, int w, int h, string c, int alpha = 255)
    {
        if (w <= 0 || h <= 0)
            return;
        using (var brush = new SolidBrush(C(c, alpha))) g.FillRectangle(brush, x, y, w, h);
    }
    void T(string text, int x, int y, string c = White, int size = 15, bool right = false)
    {
        using (var font = new Font("Consolas", size, FontStyle.Bold, GraphicsUnit.Pixel)) using (
            var brush = new SolidBrush(C(c))) using (var fmt =
                                                         new StringFormat(StringFormat.GenericTypographic))
        {
            if (right)
                fmt.Alignment = StringAlignment.Far;
            g.DrawString(text, font, brush, x, y, fmt);
        }
    }
    // Five by seven bitmap lettering.
    static string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ%.-/ ";
    static string[] glyphs =
        ("0E11131519110E 040C040404040E 0E11010204081F 1E01010E01011E 02060A121F0202 1F10101E01011E " +
         "0E10101E11110E 1F010204080808 0E11110E11110E 0E11110F01010E " +
         "0E11111F111111 1E11111E11111E 0F10101010100F 1E11111111111E 1F10101E10101F 1F10101E101010 " +
         "0F10101711110F 1111111F111111 0E04040404040E 0702020212120C 11121418141211 1010101010101F " +
         "111B1515111111 11191513111111 0E11111111110E 1E11111E101010 0E11111115120D 1E11111E141211 " +
         "0F10100E01011E 1F040404040404 1111111111110E 11111111110A04 11111115151B11 11110A040A1111 " +
         "11110A04040404 1F01020408101F 19190204081313 00000000000C0C 0000001F000000 01010204081010 " +
         "00000000000000")
            .Split(' ');
    void Pix(string s, int x, int y, int scale, string color)
    {
        foreach (char ch in s)
        {
            int index = alphabet.IndexOf(ch);
            if (index >= 0)
                for (int j = 0; j < 7; j++)
                {
                    int row = Convert.ToInt32(glyphs[index].Substring(j * 2, 2), 16);
                    for (int i = 0; i < 5; i++)
                        if ((row & (16 >> i)) != 0)
                            B(x + i * scale, y + j * scale, scale, scale, color);
                }
            x += scale * 6;
        }
    }
    static string Cut(string s, int n)
    {
        return s.Length <= n ? s : s.Substring(0, n - 2) + "..";
    }
    static string Rate(double b)
    {
        if (b < 0)
            return "--";
        if (b >= 1048576)
            return (b / 1048576).ToString("0.0") + " MiB/s";
        return (b / 1024).ToString("0.0") + " KiB/s";
    }
    static string Num(int v, string unit)
    {
        return v < 0 ? "--" : v + unit;
    }
    static string Temp(int v)
    {
        return v <= 0 ? "--" : v + "\u00B0C";
    }
    static string Alert(int usage, int temp, string c)
    {
        ulong k = hud_flag((ulong)Math.Max(usage, 0), (ulong)Math.Max(temp, 0));
        return k == 2 ? "FF6479" : k == 1 ? Gold : c;
    }
    void Row(int x, int y, string label, string value, string c = White)
    {
        T(label, x, y, Grey);
        T(value, x + 315, y, c, 15, true);
    }
    void Bar(int x, int y, int w, int percent, string c)
    {
        for (int i = 0; i < w / 7; i++)
            B(x + i * 7, y, 5, 9, i * 100 < percent * (w / 7) ? c : Dim);
    }
    void Plot(int x, int y, List<double> series, string c, double peak)
    {
        for (int j = 0; j <= 3; j++)
            B(x, y + j * 16, 315, 1, Dim, 160);
        for (int j = 0; j < 315; j += 35)
            B(x + j, y, 1, 48, Dim, 100);
        int prev = -1;
        for (int i = 0; i < series.Count; i++)
        {
            if (series[i] < 0)
            {
                prev = -1;
                continue;
            }
            int xx = x + 310 - 5 * (series.Count - 1 - i), h = Math.Min(47, (int)(series[i] * 47 / peak));
            B(xx, y + 48 - h, 5, h, c, 50);
            B(xx, y + 46 - h, 5, 3, c);
            if (prev >= 0)
                B(xx, y + 46 - Math.Max(h, prev), 2, Math.Abs(h - prev) + 2, c);
            prev = h;
        }
    }
    void Card(int i, string title, string detail, string value, string side, string color, Data d)
    {
        int x = 36 + i * 350;
        if (i > 0)
            B(x - 18, 76, 1, 263, Dim);
        B(x, 79, 6, 15, color);
        Pix(title, x + 15, 79, 2, color);
        T(Cut(detail, 26), x + 315, 77, Grey, 14, true);
        Pix(value, x, 110, 5, White);
        T(side, x + 315, 119, color, 19, true);
        Plot(x, 160, d.trace[i], color, i == 3 ? Math.Max(1024, d.trace[i].Max()) : 100);
    }
    void Draw(Data d)
    {
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        B(0, 0, W, H - 18, "07111F", 226);
        for (int i = 1; i <= 4; i++)
            B(i * 5, H - 18 + (i - 1) * 4, W - 10 * i, 4, "07111F", 226);
        for (int i = 2; i < H - 20; i += 4)
            B(2, i, W - 4, 1, "324B66", 32);
        B(0, 0, W, 3, Aqua);
        B(0, 3, 3, H - 21, Aqua);
        B(W - 3, 3, 3, H - 21, Aqua);
        for (int i = 0; i < 4; i++)
        {
            B(i * 5, H - 19 + i * 4, 6, 4, Aqua);
            B(W - 6 - i * 5, H - 19 + i * 4, 6, 4, Aqua);
        }
        B(20, H - 4, W - 40, 3, Aqua);
        for (int i = 0; i < 3; i++)
            B(W / 2 - 24 + i * 18, H - 9, 12, 3, Aqua);
        string[] badge = { "00100000100", "00010001000", "00111111100", "01101110110",
                           "11111111111", "10111111101", "10100000101", "00011011000" };
        for (int j = 0; j < 8; j++)
            for (int i = 0; i < 11; i++)
                if (badge[j][i] == '1')
                    B(34 + i * 4, 18 + j * 4, 4, 4, j < 5 ? Aqua : Blue);
        Pix("SCANLINE", 96, 24, 3, White);
        T("// SYSTEM TELEMETRY", 260, 26, Aqua);
        for (int i = 0; i < 9; i++)
            for (int j = 0; j < 4; j++)
                B(451 + i * 10 - j * 2, 26 + j * 4, 6, 4, Dim);
        var up = TimeSpan.FromMilliseconds(demo ? 30000000 : GetTickCount64());
        T("UP  " + up.Days + "d " + up.Hours.ToString("00") + "h " + up.Minutes.ToString("00") + "m", 578, 26,
          Grey);
        var bat = SystemInformation.PowerStatus;
        T(demo ? "AC  85%"
               : (bat.PowerLineStatus == PowerLineStatus.Online ? "AC" : "BAT") + "  " +
                     (bat.BatteryChargeStatus != BatteryChargeStatus.NoSystemBattery &&
                              bat.BatteryLifePercent >= 0 && bat.BatteryLifePercent <= 1
                          ? Math.Round(100 * bat.BatteryLifePercent) + "%"
                          : "--"),
          755, 26, Gold);
        B(889, 30, 8, 8, Aqua);
        T(demo ? "DEMO" : "LIVE", 907, 26, Aqua);
        T(demo ? "12:34:56" : DateTime.Now.ToString("HH:mm:ss"), 980, 22, White, 21);
        T("DISPLAY 0" + display, 1101, 26, Grey);
        B(1230, 16, 101, 36, pinned ? Aqua : Dim);
        T(pinned ? "UNPIN" : "PIN", 1257, 24, pinned ? Dark : White, 17);
        B(1344, 16, 61, 36, Dim);
        Pix("X", 1367, 23, 3, Pink);
        B(24, 63, W - 48, 1, Dim);
        int ct = d.sensor[0] > 0 ? d.sensor[0] : d.sensor[1];
        Card(0, "CPU", d.cpuName, Num(d.cpu, "%"), Temp(ct), Aqua, d);
        Card(1, "GPU", d.gpuName, Num(d.gpu, "%"), Temp(d.heat), Pink, d);
        Card(2, "RAM", d.ramSpec, d.ram + "%", Temp(d.sensor[2]), Blue, d);
        double net = d.down;
        Card(3, "NET", Cut(d.adapter, 24), (net >= 1048576 ? net / 1048576 : net / 1024).ToString("0.0"),
             net >= 1048576 ? "MiB/s IN" : "KiB/s IN", Gold, d);
        Row(36, 222, "CLOCK / PACKAGE",
            (d.clock > 0 ? d.clock.ToString("0.00") + " GHz" : "--") + " / " +
                Num(d.sensor[3] == 0 ? -1 : d.sensor[3], " W"));
        Row(36, 246, "PROCESSES / THREADS", d.process + " / " + d.threads);
        Row(36, 270, "LOGICAL PROCESSORS", d.cores.Length + " LANES", Aqua);
        int columns = Math.Min(48, d.cores.Length), step = 315 / columns,
            rows = (d.cores.Length + columns - 1) / columns, hh = 34 / rows;
        for (int i = 0; i < d.cores.Length; i++)
        {
            int x = 36 + (i % columns) * step, y = 298 + (i / columns) * hh;
            B(x, y, step - 2, hh - 1, Dim);
            int h = Math.Max(1, d.cores[i] * (hh - 1) / 100);
            B(x, y + hh - 1 - h, step - 2, h, Alert(d.cores[i], 0, Aqua));
        }
        Row(386, 222, "VRAM",
            d.vtotal > 0 ? d.vram.ToString("0.0") + " / " + d.vtotal.ToString("0.0") + " GiB" : "--");
        if (d.shared >= 0)
            Row(386, 246, "SHARED",
                d.shared.ToString("0.00") + " / " + d.sharedTotal.ToString("0.0") + " GiB");
        else
            Row(386, 246, "CORE / POWER", Num(d.mhz, " MHz") + " / " + Num(d.power, " W"));
        Row(386, 270, "ENCODE / DECODE", Num(d.enc, "%") + " / " + Num(d.dec, "%"));
        Row(386, 294, "FAN", d.rpm > 0 ? d.rpm + " RPM" : Num(d.fan, "%"));
        Bar(386, 321, 315, d.vtotal > 0 ? (int)(100 * d.vram / d.vtotal) : 0, Pink);
        Row(736, 222, "IN USE", d.used.ToString("0.0") + " / " + d.total.ToString("0.0") + " GiB");
        Row(736, 246, "AVAILABLE", (d.total - d.used).ToString("0.0") + " GiB");
        Row(736, 270, "CACHE", d.cache.ToString("0.0") + " GiB");
        Row(736, 294, "COMMITTED", d.commit.ToString("0.0") + " / " + d.limit.ToString("0.0") + " GiB");
        Bar(736, 321, 315, d.ram, Alert(d.ram, 0, Blue));
        Row(1086, 222, "DOWNLOAD", Rate(d.down));
        Row(1086, 246, "UPLOAD", Rate(d.up));
        Row(1086, 270, "LINK", d.speed > 0 ? d.speed / 1000000 + " Mbps" : "--");
        Row(1086, 294, "GRAPH", "IN + OUT / 60 SAMPLES", Gold);
        Row(1086, 318, "PEAK", Rate(d.trace[3].Max()));
        B(24, 351, W - 48, 1, Dim);
        for (int i = 0; i < d.disks.Count; i++)
        {
            var v = d.disks[i];
            int x = 36 + (i % 3) * 467, y = 368 + (i / 3) * 116, used = (int)hud_load(v.free, v.size);
            int temp = v.id >= 0 && v.id < 16 ? d.sensor[v.id + 6] : 0;
            string c = Alert(used, 0, Aqua);
            Pix(v.name.Substring(0, 1), x, y, 3, c);
            T(Cut(v.label.ToUpperInvariant(), 15), x + 26, y + 1, White, 16);
            T((v.free / G).ToString("0.0") + " / " + (v.size / G).ToString("0") + " GiB FREE", x + 430, y + 1,
              White, 15, true);
            Bar(x, y + 30, 434, used, c);
            T("R " + Rate(v.read) + "   W " + Rate(v.write), x, y + 51, Grey, 14);
            T(Temp(temp) + "  " + v.health, x + 430, y + 51, Grey, 14, true);
            T(Cut(v.model, 38), x, y + 73, Grey, 14);
            T("USED " + used + "%", x + 430, y + 73, c, 14, true);
            if (i % 3 > 0)
                B(x - 18, y, 1, 90, Dim);
        }
        B(24, H - 55, W - 48, 1, Dim);
        T("TOP RAM   " + Cut(d.heavy, 25) + "  " + d.heavySize.ToString("0.00") + " GiB", 36, H - 42, Blue,
          14);
        T("SENSORS   " + (ct > 0 ? "EXTENDED" : "STANDARD") + "    /    -- UNAVAILABLE", 510, H - 42, Grey,
          14);
        T("RIGHT CLICK  /  OPTIONS", 1401, H - 42, Aqua, 14, true);
    }
    bool pinned, open, blocked, menuOpen, demo;
    int display = 1, extent, scaleWidth = W;
    long last, enter = -1, leave = -1;
    Rectangle screen;
    Screen target;
    Data drawn;
    Stopwatch timer = Stopwatch.StartNew();
    NotifyIcon tray;
    ContextMenuStrip menu;
    System.Windows.Forms.Timer pulse = new System.Windows.Forms.Timer();
    Bitmap Picture(Data d)
    {
        H = 524 + 116 * Math.Max(0, (d.disks.Count - 1) / 3);
        var pic = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
        using (g = Graphics.FromImage(pic)) Draw(d);
        return pic;
    }
    void PaintHud(Data d, bool refresh)
    {
        if (d == null)
            return;
        if (refresh || drawn != d)
        {
            using (var pic = Picture(d))
            {
                scaleWidth = Math.Min(W, screen.Width - 16);
                scaleWidth = Math.Min(scaleWidth, (screen.Height - 14) * W / H);
                using (var scaled = new Bitmap(scaleWidth, H * scaleWidth / W, PixelFormat.Format32bppPArgb))
                {
                    using (var gr = Graphics.FromImage(scaled))
                    {
                        gr.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        if (scaleWidth == W)
                            gr.DrawImageUnscaled(pic, 0, 0);
                        else
                            gr.DrawImage(pic, 0, 0, scaled.Width, scaled.Height);
                    }
                    IntPtr dc = CreateCompatibleDC(IntPtr.Zero), h = scaled.GetHbitmap(Color.FromArgb(0)),
                           old = SelectObject(dc, h);
                    var p = Position();
                    var sz = scaled.Size;
                    var z = Point.Empty;
                    int blend = 0x01ff0000;
                    UpdateLayeredWindow(Handle, IntPtr.Zero, ref p, ref sz, dc, ref z, 0, ref blend, 2);
                    SelectObject(dc, old);
                    DeleteObject(h);
                    DeleteDC(dc);
                }
            }
            drawn = d;
        }
        else
            Location = Position();
    }
    Point Position()
    {
        return new Point(screen.Left + (screen.Width - scaleWidth) / 2,
                         screen.Top -
                             (int)((1000 - hud_slide((ulong)extent)) * (ulong)(H * scaleWidth / W) / 1000));
    }
    void ActivateAt(Screen s)
    {
        target = s;
        screen = s.Bounds;
        display = Array.FindIndex(Screen.AllScreens, x => x.DeviceName == s.DeviceName) + 1;
        open = true;
        leave = -1;
        drawn = null;
    }
    void TogglePin()
    {
        pinned = !pinned;
        if (pinned && !open)
            ActivateAt(Screen.FromPoint(Cursor.Position));
        drawn = null;
    }
    Point? simulate;
    void Poll()
    {
        long now = timer.ElapsedMilliseconds, dt = Math.Min(70, now - last);
        last = now;
        Point p = simulate ?? Cursor.Position;
        Screen s = Screen.FromPoint(p);
        bool edge = p.Y - s.Bounds.Top <= 1;
        if (!edge)
            blocked = false;
        if (!open && !blocked && edge && MouseButtons == MouseButtons.None)
        {
            if (enter < 0)
                enter = now;
            if (now - enter >= 115 && data != null)
                ActivateAt(s);
        }
        else
            enter = -1;
        if (open && !pinned && !menuOpen)
        {
            bool inside = screen.Contains(p) &&
                          (edge || (Math.Abs(p.X - (screen.Left + screen.Width / 2)) <= scaleWidth / 2 + 8 &&
                                    p.Y <= screen.Top + H * scaleWidth / W + 12));
            if (inside)
                leave = -1;
            else if (leave < 0)
                leave = now;
            else if (now - leave > 340)
                open = false;
        }
        int before = extent;
        extent = Math.Max(0, Math.Min(1000, extent + (int)dt * (open ? 4 : -5)));
        pulse.Interval = extent > 0 && extent < 1000 ? 15 : 45;
        if (extent == 0)
        {
            if (Visible)
                Hide();
            return;
        }
        if (data == null)
            return;
        if (before != extent || data != drawn || !Visible)
            PaintHud(data, !Visible);
        if (!Visible)
            Show();
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            menu.Show(Cursor.Position);
            return;
        }
        int x = e.X * W / scaleWidth, y = e.Y * W / scaleWidth;
        if (y >= 14 && y <= 56)
        {
            if (x >= 1230 && x <= 1331)
                TogglePin();
            if (x >= 1344 && x <= 1405)
                Close();
        }
    }
    void Probe()
    {
        try
        {
            var psi = new ProcessStartInfo(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sensors", "Probe.exe"), pid.ToString()) {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sensors")
            };
            Process.Start(psi);
        }
        catch
        {
        }
    }
    Scan()
    {
        Text = "Scanline";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        ShowInTaskbar = false;
        menu = new ContextMenuStrip();
        menu.Opening += delegate
        {
            menuOpen = true;
        };
        menu.Closed += delegate
        {
            menuOpen = false;
        };
        menu.Items.Add("Pin / unpin panel", null, delegate { TogglePin(); });
        var gpuList = new ToolStripMenuItem("Graphics adapter");
        menu.Items.Add(gpuList);
        menu.Opening += delegate
        {
            while (gpuList.DropDownItems.Count > 0)
                gpuList.DropDownItems[0].Dispose();
            var list = cards;
            foreach (var card in list)
            {
                var item =
                    new ToolStripMenuItem(card.Name) { Checked = data != null && data.key == card.Key };
                item.Click += delegate
                {
                    selected = card.Key;
                };
                gpuList.DropDownItems.Add(item);
            }
            gpuList.Enabled = list.Length > 0;
        };
        if (File.Exists(Path.Combine("sensors", "Probe.exe")))
            menu.Items.Add("Extended sensors (administrator)...", null, delegate { Probe(); });
        menu.Items.Add("Exit Scanline", null, delegate { Close(); });
        tray = new NotifyIcon { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath),
                                Text = "Scanline | Top edge monitor", ContextMenuStrip = menu };
        tray.DoubleClick += delegate
        {
            TogglePin();
        };
        FormClosed += delegate
        {
            stop = true;
            tray.Visible = false;
            tray.Dispose();
            pulse.Stop();
            Application.ExitThread();
        };
        pulse.Tick += delegate
        {
            Poll();
        };
    }
    [STAThread]
    static void Main(string[] args)
    {
        SetProcessDPIAware();
        Application.EnableVisualStyles();
        Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);
        if (args.Length > 0)
        {
            using (var a = new Scan())
            {
                if (args[0] == "demo")
                {
                    a.Demo();
                    return;
                }
                a.Hardware();
                for (int i = 0; i < 5; i++)
                {
                    a.Sample(i);
                    Thread.Sleep(550);
                }
                using (var pic = a.Picture(a.data)) pic.Save("preview.png", ImageFormat.Png);
                if (args[0] == "test")
                {
                    VerifyAdapters();
                    foreach (var card in a.cards)
                    {
                        a.selected = card.Key;
                        a.Sample(1);
                        if (a.data.key != card.Key)
                            Environment.Exit(14);
                        Console.WriteLine(card.Name + " load=" + a.data.gpu + " shared=" + a.data.shared +
                                          " dedicated=" + a.data.vram + " temp=" + a.data.heat);
                    }
                    var handle = a.Handle;
                    foreach (var display in Screen.AllScreens)
                    {
                        var box = display.Bounds;
                        a.simulate = new Point(box.Left + box.Width / 2, box.Top);
                        for (int j = 0; j < 24; j++)
                        {
                            a.Poll();
                            Application.DoEvents();
                            Thread.Sleep(22);
                        }
                        if (!a.Visible || a.Top != box.Top ||
                            a.Left != box.Left + (box.Width - a.scaleWidth) / 2 || a.Width != a.scaleWidth ||
                            a.Height != a.H * a.scaleWidth / W)
                            Environment.Exit(11);
                        a.TogglePin();
                        a.simulate = new Point(box.Left + 50, box.Bottom - 1);
                        a.Poll();
                        if (!a.pinned || !a.open)
                            Environment.Exit(12);
                        a.TogglePin();
                        for (int j = 0; j < 32; j++)
                        {
                            a.Poll();
                            Application.DoEvents();
                            Thread.Sleep(22);
                        }
                        if (a.Visible || a.open)
                            Environment.Exit(13);
                    }
                }
            }
            return;
        }
        using (var mutex = new Mutex(false, "Local\\ScanlineMonitor"))
        {
            try
            {
                if (!mutex.WaitOne(0))
                    return;
            }
            catch (AbandonedMutexException)
            {
            }
            using (var a = new Scan())
            {
                var h = a.Handle;
                a.tray.Visible = true;
                new Thread(a.Collect) { IsBackground = true }.Start();
                a.pulse.Start();
                Application.Run();
            }
            mutex.ReleaseMutex();
        }
    }
}
