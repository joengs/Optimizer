namespace Optimizer.Core.Models;

public sealed class SuspendedProcessRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Path { get; set; }
    public string? Description { get; set; }
    public string? Company { get; set; }
    public string? Product { get; set; }
    public DateTime? StartTimeUtc { get; set; }

    public string Location => string.IsNullOrWhiteSpace(Path) ? "Unknown location" : Path;
    public string WhatItIs => string.IsNullOrWhiteSpace(Description) ? "Unknown background process" : Description;
    public string Publisher => string.IsNullOrWhiteSpace(Company) ? "Unknown publisher" : Company;
}

public sealed class SuspendedSessionRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? EndedUtc { get; set; }
    public string? GameName { get; set; }
    public List<SuspendedProcessRecord> Suspended { get; set; } = [];

    public string DisplayName
    {
        get
        {
            var start = StartedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            var game = string.IsNullOrWhiteSpace(GameName) ? "Game Mode" : GameName;
            var state = EndedUtc is null ? "in progress" : "ended";
            return $"{start} · {game} · {Suspended.Count} apps · {state}";
        }
    }
}

public sealed class PriorityRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime? StartTimeUtc { get; set; }
    public uint PriorityClass { get; set; }
}

public sealed class AffinityRecord
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime? StartTimeUtc { get; set; }
    public ulong Mask { get; set; }
}

public sealed class ServiceRecord
{
    public string Name { get; set; } = "";
    public bool WasRunning { get; set; }
}

public sealed class BoostSnapshot
{
    public Guid SessionId { get; set; } = Guid.NewGuid();
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public Guid? PreviousPowerScheme { get; set; }
    public string? ActiveGameName { get; set; }
    public List<SuspendedProcessRecord> Suspended { get; set; } = [];
    public List<PriorityRecord> Priorities { get; set; } = [];
    public List<AffinityRecord> Affinities { get; set; } = [];
    public List<ServiceRecord> Services { get; set; } = [];
    public List<string> Notes { get; set; } = [];
}
