namespace Coral.Desktop.Tests;

/// <summary>A theory for Linux-only code (the app uses it only on Linux): skipped, and reported so, on other systems.</summary>
public sealed class LinuxTheoryAttribute : TheoryAttribute
{
    public LinuxTheoryAttribute()
    {
        if (!OperatingSystem.IsLinux()) Skip = "Linux only";
    }
}
