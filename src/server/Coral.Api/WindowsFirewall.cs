using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace Coral.Api;

/// <summary>
/// What Coral reads from Windows Defender Firewall: a block rule for this program, and whether Public is the only
/// profile of the networks this computer is on.
/// </summary>
public record FirewallState(bool BlocksProgram, bool PublicNetwork);

/// <summary>
/// Reads Windows Defender Firewall with its COM object (HNetCfg.FwPolicy2), which works without admin rights. Coral only
/// reads: it never adds or changes a rule. Program.cs calls <see cref="PrintAdvice"/> once; nothing else uses this file.
/// </summary>
public static class WindowsFirewall
{
    /// <summary>Prints what blocks other devices, if anything. Silent when Windows doesn't answer.</summary>
    [SupportedOSPlatform("windows")]
    public static void PrintAdvice(string program, int port)
    {
        if (Read(program) is { } state)
            foreach (var line in Lines(state, program, port))
                Console.WriteLine(line);
    }

    public static List<string> Lines(FirewallState state, string program, int port)
    {
        // "Cancel" in Windows' alert adds block rules for the program, and a block rule wins over every allow rule
        if (state.BlocksProgram)
            return
            [
                "Windows Firewall blocks Coral. Other devices can't open it.",
                "To allow Coral, run this in PowerShell as administrator:",
                AllowCommand(program, port),
            ];
        if (state.PublicNetwork)
            return
            [
                "This network is set to Public. Other devices may not be able to open Coral.",
                "Set the network to Private in Windows Settings › Network & internet.",
            ];
        return [];
    }

    /// <summary>Removes the program's block rules, then allows it on private networks, for TCP on the port.</summary>
    public static string AllowCommand(string program, int port)
    {
        var path = $"'{program.Replace("'", "''")}'";
        return $"Get-NetFirewallApplicationFilter -Program {path} | Get-NetFirewallRule | Where-Object Action -eq Block | Remove-NetFirewallRule; " +
               $"New-NetFirewallRule -DisplayName \"Coral\" -Direction Inbound -Action Allow -Protocol TCP -LocalPort {port} -Program {path} -Profile Private";
    }

    // icftypes.h
    private const int NET_FW_PROFILE2_PUBLIC = 0x4;
    private const int NET_FW_RULE_DIR_IN = 1;
    private const int NET_FW_ACTION_BLOCK = 0;

    [SupportedOSPlatform("windows")]
    private static FirewallState? Read(string program)
    {
        try
        {
            if (Type.GetTypeFromProgID("HNetCfg.FwPolicy2") is not { } type || Activator.CreateInstance(type) is not INetFwPolicy2 policy)
                return null;
            var current = policy.CurrentProfileTypes;
            var blocks = false;
            var rules = (IEnumVARIANT)policy.Rules._NewEnum;
            var one = new object[1];
            // Next's last parameter (how many it gave) may be null when it asks for one; it answers S_OK (0) for one more
            while (!blocks && rules.Next(1, one, IntPtr.Zero) == 0)
                blocks = one[0] is INetFwRule { Enabled: true, Direction: NET_FW_RULE_DIR_IN, Action: NET_FW_ACTION_BLOCK } rule
                         && (rule.Profiles & current) != 0
                         && string.Equals(Environment.ExpandEnvironmentVariables(rule.ApplicationName ?? ""), program, StringComparison.OrdinalIgnoreCase);
            // Only when Public is the only profile: Hyper-V's switch is an unidentified (Public) network next to a Private one
            return new FirewallState(blocks, current == NET_FW_PROFILE2_PUBLIC);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // netfw.h. Each interface lists its methods in the header's order up to the last one Coral reads, so each has its
    // place; the ones Coral doesn't call are named Unused.
    [ComImport, Guid("98325047-C671-4174-8D81-DEFCD3F03186"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetFwPolicy2
    {
        int CurrentProfileTypes { get; }
        void Unused1(); void Unused2(); void Unused3(); void Unused4(); void Unused5(); void Unused6(); void Unused7();
        void Unused8(); void Unused9(); void Unused10(); // FirewallEnabled … UnicastResponsesToMulticastBroadcastDisabled
        INetFwRules Rules { get; }
    }

    [ComImport, Guid("9C4C6277-5027-441E-AFAE-CA1F542DA009"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetFwRules
    {
        void Unused1(); void Unused2(); void Unused3(); void Unused4(); // Count, Add, Remove, Item
        object _NewEnum { [return: MarshalAs(UnmanagedType.IUnknown)] get; }
    }

    [ComImport, Guid("AF230D27-BABA-4E42-ACED-F524F22CFCE2"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetFwRule
    {
        void Unused1(); void Unused2(); void Unused3(); void Unused4(); // Name, Description
        string? ApplicationName { [return: MarshalAs(UnmanagedType.BStr)] get; }
        void Unused5(); void Unused6(); void Unused7(); void Unused8(); void Unused9(); void Unused10(); void Unused11();
        void Unused12(); void Unused13(); void Unused14(); void Unused15(); void Unused16(); void Unused17(); void Unused18();
        void Unused19(); // ApplicationName's put … IcmpTypesAndCodes
        int Direction { get; }
        void Unused20(); void Unused21(); void Unused22(); void Unused23(); void Unused24(); // Direction's put … InterfaceTypes
        bool Enabled { [return: MarshalAs(UnmanagedType.VariantBool)] get; }
        void Unused25(); void Unused26(); void Unused27(); // Enabled's put, Grouping
        int Profiles { get; }
        void Unused28(); void Unused29(); void Unused30(); // Profiles' put, EdgeTraversal
        int Action { get; }
    }
}
