using System.Windows;
using System.Windows.Controls;

namespace Layover.App.Controls;

/// <summary>
/// A navigation rail item: icon glyph above a label, highlighted while <see cref="IsActive"/>.
/// A plain Button (not a RadioButton) so the highlight is always driven by the bound value;
/// clicking a RadioButton sets IsChecked locally and breaks a one way binding.
/// </summary>
public class NavRailButton : Button
{
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(NavRailButton), new PropertyMetadata(""));

    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(NavRailButton), new PropertyMetadata(false));

    /// <summary>Segoe Fluent Icons glyph, e.g. "&#xE80F;" for Home.</summary>
    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }
}
