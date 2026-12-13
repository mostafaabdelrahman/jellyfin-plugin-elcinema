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
/// elCinema remote episode metadata provider.
/// </summary>
public class ElCinemaEpisodeProvider : IRemoteMetadataProvider<Episode, EpisodeInfo>, IHasOrder
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ElCinemaEpisodeProvider> _logger;
    private readonly ElCinemaApiClient _apiClient;

    /// <summary>
    /// Initializes a new instance of the <see cref="ElCinemaEpisodeProvider"/> class.
    /// </summary>
    /// <param name="httpClientFactory">Instance of <see cref="IHttpClientFactory"/>.</param>
    /// <param name="logger">Instance of <see cref="ILogger{ElCinemaEpisodeProvider}"/>.</param>
    /// <param name="loggerFactory">Instance of <see cref="ILoggerFactory"/>.</param>
    public ElCinemaEpisodeProvider(
        IHttpClientFactory httpClientFactory,
        ILogger<ElCinemaEpisodeProvider> logger,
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
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(EpisodeInfo searchInfo, CancellationToken cancellationToken)
    {
        var seasonWorkId = await GetSeasonWorkIdAsync(searchInfo, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(seasonWorkId))
        {
            return Array.Empty<RemoteSearchResult>();
        }

        var episodes = await _apiClient.GetEpisodesAsync(seasonWorkId, cancellationToken).ConfigureAwait(false);
        var results = new List<RemoteSearchResult>();

        foreach (var episode in episodes)
        {
            if (searchInfo.IndexNumber.HasValue && episode.EpisodeNumber != searchInfo.IndexNumber.Value)
            {
                continue;
            }

            if (searchInfo.ParentIndexNumber.HasValue
                && episode.SeasonNumber.HasValue
                && episode.SeasonNumber.Value != searchInfo.ParentIndexNumber.Value)
            {
                continue;
            }

            var result = new RemoteSearchResult
            {
                Name = episode.Title,
                SearchProviderName = Name,
                ProviderIds = CreateProviderIds(seasonWorkId, episode.EpisodeId),
                ProductionYear = searchInfo.Year
            };

            if (!string.IsNullOrWhiteSpace(episode.PosterUrl))
            {
                result.ImageUrl = episode.PosterUrl;
            }

            results.Add(result);
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<MetadataResult<Episode>> GetMetadata(EpisodeInfo info, CancellationToken cancellationToken)
    {
        var result = new MetadataResult<Episode>
        {
            Item = new Episode(),
            HasMetadata = false
        };

        var seasonWorkId = await GetSeasonWorkIdAsync(info, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(seasonWorkId))
        {
            _logger.LogWarning(
                "No elCinema season work ID found for episode '{Name}' (season {SeasonNumber}, episode {EpisodeNumber})",
                info.Name,
                info.ParentIndexNumber,
                info.IndexNumber);
            return result;
        }

        var episodes = await _apiClient.GetEpisodesAsync(seasonWorkId, cancellationToken).ConfigureAwait(false);
        var episodeId = info.GetProviderId(ElCinemaExternalId.EpisodeProviderIdKey);
        var episode = !string.IsNullOrWhiteSpace(episodeId)
            ? episodes.FirstOrDefault(candidate => string.Equals(candidate.EpisodeId, episodeId, StringComparison.Ordinal))
            : null;

        episode ??= episodes.FirstOrDefault(candidate =>
            (!info.IndexNumber.HasValue || candidate.EpisodeNumber == info.IndexNumber.Value)
            && (!info.ParentIndexNumber.HasValue
                || !candidate.SeasonNumber.HasValue
                || candidate.SeasonNumber.Value == info.ParentIndexNumber.Value));

        if (episode == null)
        {
            _logger.LogWarning(
                "No elCinema episode match found for '{Name}' (season {SeasonNumber}, episode {EpisodeNumber})",
                info.Name,
                info.ParentIndexNumber,
                info.IndexNumber);
            return result;
        }

        result.Item.Name = episode.Title;
        result.Item.Overview = episode.Overview;
        result.Item.IndexNumber = episode.EpisodeNumber;
        result.Item.ParentIndexNumber = info.ParentIndexNumber ?? episode.SeasonNumber;
        result.Item.SetProviderId(ElCinemaExternalId.ProviderIdKey, seasonWorkId);
        if (!string.IsNullOrWhiteSpace(episode.EpisodeId))
        {
            result.Item.SetProviderId(ElCinemaExternalId.EpisodeProviderIdKey, episode.EpisodeId);
        }

        var seasonDetails = await _apiClient.GetShowDetailsAsync(seasonWorkId, cancellationToken).ConfigureAwait(false);
        if (seasonDetails != null)
        {
            result.Item.ProductionYear = seasonDetails.Year;
        }

        result.HasMetadata = true;
        return result;
    }

    private async Task<string?> GetSeasonWorkIdAsync(EpisodeInfo info, CancellationToken cancellationToken)
    {
        var episodeWorkId = info.GetProviderId(ElCinemaExternalId.ProviderIdKey);
        if (!string.IsNullOrWhiteSpace(episodeWorkId))
        {
            return episodeWorkId;
        }

        if (info.SeasonProviderIds.TryGetValue(ElCinemaExternalId.ProviderIdKey, out var seasonWorkId)
            && !string.IsNullOrWhiteSpace(seasonWorkId))
        {
            return seasonWorkId;
        }

        if (info.SeriesProviderIds.TryGetValue(ElCinemaExternalId.ProviderIdKey, out var seriesWorkId)
            && !string.IsNullOrWhiteSpace(seriesWorkId))
        {
            return await _apiClient.GetSeasonWorkIdAsync(seriesWorkId, info.ParentIndexNumber, cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    private static Dictionary<string, string> CreateProviderIds(string seasonWorkId, string episodeId)
    {
        var providerIds = new Dictionary<string, string>
        {
            { ElCinemaExternalId.ProviderIdKey, seasonWorkId }
        };

        if (!string.IsNullOrWhiteSpace(episodeId))
        {
            providerIds[ElCinemaExternalId.EpisodeProviderIdKey] = episodeId;
        }

        return providerIds;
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
