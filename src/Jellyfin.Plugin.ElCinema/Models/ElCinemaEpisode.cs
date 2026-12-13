namespace Jellyfin.Plugin.ElCinema.Models;

/// <summary>
/// Episode metadata extracted from an elCinema season work page.
/// </summary>
public class ElCinemaEpisode
{
    /// <summary>
    /// Gets or sets the elCinema episode identifier.
    /// </summary>
    public string EpisodeId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the season number.
    /// </summary>
    public int? SeasonNumber { get; set; }

    /// <summary>
    /// Gets or sets the episode number.
    /// </summary>
    public int EpisodeNumber { get; set; }

    /// <summary>
    /// Gets or sets the episode title.
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the episode overview.
    /// </summary>
    public string Overview { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the episode or series image URL.
    /// </summary>
    public string PosterUrl { get; set; } = string.Empty;
}
