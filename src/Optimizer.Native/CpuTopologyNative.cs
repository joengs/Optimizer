using System.Runtime.InteropServices;

namespace Optimizer.Native;

public sealed class CpuLogicalProcessor
{
    public uint CpuSetId { get; init; }
    public ushort Group { get; init; }
    public byte LogicalProcessorIndex { get; init; }
    public byte CoreIndex { get; init; }
    public byte LastLevelCacheIndex { get; init; }
}

public sealed class CpuTopology
{
    public int PhysicalCoreCount { get; init; }
    public int LogicalProcessorCount { get; init; }
    public bool HasSmt { get; init; }
    public int CacheGroupCount { get; init; }
    public ulong AllProcessorsMask { get; init; }
    public ulong PhysicalCoresMask { get; init; }
    public ulong OneCcdMask { get; init; }
    public IReadOnlyList<CpuLogicalProcessor> Processors { get; init; } = [];

    public ulong BuildGameMask(bool physicalCoresOnly, bool oneCcd)
    {
        var mask = AllProcessorsMask;
        if (oneCcd && CacheGroupCount > 1)
        {
            mask &= OneCcdMask;
        }

        if (physicalCoresOnly && HasSmt)
        {
            mask &= PhysicalCoresMask;
        }

        return mask == 0 ? AllProcessorsMask : mask;
    }

    public uint[] GetCpuSetIds(ulong mask)
    {
        return Processors
            .Where(processor => processor.Group == 0 && (mask & (1UL << processor.LogicalProcessorIndex)) != 0)
            .Select(processor => processor.CpuSetId)
            .ToArray();
    }
}

public static class CpuTopologyNative
{
    private static readonly object Gate = new();
    private static CpuTopology? _cached;

    public static CpuTopology Read()
    {
        lock (Gate)
        {
            return _cached ??= ReadUncached();
        }
    }

    private static CpuTopology ReadUncached()
    {
        var processors = ReadCpuSets();
        if (processors.Count == 0)
        {
            var fallbackMask = Environment.ProcessorCount >= 64
                ? ulong.MaxValue
                : (1UL << Environment.ProcessorCount) - 1;
            return new CpuTopology
            {
                PhysicalCoreCount = Environment.ProcessorCount,
                LogicalProcessorCount = Environment.ProcessorCount,
                AllProcessorsMask = fallbackMask,
                PhysicalCoresMask = fallbackMask,
                OneCcdMask = fallbackMask
            };
        }

        var group0 = processors.Where(processor => processor.Group == 0 && processor.LogicalProcessorIndex < 64).ToList();
        ulong allMask = 0;
        foreach (var processor in group0)
        {
            allMask |= 1UL << processor.LogicalProcessorIndex;
        }

        var cores = group0
            .GroupBy(processor => processor.CoreIndex)
            .Select(group => group.OrderBy(processor => processor.LogicalProcessorIndex).First())
            .ToList();
        ulong physicalMask = 0;
        foreach (var processor in cores)
        {
            physicalMask |= 1UL << processor.LogicalProcessorIndex;
        }

        var ccdMasks = ReadDieMasks();
        if (ccdMasks.Count == 0)
        {
            ccdMasks = group0
                .GroupBy(processor => processor.LastLevelCacheIndex)
                .Select(group =>
                {
                    ulong mask = 0;
                    foreach (var processor in group)
                    {
                        mask |= 1UL << processor.LogicalProcessorIndex;
                    }

                    return mask;
                })
                .Where(mask => mask != 0)
                .ToList();
        }

        var oneCcdMask = ccdMasks
            .OrderByDescending(CountBits)
            .ThenBy(mask => mask)
            .FirstOrDefault();
        if (oneCcdMask == 0)
        {
            oneCcdMask = allMask;
        }

        return new CpuTopology
        {
            PhysicalCoreCount = cores.Count,
            LogicalProcessorCount = group0.Count,
            HasSmt = group0.Count > cores.Count,
            CacheGroupCount = ccdMasks.Count == 0 ? 1 : ccdMasks.Count,
            AllProcessorsMask = allMask,
            PhysicalCoresMask = physicalMask == 0 ? allMask : physicalMask,
            OneCcdMask = oneCcdMask,
            Processors = processors
        };
    }

    private static List<CpuLogicalProcessor> ReadCpuSets()
    {
        var processors = new List<CpuLogicalProcessor>();
        NativeMethods.GetSystemCpuSetInformation(IntPtr.Zero, 0, out var length, IntPtr.Zero, 0);
        if (length == 0)
        {
            return processors;
        }

        var buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!NativeMethods.GetSystemCpuSetInformation(buffer, length, out length, IntPtr.Zero, 0))
            {
                return processors;
            }

            var offset = 0;
            while (offset + 8 <= length)
            {
                var size = Marshal.ReadInt32(buffer, offset);
                var type = Marshal.ReadInt32(buffer, offset + 4);
                if (size <= 0)
                {
                    break;
                }

                if (type == 0 && offset + 17 < length)
                {
                    processors.Add(new CpuLogicalProcessor
                    {
                        CpuSetId = (uint)Marshal.ReadInt32(buffer, offset + 8),
                        Group = (ushort)Marshal.ReadInt16(buffer, offset + 12),
                        LogicalProcessorIndex = Marshal.ReadByte(buffer, offset + 14),
                        CoreIndex = Marshal.ReadByte(buffer, offset + 15),
                        LastLevelCacheIndex = Marshal.ReadByte(buffer, offset + 16)
                    });
                }

                offset += size;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return processors;
    }

    private static List<ulong> ReadDieMasks()
    {
        var masks = new List<ulong>();
        var length = 0;
        NativeMethods.GetLogicalProcessorInformationEx(5, IntPtr.Zero, ref length);
        if (length <= 0)
        {
            return masks;
        }

        var buffer = Marshal.AllocHGlobal(length);
        try
        {
            if (!NativeMethods.GetLogicalProcessorInformationEx(5, buffer, ref length))
            {
                return masks;
            }

            var offset = 0;
            while (offset + 40 <= length)
            {
                var size = Marshal.ReadInt32(buffer, offset + 4);
                if (size <= 0)
                {
                    break;
                }

                var mask = (ulong)Marshal.ReadInt64(buffer, offset + 32);
                if (mask != 0)
                {
                    masks.Add(mask);
                }

                offset += size;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return masks;
    }

    private static int CountBits(ulong mask)
    {
        var count = 0;
        while (mask != 0)
        {
            count += (int)(mask & 1);
            mask >>= 1;
        }

        return count;
    }
}
