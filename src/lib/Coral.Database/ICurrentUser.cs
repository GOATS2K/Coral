namespace Coral.Database;

/// <summary>
/// The signed-in user of the request: favourites (albums, artists, Liked Songs) are theirs. Null outside a request
/// (scans, workers, the CLI), where no favourite is read as the user's.
/// </summary>
public interface ICurrentUser
{
    Guid? Id { get; }
}
