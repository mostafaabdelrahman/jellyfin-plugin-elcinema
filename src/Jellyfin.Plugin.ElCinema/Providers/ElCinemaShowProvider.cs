using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ElCinema.ExternalId;
using Jellyfin.Plugin.ElCinema.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ElCinema.Providers;

/// <summary>
/// elCinema remote TV show metadata provider.
/// </summary>
public class ElCinemaShowProvider : IRemoteMetadataProvider<Series, SeriesInfo>, IHasOrder
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ElCinemaShowProvider> _logger;
    private readonly ElCinemaApiClient _apiClient;

    /// <summary>
    /// Initializes a new instance of the <see cref="ElCinemaShowProvider"/> class.
    /// </summary>
    /// <param name="httpClientFactory">Instance of <see cref="IHttpClientFactory"/>.</param>
    /// <param name="logger">Instance of <see cref="ILogger{ElCinemaShowProvider}"/>.</param>
    /// <param name="loggerFactory">Instance of <see cref="ILoggerFactory"/>.</param>
    public ElCinemaShowProvider(
        IHttpClientFactory httpClientFactory,
        ILogger<ElCinemaShowProvider> logger,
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
    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(SeriesInfo searchInfo, CancellationToken cancellationToken)
    {
        var list = new List<RemoteSearchResult>();
        if (searchInfo == null || string.IsNullOrWhiteSpace(searchInfo.Name))
        {
            return list;
        }

        _logger.LogInformation("Searching elCinema for TV show: '{Query}' ({Year})", searchInfo.Name, searchInfo.Year);
        var searchResults = await _apiClient.SearchAsync(searchInfo.Name, cancellationToken).ConfigureAwait(false);

        foreach (var searchResult in searchResults)
        {
            var result = new RemoteSearchResult
            {
                Name = searchResult.Title,
                SearchProviderName = Name,
                ProviderIds = new Dictionary<string, string>
                {
                    { ElCinemaExternalId.ProviderIdKey, searchResult.WorkId }
                },
                ProductionYear = searchResult.Year ?? searchInfo.Year
            };

            if (!string.IsNullOrEmpty(searchResult.PosterUrl))
            {
                result.ImageUrl = searchResult.PosterUrl;
            }

            list.Add(result);
        }

        return list;
    }

    /// <inheritdoc />
    public async Task<MetadataResult<Series>> GetMetadata(SeriesInfo info, CancellationToken cancellationToken)
    {
        var result = new MetadataResult<Series>
        {
            Item = new Series(),
            HasMetadata = false
        };

        if (info == null)
        {
            _logger.LogWarning("elCinema GetMetadata was called without TV show lookup information");
            return result;
        }

        var workId = info.GetProviderId(ElCinemaExternalId.ProviderIdKey);
        _logger.LogInformation(
            "elCinema GetMetadata called for TV show '{Name}' ({Year}); supplied work ID: {WorkId}",
            info.Name,
            info.Year,
            workId ?? "<none>");

        if (string.IsNullOrEmpty(workId))
        {
            var searchResults = await _apiClient.SearchAsync(info.Name, cancellationToken).ConfigureAwait(false);
            var match = searchResults.FirstOrDefault(searchResult =>
                !info.Year.HasValue || !searchResult.Year.HasValue || searchResult.Year.Value == info.Year.Value)
                ?? searchResults.FirstOrDefault();

            if (match != null)
            {
                workId = match.WorkId;
            }
        }

        if (string.IsNullOrEmpty(workId))
        {
            _logger.LogWarning("No elCinema work ID found for TV show '{Name}' ({Year})", info.Name, info.Year);
            return result;
        }

        _logger.LogInformation("Fetching elCinema TV show details for '{Name}' using work ID {WorkId}", info.Name, workId);
        var showDetails = await _apiClient.GetShowDetailsAsync(workId, cancellationToken).ConfigureAwait(false);
        if (showDetails == null)
        {
            _logger.LogWarning("elCinema returned no TV show details for '{Name}' (work ID {WorkId})", info.Name, workId);
            return result;
        }

        var config = Plugin.Instance?.Configuration;
        var preferArabic = config?.PreferArabicTitle ?? true;

        if (preferArabic && !string.IsNullOrEmpty(showDetails.Title))
        {
            result.Item.Name = showDetails.Title;
            if (!string.IsNullOrEmpty(showDetails.TransliteratedTitle))
            {
                result.Item.OriginalTitle = showDetails.TransliteratedTitle;
                result.Item.SortName = showDetails.TransliteratedTitle;
            }
        }
        else if (!preferArabic && !string.IsNullOrEmpty(showDetails.TransliteratedTitle))
        {
            result.Item.Name = showDetails.TransliteratedTitle;
            result.Item.OriginalTitle = showDetails.Title;
            result.Item.SortName = showDetails.TransliteratedTitle;
        }
        else
        {
            result.Item.Name = !string.IsNullOrEmpty(showDetails.Title)
                ? showDetails.Title
                : showDetails.TransliteratedTitle;
        }

        result.Item.Overview = showDetails.Plot;
        result.Item.ProductionYear = showDetails.Year;

        if (showDetails.Rating.HasValue)
        {
            result.Item.CommunityRating = showDetails.Rating.Value;
        }

        if (!string.IsNullOrEmpty(showDetails.StreamUrl))
        {
            result.Item.RemoteTrailers = new[] { new MediaUrl { Url = showDetails.StreamUrl } };
        }

        result.Item.SetProviderId(ElCinemaExternalId.ProviderIdKey, workId);

        foreach (var genre in showDetails.Genres)
        {
            result.Item.AddGenre(genre);
        }

        if (config?.ImportDirectors ?? true)
        {
            foreach (var director in showDetails.Directors)
            {
                result.AddPerson(await CreatePersonInfoAsync(showDetails, director, PersonKind.Director, cancellationToken).ConfigureAwait(false));
            }
        }

        if (config?.ImportWriters ?? true)
        {
            foreach (var writer in showDetails.Writers)
            {
                result.AddPerson(await CreatePersonInfoAsync(showDetails, writer, PersonKind.Writer, cancellationToken).ConfigureAwait(false));
            }
        }

        if (config?.ImportActors ?? true)
        {
            foreach (var actor in showDetails.Cast)
            {
                result.AddPerson(await CreatePersonInfoAsync(showDetails, actor, PersonKind.Actor, cancellationToken).ConfigureAwait(false));
            }
        }

        result.HasMetadata = true;
        return result;
    }

    private async Task<PersonInfo> CreatePersonInfoAsync(
        Models.ElCinemaShow showDetails,
        string name,
        PersonKind personKind,
        CancellationToken cancellationToken)
    {
        var personInfo = new PersonInfo
        {
            Name = name,
            Type = personKind,
            ProviderIds = new Dictionary<string, string>()
        };

        if (!showDetails.PersonIds.TryGetValue(name, out var personId))
        {
            _logger.LogDebug("No elCinema person ID found for {PersonKind} '{Name}'", personKind, name);
            return personInfo;
        }

        personInfo.ProviderIds[ElCinemaPersonExternalId.ProviderIdKey] = personId;
        showDetails.PersonImageUrls.TryGetValue(personId, out var imageUrl);
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            var personDetails = await _apiClient.GetPersonDetailsAsync(personId, cancellationToken).ConfigureAwait(false);
            imageUrl = personDetails?.ImageUrl;
        }

        if (!string.IsNullOrWhiteSpace(imageUrl))
        {
            personInfo.ImageUrl = imageUrl;
        }

        return personInfo;
    }

    /// <inheritdoc />
    public Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
    {
        var httpClient = _httpClientFactory.CreateClient("Default");
        var userAgent = Plugin.Instance?.Configuration.UserAgent ?? "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";

        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(userAgent);
        request.Headers.Referrer = new System.Uri("https://elcinema.com/");

        return httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }
}
