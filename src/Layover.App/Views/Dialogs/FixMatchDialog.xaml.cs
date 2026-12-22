using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Layover.App.Interop;
using Layover.App.ViewModels;

namespace Layover.App.Views.Dialogs;

public partial class FixMatchDialog : Window
{
    private readonly FixMatchViewModel _vm;

    public FixMatchDialog(FixMatchViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        vm.Applied += (_, _) => DialogResult = true;

        // Search straight away with the current title, and leave the cursor in the box for edits
        Loaded += async (_, _) =>
        {
            QueryBox.Focus();
            QueryBox.SelectAll();
            await vm.SearchCommand.ExecuteAsync(null);
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this, (Color)FindResource("SurfaceColor"));
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm.ApplyCommand.CanExecute(null)) _vm.ApplyCommand.Execute(null);
    }
}
