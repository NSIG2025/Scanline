using System;
using System.Drawing.Imaging;

// Render a shareable example without reading process or volume names.
partial class Scan
{
    void Demo()
    {
        demo = true;
        var d = new Data { cpuName = "AMD Ryzen 7 7700",
                           gpuName = "AMD Radeon RX 7800 XT",
                           ramSpec = "2 DIMMs / 6000 MT/s",
                           cpu = 37,
                           clock = 4.50,
                           process = 176,
                           threads = 2473,
                           gpu = 68,
                           heat = 63,
                           shared = 0.6,
                           sharedTotal = 16,
                           vram = 9.6,
                           vtotal = 16,
                           enc = 0,
                           dec = 8,
                           rpm = 1420,
                           total = 32,
                           ram = 43,
                           used = 13.8,
                           cache = 8.1,
                           commit = 18.3,
                           limit = 48,
                           adapter = "Ethernet",
                           speed = 1000000000,
                           down = 3600000,
                           up = 176000,
                           heavy = "Blender",
                           heavySize = 3.6,
                           cores = new int[16] };
        d.sensor[0] = 52;
        d.sensor[3] = 48;
        var rand = new Random(141);
        for (int i = 0; i < 16; i++)
            d.cores[i] = rand.Next(10, 80);
        for (int t = 0; t < 60; t++)
        {
            d.trace[0].Add(28 + Math.Sin(t * .5) * 10 + rand.Next(22));
            d.trace[1].Add(52 + Math.Sin(t * .35) * 15 + rand.Next(22));
            d.trace[2].Add(33 + t / 6 + rand.Next(3));
            d.trace[3].Add(600000 + Math.Abs(Math.Sin(t * .18)) * 4000000 + rand.Next(1600000));
        }
        for (int i = 0; i < 3; i++)
            d.disks.Add(new Disk { name = "CDE"[i] + ":",
                                   label = new[] { "System", "Games", "Archive" }[i],
                                   free = (ulong)(new[] { 154, 280, 1540 }[i] * G),
                                   size = (ulong)(512 * G * (1 << i)),
                                   model = new[] { "NVMe SSD", "SATA SSD", "USB HDD" }[i], health = "OK",
                                   read = rand.Next(8000000), write = rand.Next(1000000) });
        using (var pic = Picture(d)) pic.Save("demo.png", ImageFormat.Png);
    }
}
