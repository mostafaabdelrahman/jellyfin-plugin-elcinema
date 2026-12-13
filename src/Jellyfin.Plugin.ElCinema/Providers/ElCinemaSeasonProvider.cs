using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.ElCinema.ExternalId;
using Jellyfin.Plugin.ElCinema.Services;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ElCinema.Providers;

/// <summary>
/// elCinema remote season metadata provider.
/// </summary>
public class ElCinemaSeasonProvider : IRemoteMetadataProvider<Season, SeasonInfo>, IHasOrder
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ElCinemaSeasonProvider> _logger;
    private readonly ElCinemaApiClient _apiClient;

    /// <summary>
    /// Initializes a new instance of the <see cref="ElCinemaSeasonProvider"/> class.
    /// </summary>
    /// <param name="httpClientFactory">Instance of <see cref="IHttpClientFactory"/>.</param>
    /// <param name="logger">Instance of <see cref="ILogger{ElCinemaSeasonProvider}"/>.</param>
    /// <param name="loggerFactory">Instance of <see cref="ILoggerFactory"/>.</param>
    public ElCinemaSeasonProvider(
        IHttpClientFactory httpClientFactory,
        ILogger<ElCinemaSeasonProvider> logger,
        ILoggerFactory loggerFactory)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        _apiClient = new ElCinemaApiClient(_httpClientFactory, loggerFactory.CreateLogger<ElCinemaApiClient>());
    }

    /// <inheritdoc />
    public string Name => "elCinema";

    /// <inheritdoc />
    public int Order => 1;

    /// <inheritdoc />
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(SeasonInfo searchInfo, CancellationToken cancellationToken)
    {
        var directWorkId = searchInfo.GetProviderId(ElCinemaExternalId.ProviderIdKey);
        if (!string.IsNullOrWhiteSpace(directWorkId))
        {
            var directSeason = await _apiClient.GetShowDetailsAsync(directWorkId, cancellationToken).ConfigureAwait(false);
            return directSeason == null
                ? Array.Empty<RemoteSearchResult>()
                : new[] { CreateSearchResult(directSeason.WorkId, directSeason.Title, directSeason.Year, directSeason.PosterUrl) };
        }

        var seriesWorkId = GetSeriesWorkId(searchInfo);
        if (!string.IsNullOrWhiteSpace(seriesWorkId))
        {
            var seasonWorkId = await _apiClient.GetSeasonWorkIdAsync(seriesWorkId, searchInfo.IndexNumber, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(seasonWorkId))
            {
                return Array.Empty<RemoteSearchResult>();
            }

            var season = await _apiClient.GetShowDetailsAsync(seasonWorkId, cancellationToken).ConfigureAwait(false);
            return season == null
                ? Array.Empty<RemoteSearchResult>()
                : new[] { CreateSearchResult(season.WorkId, season.Title, season.Year, season.PosterUrl) };
        }

        if (string.IsNullOrWhiteSpace(searchInfo.Name))
        {
            return Array.Empty<RemoteSearchResult>();
        }

        var searchResults = await _apiClient.SearchAsync(searchInfo.Name, cancellationToken).ConfigureAwait(false);
        var results = new List<RemoteSearchResult>();
        foreach (var searchResult in searchResults)
        {
            var season = await _apiClient.GetShowDetailsAsync(searchResult.WorkId, cancellationToken).ConfigureAwait(false);
            if (season == null || (searchInfo.IndexNumber.HasValue && season.SeasonNumber != searchInfo.IndexNumber))
            {
                continue;
            }

            results.Add(CreateSearchResult(season.WorkId, season.Title, season.Year, season.PosterUrl));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<MetadataResult<Season>> GetMetadata(SeasonInfo info, CancellationToken cancellationToken)
    {
        var result = new MetadataResult<Season>
        {
            Item = new Season(),
            HasMetadata = false
        };

        var workId = info.GetProviderId(ElCinemaExternalId.ProviderIdKey);
        if (string.IsNullOrWhiteSpace(workId))
        {
            var seriesWorkId = GetSeriesWorkId(info);
            if (!string.IsNullOrWhiteSpace(seriesWorkId))
            {
                workId = await _apiClient.GetSeasonWorkIdAsync(seriesWorkId, info.IndexNumber, cancellationToken).ConfigureAwait(false);
            }
        }

        if (string.IsNullOrWhiteSpace(workId))
        {
            _logger.LogWarning("No elCinema work ID found for season '{Name}' (season {SeasonNumber})", info.Name, info.IndexNumber);
            return result;
        }

        var season = await _apiClient.GetShowDetailsAsync(workId, cancellationToken).ConfigureAwait(false);
        if (season == null)
        {
            _logger.LogWarning("elCinema returned no metadata for season '{Name}' (work ID {WorkId})", info.Name, workId);
            return result;
        }

        result.Item.Name = !string.IsNullOrWhiteSpace(info.Name)
            ? info.Name
            : season.SeasonNumber.HasValue ? $"Season {season.SeasonNumber.Value}" : season.Title;
        result.Item.IndexNumber = info.IndexNumber ?? season.SeasonNumber;
        result.Item.Overview = season.Plot;
        result.Item.ProductionYear = season.Year;
        if (season.Rating.HasValue)
        {
            result.Item.CommunityRating = season.Rating.Value;
        }

        foreach (var genre in season.Genres)
        {
            result.Item.AddGenre(genre);
        }

        result.Item.SetProviderId(ElCinemaExternalId.ProviderIdKey, workId);
        result.HasMetadata = true;
        return result;
    }

    private static string? GetSeriesWorkId(SeasonInfo info)
    {
        return info.SeriesProviderIds.TryGetValue(ElCinemaExternalId.ProviderIdKey, out var workId)
            ? workId
            : null;
    }

    private static RemoteSearchResult CreateSearchResult(string workId, string name, int? year, string? imageUrl)
    {
        var result = new RemoteSearchResult
        {
            Name = name,
            SearchProviderName = "elCinema",
            ProviderIds = new Dictionary<string, string>
            {
                { ElCinemaExternalId.ProviderIdKey, workId }
            },
            ProductionYear = year
        };

        if (!string.IsNullOrWhiteSpace(imageUrl))
        {
            result.ImageUrl = imageUrl;
        }

        return result;
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
    {
        var httpClient = _httpClientFactory.CreateClient("Default");
        var userAgent = Plugin.Instance?.Configuration.UserAgent ?? "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(userAgent);
        request.Headers.Referrer = new Uri("https://elcinema.com/");
        return httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }
}
