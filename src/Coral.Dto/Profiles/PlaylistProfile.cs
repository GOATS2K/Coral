using AutoMapper;
using Coral.Database.Models;
using Coral.Dto.Models;

namespace Coral.Dto.Profiles;

public class PlaylistProfile : Profile
{
    public PlaylistProfile()
    {
        CreateMap<Playlist, PlaylistSummaryDto>()
            .ForMember(dest => dest.TrackCount, opt => opt.MapFrom(src => src.Tracks.Count))
            .ForMember(dest => dest.DurationInSeconds, opt => opt.MapFrom(src => src.Tracks.Sum(t => t.Track.DurationInSeconds)))
            .ForMember(dest => dest.Artworks, opt => opt.Ignore()); // Filled post-query

        CreateMap<Playlist, PlaylistDto>()
            .ForMember(dest => dest.TrackCount, opt => opt.MapFrom(src => src.Tracks.Count))
            .ForMember(dest => dest.DurationInSeconds, opt => opt.MapFrom(src => src.Tracks.Sum(t => t.Track.DurationInSeconds)))
            .ForMember(dest => dest.Artworks, opt => opt.Ignore()) // Filled post-query
            .ForMember(dest => dest.Tracks, opt => opt.MapFrom(src => src.Tracks.OrderBy(t => t.Position)));

        CreateMap<PlaylistTrack, PlaylistTrackDto>()
            .ForMember(dest => dest.AddedAt, opt => opt.MapFrom(src => src.CreatedAt))
            .ForMember(dest => dest.Track, opt => opt.MapFrom(src => src.Track))
            .ForMember(dest => dest.Artworks, opt => opt.Ignore()); // Filled post-query
    }
}
