using System.Collections.ObjectModel;
using System.Windows.Media;
using avgstef.Core.Modules;
using avgstef.Resources.Controls;
using CommunityToolkit.Mvvm.ComponentModel;

namespace avgstef.App.Hud;

/// <summary>The colour of the light behind everything: the chosen game's on the Play page, each other place has its own.</summary>
public sealed class RoomLight : ObservableObject
{
    private GameLook _game = GameLook.Default;
    private string _place = ModuleIds.Home;

    public GameLook Game
    {
        get => _game;
        set
        {
            _game = value;
            Changed();
        }
    }

    public string Place
    {
        get => _place;
        set
        {
            _place = value;
            Changed();
        }
    }

    public Color Primary => _place switch
    {
        ModuleIds.Overlay => Color.FromRgb(0x1F, 0x7F, 0xA8),
        ModuleIds.Widgets => Color.FromRgb(0x1F, 0x8A, 0x93),
        ModuleIds.BlindTest or ModuleIds.Tune => Color.FromRgb(0xFF, 0x7A, 0x1A),
        ModuleIds.Care => Color.FromRgb(0x19, 0xBF, 0xE0),
        _ => _game.Edge,
    };

    public Color Secondary => _place switch
    {
        ModuleIds.Overlay => Color.FromRgb(0x2B, 0x4F, 0xB0),
        ModuleIds.Widgets => Color.FromRgb(0x12, 0x50, 0x6A),
        ModuleIds.BlindTest => Color.FromRgb(0x1A, 0xA9, 0xC4),
        ModuleIds.Tune => Color.FromRgb(0xB8, 0x36, 0x1F),
        ModuleIds.Care => Color.FromRgb(0x1F, 0x5F, 0xC0),
        _ => _game.Second,
    };

    private void Changed()
    {
        OnPropertyChanged(nameof(Primary));
        OnPropertyChanged(nameof(Secondary));
    }
}

/// <summary>The full-window moment between pressing Play and the game opening.</summary>
public sealed class LaunchShow : ObservableObject
{
    private bool _isOpen;
    private bool _isLeaving;
    private string _name = string.Empty;
    private GameLook _look = GameLook.Default;

    public bool IsOpen { get => _isOpen; private set => SetProperty(ref _isOpen, value); }

    public bool IsLeaving { get => _isLeaving; private set => SetProperty(ref _isLeaving, value); }

    public string Name { get => _name; private set => SetProperty(ref _name, value); }

    public GameLook Look { get => _look; private set => SetProperty(ref _look, value); }

    public ObservableCollection<string> Steps { get; } = [];

    /// <summary>Plays the sequence and starts the game in the middle of it, so the wait for the launcher is part of the show.</summary>
    public async Task PlayAsync(string name, GameLook look, IReadOnlyList<string> steps, Action start)
    {
        if (IsOpen)
        {
            return;
        }

        if (!MotionSettings.AnimationsEnabled)
        {
            start();
            return;
        }

        Steps.Clear();
        (Name, Look, IsLeaving) = (name, look, false);
        IsOpen = true;
        await Task.Delay(1000);
        start();
        foreach (var step in steps)
        {
            Steps.Add(step);
            await Task.Delay(420);
        }

        await Task.Delay(700);
        IsLeaving = true;
        await Task.Delay(480);
        IsOpen = false;
    }
}
