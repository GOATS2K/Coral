using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Helpers;
using Coral.Services.Models;
using Diacritics.Extensions;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace Coral.Services
{
    public interface ISearchService
    {
        public Task<PaginatedCustomData<SearchResult>> Search(
            string query, int offset = 0, int limit = 100, SearchType type = SearchType.All);
    }

    /// <summary>
    /// Full-text search over the FTS5 tables, ranked by bm25 (best first).
    ///
    /// Ranking, over the whole match set rather than the current page:
    /// - Tracks: by bm25 of their search text (title, artists, album, year, genre…).
    /// - Albums: direct album matches by bm25 (an album's search text includes its artists, label and year),
    ///   then the albums of matching tracks, in the order of their best track.
    /// - Artists: direct name matches by bm25, then the artists of matching tracks, in the order of their best track.
    ///
    /// Matches with the same bm25 keep one order (the search row, then a track's artists in their order), so each match
    /// is on exactly one page.
    ///
    /// Paging (offset/limit):
    /// - type All: tracks are paged; artists, albums and the top result come once, on offset 0
    ///   (the first `limit` of each). Later pages carry tracks only. AvailableRecords/TotalRecords count tracks.
    /// - type Tracks, Albums or Artists: that list alone is paged, and AvailableRecords/TotalRecords count it.
    ///
    /// Top result: the first match by these rules, comparing names only (artist name, album name, track title),
    /// ignoring case, diacritics and punctuation:
    /// 1. the name is exactly the query: an artist, else an album, else a track;
    /// 2. every query word starts a word of the name: an artist, else an album, else a track;
    /// 3. otherwise the best track, else the best album, else the best artist.
    /// Within a kind, candidates are the 20 best by bm25, tried in that order.
    /// </summary>
    public class SearchService : ISearchService
    {
        private const int TopResultCandidates = 20;

        private readonly CoralDbContext _context;
        private readonly IFavoritedMappingHelper _favoritedMappingHelper;
        private readonly IAlbumMappingHelper _albumMappingHelper;
        private static readonly Regex _keywordExtractionRegex = RegexPatterns.KeywordExtraction();

        /// <param name="albumMappingHelper">Fills the albums' label, catalogue number and genres; null: one of its own.</param>
        public SearchService(CoralDbContext context, IFavoritedMappingHelper favoritedMappingHelper,
            IAlbumMappingHelper? albumMappingHelper = null)
        {
            _context = context;
            _favoritedMappingHelper = favoritedMappingHelper;
            _albumMappingHelper = albumMappingHelper ?? new AlbumMappingHelper(context);
        }

        private record RankedTrack
        {
            public Guid Id { get; init; }
            public Guid AlbumId { get; init; }
        }

        private record NamedCandidate(Guid Id, string Name);

        private record CandidateList(SearchResultKind Kind, List<NamedCandidate> Names);

        /// <summary>
        /// Tracks by an artist the query names come first, then tracks featuring or remixed by one, then the rest
        /// (matched on the title, album and so on), each group keeping its bm25 order. Searching "halogenix" lists
        /// Halogenix's own tracks before other artists' "(feat. Halogenix)".
        /// </summary>
        private async Task<List<RankedTrack>> ArtistMatchesFirst(List<RankedTrack> tracks, List<Guid> matchedArtistIds)
        {
            if (matchedArtistIds.Count == 0 || tracks.Count == 0)
            {
                return tracks;
            }

            var credits = await _context.Set<TrackArtist>()
                .Where(l => matchedArtistIds.Contains(l.ArtistWithRole.ArtistId))
                .Select(l => new { l.TracksId, l.ArtistWithRole.Role })
                .ToListAsync();
            var mainCredit = credits.Where(c => c.Role == ArtistRole.Main).Select(c => c.TracksId).ToHashSet();
            var otherCredit = credits.Select(c => c.TracksId).ToHashSet();

            return tracks
                .OrderBy(t => mainCredit.Contains(t.Id) ? 0 : otherCredit.Contains(t.Id) ? 1 : 2)
                .ToList();
        }

        public async Task<PaginatedCustomData<SearchResult>> Search(
            string query, int offset = 0, int limit = 100, SearchType type = SearchType.All)
        {
            var ftsQuery = BuildFts5Query(query);
            if (string.IsNullOrEmpty(ftsQuery))
            {
                return new PaginatedCustomData<SearchResult> { Data = new SearchResult() };
            }

            var rankedTracks = await _context.Database
                .SqlQueryRaw<RankedTrack>(
                    "SELECT t.Id AS Id, t.AlbumId AS AlbumId FROM TrackSearch "
                    + "JOIN Tracks t ON t.Id = TrackSearch.id "
                    + "WHERE TrackSearch MATCH {0} ORDER BY bm25(TrackSearch), TrackSearch.rowid", ftsQuery)
                .ToListAsync();
            var directAlbumIds = await RankedIds(
                "SELECT id AS Value FROM AlbumSearch WHERE AlbumSearch MATCH {0} ORDER BY bm25(AlbumSearch), rowid", ftsQuery);
            var directArtistIds = await RankedIds(
                "SELECT id AS Value FROM ArtistSearch WHERE ArtistSearch MATCH {0} ORDER BY bm25(ArtistSearch), rowid", ftsQuery);
            var trackArtistIds = await RankedIds(
                "SELECT awr.ArtistId AS Value FROM TrackSearch "
                + "JOIN ArtistWithRoleTrack x ON x.TracksId = TrackSearch.id "
                + "JOIN ArtistsWithRoles awr ON awr.Id = x.ArtistsId "
                + "WHERE TrackSearch MATCH {0} "
                + "ORDER BY bm25(TrackSearch), TrackSearch.rowid, x.AppearanceOrder, awr.Id", ftsQuery);

            rankedTracks = await ArtistMatchesFirst(rankedTracks.DistinctBy(t => t.Id).ToList(), directArtistIds);
            var trackIds = rankedTracks.Select(t => t.Id).ToList();
            var albumIds = directAlbumIds.Concat(rankedTracks.Select(t => t.AlbumId)).Distinct().ToList();
            var artistIds = directArtistIds.Concat(trackArtistIds).Distinct().ToList();

            var firstPage = offset == 0;
            var tracks = type is SearchType.All or SearchType.Tracks
                ? await LoadTracks(trackIds.Skip(offset).Take(limit).ToList())
                : [];
            var albums = type == SearchType.Albums || (type == SearchType.All && firstPage)
                ? await LoadAlbums(albumIds.Skip(type == SearchType.All ? 0 : offset).Take(limit).ToList())
                : [];
            var artists = type == SearchType.Artists || (type == SearchType.All && firstPage)
                ? await LoadArtists(artistIds.Skip(type == SearchType.All ? 0 : offset).Take(limit).ToList())
                : [];
            var topResult = type == SearchType.All && firstPage
                ? await FindTopResult(query, directArtistIds, directAlbumIds, trackIds)
                : null;

            await _favoritedMappingHelper.MapFavoritedToTracks(tracks);
            if (topResult?.Track != null)
            {
                await _favoritedMappingHelper.MapFavoritedToTracks([topResult.Track]);
            }

            // the paged list's totals
            var paged = type switch
            {
                SearchType.Albums => albumIds.Count,
                SearchType.Artists => artistIds.Count,
                _ => trackIds.Count,
            };
            var pageCount = type switch
            {
                SearchType.Albums => albums.Count,
                SearchType.Artists => artists.Count,
                _ => tracks.Count,
            };

            return new PaginatedCustomData<SearchResult>
            {
                Data = new SearchResult
                {
                    TopResult = topResult,
                    Artists = artists,
                    Albums = albums,
                    Tracks = tracks,
                    TotalArtists = artistIds.Count,
                    TotalAlbums = albumIds.Count,
                    TotalTracks = trackIds.Count,
                },
                AvailableRecords = Math.Max(0, paged - offset - pageCount),
                ResultCount = pageCount,
                TotalRecords = paged
            };
        }

        private async Task<SearchTopResult?> FindTopResult(
            string query, List<Guid> directArtistIds, List<Guid> directAlbumIds, List<Guid> trackIds)
        {
            var artistCandidates = directArtistIds.Take(TopResultCandidates).ToList();
            var albumCandidates = directAlbumIds.Take(TopResultCandidates).ToList();
            var trackCandidates = trackIds.Take(TopResultCandidates).ToList();

            var artistNames = await _context.Artists.AsNoTracking()
                .Where(a => artistCandidates.Contains(a.Id))
                .Select(a => new NamedCandidate(a.Id, a.Name))
                .ToListAsync();
            var albumNames = await _context.Albums.AsNoTracking()
                .Where(a => albumCandidates.Contains(a.Id))
                .Select(a => new NamedCandidate(a.Id, a.Name))
                .ToListAsync();
            var trackNames = await _context.Tracks.AsNoTracking()
                .Where(t => trackCandidates.Contains(t.Id))
                .Select(t => new NamedCandidate(t.Id, t.Title))
                .ToListAsync();

            CandidateList[] candidates =
            [
                new(SearchResultKind.Artist, InOrder(artistNames, artistCandidates)),
                new(SearchResultKind.Album, InOrder(albumNames, albumCandidates)),
                new(SearchResultKind.Track, InOrder(trackNames, trackCandidates)),
            ];

            var queryWords = Words(query);
            Func<List<string>, bool>[] tiers =
            [
                name => name.SequenceEqual(queryWords),
                name => queryWords.All(q => name.Any(w => w.StartsWith(q, StringComparison.Ordinal))),
            ];

            foreach (var tier in tiers)
            {
                foreach (var list in candidates)
                {
                    var match = list.Names.FirstOrDefault(n => tier(Words(n.Name)));
                    if (match != null)
                    {
                        return await TopResult(list.Kind, match.Id);
                    }
                }
            }

            foreach (var list in candidates.Reverse())
            {
                if (list.Names.Count > 0)
                {
                    return await TopResult(list.Kind, list.Names[0].Id);
                }
            }

            return null;
        }

        private async Task<SearchTopResult> TopResult(SearchResultKind kind, Guid id)
        {
            return kind switch
            {
                SearchResultKind.Artist => new SearchTopResult { Kind = kind, Artist = (await LoadArtists([id])).Single() },
                SearchResultKind.Album => new SearchTopResult { Kind = kind, Album = (await LoadAlbums([id])).Single() },
                _ => new SearchTopResult { Kind = kind, Track = (await LoadTracks([id])).Single() },
            };
        }

        private static List<NamedCandidate> InOrder(List<NamedCandidate> loaded, List<Guid> order)
        {
            return loaded.OrderBy(c => order.IndexOf(c.Id)).ToList();
        }

        /// <summary>A name's words for comparing with the query: lower case, without diacritics or punctuation.</summary>
        private static List<string> Words(string text)
        {
            return _keywordExtractionRegex.Matches(text.RemoveDiacritics())
                .Select(m => m.Value.ToLowerInvariant())
                .ToList();
        }

        private async Task<List<Guid>> RankedIds(string sql, string ftsQuery)
        {
            var ids = await _context.Database.SqlQueryRaw<Guid>(sql, ftsQuery).ToListAsync();
            return ids.Distinct().ToList();
        }

        private async Task<List<SimpleArtistDto>> LoadArtists(List<Guid> ids)
        {
            if (ids.Count == 0)
            {
                return [];
            }

            var artists = await _context.Artists
                .AsNoTracking()
                .Where(a => ids.Contains(a.Id))
                .Select(a => new SimpleArtistDto { Id = a.Id, Name = a.Name, Favorited = a.Favorites.Any() })
                .ToListAsync();
            return artists.OrderBy(a => ids.IndexOf(a.Id)).ToList();
        }

        private async Task<List<SimpleAlbumDto>> LoadAlbums(List<Guid> ids)
        {
            if (ids.Count == 0)
            {
                return [];
            }

            var albums = await _context.Albums
                .AsNoTracking()
                .Where(a => ids.Contains(a.Id))
                .Select(a => new SimpleAlbumDto
                {
                    Id = a.Id,
                    Name = a.Name,
                    ReleaseYear = a.ReleaseYear ?? 0,
                    ReleaseDate = a.ReleaseDate,
                    Type = a.Type,
                    CreatedAt = a.CreatedAt,
                    Favorited = a.Favorites.Any(),
                    Artists = a.ArtistLinks
                        .Where(l => l.ArtistWithRole.Role == ArtistRole.Main)
                        .OrderBy(l => l.AppearanceOrder)
                        .Select(l => new SimpleArtistDto { Id = l.ArtistWithRole.Artist.Id, Name = l.ArtistWithRole.Artist.Name })
                        .ToList(),
                    Artworks = a.Artwork != null ? new ArtworkDto
                    {
                        Small = "/api/artwork/" + a.Artwork.Id + "?size=Small",
                        Medium = "/api/artwork/" + a.Artwork.Id + "?size=Medium",
                        Original = "/api/artwork/" + a.Artwork.Id + "?size=Original",
                        Colors = a.Artwork.Colors
                    } : null
                })
                .ToListAsync();
            await _albumMappingHelper.MapAlbums(albums);
            return albums.OrderBy(a => ids.IndexOf(a.Id)).ToList();
        }

        private async Task<List<TrackDto>> LoadTracks(List<Guid> ids)
        {
            if (ids.Count == 0)
            {
                return [];
            }

            var tracks = await _context.Tracks
                .AsNoTracking()
                .Where(t => ids.Contains(t.Id))
                .Select(t => new TrackDto
                {
                    Id = t.Id,
                    Title = t.Title,
                    DurationInSeconds = t.DurationInSeconds,
                    Comment = t.Comment,
                    TrackNumber = t.TrackNumber ?? 0,
                    DiscNumber = t.DiscNumber ?? 0,
                    SortIndex = t.SortIndex,
                    Favorited = false, // Set via MapFavoritedToTracks
                    Artists = t.ArtistLinks
                        .OrderBy(l => l.AppearanceOrder)
                        .Select(l => new ArtistWithRoleDto
                        {
                            Id = l.ArtistWithRole.Artist.Id,
                            Name = l.ArtistWithRole.Artist.Name,
                            Role = l.ArtistWithRole.Role
                        }).ToList(),
                    Album = new SimpleAlbumDto
                    {
                        Id = t.Album.Id,
                        Name = t.Album.Name,
                        ReleaseYear = t.Album.ReleaseYear ?? 0,
                        ReleaseDate = t.Album.ReleaseDate,
                        Type = t.Album.Type,
                        CreatedAt = t.Album.CreatedAt,
                        Favorited = t.Album.Favorites.Any(),
                        Artists = t.Album.ArtistLinks
                            .Where(l => l.ArtistWithRole.Role == ArtistRole.Main)
                            .OrderBy(l => l.AppearanceOrder)
                            .Select(l => new SimpleArtistDto { Id = l.ArtistWithRole.Artist.Id, Name = l.ArtistWithRole.Artist.Name })
                            .ToList(),
                        Artworks = t.Album.Artwork != null ? new ArtworkDto
                        {
                            Small = "/api/artwork/" + t.Album.Artwork.Id + "?size=Small",
                            Medium = "/api/artwork/" + t.Album.Artwork.Id + "?size=Medium",
                            Original = "/api/artwork/" + t.Album.Artwork.Id + "?size=Original",
                            Colors = t.Album.Artwork.Colors
                        } : null
                    },
                    Genre = t.Genre != null ? new GenreDto { Id = t.Genre.Id, Name = t.Genre.Name } : null,
                    Genres = t.GenreLinks
                        .OrderBy(l => l.AppearanceOrder)
                        .Select(l => new GenreDto { Id = l.Genre.Id, Name = l.Genre.Name })
                        .ToList(),
                    Format = new AudioFormatDto
                    {
                        Codec = t.AudioFile.Codec,
                        BitDepth = t.AudioFile.AudioMetadata.BitDepth,
                        SampleRate = (int)t.AudioFile.AudioMetadata.SampleRate,
                        Bitrate = t.AudioFile.AudioMetadata.Bitrate,
                        Channels = t.AudioFile.AudioMetadata.Channels,
                    }
                })
                .ToListAsync();
            await _albumMappingHelper.MapAlbums(tracks.Select(t => t.Album));
            // the database returns them in its own order: put them back in bm25 order
            return tracks.OrderBy(t => ids.IndexOf(t.Id)).ToList();
        }

        private string? BuildFts5Query(string query)
        {
            var terms = ProcessInputString(query);
            if (!terms.Any())
                return null;

            // Convert to FTS5 prefix query: "calibre shelflife" -> "calibre* AND shelflife*"
            var ftsTerms = terms.Select(t => $"{EscapeFts5Term(t)}*");
            return string.Join(" AND ", ftsTerms);
        }

        private static string EscapeFts5Term(string term)
        {
            // Escape FTS5 special characters: " * ( ) ^
            return term
                .Replace("\"", "\"\"")
                .Replace("*", "")
                .Replace("(", "")
                .Replace(")", "")
                .Replace("^", "");
        }

        private List<string> ProcessInputString(string inputString)
        {
            // split by word boundary and alphanumerical values using source-generated regex
            // \p{L}    => matches unicode letters / L     Letter
            // \p{Nd}   => matches unicode numbers / Nd    Decimal number
            // +        => one or more of
            // http://www.pcre.org/original/doc/html/pcrepattern.html
            // Note: We don't remove diacritics here - SearchText contains both original and normalized
            // versions, so users can search with or without diacritics
            var matches = _keywordExtractionRegex.Matches(inputString);
            // return split
            return matches?.Select(m => m.Value.ToLower()).Distinct().ToList() ?? new List<string>();
        }
    }
}
