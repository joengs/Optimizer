namespace Optimizer.Native;

public sealed class SystemMetrics
{
    public double CpuPercent { get; init; }
    public ulong TotalMemoryBytes { get; init; }
    public ulong AvailableMemoryBytes { get; init; }
    public uint MemoryLoadPercent { get; init; }
    public ulong DedicatedVideoTotalBytes { get; init; }
    public ulong DedicatedVideoUsedBytes { get; init; }
    public string GpuName { get; init; } = "GPU";
}

public sealed class SystemMetricsNative : IDisposable
{
    private readonly GpuMemoryNative _gpu = new();
    private ulong _lastIdle;
    private ulong _lastKernel;
    private ulong _lastUser;
    private bool _hasSample;
    private bool _disposed;

    public SystemMetrics Sample()
    {
        var cpu = SampleCpu();
        var memory = new NativeMethods.MemoryStatusEx { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MemoryStatusEx>() };
        NativeMethods.GlobalMemoryStatusEx(ref memory);
        var gpu = _gpu.Sample();
        return new SystemMetrics
        {
            CpuPercent = cpu,
            TotalMemoryBytes = memory.TotalPhys,
            AvailableMemoryBytes = memory.AvailPhys,
            MemoryLoadPercent = memory.MemoryLoad,
            DedicatedVideoTotalBytes = gpu.DedicatedTotalBytes,
            DedicatedVideoUsedBytes = gpu.DedicatedUsedBytes,
            GpuName = gpu.AdapterName
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gpu.Dispose();
    }

    private double SampleCpu()
    {
        if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return 0;
        }

        var idleValue = idle.ToUInt64();
        var kernelValue = kernel.ToUInt64();
        var userValue = user.ToUInt64();

        if (!_hasSample)
        {
            _lastIdle = idleValue;
            _lastKernel = kernelValue;
            _lastUser = userValue;
            _hasSample = true;
            return 0;
        }

        var idleDelta = idleValue - _lastIdle;
        var kernelDelta = kernelValue - _lastKernel;
        var userDelta = userValue - _lastUser;
        _lastIdle = idleValue;
        _lastKernel = kernelValue;
        _lastUser = userValue;

        var total = kernelDelta + userDelta;
        if (total == 0)
        {
            return 0;
        }

        var busy = total - idleDelta;
        return Math.Clamp(busy * 100.0 / total, 0, 100);
    }
}
