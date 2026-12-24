using System.Collections.Concurrent;
using Coral.Dto.Models;

namespace Coral.Services.Tagging;

/// <summary>
/// How far each user's save or rename is, for "Saving · 38 of 200". One value per user, swapped in one step; the
/// save that runs sets it, and it goes when the save is done.
/// </summary>
public class TagSaveProgress
{
    private readonly ConcurrentDictionary<Guid, SaveProgressDto> _saves = new();

    public SaveProgressDto? Of(Guid userId) => _saves.GetValueOrDefault(userId);

    public void Set(Guid userId, SaveKind kind, int done, int total) => _saves[userId] = new SaveProgressDto(kind, done, total);

    public void Done(Guid userId) => _saves.TryRemove(userId, out _);
}
