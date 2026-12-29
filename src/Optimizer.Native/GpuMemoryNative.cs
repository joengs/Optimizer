using System.Runtime.InteropServices;

namespace Optimizer.Native;

public sealed class GpuMemorySample
{
    public ulong DedicatedTotalBytes { get; init; }
    public ulong DedicatedUsedBytes { get; init; }
    public string AdapterName { get; init; } = "GPU";
}

public sealed class GpuMemoryNative : IDisposable
{
    private static readonly Guid DxgiFactory1Iid = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private IntPtr _query;
    private IntPtr _counter;
    private bool _pdhReady;
    private bool _disposed;
    private GpuMemorySample? _adapter;
    private ulong _lastUsedBytes;

    public GpuMemoryNative()
    {
        TryOpenPdh();
    }

    public GpuMemorySample Sample()
    {
        var adapter = _adapter ??= ReadPrimaryAdapter();
        var used = ReadDedicatedUsedBytes();
        if (adapter.DedicatedTotalBytes > 0 && used > adapter.DedicatedTotalBytes)
        {
            used = adapter.DedicatedTotalBytes;
        }

        return new GpuMemorySample
        {
            DedicatedTotalBytes = adapter.DedicatedTotalBytes,
            DedicatedUsedBytes = used,
            AdapterName = adapter.AdapterName
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_query != IntPtr.Zero)
        {
            NativeMethods.PdhCloseQuery(_query);
            _query = IntPtr.Zero;
            _counter = IntPtr.Zero;
        }
    }

    private void TryOpenPdh()
    {
        if (NativeMethods.PdhOpenQuery(null, IntPtr.Zero, out _query) != 0)
        {
            _query = IntPtr.Zero;
            return;
        }

        if (NativeMethods.PdhAddEnglishCounter(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out _counter) != 0)
        {
            NativeMethods.PdhCloseQuery(_query);
            _query = IntPtr.Zero;
            _counter = IntPtr.Zero;
            return;
        }

        NativeMethods.PdhCollectQueryData(_query);
        _pdhReady = true;
    }

    private ulong ReadDedicatedUsedBytes()
    {
        if (!_pdhReady || _query == IntPtr.Zero || _counter == IntPtr.Zero)
        {
            return 0;
        }

        if (NativeMethods.PdhCollectQueryData(_query) != 0)
        {
            return 0;
        }

        var used = ReadDedicatedUsedBytesOnce();
        if (used > 0)
        {
            _lastUsedBytes = used;
            return used;
        }

        return _lastUsedBytes;
    }

    private ulong ReadDedicatedUsedBytesOnce()
    {
        uint bufferSize = 0;
        var status = NativeMethods.PdhGetFormattedCounterArray(_counter, NativeMethods.PdhFmtLarge, ref bufferSize, out _, IntPtr.Zero);
        if (status != NativeMethods.PdhMoreData || bufferSize == 0)
        {
            return 0;
        }

        var buffer = Marshal.AllocHGlobal((int)bufferSize);
        try
        {
            status = NativeMethods.PdhGetFormattedCounterArray(_counter, NativeMethods.PdhFmtLarge, ref bufferSize, out var itemCount, buffer);
            if (status != 0 || itemCount == 0)
            {
                return 0;
            }

            ulong total = 0;
            var itemSize = Marshal.SizeOf<NativeMethods.PdhFmtCounterValueItem>();
            for (var i = 0; i < itemCount; i++)
            {
                var item = Marshal.PtrToStructure<NativeMethods.PdhFmtCounterValueItem>(buffer + (i * itemSize));
                if (item.Value.LargeValue > 0)
                {
                    total += (ulong)item.Value.LargeValue;
                }
            }

            return total;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static GpuMemorySample ReadPrimaryAdapter()
    {
        var iid = DxgiFactory1Iid;
        if (NativeMethods.CreateDXGIFactory1(ref iid, out var factory) != 0 || factory == IntPtr.Zero)
        {
            return new GpuMemorySample();
        }

        try
        {
            GpuMemorySample? best = null;
            for (uint index = 0; ; index++)
            {
                var adapter = EnumAdapter(factory, index);
                if (adapter == IntPtr.Zero)
                {
                    break;
                }

                try
                {
                    if (!TryGetAdapterDesc(adapter, out var desc))
                    {
                        continue;
                    }

                    var dedicated = desc.DedicatedVideoMemory.ToUInt64();
                    if (dedicated == 0)
                    {
                        continue;
                    }

                    if (best is null || dedicated > best.DedicatedTotalBytes)
                    {
                        best = new GpuMemorySample
                        {
                            DedicatedTotalBytes = dedicated,
                            AdapterName = string.IsNullOrWhiteSpace(desc.Description) ? "GPU" : desc.Description.Trim()
                        };
                    }
                }
                finally
                {
                    Release(adapter);
                }
            }

            return best ?? new GpuMemorySample();
        }
        finally
        {
            Release(factory);
        }
    }

    private static IntPtr EnumAdapter(IntPtr factory, uint index)
    {
        var enumAdapters1 = GetMethod<EnumAdapters1Delegate>(factory, 12);
        var result = enumAdapters1(factory, index, out var adapter);
        return result == 0 ? adapter : IntPtr.Zero;
    }

    private static bool TryGetAdapterDesc(IntPtr adapter, out NativeMethods.DxgiAdapterDesc desc)
    {
        desc = default;
        var getDesc = GetMethod<GetDescDelegate>(adapter, 8);
        return getDesc(adapter, out desc) == 0;
    }

    private static void Release(IntPtr unknown)
    {
        var release = GetMethod<ReleaseDelegate>(unknown, 2);
        release(unknown);
    }

    private static T GetMethod<T>(IntPtr unknown, int slot) where T : Delegate
    {
        var vtable = Marshal.ReadIntPtr(unknown);
        var method = Marshal.ReadIntPtr(vtable, slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(method);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumAdapters1Delegate(IntPtr factory, uint adapterIndex, out IntPtr adapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDescDelegate(IntPtr adapter, out NativeMethods.DxgiAdapterDesc desc);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ReleaseDelegate(IntPtr unknown);
}
