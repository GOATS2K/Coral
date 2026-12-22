namespace Coral.Desktop.Views;

/// <summary>Which window chrome the layout follows: Windows draws its own caption buttons at the top right.</summary>
internal static class Chrome
{
    /// <summary>For the snapshot harness: lay out as on Windows on another OS.</summary>
    internal static bool ForceWindows { get; set; }

    /// <summary>For the snapshot harness: lay out as on macOS (the traffic lights' 52px at the top) on another OS.</summary>
    internal static bool ForceMac { get; set; }

    public static bool Windows => OperatingSystem.IsWindows() || ForceWindows;

    public static bool Mac => ForceMac || OperatingSystem.IsMacOS() && !ForceWindows;
}
