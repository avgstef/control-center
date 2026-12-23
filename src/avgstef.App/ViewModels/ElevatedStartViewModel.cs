using avgstef.App.Services;
using avgstef.Core.Configuration;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>
/// Says whether fans and clocks come back after a restart of Windows, and sets it up in one step. Shown on the
/// Performance page and in the settings.
/// </summary>
public sealed class ElevatedStartViewModel : ObservableObject
{
    private readonly IStartupRegistration _startup;
    private readonly ISettingsService _settings;
    private bool _isOn;
    private bool _isBusy;
    private string? _message;

    public ElevatedStartViewModel(IStartupRegistration startup, ISettingsService settings)
    {
        _startup = startup ?? throw new ArgumentNullException(nameof(startup));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        ChangeCommand = new AsyncRelayCommand(ChangeAsync, () => !_isBusy && CanChange);
    }

    public bool IsOn { get => _isOn; private set => SetProperty(ref _isOn, value); }

    public bool CanChange => IsOn || _startup.CanStartElevated;

    public string Text => IsOn
        ? "Fans, power and clocks come back when Windows starts."
        : _startup.CanStartElevated
            ? "Fans, power and clocks do not come back when Windows starts, because avgstef needs administrator rights for them. Windows asks once, then never again."
            : "Fans, power and clocks do not come back when Windows starts. For that, install avgstef for all users: run its setup again and choose “Install for all users”.";

    public string ButtonText => IsOn ? "Turn off" : "Bring them back";

    /// <summary>Why the last change did not work, or null.</summary>
    public string? Message { get => _message; private set => SetProperty(ref _message, value); }

    public IAsyncRelayCommand ChangeCommand { get; }

    /// <summary>Asks Windows again, off the UI thread because the Task Scheduler can take a moment.</summary>
    public async Task RefreshAsync()
    {
        IsOn = await Task.Run(() => _startup.StartsElevated) && _settings.Current.StartWithWindows;
        Show();
    }

    private async Task ChangeAsync()
    {
        var on = !IsOn;
        _isBusy = true;
        Message = null;
        ChangeCommand.NotifyCanExecuteChanged();
        try
        {
            // The task can still be there when only “Start with Windows” was turned off; then there is nothing to ask.
            var result = on && await Task.Run(() => _startup.StartsElevated)
                ? Core.Results.OperationResult.Success("It is set up already.")
                : await _startup.SetElevatedAsync(on);
            Message = result.Succeeded ? null : result.Message;
            if (result.Succeeded && on && !_settings.Current.StartWithWindows)
            {
                var settings = _settings.Current;
                settings.StartWithWindows = true;
                await _settings.SaveAsync(settings);
            }

            // Changes between the Run entry and the task, so avgstef starts exactly once.
            _startup.Sync(_settings.Current.StartWithWindows);
        }
        finally
        {
            _isBusy = false;
            await RefreshAsync();
        }
    }

    private void Show()
    {
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(ButtonText));
        OnPropertyChanged(nameof(CanChange));
        ChangeCommand.NotifyCanExecuteChanged();
    }
}
