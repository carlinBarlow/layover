using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Layover.App.Interop;
using Layover.App.ViewModels;

namespace Layover.App.Views.Dialogs;

public partial class ChooseReleaseDialog : Window
{
    private readonly ChooseReleaseViewModel _vm;

    public ChooseReleaseDialog(ChooseReleaseViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        vm.Grabbed += (_, message) =>
        {
            Result = message;
            DialogResult = true;
        };
        Loaded += async (_, _) => await vm.LoadAsync();   // searching starts straight away
    }

    /// <summary>What Radarr or Sonarr said once the release was sent, for a notice.</summary>
    public string? Result { get; private set; }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DarkTitleBar.Apply(this, (Color)FindResource("SurfaceColor"));
    }

    private void OnReleaseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm.DownloadCommand.CanExecute(null)) _vm.DownloadCommand.Execute(null);
    }
}
