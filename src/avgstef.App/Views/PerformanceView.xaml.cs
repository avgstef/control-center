using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using avgstef.App.ViewModels;
using avgstef.Resources.Controls;

namespace avgstef.App.Views;

public partial class PerformanceView : UserControl
{
    public PerformanceView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is INotifyPropertyChanged old)
        {
            PropertyChangedEventManager.RemoveHandler(old, OnTabChanged, nameof(PerformanceViewModel.Tab));
        }

        if (e.NewValue is INotifyPropertyChanged now)
        {
            PropertyChangedEventManager.AddHandler(now, OnTabChanged, nameof(PerformanceViewModel.Tab));
        }
    }

    /// <summary>Graphics card, Processor and Fans share this page, so the next one must not open where the last one was scrolled to.</summary>
    private void OnTabChanged(object? sender, PropertyChangedEventArgs e) => SmoothScroll.JumpToTop(Scroll);
}
