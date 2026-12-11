namespace QMS.Domain.Entities;

/// <summary>
/// Manager's default daily set-up for one counter: who normally sits there and which lanes it serves.
/// Applied automatically when the branch opens (see CounterDefaultsService) because the after-hours sweep
/// clears staff and closes counters every night.
/// </summary>
public class CounterDefault
{
    public Guid CounterId { get; set; }
    public Counter Counter { get; set; } = null!;
    public Guid? StaffId { get; set; }
    public Staff? Staff { get; set; }
    /// <summary>Optional "primary lane" (must be one of <see cref="Services"/>).</summary>
    public Guid? DedicatedServiceTypeId { get; set; }
    public ICollection<CounterDefaultService> Services { get; set; } = new List<CounterDefaultService>();
}

/// <summary>One allowed lane inside a <see cref="CounterDefault"/>.</summary>
public class CounterDefaultService
{
    public Guid CounterId { get; set; }
    public CounterDefault CounterDefault { get; set; } = null!;
    public Guid ServiceTypeId { get; set; }
    public ServiceType ServiceType { get; set; } = null!;
}

/// <summary>Per-branch switch and bookkeeping so the default is auto-applied at most once per Malaysia day.</summary>
public class BranchCounterDefaultState
{
    public Guid BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public bool AutoApplyEnabled { get; set; } = true;
    /// <summary>Malaysia calendar date the default was last applied (auto or manual).</summary>
    public DateOnly? LastAppliedDate { get; set; }
}
