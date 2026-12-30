using System.Runtime.InteropServices;

namespace Optimizer.Native;

public sealed class ProcessorTimesNative : IDisposable
{
    private long[] _lastIdle = [];
    private long[] _lastKernel = [];
    private long[] _lastUser = [];
    private IntPtr _buffer;
    private int _bufferBytes;
    private bool _hasSample;

    public int ProcessorCount { get; private set; }

    public bool TrySample(Span<byte> usagePercent)
    {
        if (!TryRead(out var count))
        {
            return false;
        }

        if (usagePercent.Length < count)
        {
            return false;
        }

        var infoSize = Marshal.SizeOf<NativeMethods.ProcessorPerformanceInformation>();
        if (!_hasSample || _lastIdle.Length != count)
        {
            EnsureHistory(count);
            for (var i = 0; i < count; i++)
            {
                var info = ReadInfo(i, infoSize);
                _lastIdle[i] = info.IdleTime;
                _lastKernel[i] = info.KernelTime;
                _lastUser[i] = info.UserTime;
                usagePercent[i] = 0;
            }

            _hasSample = true;
            ProcessorCount = count;
            return true;
        }

        for (var i = 0; i < count; i++)
        {
            var info = ReadInfo(i, infoSize);
            var idleDelta = info.IdleTime - _lastIdle[i];
            var kernelDelta = info.KernelTime - _lastKernel[i];
            var userDelta = info.UserTime - _lastUser[i];
            _lastIdle[i] = info.IdleTime;
            _lastKernel[i] = info.KernelTime;
            _lastUser[i] = info.UserTime;

            var total = kernelDelta + userDelta;
            if (total <= 0)
            {
                usagePercent[i] = 0;
                continue;
            }

            var busy = total - idleDelta;
            usagePercent[i] = (byte)Math.Clamp((int)Math.Round(busy * 100.0 / total), 0, 100);
        }

        ProcessorCount = count;
        return true;
    }

    public void Reset()
    {
        _hasSample = false;
    }

    public void Dispose()
    {
        if (_buffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
            _bufferBytes = 0;
        }
    }

    private bool TryRead(out int count)
    {
        count = 0;
        var infoSize = Marshal.SizeOf<NativeMethods.ProcessorPerformanceInformation>();
        var needed = infoSize * Math.Max(Environment.ProcessorCount, 1);
        EnsureBuffer(needed + infoSize);
        var status = NativeMethods.NtQuerySystemInformation(
            NativeMethods.SystemProcessorPerformanceInformation,
            _buffer,
            _bufferBytes,
            out var written);
        if (status != 0 || written < infoSize)
        {
            return false;
        }

        count = written / infoSize;
        return count > 0;
    }

    private NativeMethods.ProcessorPerformanceInformation ReadInfo(int index, int infoSize) =>
        Marshal.PtrToStructure<NativeMethods.ProcessorPerformanceInformation>(_buffer + (index * infoSize));

    private void EnsureHistory(int count)
    {
        _lastIdle = new long[count];
        _lastKernel = new long[count];
        _lastUser = new long[count];
    }

    private void EnsureBuffer(int bytes)
    {
        if (_buffer != IntPtr.Zero && _bufferBytes >= bytes)
        {
            return;
        }

        Dispose();
        _bufferBytes = bytes;
        _buffer = Marshal.AllocHGlobal(_bufferBytes);
    }
}
