namespace Coral.Services.Models;

/// <summary>What the database knows about a track's file. The path is for the server and admins only.</summary>
public record TrackFile(string Path, long SizeInBytes, string? Codec);
