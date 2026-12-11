using Microsoft.Win32;

namespace avgstef.App.Services;

/// <summary>Standard Windows file and folder pickers, behind an interface so view models stay testable.</summary>
public interface IFileDialogService
{
    string? PickFile(string title, string filter);

    string? PickSaveFile(string title, string filter, string defaultName);

    string? PickFolder(string title);
}

public sealed class FileDialogService : IFileDialogService
{
    public string? PickFile(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = false };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickSaveFile(string title, string filter, string defaultName)
    {
        var dialog = new SaveFileDialog { Title = title, Filter = filter, FileName = defaultName, OverwritePrompt = true, AddExtension = true };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickFolder(string title)
    {
        var dialog = new OpenFolderDialog { Title = title, Multiselect = false };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}
