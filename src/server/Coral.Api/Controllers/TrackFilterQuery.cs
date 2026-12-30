using Coral.Dto.Models;
using Microsoft.AspNetCore.Mvc;

namespace Coral.Api.Controllers;

/// <summary>The Tracks list's filter, as query parameters.</summary>
public class TrackFilterQuery
{
    /// <summary>Camelot keys, once for each: keys=8A&amp;keys=9A. None: any key.</summary>
    [FromQuery(Name = "keys")]
    public List<string>? Keys { get; init; }

    /// <summary>The slowest BPM. Tracks at half or double the tempo count too.</summary>
    [FromQuery(Name = "bpmFrom")]
    public double? BpmFrom { get; init; }

    [FromQuery(Name = "bpmTo")]
    public double? BpmTo { get; init; }

    /// <summary>The track the list starts from. It isn't in the list, and the sorts Alike and Key go by it.</summary>
    [FromQuery(Name = "seed")]
    public Guid? Seed { get; init; }

    internal TrackFilter Filter => new() { Keys = Keys ?? [], BpmFrom = BpmFrom, BpmTo = BpmTo, Seed = Seed };
}
