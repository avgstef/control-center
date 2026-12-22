using System.Runtime.InteropServices;
using avgstef.Core.SystemInfo;

namespace avgstef.WindowsIntegration.SystemInfo;

public sealed class WindowsPowerMode : IPowerModeSwitcher
{
    private const uint Continuous = 0x80000000;
    private const uint SystemRequired = 0x1;
    private const uint DisplayRequired = 0x2;

    private static readonly Guid Efficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    private static readonly Guid Performance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    public PowerMode? Read()
    {
        try
        {
            if (PowerGetActualOverlayScheme(out var scheme) != 0)
            {
                return null;
            }

            return scheme == Efficiency ? PowerMode.Efficiency
                : scheme == Performance ? PowerMode.Performance
                : PowerMode.Balanced;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    public bool Set(PowerMode mode)
    {
        var scheme = mode switch
        {
            PowerMode.Efficiency => Efficiency,
            PowerMode.Performance => Performance,
            _ => Guid.Empty,
        };
        try
        {
            return PowerSetActiveOverlayScheme(scheme) == 0 && Read() == mode;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    public void KeepAwake(bool on) => _ = SetThreadExecutionState(on ? Continuous | SystemRequired | DisplayRequired : Continuous);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActualOverlayScheme(out Guid scheme);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveOverlayScheme(Guid scheme);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
