namespace Optimizer.Core.Models;

public sealed class OptimizerProfile
{
    public List<AllowlistEntry> Allowlist { get; set; } = [];
    public List<AllowlistEntry> Games { get; set; } = [];
    public OptimizerSettings Settings { get; set; } = new();
}
