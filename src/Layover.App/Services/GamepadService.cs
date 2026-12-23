using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using Layover.App.Interop;
using Layover.App.Messages;
using Layover.App.Views;
using Layover.Core;
using Layover.Core.Services;
using Microsoft.Extensions.Logging;

namespace Layover.App.Services;

/// <summary>
/// Polls an Xbox style controller and turns its presses into actions: the player gets them directly, the
/// library and dialogs get them as arrow, Enter and Esc key presses. Looks for a controller every couple of
/// seconds, so one plugged in (or switched on) mid flight just starts working.
/// </summary>
public sealed class GamepadService(ISettingsService settings, ILogger<GamepadService> log)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(16);
    private const int TicksBetweenSearches = 120;   // about every 2 seconds while none is connected

    private readonly GamepadInput _input = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private DispatcherTimer? _timer;
    private int? _slot;
    private int _ticksSinceSearch = TicksBetweenSearches;

    public bool IsConnected => _slot is not null;

    /// <summary>Raised on the UI thread when a controller connects or goes away.</summary>
    public event EventHandler? ConnectionChanged;

    public void Start()
    {
        if (_timer is not null) return;
        _timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = PollInterval };
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
    }

    private void Poll()
    {
        if (!settings.Current.GamepadEnabled)
        {
            SetSlot(null, announce: false);
            return;
        }
        if (_slot is null)
        {
            if (++_ticksSinceSearch < TicksBetweenSearches) return;
            _ticksSinceSearch = 0;
            for (var i = 0; i < XInput.MaxControllers && _slot is null; i++)
                if (XInput.Read(i) is not null) SetSlot(i, announce: true);
            if (_slot is null) return;
        }

        if (XInput.Read(_slot.Value) is not { } state)
        {
            SetSlot(null, announce: true);
            return;
        }
        var presses = _input.Update(state, _clock.Elapsed);
        if (presses.Count == 0 || !KeyInjector.AppIsInFront()) return;
        foreach (var button in presses) Dispatch(button);
    }

    private void SetSlot(int? slot, bool announce)
    {
        if (slot == _slot) return;
        _slot = slot;
        _input.Reset();
        log.LogInformation(slot is null ? "Controller disconnected" : "Controller connected in slot {Slot}", slot);
        if (announce) WeakReferenceMessenger.Default.Send(new NoticeMessage(slot is null ? "Controller disconnected" : "Controller connected"));
        ConnectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void Dispatch(PadButton button)
    {
        var active = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);
        switch (active)
        {
            case null: return;
            // The player, or the transparent window over its video that holds the controls
            case PlayerWindow player: player.HandlePad(button); return;
            case { Owner: PlayerWindow player }: player.HandlePad(button); return;
            case ShellWindow shell: shell.HandlePad(button); return;
            default: Navigate(button); return;   // a dialog
        }
    }

    /// <summary>The controller as a keyboard: directions move focus, A presses, B cancels, Start opens the menu.</summary>
    public static bool Navigate(PadButton button)
    {
        switch (button)
        {
            case PadButton.Up: KeyInjector.Press(KeyInjector.Up); break;
            case PadButton.Down: KeyInjector.Press(KeyInjector.Down); break;
            case PadButton.Left: KeyInjector.Press(KeyInjector.Left); break;
            case PadButton.Right: KeyInjector.Press(KeyInjector.Right); break;
            case PadButton.A: Activate(); break;
            case PadButton.B: KeyInjector.Press(KeyInjector.Escape); break;
            case PadButton.Start: KeyInjector.Press(KeyInjector.F10, shift: true); break;   // the focused item's right click menu
            default: return false;
        }
        return true;
    }

    // Space presses a focused button, ticks a toggle and picks a chip; Enter is for text boxes, menus and lists
    private static void Activate()
    {
        switch (Keyboard.FocusedElement)
        {
            case ComboBox { IsDropDownOpen: false } combo: combo.IsDropDownOpen = true; break;
            case TextBox or MenuItem or ContextMenu or ComboBoxItem: KeyInjector.Press(KeyInjector.Return); break;
            default: KeyInjector.Press(KeyInjector.Space); break;
        }
    }

    /// <summary>True while keyboard focus is in an open menu, where B should close the menu rather than go back.</summary>
    public static bool IsInMenu() => Keyboard.FocusedElement is MenuItem or ContextMenu;
}
