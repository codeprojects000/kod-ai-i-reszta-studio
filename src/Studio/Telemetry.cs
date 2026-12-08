using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace KaiLocal
{
    public sealed class HardwareSample
    {
        public long Milliseconds { get; set; }
        public double? Cpu { get; set; }
        public double? Gpu { get; set; }
        public double? Ram { get; set; }
        public double? Vram { get; set; }
        public double? GpuTemperature { get; set; }
    }

    internal sealed class HardwareSession
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Length, Load;
            public ulong Physical, Available, Page, AvailablePage, Virtual, AvailableVirtual, Extended;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct NvidiaUtilization { public uint Gpu, Memory; }
        [StructLayout(LayoutKind.Sequential)]
        private struct NvidiaMemory { public ulong Total, Free, Used; }

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] private static extern int nvmlShutdown();
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvidiaUtilization usage);
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NvidiaMemory memory);
        [DllImport("nvml.dll")] private static extern int nvmlDeviceGetTemperature(IntPtr device, uint type, out uint temperature);

        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly TaskCompletionSource<bool> ready = new TaskCompletionSource<bool>();
        private readonly List<HardwareSample> samples = new List<HardwareSample>();
        private readonly Stopwatch watch = new Stopwatch();
        private Task work;
        private long previousIdle, previousTotal;
        private bool haveCpu, nvidiaInitialized;
        private IntPtr nvidia;

        public Task Start()
        {
            if (work != null) return ready.Task;
            work = Task.Run(async delegate
            {
                try
                {
                    try
                    {
                        nvidiaInitialized = nvmlInit_v2() == 0;
                        if (nvidiaInitialized && nvmlDeviceGetHandleByIndex_v2(0, out nvidia) != 0) nvidia = IntPtr.Zero;
                    }
                    catch (DllNotFoundException) { }
                    catch (EntryPointNotFoundException) { }
                    catch (BadImageFormatException) { }
                    Cpu();
                    await Task.Delay(130).ConfigureAwait(false);
                    samples.Add(Sample());
                    watch.Start();
                    ready.TrySetResult(true);
                    while (!stop.IsCancellationRequested)
                    {
                        await Task.Delay(900, stop.Token).ConfigureAwait(false);
                        if (samples.Count < 720) samples.Add(Sample());
                    }
                }
                catch (OperationCanceledException) { }
                finally
                {
                    if (watch.IsRunning)
                    {
                        Cpu();
                        // Measure CPU in a short interval after generation has ended.
                        Thread.Sleep(130);
                        samples.Add(Sample());
                    }
                    if (nvidiaInitialized) nvmlShutdown();
                    ready.TrySetResult(true);
                }
            });
            return ready.Task;
        }

        public async Task<HardwareSample[]> Finish()
        {
            stop.Cancel();
            try { if (work != null) await work.ConfigureAwait(false); }
            finally { stop.Dispose(); }
            return samples.ToArray();
        }

        private double? Cpu()
        {
            long idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user)) return null;
            long total = kernel + user;
            long delta = total - previousTotal;
            double? load = haveCpu && delta > 0 ? (double?)Math.Max(0, Math.Min(100, 100.0 * (delta - (idle - previousIdle)) / delta)) : null;
            haveCpu = true;
            previousTotal = total;
            previousIdle = idle;
            return load;
        }

        private HardwareSample Sample()
        {
            var sample = new HardwareSample { Milliseconds = watch.ElapsedMilliseconds, Cpu = Cpu() };
            var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (GlobalMemoryStatusEx(ref memory) && memory.Physical > 0)
                sample.Ram = (memory.Physical - memory.Available) / 1073741824.0;
            if (nvidia == IntPtr.Zero) return sample;
            try
            {
                NvidiaUtilization usage;
                NvidiaMemory graphics;
                uint degrees;
                if (nvmlDeviceGetUtilizationRates(nvidia, out usage) == 0) sample.Gpu = usage.Gpu;
                if (nvmlDeviceGetMemoryInfo(nvidia, out graphics) == 0) sample.Vram = graphics.Used / 1073741824.0;
                if (nvmlDeviceGetTemperature(nvidia, 0, out degrees) == 0) sample.GpuTemperature = degrees;
            }
            catch (EntryPointNotFoundException) { }
            return sample;
        }
    }
}
