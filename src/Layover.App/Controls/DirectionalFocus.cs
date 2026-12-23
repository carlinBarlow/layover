using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Layover.App.Controls;

/// <summary>
/// Arrow keys (and a controller's D-pad, which arrives as arrow keys) move focus to whatever is that way on
/// screen. WPF does this by itself only until focus is inside a scrolling list: a row of posters or the library
/// grid keeps the arrows for scrolling, which traps the keyboard there. This picks the nearest element that way
/// by position alone, and stays put at the edge of the window rather than wrapping round to the other side.
/// </summary>
internal static class DirectionalFocus
{
    public static void Handle(KeyEventArgs e)
    {
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None) return;
        FocusNavigationDirection? direction = e.Key switch
        {
            Key.Up => FocusNavigationDirection.Up, Key.Down => FocusNavigationDirection.Down,
            Key.Left => FocusNavigationDirection.Left, Key.Right => FocusNavigationDirection.Right,
            _ => null,
        };
        if (direction is not { } dir) return;
        if (Keyboard.FocusedElement is not UIElement { IsVisible: true } focused || KeepsArrows(focused, dir)) return;

        if (Window.GetWindow(focused) is not { } window) return;
        e.Handled = true;
        if (Nearest(window, focused, dir) is { } next) next.Focus();
    }

    /// <summary>
    /// The closest focusable element lying wholly beyond the focused one in that direction. Distance along the
    /// direction counts, and so does how far it's off to the side, three times over, so the card straight
    /// below beats a nearer one diagonally below.
    /// </summary>
    private static UIElement? Nearest(Window window, UIElement focused, FocusNavigationDirection dir)
    {
        if (!BoundsIn(window, focused, out var from)) return null;
        const double Overlap = 2;   // touching edges still count as "beyond"
        UIElement? best = null;
        var bestScore = double.MaxValue;
        foreach (var candidate in Focusables(window))
        {
            if (ReferenceEquals(candidate, focused) || !BoundsIn(window, candidate, out var to)) continue;
            double along, across;
            switch (dir)
            {
                case FocusNavigationDirection.Up:
                    if (to.Bottom > from.Top + Overlap) continue;
                    along = from.Top - to.Bottom; across = Gap(from.Left, from.Right, to.Left, to.Right); break;
                case FocusNavigationDirection.Down:
                    if (to.Top < from.Bottom - Overlap) continue;
                    along = to.Top - from.Bottom; across = Gap(from.Left, from.Right, to.Left, to.Right); break;
                case FocusNavigationDirection.Left:
                    if (to.Right > from.Left + Overlap) continue;
                    along = from.Left - to.Right; across = Gap(from.Top, from.Bottom, to.Top, to.Bottom); break;
                default:
                    if (to.Left < from.Right - Overlap) continue;
                    along = to.Left - from.Right; across = Gap(from.Top, from.Bottom, to.Top, to.Bottom); break;
            }
            // Up and Down only go to things roughly above or below: at the bottom of the grid, Down stays put
            // rather than jumping across to the nav rail. Left and Right may go anywhere that way (rail to page).
            if (dir is FocusNavigationDirection.Up or FocusNavigationDirection.Down && across > Math.Max(from.Width, 120)) continue;
            var score = Math.Max(0, along) + 3 * across;
            if (score < bestScore) (best, bestScore) = (candidate, score);
        }
        return best;
    }

    // How far apart two spans are on the cross axis; 0 when they overlap (side by side, or one above the other)
    private static double Gap(double aStart, double aEnd, double bStart, double bEnd) =>
        Math.Max(0, Math.Max(bStart - aEnd, aStart - bEnd));

    private static bool BoundsIn(Window window, UIElement element, out Rect bounds)
    {
        bounds = Rect.Empty;
        if (!window.IsAncestorOf(element)) return false;
        bounds = element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
        return bounds.Width > 0 && bounds.Height > 0;
    }

    /// <summary>Everything in the window the keyboard could land on, skipping hidden and disabled parts.</summary>
    private static IEnumerable<UIElement> Focusables(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(root, i) is not UIElement child || !child.IsVisible || !child.IsEnabled) continue;
            if (child.Focusable && child is not Control { IsTabStop: false } && KeyboardNavigation.GetIsTabStop(child))
                yield return child;
            foreach (var inner in Focusables(child)) yield return inner;
        }
    }

    /// <summary>Controls whose arrows mean something else: moving the caret (until it reaches the end), a
    /// slider's value, or a menu or open drop-down's selection. A row of chips is just buttons here: arrows move
    /// along it and Space picks one, rather than every arrow press changing the sort order.</summary>
    private static bool KeepsArrows(UIElement element, FocusNavigationDirection dir) => element switch
    {
        TextBox { AcceptsReturn: false } box => dir switch
        {
            FocusNavigationDirection.Left => box.CaretIndex > 0 || box.SelectionLength > 0,
            FocusNavigationDirection.Right => box.CaretIndex < box.Text.Length || box.SelectionLength > 0,
            _ => false,
        },
        PasswordBox => dir is FocusNavigationDirection.Left or FocusNavigationDirection.Right,
        TextBoxBase or Slider or ScrollBar or MenuItem or ComboBoxItem => true,
        ComboBox { IsDropDownOpen: true } => true,
        _ => false,
    };

}
