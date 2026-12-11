using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.Services;

public interface IConfirmationService
{
    /// <summary>Asks the user to confirm an action. Returns false if they cancel.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive = false);
}

/// <summary>
/// In-app confirmation dialog shown as an overlay by the main window. Only one request is shown at a time;
/// a new request while one is open cancels the previous one.
/// </summary>
public sealed class ConfirmationService : ObservableObject, IConfirmationService
{
    private TaskCompletionSource<bool>? _pending;
    private bool _isOpen;
    private string _title = string.Empty;
    private string _message = string.Empty;
    private string _confirmText = "Confirm";
    private bool _isDestructive;

    public ConfirmationService()
    {
        ConfirmCommand = new RelayCommand(() => Complete(true));
        CancelCommand = new RelayCommand(() => Complete(false));
    }

    public IRelayCommand ConfirmCommand { get; }

    public IRelayCommand CancelCommand { get; }

    public bool IsOpen { get => _isOpen; private set => SetProperty(ref _isOpen, value); }

    public string Title { get => _title; private set => SetProperty(ref _title, value); }

    public string Message { get => _message; private set => SetProperty(ref _message, value); }

    public string ConfirmText { get => _confirmText; private set => SetProperty(ref _confirmText, value); }

    public bool IsDestructive { get => _isDestructive; private set => SetProperty(ref _isDestructive, value); }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive = false)
    {
        _pending?.TrySetResult(false);
        _pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Title = title;
        Message = message;
        ConfirmText = confirmText;
        IsDestructive = isDestructive;
        IsOpen = true;
        return _pending.Task;
    }

    private void Complete(bool confirmed)
    {
        IsOpen = false;
        var pending = _pending;
        _pending = null;
        pending?.TrySetResult(confirmed);
    }
}
