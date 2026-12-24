using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using avgstef.Resources.Controls;

namespace avgstef.UnitTests.App;

/// <summary>The moving parts in a real window: they move, they end exactly where they should, and with animations off they are there at once.</summary>
public class MotionTests
{
    [Fact]
    public void A_meter_fills_and_ends_at_its_value() => InWindow(true, async window =>
    {
        var meter = new MeterFill { Width = 200, Height = 6, Maximum = 50, Value = 20 };
        window.Content = meter;
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.True(meter.HasAnimatedProperties);
        await Task.Delay(1400);
        Assert.Equal(0.4, meter.Shown, 3);

        meter.Value = 50;
        await Task.Delay(900);
        Assert.Equal(1, meter.Shown, 3);
    });

    [Fact]
    public void A_number_runs_and_ends_on_the_exact_text() => InWindow(true, async window =>
    {
        var text = new TextBlock();
        CountUp.SetText(text, "1,917 MHz");
        window.Content = text;
        await Task.Delay(1500);
        Assert.Equal("1,917 MHz", text.Text);

        CountUp.SetText(text, "2,100 MHz");
        CountUp.SetText(text, "Not reported");
        Assert.Equal("Not reported", text.Text);
        await Task.Delay(500);
        Assert.Equal("Not reported", text.Text);
    });

    [Fact]
    public void What_lies_below_glides_up_when_a_row_goes_away() => InWindow(true, async window =>
    {
        var stack = new FlowStack { Width = 200, VerticalAlignment = VerticalAlignment.Top };
        var (first, second) = (new Border { Height = 60 }, new Border { Height = 60 });
        stack.Children.Add(first);
        stack.Children.Add(second);
        window.Content = stack;
        await Task.Delay(200);
        Assert.Equal(0, Shift(second));

        stack.Children.Remove(first);
        window.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.True(((TransformGroup)second.RenderTransform).Children[1].HasAnimatedProperties);
        await Task.Delay(900);
        Assert.Equal(0, Shift(second), 3);
    });

    [Fact]
    public void The_thumb_of_a_slider_glides_to_a_value_that_was_set() => InWindow(true, async window =>
    {
        var slider = new Slider { Maximum = 100, Value = 10 };
        Glide.SetOn(slider, true);
        window.Content = slider;
        await Task.Delay(200);
        Assert.Equal(10, Glide.GetShown(slider));

        slider.Value = 90;
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.True(slider.HasAnimatedProperties);
        await Task.Delay(1000);
        Assert.Equal(90, Glide.GetShown(slider), 3);
    });

    [Fact]
    public void Without_animations_everything_is_there_at_once() => InWindow(false, async window =>
    {
        var meter = new MeterFill { Height = 6, Value = 40 };
        var text = new TextBlock();
        CountUp.SetText(text, "78 °C");
        var slider = new Slider { Maximum = 100, Value = 10 };
        Glide.SetOn(slider, true);
        window.Content = new FlowStack { Children = { meter, text, slider } };
        await Dispatcher.Yield(DispatcherPriority.Background);
        slider.Value = 70;
        CountUp.SetText(text, "80 °C");

        Assert.Equal(0.4, meter.Shown, 3);
        Assert.Equal("80 °C", text.Text);
        Assert.Equal(70, Glide.GetShown(slider));
    });

    private static double Shift(UIElement element) => element.RenderTransform is TransformGroup { Children: [_, TranslateTransform move] } ? move.Y : 0;

    /// <summary>Runs a test on a thread of its own with a small window, as WPF wants it.</summary>
    private static void InWindow(bool animated, Func<Window, Task> test)
    {
        ExceptionDispatchInfo? problem = null;
        var thread = new Thread(() =>
        {
            var before = MotionSettings.AnimationsEnabled;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var window = new Window { Width = 300, Height = 300, Left = 0, Top = 0, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            window.Loaded += async (_, _) =>
            {
                try
                {
                    MotionSettings.AnimationsEnabled = animated;
                    await test(window);
                }
                catch (Exception ex)
                {
                    problem = ExceptionDispatchInfo.Capture(ex);
                }
                finally
                {
                    MotionSettings.AnimationsEnabled = before;
                    window.Close();
                    Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            };
            window.Show();
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "The window did not answer.");
        problem?.Throw();
    }
}
