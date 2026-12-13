using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;

namespace Jellyfin.Plugin.ElCinema.ExternalId;

/// <summary>
/// External ID provider for elCinema works.
/// </summary>
public class ElCinemaExternalId : IExternalId
{
    /// <summary>
    /// Name of provider key used across metadata and image providers.
    /// </summary>
    public const string ProviderIdKey = "ElCinema";

    /// <summary>
    /// Provider key for an individual elCinema episode identifier.
    /// </summary>
    public const string EpisodeProviderIdKey = "ElCinemaEpisode";

    /// <inheritdoc />
    public string ProviderName => "elCinema";

    /// <inheritdoc />
    public string Key => ProviderIdKey;

    /// <inheritdoc />
    public ExternalIdMediaType? Type => null;

    /// <inheritdoc />
    public string UrlFormatString => "https://elcinema.com/work/{0}/";

    /// <inheritdoc />
    public bool Supports(IHasProviderIds item) => item is Movie or Series or Season;
}
