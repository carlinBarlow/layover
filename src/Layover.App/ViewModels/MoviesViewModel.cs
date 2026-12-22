using Layover.App.Navigation;
using Layover.App.Services;
using Layover.App.ViewModels.Items;
using Layover.Core.Services;

namespace Layover.App.ViewModels;

public sealed class MoviesViewModel(INavigationService navigation, LibraryActions actions, ILibraryReader reader)
    : LibraryGridViewModel(navigation, actions)
{
    public override string PageTitle => "Movies";
    public override string FilterPlaceholder => "Search movies";
    public override string EmptyGlyph => "\uE8B2";
    public override string EmptyTitle => "No movies yet";
    public override string EmptyMessage => "Add a Movies folder in Settings and Layover will list everything inside it.";
    protected override string ItemNoun => "movie";

    protected override Task<IReadOnlyList<PosterCardInfo>> LoadAsync() => reader.GetMoviesAsync();
    protected override Task OpenAsync(PosterItemViewModel item) => Navigation.NavigateToAsync<MovieDetailViewModel>(item.Id);
}
