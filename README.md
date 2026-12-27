# Scanline

**My first project with the Blood programming language!** I built Scanline because I wanted to try out Blood. It turned into a cool little program that I wanted to give away to everyone. Enjoy it, change it, and share it.

Move your pointer to the top of a screen and a translucent, pixel-art PC monitor slides down. Move away and it slides back up. No account, startup registration or installer.

[**Download Scanline for Windows x64**](https://github.com/NSIG2025/Scanline/releases/latest/download/Scanline-windows-x64.zip) · [Release notes](https://github.com/NSIG2025/Scanline/releases) · [Report a problem](https://github.com/NSIG2025/Scanline/issues)

![Scanline demo showing CPU, GPU, memory, network and storage](demo.png)

*Rendered by Scanline with simulated readings. The pictured AMD hardware is an example.*

## Try it

1. Extract the ZIP into a folder you control. Keep **Scanline.exe** and **scan.dll** together.
2. Run **Scanline.exe**. Look for the turquoise pixel icon in the notification area. Give the first hardware scan a few seconds.
3. Hold your pointer against the top edge of a display. Use **PIN** to keep it open, or double-click the tray icon. **X** closes the app.
4. Right-click the panel or tray icon and choose **Graphics adapter** to switch GPUs.

The portable build is unsigned. It targets 64-bit Windows 10 and 11 with .NET Framework 4.8. Blood is only needed to build from source.

## What's on the panel

- **CPU** — utilization, logical processor meters, estimated clock, process and thread counts.
- **GPU** — utilization, graphics memory, video encode/decode, and driver-dependent temperature and fan data. A single supported NVIDIA GPU can also report clock and watts through NVML.
- **Memory** — used, available, cached and committed RAM, memory configuration and the process with the largest working set.
- **Network** — receive/send rates, recent peak and link speed for the busiest connected adapter with a gateway.
- **Storage** — free space, capacity, read/write rates, model and Windows health status for ready local drive letters. Removable volumes appear and disappear automatically. Model and health details refresh less frequently.
- **System** — uptime, battery, power source, clock and active display.

The graphs retain up to 60 samples in memory. Collection runs locally. Live screenshots may contain volume labels and process names.

## Compatibility

Windows processor counters work independently of CPU brand. Scanline matches AMD, Intel and NVIDIA cards to Windows counters using DXGI adapter IDs. Windows GPU load reflects the busiest engine. On hybrid PCs, use the adapter menu to choose a different GPU.

Tested on an Intel CPU with Intel UHD and NVIDIA RTX graphics and three displays. AMD adapter selection and counter aggregation have synthetic tests. AMD hardware testing is still welcome. Some virtual, remote or older display drivers lack GPU counters. A dash means the reading is unavailable.

### Optional sensors

The portable ZIP runs without administrator rights. CPU, memory and disk temperatures need additional sensor support and may remain unavailable. To try the optional helper, download the source, place the portable files beside build-sensors.ps1, and run that script in PowerShell. It downloads and verifies LibreHardwareMonitor 0.9.6 from its official release and compiles Probe.cs. Restart Scanline, right-click and choose **Extended sensors**. Only approve a helper you built and trust. The helper runs elevated until Scanline exits. Some readings require additional drivers.

## Build and test

I used [Blood](https://github.com/anomalyco/blood) for the native calculations behind load, transfer rates, warning thresholds and slide animation. C# handles Windows sensors, graphics and the system tray.

Use Blood 0.0.25 with its Windows build prerequisites and the .NET Framework 4.8 compiler. Put blood on PATH or set BLOOD_CMD to the full path of your Blood executable or wrapper. From a Windows command prompt in the source folder, run

~~~bat
blood test
build.cmd
start /wait Scanline.exe test
~~~

The last command checks GPU counters and exercises the drop-down on each screen. It writes a local preview.png containing live readings. Exit code zero means it passed. Run Scanline.exe demo to render demo.png using sample data.

## License

[MIT](LICENSE). The [notices](notices/) cover Blood and its dependencies. The optional [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) component is distributed separately by its authors under its own license.
