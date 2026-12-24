using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Layover.App.ViewModels.Items;

/// <summary>
/// Season tick boxes and a "Download ticked seasons" button, shared by Browse's show page and the library show
/// page so the two can't drift apart. The page that owns it does the asking and reports back through
/// <see cref="Message"/>.
/// </summary>
/// <param name="request">Called with the ticked season numbers (never empty).</param>
public sealed partial class SeasonRequestViewModel(string heading, Func<IReadOnlyList<int>, Task> request) : ObservableObject
{
    public string Heading { get; } = heading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOptions))]
    private IReadOnlyList<SeasonOptionViewModel> _options = [];

    public bool HasOptions => Options.Count > 0;

    /// <summary>The owning page allows a request now (the app answered, nothing else is running).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestCommand))]
    private bool _isEnabled = true;

    /// <summary>Under the button: "Tick the seasons you want first", or what went wrong.</summary>
    [ObservableProperty]
    private string? _message;

    /// <summary>
    /// Shows these seasons. The list is only rebuilt when the seasons or their wording change, so a page that
    /// refreshes every few seconds doesn't clear the ticks; when it is rebuilt, ticks are kept by season number.
    /// </summary>
    public void Update(IEnumerable<(int Number, string Label)> seasons)
    {
        var next = seasons.ToList();
        if (next.SequenceEqual(Options.Select(o => (o.Number, o.Label)))) return;

        var ticked = Options.Where(o => o.IsChecked).Select(o => o.Number).ToHashSet();
        Options = next.Select(s => new SeasonOptionViewModel(s.Number, s.Label) { IsChecked = ticked.Contains(s.Number) }).ToList();
    }

    public void Clear() => Update([]);

    public IReadOnlyList<int> Ticked => Options.Where(o => o.IsChecked).Select(o => o.Number).ToList();

    [RelayCommand(CanExecute = nameof(IsEnabled))]
    private async Task Request()
    {
        var picked = Ticked;
        if (picked.Count == 0)
        {
            Message = "Tick the seasons you want first.";
            return;
        }
        Message = null;
        await request(picked);
    }
}
