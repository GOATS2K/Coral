using AutoMapper;
using Coral.Database.Models;
using Coral.Dto.Models;

namespace Coral.Dto.Profiles;

public class TrackProfile : Profile
{
    public TrackProfile()
    {
        // Credits in the order they appear in the tags
        CreateMap<Track, TrackDto>()
            .ForMember(dest => dest.Artists, opt => opt.MapFrom(src => src.ArtistLinks
                .OrderBy(l => l.AppearanceOrder)
                .Select(l => l.ArtistWithRole)))
            .ForMember(dest => dest.Genres, opt => opt.MapFrom(src => src.GenreLinks
                .OrderBy(l => l.AppearanceOrder)
                .Select(l => l.Genre)))
            .ForMember(dest => dest.Format, opt => opt.MapFrom(src => new AudioFormatDto
            {
                Codec = src.AudioFile.Codec,
                BitDepth = src.AudioFile.AudioMetadata.BitDepth,
                SampleRate = (int)src.AudioFile.AudioMetadata.SampleRate,
                Bitrate = src.AudioFile.AudioMetadata.Bitrate,
                Channels = src.AudioFile.AudioMetadata.Channels,
            }));
        CreateMap<Track, SimpleTrackDto>()
            .ForMember(dest => dest.Artists, opt => opt.MapFrom(src => src.ArtistLinks
                .OrderBy(l => l.AppearanceOrder)
                .Select(l => l.ArtistWithRole)))
            .ForMember(dest => dest.Genres, opt => opt.MapFrom(src => src.GenreLinks
                .OrderBy(l => l.AppearanceOrder)
                .Select(l => l.Genre)))
            .ForMember(dest => dest.Format, opt => opt.MapFrom(src => new AudioFormatDto
            {
                Codec = src.AudioFile.Codec,
                BitDepth = src.AudioFile.AudioMetadata.BitDepth,
                SampleRate = (int)src.AudioFile.AudioMetadata.SampleRate,
                Bitrate = src.AudioFile.AudioMetadata.Bitrate,
                Channels = src.AudioFile.AudioMetadata.Channels,
            }));
    }
}