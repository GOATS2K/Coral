using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Coral.Services.Tests;

/// <summary>
/// The query plans of the statements inside a trigger. SQLite's plan for an UPDATE leaves out the triggers it runs.
/// </summary>
internal static class TriggerPlans
{
    public static List<string> Of(SqliteConnection connection, string trigger, SqliteTransaction? transaction = null)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'trigger' AND name = $name";
        command.Parameters.AddWithValue("$name", trigger);
        var sql = command.ExecuteScalar() as string ?? throw new InvalidOperationException($"No trigger {trigger}");
        command.Parameters.Clear();

        var body = Regex.Match(sql, @"\bBEGIN\b(.*)\bEND\b", RegexOptions.Singleline).Groups[1].Value;
        var plans = new List<string>();
        foreach (var statement in body.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            // new.Id and old.Id exist only in a trigger: any value gives the same plan
            command.CommandText = "EXPLAIN QUERY PLAN " + Regex.Replace(statement, @"\b(new|old)\.\w+", "'x'");
            using var reader = command.ExecuteReader();
            while (reader.Read())
                plans.Add(reader.GetString(3));
        }
        return plans;
    }

    /// <summary>
    /// Whether this line of a plan reads every row. FTS5 says "SCAN" for every search. With a rowid or a MATCH there is
    /// something after "INDEX 0:". Other virtual tables are lists of ids in the query (json_each).
    /// </summary>
    public static bool ReadsAWholeTable(string line) =>
        line.StartsWith("SCAN ") && !line.StartsWith("SCAN CONSTANT")
        && (!line.Contains("VIRTUAL TABLE") || Regex.IsMatch(line, @"^SCAN \w+Search VIRTUAL TABLE INDEX 0:$"));
}
