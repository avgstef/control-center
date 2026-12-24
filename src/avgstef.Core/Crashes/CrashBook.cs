using System.Globalization;

namespace avgstef.Core.Crashes;

/// <summary>What avgstef knows about the numbers Windows writes down when something crashes.</summary>
/// <param name="Text">What the number says, in one sentence.</param>
/// <param name="Suspects">What is usually behind it, the most common first. Empty when it says nothing about the cause.</param>
public sealed record CrashFact(string Text, IReadOnlyList<Suspect> Suspects);

/// <summary>What can be behind a crash. Each has its own next steps.</summary>
public enum Suspect
{
    GraphicsDriver,
    Memory,
    Processor,
    Power,
    Drive,
    Driver,
    Overlay,
    GameFiles,
    Windows,
}

public static class CrashBook
{
    private static readonly Dictionary<uint, CrashFact> StopCodes = new()
    {
        [0x0A] = new("A driver used memory in a way that is not allowed.", [Suspect.Driver, Suspect.Memory]),
        [0x1A] = new("Windows found an error in its management of the memory.", [Suspect.Memory, Suspect.Driver]),
        [0x1E] = new("A driver or Windows itself caused an error that nobody caught.", [Suspect.Driver, Suspect.Memory]),
        [0x3B] = new("A part of Windows stopped with an error while a program used it.", [Suspect.Driver, Suspect.Memory]),
        [0x50] = new("Something read memory that does not exist.", [Suspect.Memory, Suspect.Driver]),
        [0x7A] = new("Windows could not read its own data back from the drive.", [Suspect.Drive, Suspect.Memory]),
        [0x7E] = new("A driver caused an error that nobody caught.", [Suspect.Driver, Suspect.Memory]),
        [0x7F] = new("The processor reported an error that must not happen.", [Suspect.Memory, Suspect.Processor]),
        [0x9F] = new("A driver did not follow when the PC went to sleep or woke up.", [Suspect.Driver]),
        [0xBE] = new("A driver tried to write to protected memory.", [Suspect.Driver]),
        [0xC2] = new("A driver asked for memory in a wrong way.", [Suspect.Driver, Suspect.Memory]),
        [0xD1] = new("A driver used memory in a way that is not allowed.", [Suspect.Driver]),
        [0xEF] = new("A process Windows cannot do without has ended.", [Suspect.Drive, Suspect.Windows, Suspect.Memory]),
        [0x101] = new("A processor core stopped answering.", [Suspect.Processor, Suspect.Memory]),
        [0x109] = new("Windows found changed data in its own core.", [Suspect.Memory, Suspect.Driver]),
        [0x113] = new("The graphics system of Windows found an error.", [Suspect.GraphicsDriver]),
        [0x116] = new("The graphics card stopped answering and could not be restarted.", [Suspect.GraphicsDriver, Suspect.Power]),
        [0x117] = new("The graphics card stopped answering for a moment.", [Suspect.GraphicsDriver, Suspect.Power]),
        [0x119] = new("The graphics driver reported an error to Windows.", [Suspect.GraphicsDriver]),
        [0x124] = new("The hardware itself reported an error it could not correct.", [Suspect.Processor, Suspect.Memory, Suspect.Power]),
        [0x133] = new("A driver kept the processor busy for too long.", [Suspect.Driver, Suspect.Drive]),
        [0x139] = new("Windows found damaged data in its core and stopped to be safe.", [Suspect.Driver, Suspect.Memory]),
        [0x154] = new("The part of Windows that compresses memory found an error.", [Suspect.Drive, Suspect.Memory]),
        [0x1CA] = new("Windows did not answer for so long that the PC was stopped.", [Suspect.Processor, Suspect.Power]),
    };

    private static readonly Dictionary<uint, CrashFact> ProgramCodes = new()
    {
        [0xC0000005] = new("The program used memory that does not belong to it.", []),
        [0xC0000374] = new("The program damaged its own memory.", []),
        [0xC0000409] = new("The program found damage in itself and stopped to be safe.", []),
        [0xC000001D] = new("The program used an instruction this processor does not know.", [Suspect.Processor]),
        [0xC0000096] = new("The program used an instruction it may not use.", []),
        [0xC00000FD] = new("The program ran in circles until its memory was used up.", []),
        [0xC0000006] = new("The program could not read its files.", [Suspect.Drive, Suspect.GameFiles]),
        [0xC000012F] = new("A file of the program is damaged.", [Suspect.GameFiles]),
        [0x80000003] = new("The program stopped itself at a point meant for its developers.", []),
        [0xE06D7363] = new("The program ran into an error of its own and did not catch it.", []),
        [0xE0434352] = new("The program ran into an error of its own and did not catch it.", []),
        [0x887A0005] = new("The connection to the graphics card was lost.", [Suspect.GraphicsDriver, Suspect.Power]),
        [0x887A0006] = new("The graphics card stopped answering.", [Suspect.GraphicsDriver, Suspect.Power]),
        [0x887A0007] = new("The graphics card was reset.", [Suspect.GraphicsDriver, Suspect.Power]),
        [0x887A0020] = new("The graphics driver reported an error.", [Suspect.GraphicsDriver]),
    };

    private static readonly (string Start, string Name, Suspect Suspect)[] Modules =
    [
        ("nvwgf2um", "NVIDIA’s graphics driver", Suspect.GraphicsDriver), ("nvoglv", "NVIDIA’s graphics driver", Suspect.GraphicsDriver), ("nvd3dum", "NVIDIA’s graphics driver", Suspect.GraphicsDriver),
        ("nvlddmkm", "NVIDIA’s graphics driver", Suspect.GraphicsDriver), ("nvcuda", "NVIDIA’s graphics driver", Suspect.GraphicsDriver), ("nvgpucomp", "NVIDIA’s shader compiler", Suspect.GraphicsDriver),
        ("amdxx", "AMD’s graphics driver", Suspect.GraphicsDriver), ("amdxc", "AMD’s graphics driver", Suspect.GraphicsDriver), ("atidxx", "AMD’s graphics driver", Suspect.GraphicsDriver), ("atikmdag", "AMD’s graphics driver", Suspect.GraphicsDriver),
        ("amdvlk", "AMD’s graphics driver", Suspect.GraphicsDriver), ("amdkmdag", "AMD’s graphics driver", Suspect.GraphicsDriver), ("atio6axx", "AMD’s graphics driver", Suspect.GraphicsDriver),
        ("igd", "Intel’s graphics driver", Suspect.GraphicsDriver), ("igc64", "Intel’s graphics driver", Suspect.GraphicsDriver), ("igxelp", "Intel’s graphics driver", Suspect.GraphicsDriver),
        ("d3d12", "DirectX", Suspect.GraphicsDriver), ("d3d11", "DirectX", Suspect.GraphicsDriver), ("dxgi", "DirectX", Suspect.GraphicsDriver), ("dxgkrnl", "DirectX", Suspect.GraphicsDriver), ("dxgmms", "DirectX", Suspect.GraphicsDriver),
        ("rtsshooks", "RivaTuner’s overlay", Suspect.Overlay), ("gameoverlayrenderer", "Steam’s overlay", Suspect.Overlay), ("discordhook", "Discord’s overlay", Suspect.Overlay), ("eosovh", "Epic’s overlay", Suspect.Overlay),
        ("nvspcap", "NVIDIA’s overlay", Suspect.Overlay), ("graphics-hook", "OBS’ game capture", Suspect.Overlay), ("reshade", "ReShade", Suspect.Overlay), ("overwolf", "Overwolf’s overlay", Suspect.Overlay),
    ];

    public static CrashFact? StopCode(uint code) => StopCodes.GetValueOrDefault(code & 0xFFFF) is { } fact && (code & 0xFFFF0000) is 0 or 0x10000000 ? fact : null;

    public static CrashFact? ProgramCode(uint code) => ProgramCodes.GetValueOrDefault(code);

    /// <summary>Whose file it was, or null when the name says nothing. ntdll and kernelbase appear in nearly every crash.</summary>
    public static (string Name, Suspect Suspect)? Module(string? file)
        => file is null ? null : Modules.FirstOrDefault(m => file.StartsWith(m.Start, StringComparison.OrdinalIgnoreCase)) is { Name: { } name } found ? (name, found.Suspect) : null;

    public static string Name(Suspect suspect) => suspect switch
    {
        Suspect.GraphicsDriver => "the graphics driver or the graphics card",
        Suspect.Memory => "the memory or its profile in the BIOS",
        Suspect.Processor => "the processor, its voltage or its cooling",
        Suspect.Power => "the power supply or a cable",
        Suspect.Drive => "the drive",
        Suspect.Driver => "a driver",
        Suspect.Overlay => "a program that draws over the game",
        Suspect.GameFiles => "the files of the game",
        _ => "Windows itself",
    };

    public static string Step(Suspect suspect) => suspect switch
    {
        Suspect.GraphicsDriver => "Install the newest graphics driver, or go back to the last one that worked if this began after an update.",
        Suspect.Memory => "Turn the memory profile (XMP or EXPO) off for a while. If the crashes stop, choose a slower profile. Windows’ own memory test helps too: press Start and type “Memory Diagnostic”.",
        Suspect.Processor => "Take every overclock and undervolt of the processor back and look at its temperature in a game.",
        Suspect.Power => "Check that the power cables of the graphics card sit tight, each on its own cable if the power supply allows it.",
        Suspect.Drive => "Look at the health of the drive in Performance, Live readings, and back up what matters to you.",
        Suspect.Driver => "Check Care, Drivers for devices with a problem, and update what was installed last.",
        Suspect.Overlay => "Close it and play once without it.",
        Suspect.GameFiles => "Let the launcher check the files: in Steam under Properties, Installed Files.",
        _ => "Open a terminal as administrator and run “sfc /scannow”.",
    };

    public static string Hex(uint code) => "0x" + code.ToString("X8", CultureInfo.InvariantCulture);
}
