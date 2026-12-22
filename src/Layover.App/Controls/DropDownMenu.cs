using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Layover.App.Controls;

/// <summary>
/// Makes a button open its ContextMenu on a normal click, below the button (the "⋯" menu).
/// Usage: <c>&lt;Button controls:DropDownMenu.IsEnabled="True"&gt;&lt;Button.ContextMenu&gt;...</c>
/// </summary>
public static class DropDownMenu
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(DropDownMenu), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(Button button) => (bool)button.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(Button button, bool value) => button.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Button button) return;
        if ((bool)e.NewValue) button.Click += OnClick;
        else button.Click -= OnClick;
    }

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.VerticalOffset = 6;
        menu.IsOpen = true;
    }
}
