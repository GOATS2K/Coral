using Coral.Database;

namespace Coral.Services.Tagging;

/// <summary>A test stopped an operation before or after one of its steps, as a power cut would.</summary>
public sealed class StepStopped(string step) : OperationCanceledException($"Stopped at {step}");

/// <summary>
/// The only way the tag editor changes files and its journal. The rule: write down first,
/// then do. Each method is one step; a test can stop or break an operation before and after every one of them
/// (<see cref="At"/>), and the recovery then goes on or goes back by what is on the disk (TagEditService.Recover).
/// </summary>
public class TagSteps(TagUndoStore store, OwnChanges own)
{
    /// <summary>
    /// Tests: called before and after each step with its name and number. It may stop the operation there
    /// (<see cref="StepStopped"/>), make the step fail, or change the disk (a folder that goes away).
    /// </summary>
    internal Action<string, int>? At { get; set; }

    /// <summary>The steps taken so far, each counted before and after.</summary>
    public int Count { get; private set; }

    private void Point(string step)
    {
        Count++;
        At?.Invoke(step, Count);
    }

    private void Do(string step, Action action)
    {
        Point(step);
        action();
        Point(step);
    }

    /// <summary>Writes the operation down, in one rename of its record.</summary>
    public void Journal(Guid userId, TagOperation operation) => Do("journal", () => store.Save(userId, operation));

    /// <summary>Makes a swap's copy (it is named in the journal before).</summary>
    public async Task<TagWriteResult> Copy(Func<Task<TagWriteResult>> make)
    {
        Point("copy");
        var result = await make();
        Point("copy");
        return result;
    }

    /// <summary>Writes new bytes to a file that doesn't exist yet: a kept tag in the store.</summary>
    public void Create(string path, byte[] data) => Do("create", () =>
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(data);
        file.Flush(flushToDisk: true);
    });

    /// <summary>The copy takes the file's place, in one rename.</summary>
    public void Swap(string copy, string path) => Do("swap", () =>
    {
        own.Add(path);
        TagWriter.Swap(copy, path);
    });

    /// <summary>The file gets a new name, in its folder or in another one; a file that has the name is never replaced.</summary>
    public void Rename(string path, string target) => Do("rename", () =>
    {
        own.Add(path, target);
        if (Path.GetDirectoryName(path) == Path.GetDirectoryName(target))
            File.Move(path, target, overwrite: false);
        else
            // Takes a file too, and only ever renames: File.Move copies to another drive, and a stop leaves half a file
            Directory.Move(path, target);
    });

    /// <summary>Makes a folder and the ones above it that are missing.</summary>
    /// <param name="missing">Deepest first.</param>
    public void MakeFolder(IReadOnlyList<string> missing) => Do("make folder", () =>
    {
        own.Add([.. missing]);
        Directory.CreateDirectory(missing[0]);
    });

    /// <summary>Removes a folder that is empty; one with anything in it stays (an IOException).</summary>
    public void RemoveFolder(string path) => Do("remove folder", () =>
    {
        own.Add(path);
        Directory.Delete(path);
    });

    /// <summary>Deletes a file Coral made: a swap's copy.</summary>
    public void Delete(string path) => Do("delete", () =>
    {
        if (File.Exists(path))
            File.Delete(path);
    });

    /// <summary>Saves the database, as a step.</summary>
    public async Task SaveDatabase(CoralDbContext context, CancellationToken cancellationToken)
    {
        Point("database");
        await context.SaveChangesAsync(cancellationToken);
        Point("database");
    }
}
