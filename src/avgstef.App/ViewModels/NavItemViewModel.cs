using avgstef.Core.Modules;
using CommunityToolkit.Mvvm.ComponentModel;

namespace avgstef.App.ViewModels;

/// <summary>A module button in the floating dock.</summary>
public sealed class NavItemViewModel : ObservableObject
{
    private bool _isActive;

    public NavItemViewModel(ModuleDescriptor module)
    {
        Module = module ?? throw new ArgumentNullException(nameof(module));
    }

    public ModuleDescriptor Module { get; }

    public string Id => Module.Id;

    public string Title => Module.Title;

    public string IconKey => Module.IconKey;

    public bool IsAvailable => Module.IsAvailable;

    public string ToolTip => Module.IsAvailable ? Module.Title : $"{Module.Title} · planned for Phase {Module.RoadmapPhase}";

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}
