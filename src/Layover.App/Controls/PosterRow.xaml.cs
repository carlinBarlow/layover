using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace Layover.App.Controls;

/// <summary>A titled, horizontally scrolling row of cards for the Home page.</summary>
public partial class PosterRow : UserControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(PosterRow), new PropertyMetadata(""));

    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(nameof(ItemsSource), typeof(IEnumerable), typeof(PosterRow));

    public static readonly DependencyProperty ItemTemplateProperty =
        DependencyProperty.Register(nameof(ItemTemplate), typeof(DataTemplate), typeof(PosterRow));

    /// <summary>Animation target: changing it scrolls the row, which ScrollViewer can't animate by itself.</summary>
    private static readonly DependencyProperty AnimatedOffsetProperty =
        DependencyProperty.Register("AnimatedOffset", typeof(double), typeof(PosterRow),
            new PropertyMetadata(0.0, (d, e) => ((PosterRow)d).Scroller.ScrollToHorizontalOffset((double)e.NewValue)));

    public PosterRow()
    {
        InitializeComponent();
        RowArea.MouseEnter += (_, _) => UpdateArrows();
        RowArea.MouseLeave += (_, _) => UpdateArrows();
        UpdateArrows();
    }

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public IEnumerable? ItemsSource { get => (IEnumerable?)GetValue(ItemsSourceProperty); set => SetValue(ItemsSourceProperty, value); }
    public DataTemplate? ItemTemplate { get => (DataTemplate?)GetValue(ItemTemplateProperty); set => SetValue(ItemTemplateProperty, value); }

    private void OnLeftClick(object sender, RoutedEventArgs e) => ScrollBy(-Scroller.ViewportWidth * 0.8);
    private void OnRightClick(object sender, RoutedEventArgs e) => ScrollBy(Scroller.ViewportWidth * 0.8);

    private void ScrollBy(double delta)
    {
        var target = Math.Clamp(Scroller.HorizontalOffset + delta, 0, Scroller.ScrollableWidth);
        var animation = new DoubleAnimation(Scroller.HorizontalOffset, target, TimeSpan.FromMilliseconds(350))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        BeginAnimation(AnimatedOffsetProperty, animation);
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e) => UpdateArrows();

    private void UpdateArrows()
    {
        var hover = RowArea.IsMouseOver;
        LeftArrow.Visibility = hover && Scroller.HorizontalOffset > 1 ? Visibility.Visible : Visibility.Collapsed;
        RightArrow.Visibility = hover && Scroller.HorizontalOffset < Scroller.ScrollableWidth - 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// A ScrollViewer swallows the mouse wheel even when it can't scroll that way, which would stop the page
    /// from scrolling while the pointer is over a row. Pass the wheel up to the page instead.
    /// </summary>
    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = this });
    }
}
