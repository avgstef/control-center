using System.Runtime.InteropServices;
using avgstef.Core.Performance;

namespace avgstef.WindowsIntegration.Performance;

/// <summary>Processor settings of the active power plan, through Windows' power functions (what powercfg uses).</summary>
public sealed class ProcessorPower : IProcessorPower
{
    private static readonly Guid Processor = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid Boost = new("be337238-0d82-4146-a960-4f3749d470c7");
    private static readonly Guid MaxState = new("bc5038f7-23e0-4960-96da-33abaf5935ec");
    private static readonly Guid MinState = new("893dee8e-2bef-41e0-89c6-b55d0929964c");
    private static readonly Guid ActiveCores = new("0cc5b647-c1df-4637-891a-dec35c318583");
    private static readonly Guid Preference = new("36687f9e-e3a5-4dbf-b1dc-15eb381c6863");

    public ProcessorTuning Read()
    {
        if (Plan() is not { } plan)
        {
            return new ProcessorTuning(null, null, null, null, null);
        }

        int? Value(Guid setting) => PowerReadACValueIndex(IntPtr.Zero, plan, Processor, setting, out var value) == 0 ? (int)value : null;
        return new ProcessorTuning(Value(Boost), Value(MaxState), Value(MinState), Value(ActiveCores), Value(Preference));
    }

    public string? Write(ProcessorTuning tuning)
    {
        ArgumentNullException.ThrowIfNull(tuning);
        if (Plan() is not { } plan)
        {
            return "Windows did not name the active power plan.";
        }

        foreach (var (setting, value, most) in new[] { (Boost, tuning.Boost, 6), (MaxState, tuning.MaxState, 100), (MinState, tuning.MinState, 100), (ActiveCores, tuning.ActiveCores, 100), (Preference, tuning.Preference, 100) })
        {
            if (value is { } number)
            {
                var error = PowerWriteACValueIndex(IntPtr.Zero, plan, Processor, setting, (uint)Math.Clamp(number, 0, most));
                if (error != 0)
                {
                    return error == 5 ? "This needs administrator rights." : $"Windows did not save it (error {error}).";
                }
            }
        }

        // Selecting the plan again makes the new values count at once.
        return PowerSetActiveScheme(IntPtr.Zero, plan) is var result && result == 0 ? null : $"Windows did not use it (error {result}).";
    }

    private static Guid? Plan()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var pointer) != 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            LocalFree(pointer);
        }
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr root, in Guid scheme);

    [DllImport("powrprof.dll")]
    private static extern uint PowerReadACValueIndex(IntPtr root, in Guid scheme, in Guid group, in Guid setting, out uint value);

    [DllImport("powrprof.dll")]
    private static extern uint PowerWriteACValueIndex(IntPtr root, in Guid scheme, in Guid group, in Guid setting, uint value);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
