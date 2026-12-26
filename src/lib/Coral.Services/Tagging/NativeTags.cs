namespace Coral.Services.Tagging;

/// <summary>
/// One text tag as a format stores it: its own name ("TRACKNUMBER", "TXXX:CATALOGNUMBER") and value. Raw holds the
/// bytes it was read from (an ID3 frame), so a tag nobody changed is written back exactly as it was.
/// </summary>
internal sealed class NativeEntry(string name, string value, object? raw = null)
{
    public string Name { get; } = name;
    public string Value { get; private set; } = value;
    public object? Raw { get; private set; } = raw;

    public void Set(string value)
    {
        if (value == Value)
            return;
        Value = value;
        Raw = null;
    }
}

/// <summary>How a format names Coral's keys, and other tags.</summary>
internal abstract class TagNaming
{
    /// <summary>The names a key has in this format, the one to write first. Empty for keys without one.</summary>
    public abstract IReadOnlyList<string> NamesOf(string key);

    /// <summary>The key a stored name stands for, or null when it isn't one of Coral's.</summary>
    public string? KnownKeyOf(string name) =>
        TagKeys.Known.FirstOrDefault(key => NamesOf(key).Any(n => Comparer.Equals(n, name)));

    /// <summary>The key the editor shows for a tag Coral has no field for ("mood" for TXXX:MOOD).</summary>
    public abstract string OtherKeyOf(string name);

    /// <summary>The name a new tag gets for a key the editor sent.</summary>
    public abstract string NameForNew(string key);

    public abstract StringComparer Comparer { get; }

    /// <summary>
    /// Whether the number and its total share one tag ("3/12"), as ID3's TRCK and TPOS do. Vorbis comments have
    /// TRACKTOTAL and DISCTOTAL of their own, but some programs write "3/12" in TRACKNUMBER.
    /// </summary>
    public virtual bool TotalsInNumber => false;

    public string KeyOf(string name) => KnownKeyOf(name) ?? OtherKeyOf(name);
}

/// <summary>
/// Coral's view of a list of stored text tags, and the changes on it. Shared by every format, so they all follow the
/// same rules: a tag nobody changed is kept; a changed tag keeps its own name and place; null removes every name of a
/// key; a key that is new gets the format's own name at the end.
/// </summary>
internal static class NativeTags
{
    private const string Separator = "; ";

    private record Pair(string Number, string Total);

    private static readonly Pair[] Pairs = [new(TagKeys.Track, TagKeys.TrackTotal), new(TagKeys.Disc, TagKeys.DiscTotal)];

    /// <summary>The tags as the editor shows them: one per key, several values of one name joined by "; ".</summary>
    public static List<TagEntry> View(IReadOnlyList<NativeEntry> entries, TagNaming naming)
    {
        var result = new List<TagEntry>();
        var firstName = new Dictionary<string, string>();
        foreach (var entry in entries)
        {
            var key = naming.KeyOf(entry.Name);
            if (firstName.TryAdd(key, entry.Name))
            {
                // Every value the file holds for the key, under each of its names (TPUB and TXXX:LABEL), once each:
                // the editor shows them all and says how many; a save that doesn't edit the key keeps them as stored
                var values = entries.Where(e => naming.KeyOf(e.Name) == key).Select(e => e.Value).Distinct().ToList();
                result.Add(new TagEntry(key, string.Join(Separator, values), values.Count));
            }
        }

        // "3/12" is track 3 and, without a total of its own, 12 tracks
        foreach (var pair in Pairs)
        {
            var number = result.FindIndex(t => t.Key == pair.Number);
            if (number < 0 || !Split(result[number].Value, out var n, out var total))
                continue;
            result[number] = new TagEntry(pair.Number, n);
            if (total.Length > 0 && result.All(t => t.Key != pair.Total))
                result.Insert(number + 1, new TagEntry(pair.Total, total));
            // "/12" is a total alone
            if (n.Length == 0)
                result.RemoveAt(number);
        }
        return result;
    }

    /// <summary>The stored tags with the changes applied.</summary>
    public static void Apply(List<NativeEntry> entries, IReadOnlyDictionary<string, string?> changes, TagNaming naming)
    {
        var plain = changes.Where(c => !Pairs.Any(p => p.Number == c.Key || p.Total == c.Key));
        foreach (var (key, value) in plain)
            Set(entries, key, value, naming);
        foreach (var pair in Pairs)
            ApplyPair(entries, changes, pair, naming);
    }

    private static void ApplyPair(List<NativeEntry> entries, IReadOnlyDictionary<string, string?> changes, Pair pair, TagNaming naming)
    {
        var numberChanged = changes.TryGetValue(pair.Number, out var newNumber);
        var totalChanged = changes.TryGetValue(pair.Total, out var newTotal);
        if (!numberChanged && !totalChanged)
            return;

        var numberNames = naming.NamesOf(pair.Number);
        var totalNames = naming.NamesOf(pair.Total);
        var stored = entries.FirstOrDefault(e => numberNames.Contains(e.Name, naming.Comparer))?.Value ?? "";
        var storedTogether = Split(stored, out var storedNumber, out var storedTotal);
        var hasOwnTotal = entries.Any(e => totalNames.Contains(e.Name, naming.Comparer));

        // The number's tag holds the total too ("3/12") when it does so now, or when the format keeps a new total there.
        // A file can also have the total in a tag of its own: both get the new one.
        var together = storedTogether || (totalChanged && (naming.TotalsInNumber || totalNames.Count == 0));
        var number = numberChanged ? Empty(newNumber) : Empty(storedNumber);
        var total = totalChanged ? Empty(newTotal) : Empty(storedTotal);
        if (together)
            Set(entries, pair.Number, total == null ? number : $"{number}/{total}", naming);
        else if (numberChanged)
            Set(entries, pair.Number, number, naming);
        if (totalChanged && (hasOwnTotal || !together))
            Set(entries, pair.Total, total, naming);
    }

    private static string? Empty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>"3/12" in its parts; false for a value without "/".</summary>
    private static bool Split(string value, out string number, out string total)
    {
        var slash = value.IndexOf('/');
        number = slash < 0 ? value : value[..slash].Trim();
        total = slash < 0 ? "" : value[(slash + 1)..].Trim();
        return slash >= 0;
    }

    private static void Set(List<NativeEntry> entries, string key, string? value, TagNaming naming)
    {
        var names = naming.NamesOf(key).ToList();
        if (names.Count == 0)
        {
            // A tag Coral has no field for: the names it is stored under now, or a new one
            names = entries.Where(e => naming.KnownKeyOf(e.Name) == null && naming.OtherKeyOf(e.Name) == key)
                .Select(e => e.Name).Distinct(naming.Comparer).ToList();
            if (names.Count == 0)
                names.Add(naming.NameForNew(key));
        }

        // Every tag the editor shows under the key, also one stored under a name the format has no field for (TSRC and
        // TXXX:ISRC): what View joins, Set changes or removes as one
        var present = entries.Where(e => names.Contains(e.Name, naming.Comparer) || naming.KeyOf(e.Name) == key).ToList();
        if (value == null)
        {
            entries.RemoveAll(present.Contains);
            return;
        }
        if (present.Count == 0)
        {
            entries.Add(new NativeEntry(names[0], value));
            return;
        }

        // Every name the file has for the key gets the value once, in the place of its first tag
        foreach (var group in present.GroupBy(e => e.Name, naming.Comparer))
        {
            group.First().Set(value);
            foreach (var extra in group.Skip(1))
                entries.Remove(extra);
        }
    }
}
