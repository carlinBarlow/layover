using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Layover.App.Interop;
using Layover.App.ViewModels;

namespace Layover.App.Views;

public partial class ShellWindow : Window
{
    private readonly ShellViewModel _vm;

    public ShellWindow(ShellViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this, (Color)FindResource("BgColor"));
    }

    // Mouse "back" side button
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.XButton1 && _vm.GoBackCommand.CanExecute(null))
        {
            _vm.GoBackCommand.Execute(null);
            e.Handled = true;
        }
    }

    // Bubbling KeyDown, not PreviewKeyDown: a focused TextBox handles Backspace itself
    // (deleting text) and marks it handled, so it never reaches here while typing
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Back && _vm.GoBackCommand.CanExecute(null))
        {
            _vm.GoBackCommand.Execute(null);
            e.Handled = true;
        }
    }
}
