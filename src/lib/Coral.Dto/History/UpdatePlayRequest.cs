namespace Coral.Dto.History;

public record UpdatePlayRequest
{
    /// <summary>
    /// How long the user has listened in this play so far, in whole seconds: audio really played, without pauses
    /// and seeks. Send the total each time. A lower value than the stored one changes nothing.
    /// </summary>
    public int ListenedSeconds { get; init; }
}
