namespace avgstef.Core.SystemInfo;

/// <summary>Windows' own power mode (Settings › System › Power).</summary>
public enum PowerMode
{
    Efficiency,
    Balanced,
    Performance,
}

public interface IPowerModeSwitcher
{
    /// <summary>The current mode, or null when this PC does not offer power modes.</summary>
    PowerMode? Read();

    /// <summary>Changes the mode and checks that Windows took it.</summary>
    bool Set(PowerMode mode);

    /// <summary>Stops the screen and the PC from going to sleep until it is turned off again or avgstef closes.</summary>
    void KeepAwake(bool on);
}
