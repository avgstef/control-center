namespace avgstef.Core.Performance;

/// <summary>What the graphics card reports now. A null means the card or its driver does not say.</summary>
public sealed record GraphicsReading(
    double? Temperature,
    double? Load,
    double? FanSpeed,
    double? PowerWatts,
    double? CoreClock,
    double? MemoryClock,
    double? MemoryUsedGb,
    double? MemoryTotalGb,
    string? HeldBackBy)
{
    public static GraphicsReading Empty { get; } = new(null, null, null, null, null, null, null, null, null);
}

/// <summary>What can be changed on this graphics card. Power in percent of the default, clocks in MHz.</summary>
public sealed record GraphicsLimits(
    string Name,
    bool CanSetFan,
    double LowestFan,
    bool CanSetPower,
    int MinPower,
    int MaxPower,
    double DefaultWatts,
    bool CanSetClocks,
    int MinCore,
    int MaxCore,
    int MinMemory,
    int MaxMemory);

/// <summary>One graphics card. Changes last until they are taken back or the PC restarts; nothing is written to the card's BIOS.</summary>
public interface IGraphicsCard
{
    /// <summary>Null when this PC has no card that avgstef can control.</summary>
    GraphicsLimits? Limits { get; }

    GraphicsReading Read();

    /// <summary>How the card is connected to the processor, or null when its driver does not say.</summary>
    GraphicsLink? ReadLink() => null;

    /// <summary>Speed in percent, or null for the manufacturer's own control. Returns null on success or a readable error.</summary>
    string? SetFan(double? speed);

    string? Apply(GraphicsTuning tuning);

    /// <summary>
    /// The manufacturer's fan control, power limit and clocks, for everything this process changed. Returns null when that
    /// worked, or a readable error.
    /// </summary>
    string? Reset();

    /// <summary>
    /// The same, even when an earlier process made the changes. Returns null when the card is back to normal or there is
    /// nothing to put back, or a readable error.
    /// </summary>
    string? ForceReset();
}

/// <summary>A fan or pump header on the motherboard.</summary>
public sealed record FanReading(string Id, string Name, double? Rpm, double? Speed, bool CanSet);

/// <summary>Motherboard fans and the processor's temperature. They need the optional PawnIO driver.</summary>
public interface IMotherboardFans
{
    bool IsDriverInstalled { get; }

    /// <summary>Opens the hardware. Slow the first time. Returns null on success or why nothing can be controlled.</summary>
    string? Open();

    IReadOnlyList<FanReading> Read();

    double? ProcessorTemperature { get; }

    string? Set(string id, double? speed);

    /// <summary>Every fan back to the BIOS. Returns null when that worked, or a readable error.</summary>
    string? Reset();

    /// <summary>Installs or removes the driver. Windows shows nothing; avgstef asks before.</summary>
    Task<string?> ChangeDriverAsync(bool install, CancellationToken cancellationToken = default);
}

/// <summary>Outcome of the graphics card test.</summary>
/// <param name="Error">Why it stopped, or null when it ran to the end.</param>
/// <param name="Score">Millions of checked steps per second; comparable on the same card only.</param>
public sealed record StressResult(bool Completed, long Mistakes, double Score, string? Error)
{
    public bool Passed => Completed && Mistakes == 0 && Error is null;
}

public interface IGraphicsStress
{
    Task<StressResult> RunAsync(TimeSpan duration, IProgress<double>? progress, CancellationToken cancellationToken);
}

/// <summary>Processor settings of the active Windows power plan while plugged in.</summary>
/// <param name="Boost">0 = off, 1 = on, 2 = aggressive.</param>
/// <param name="MaxState">Highest speed in percent.</param>
/// <param name="MinState">Lowest speed in percent.</param>
/// <param name="ActiveCores">Share of cores that may never be parked, in percent.</param>
/// <param name="Preference">0 = speed first … 100 = saving power first.</param>
public sealed record ProcessorTuning(int? Boost, int? MaxState, int? MinState, int? ActiveCores, int? Preference);

public interface IProcessorPower
{
    ProcessorTuning Read();

    /// <summary>Writes the values that are not null. Returns null on success or a readable error.</summary>
    string? Write(ProcessorTuning tuning);
}
