using Layover.App.Navigation;
using Layover.App.Services;
using Layover.App.ViewModels.Items;
using Layover.Core.Services;

namespace Layover.App.ViewModels;

public sealed class TvShowsViewModel(INavigationService navigation, LibraryActions actions, ILibraryReader reader)
    : LibraryGridViewModel(navigation, actions)
{
    public override string PageTitle => "TV Shows";
    public override string FilterPlaceholder => "Search shows";
    public override string EmptyGlyph => "\uE7F4";
    public override string EmptyTitle => "No TV shows yet";
    public override string EmptyMessage => "Add a TV Shows folder in Settings. Each show needs its own folder, with episodes named like S01E01.";
    protected override string ItemNoun => "show";

    protected override Task<IReadOnlyList<PosterCardInfo>> LoadAsync() => reader.GetShowsAsync();
    protected override Task OpenAsync(PosterItemViewModel item) => Navigation.NavigateToAsync<SeriesDetailViewModel>(item.Id);
}
