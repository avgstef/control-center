using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Xml.Linq;

namespace avgstef.WindowsIntegration.Startup;

/// <summary>
/// Starts avgstef at sign-in with administrator rights, through the Task Scheduler. Windows then asks once, when the task
/// is made, and not at every sign-in. The task is only made for a program in a Programs folder, where no other program can
/// swap it.
/// </summary>
public static class ElevatedStartTask
{
    /// <summary>Used as <c>avgstef.exe --autostart-task on|off [user]</c>; needs administrator rights.</summary>
    public const string Argument = "--autostart-task";

    private const string Folder = "avgstef";
    private const int CreateOrUpdate = 6;
    private const int RunInUserSession = 3;
    private static readonly XNamespace Schema = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    /// <summary>The id of the user whose session this is.</summary>
    public static string CurrentUser
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User?.Value ?? throw new InvalidOperationException("Windows did not tell who is signed in.");
        }
    }

    /// <summary>True when only administrators can change this program.</summary>
    public static bool IsProtected(string? executable)
    {
        if (string.IsNullOrWhiteSpace(executable) || !Path.IsPathFullyQualified(executable))
        {
            return false;
        }

        var full = Path.GetFullPath(executable);
        return new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(Environment.GetFolderPath)
            .Any(f => f.Length > 0 && full.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// True when avgstef's own libraries lie beside it. A build that unpacks them would load them from the temporary folder,
    /// where every program can swap them, and must never be started with administrator rights by itself.
    /// </summary>
    public static bool KeepsLibraries(string? executable)
        => Path.GetDirectoryName(executable) is { Length: > 0 } folder && File.Exists(Path.Combine(folder, "avgstef_native.dll"));

    /// <summary>True when Windows will start exactly this program for the signed-in user.</summary>
    public static bool IsOn(string executable)
        => Use(CurrentUser, task => task is not null && (bool)task.Enabled && Command((string)task.Xml) is { } command && string.Equals(command, executable, StringComparison.OrdinalIgnoreCase));

    /// <summary>Makes or replaces the task. Needs administrator rights.</summary>
    public static void TurnOn(string executable, string user, string arguments)
    {
        if (!IsProtected(executable))
        {
            throw new InvalidOperationException("Windows may only start programs from a Programs folder with administrator rights.");
        }

        if (!KeepsLibraries(executable))
        {
            throw new InvalidOperationException("The libraries of avgstef are missing beside it. Install avgstef again.");
        }

        var sid = new SecurityIdentifier(user).Value;
        dynamic service = Connect();
        try
        {
            dynamic root = service.GetFolder("\\");
            dynamic folder;
            try
            {
                folder = service.GetFolder("\\" + Folder);
            }
            catch (Exception ex) when (IsNotFound(ex))
            {
                folder = root.CreateFolder(Folder, null);
            }

            // Administrators may change the task; the user may only see it.
            var access = $"D:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;FR;;;{sid})";
            folder.RegisterTask(Name(sid), BuildXml(executable, sid, arguments), CreateOrUpdate, null, null, RunInUserSession, access);
        }
        finally
        {
            Release(service);
        }
    }

    /// <summary>Removes the task of one user, or of everybody when <paramref name="user"/> is null. Needs administrator rights.</summary>
    public static void TurnOff(string? user)
    {
        dynamic service = Connect();
        try
        {
            dynamic folder = service.GetFolder("\\" + Folder);
            var names = new List<string>();
            foreach (dynamic task in folder.GetTasks(1))
            {
                names.Add((string)task.Name);
            }

            foreach (var name in names.Where(n => user is null || n == Name(new SecurityIdentifier(user).Value)))
            {
                folder.DeleteTask(name, 0);
            }

            if (user is null)
            {
                dynamic root = service.GetFolder("\\");
                root.DeleteFolder(Folder, 0);
            }
        }
        catch (Exception ex) when (IsNotFound(ex))
        {
            // There is none.
        }
        finally
        {
            Release(service);
        }
    }

    internal static string Name(string sid) => string.Create(CultureInfo.InvariantCulture, $"Start with Windows {sid}");

    internal static string BuildXml(string executable, string sid, string arguments)
        => new XDocument(new XElement(Schema + "Task", new XAttribute("version", "1.3"),
            new XElement(Schema + "RegistrationInfo",
                new XElement(Schema + "Author", "avgstef"),
                new XElement(Schema + "Description", "Starts avgstef when you sign in, with the rights it needs for fans, power and clocks. Turn it off in avgstef under Settings, Startup.")),
            new XElement(Schema + "Triggers",
                new XElement(Schema + "LogonTrigger", new XElement(Schema + "Enabled", true), new XElement(Schema + "UserId", sid))),
            new XElement(Schema + "Principals",
                new XElement(Schema + "Principal", new XAttribute("id", "User"),
                    new XElement(Schema + "UserId", sid),
                    new XElement(Schema + "LogonType", "InteractiveToken"),
                    new XElement(Schema + "RunLevel", "HighestAvailable"))),
            new XElement(Schema + "Settings",
                new XElement(Schema + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(Schema + "DisallowStartIfOnBatteries", false),
                new XElement(Schema + "StopIfGoingOnBatteries", false),
                new XElement(Schema + "AllowHardTerminate", false),
                new XElement(Schema + "StartWhenAvailable", false),
                new XElement(Schema + "ExecutionTimeLimit", "PT0S"),
                // The Task Scheduler's own default is "below normal", which avgstef would hand on to everything it starts.
                new XElement(Schema + "Priority", 5)),
            new XElement(Schema + "Actions", new XAttribute("Context", "User"),
                new XElement(Schema + "Exec",
                    new XElement(Schema + "Command", executable),
                    new XElement(Schema + "Arguments", arguments))))).ToString();

    internal static string? Command(string xml)
    {
        try
        {
            return XDocument.Parse(xml).Descendants(Schema + "Command").SingleOrDefault()?.Value.Trim('"');
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidOperationException)
        {
            return null;
        }
    }

    public static bool IsTaskError(Exception ex)
        => ex is COMException or UnauthorizedAccessException or IOException or InvalidOperationException or ArgumentException or SecurityException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException;

    private static T Use<T>(string sid, Func<dynamic?, T> read)
    {
        dynamic service = Connect();
        try
        {
            dynamic? task = null;
            try
            {
                task = service.GetFolder("\\" + Folder).GetTask(Name(sid));
            }
            catch (Exception ex) when (IsNotFound(ex))
            {
                // Not made yet.
            }

            return read(task);
        }
        finally
        {
            Release(service);
        }
    }

    private static dynamic Connect()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("The Task Scheduler is not available.");
        dynamic service = Activator.CreateInstance(type) ?? throw new InvalidOperationException("The Task Scheduler is not available.");
        service.Connect();
        return service;
    }

    private static bool IsNotFound(Exception ex) => ex is FileNotFoundException or DirectoryNotFoundException || ex.HResult is unchecked((int)0x80070002) or unchecked((int)0x80070003);

    private static void Release(object com)
    {
        if (Marshal.IsComObject(com))
        {
            Marshal.FinalReleaseComObject(com);
        }
    }
}
