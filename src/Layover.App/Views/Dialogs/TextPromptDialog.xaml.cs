using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using Layover.App.Interop;

namespace Layover.App.Views.Dialogs;

/// <summary>Asks for one line of text: a new collection's name, or a new name for one.</summary>
public partial class TextPromptDialog : Window
{
    public TextPromptDialog(string title, string heading, string initial, string okText)
    {
        InitializeComponent();
        Title = title;
        HeadingText.Text = heading;
        InputBox.Text = initial;
        AutomationProperties.SetName(InputBox, heading);
        OkButton.Content = okText;
        OkButton.IsEnabled = initial.Trim().Length > 0;
        Loaded += (_, _) => { InputBox.Focus(); InputBox.SelectAll(); };
    }

    public string? Result { get; private set; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this, (Color)FindResource("SurfaceColor"));
    }

    private void InputBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        OkButton.IsEnabled = InputBox.Text.Trim().Length > 0;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Result = InputBox.Text.Trim();
        DialogResult = true;
    }
}
