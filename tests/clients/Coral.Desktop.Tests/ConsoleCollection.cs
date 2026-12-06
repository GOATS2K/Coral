namespace Coral.Desktop.Tests;

/// <summary>Tests that swap <see cref="Console.Error"/> to read what was logged: run one at a time, as it's process-wide.</summary>
[CollectionDefinition(nameof(ConsoleError))]
public sealed class ConsoleError;
