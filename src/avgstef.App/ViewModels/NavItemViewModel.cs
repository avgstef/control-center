using avgstef.Core.Modules;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace avgstef.App.ViewModels;

/// <summary>A place in the sidebar.</summary>
public sealed class NavItemViewModel : ObservableObject
{
    private bool _isActive;

    /// <param name="title">The name of the area, when it is not that of its first page.</param>
    public NavItemViewModel(ModuleDescriptor module, string? title = null)
    {
        Title = title ?? module?.Title ?? string.Empty;
        Module = module ?? throw new ArgumentNullException(nameof(module));
    }

    public ModuleDescriptor Module { get; }

    public string Id => Module.Id;

    public string Title { get; }

    public string IconKey => Module.IconKey;

    public bool IsAvailable => Module.IsAvailable;

    public string ToolTip => Module.IsAvailable ? Module.Title : $"{Module.Title} · planned for Phase {Module.RoadmapPhase}";

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}

/// <summary>A tab above the page.</summary>
public sealed class AreaTabViewModel(AreaTab tab, Action open) : ObservableObject
{
    private bool _isActive;

    public string Target => tab.Target;

    public string Title => tab.Title;

    public IRelayCommand OpenCommand { get; } = new RelayCommand(open);

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}
