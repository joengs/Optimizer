namespace Optimizer.Core.Models;

public sealed class SuspendedProcessRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime? StartTimeUtc { get; set; }
}

public sealed class PriorityRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime? StartTimeUtc { get; set; }
    public uint PriorityClass { get; set; }
}

public sealed class ServiceRecord
{
    public string Name { get; set; } = "";
    public bool WasRunning { get; set; }
}

public sealed class BoostSnapshot
{
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public Guid? PreviousPowerScheme { get; set; }
    public string? ActiveGameName { get; set; }
    public List<SuspendedProcessRecord> Suspended { get; set; } = [];
    public List<PriorityRecord> Priorities { get; set; } = [];
    public List<ServiceRecord> Services { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}
