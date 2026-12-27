using System;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using LibreHardwareMonitor.Hardware;
class Probe
{
    static int[] data;
    static void Inspect(IHardware h)
    {
        try
        {
            h.Update();
            foreach (var s in h.Sensors)
            {
                if (!s.Value.HasValue)
                    continue;
                int v = (int)Math.Round(s.Value.Value);
                string kind = h.HardwareType.ToString(), name = s.Name.ToLowerInvariant();
                if (s.SensorType == SensorType.Temperature && v > 0 && v < 150)
                {
                    if (kind == "Cpu")
                    {
                        if ((name.Contains("package") || name.Contains("tctl") || name.Contains("tdie")))
                            data[0] = v;
                        else if ((name.Contains("core") || name.Contains("ccd")))
                            data[1] = Math.Max(v, data[1]);
                    }
                    if (kind.Contains("Memory"))
                        data[2] = Math.Max(data[2], v);
                    if (kind == "Storage")
                    {
                        int id;
                        if (int.TryParse(h.Identifier.ToString().Split('/').Last(), out id) && id >= 0 &&
                            id < 16)
                            data[6 + id] = Math.Max(v, data[6 + id]);
                    }
                }
                if (kind == "Cpu" && s.SensorType == SensorType.Power && name.Contains("package"))
                    data[3] = v;
                if (s.SensorType == SensorType.Fan)
                    data[4] = Math.Max(data[4], v);
                if (kind == "GpuIntel" && s.SensorType == SensorType.Load && name.Contains("3d"))
                    data[5] = v + 1;
            }
            foreach (var child in h.SubHardware)
                Inspect(child);
        }
        catch
        {
        }
    }
    static void Main(string[] a)
    {
        bool test = a.Length == 0;
        var pc = new Computer { IsCpuEnabled = true, IsMemoryEnabled = true, IsStorageEnabled = true,
                                IsGpuEnabled = true };
        try
        {
            var parent = test ? null : Process.GetProcessById(int.Parse(a[0]));
            using (var map = MemoryMappedFile.CreateNew("Local\\ScanlineProbe" + (test ? "Test" : a[0]),
                                                        128)) using (var view = map.CreateViewAccessor())
            {
                pc.Open();
                do
                {
                    data = new int[22];
                    foreach (var h in pc.Hardware)
                        Inspect(h);
                    if (test)
                    {
                        Console.WriteLine(string.Join(",", data));
                        foreach (var h in pc.Hardware)
                            Console.WriteLine(h.Identifier + " " + h.Name);
                        break;
                    }
                    view.WriteArray(0, data, 0, data.Length);
                    view.Write(96, DateTime.UtcNow.Ticks);
                } while (!parent.WaitForExit(3000));
            }
        }
        catch (Exception e)
        {
            if (test)
                Console.WriteLine(e.Message);
        }
        finally
        {
            try
            {
                pc.Close();
            }
            catch
            {
            }
        }
    }
}
