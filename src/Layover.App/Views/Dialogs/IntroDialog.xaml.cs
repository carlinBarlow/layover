using System.Windows;
using System.Windows.Media;
using Layover.App.Interop;
using Layover.Core;

namespace Layover.App.Views.Dialogs;

/// <summary>A show's Skip Intro times. Both null in the result means "cleared".</summary>
public sealed record IntroTimes(long? StartMs, long? EndMs);

/// <summary>Sets the Skip Intro times for every episode of a show.</summary>
public partial class IntroDialog : Window
{
    public IntroDialog(string showTitle, long? startMs, long? endMs)
    {
        InitializeComponent();
        HeadingText.Text = $"Skip Intro for {showTitle}";
        if (endMs is { } end)
        {
            StartBox.Text = DisplayText.Clock(startMs ?? 0);
            EndBox.Text = DisplayText.Clock(end);
        }
        ClearButton.Visibility = endMs is null ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) => { StartBox.Focus(); StartBox.SelectAll(); };
    }

    /// <summary>What was chosen, once the dialog returns true.</summary>
    public IntroTimes? Result { get; private set; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this, (Color)FindResource("SurfaceColor"));
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        long start = 0;
        if (StartBox.Text.Trim().Length > 0 && !DisplayText.TryParseClock(StartBox.Text, out start))
        {
            ShowError("The start time isn't a time like 0:45.");
            return;
        }
        if (!DisplayText.TryParseClock(EndBox.Text, out var end))
        {
            ShowError("The end time isn't a time like 1:30.");
            return;
        }
        if (end <= start)
        {
            ShowError("The intro has to end after it starts.");
            return;
        }
        if (end - start > IntroFinder.MaxIntroMs)
        {
            ShowError("An intro can be up to 5 minutes long.");
            return;
        }

        Result = new IntroTimes(start, end);
        DialogResult = true;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        Result = new IntroTimes(null, null);
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
