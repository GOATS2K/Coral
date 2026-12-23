using System.Collections.ObjectModel;

namespace Coral.Desktop.ViewModels;

/// <summary>A row or card that can show newer data itself, so its control, focus and cover stay.</summary>
public interface IInPlace<in T>
{
    /// <summary>Shows what <paramref name="next"/> shows. False when it can't (another number of cards): replace it.</summary>
    bool Become(T next);
}

/// <summary>Lists that change in place: a page loaded again moves nothing that didn't change.</summary>
internal static class InPlace
{
    /// <summary>Makes <paramref name="list"/> show <paramref name="next"/>, place by place.</summary>
    public static void ShowInstead<T>(this ObservableCollection<T> list, IReadOnlyList<T> next) where T : IInPlace<T>
    {
        while (list.Count > next.Count) list.RemoveAt(list.Count - 1);
        for (var i = 0; i < next.Count; i++)
        {
            if (i == list.Count) list.Add(next[i]);
            else if (!list[i].Become(next[i])) list[i] = next[i];
        }
    }

    /// <summary>For lists that can't grow or shrink: false when the lengths differ or an item can't change.</summary>
    public static bool Become<T>(IReadOnlyList<T> now, IReadOnlyList<T> next) where T : IInPlace<T>
    {
        if (now.Count != next.Count) return false;
        for (var i = 0; i < now.Count; i++)
            if (!now[i].Become(next[i])) return false; // the caller replaces the whole list
        return true;
    }

    /// <summary>The old covers when they are the same, so the mosaic isn't loaded again.</summary>
    public static IReadOnlyList<Uri>? Covers(IReadOnlyList<Uri>? now, IReadOnlyList<Uri>? next) =>
        now is not null && next is not null && now.SequenceEqual(next) ? now : next;
}
