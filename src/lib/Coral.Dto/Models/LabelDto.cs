namespace Coral.Dto.Models;

/// <summary>A record label. Spellings that differ only in case and signs are one label (MergedNames).</summary>
[System.ComponentModel.Description("An album's label: spellings that differ only in case and signs are one. An album's label is null " +
    "without one, and in the albums of the tracks of GET /api/tracks and of download jobs.")]
public record LabelDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = null!;
}
