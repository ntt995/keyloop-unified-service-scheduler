namespace Keyloop.Scheduler.TestSupport;

/// <summary>
/// The fixed UUIDs of migration 0003_seed_reference_data.sql (T2 ticket, data-model section 8).
/// </summary>
public static class SeedIds
{
    public static readonly Guid D1 = new("00000000-0000-7000-8000-000000000d01");
    public static readonly Guid D2 = new("00000000-0000-7000-8000-000000000d02");

    public static readonly Guid D1_B1 = new("00000000-0000-7000-8000-000000000b11");
    public static readonly Guid D1_B2 = new("00000000-0000-7000-8000-000000000b12");
    public static readonly Guid D2_B1 = new("00000000-0000-7000-8000-000000000b21");

    public static readonly Guid D1_T1 = new("00000000-0000-7000-8000-000000000a11");
    public static readonly Guid D1_T2 = new("00000000-0000-7000-8000-000000000a12");
    public static readonly Guid D1_T3 = new("00000000-0000-7000-8000-000000000a13");
    public static readonly Guid D2_T1 = new("00000000-0000-7000-8000-000000000a21");

    public static readonly Guid OilChange = new("00000000-0000-7000-8000-0000000005e1");
    public static readonly Guid BrakeService = new("00000000-0000-7000-8000-0000000005e2");

    public static readonly Guid C1 = new("00000000-0000-7000-8000-000000000c01");
    public static readonly Guid C2 = new("00000000-0000-7000-8000-000000000c02");

    public static readonly Guid V1 = new("00000000-0000-7000-8000-000000000e01");
    public static readonly Guid V2 = new("00000000-0000-7000-8000-000000000e02");
}
