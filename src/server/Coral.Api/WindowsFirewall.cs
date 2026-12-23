using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace Coral.Api;

/// <summary>Firewall profiles, NET_FW_PROFILE_TYPE2 in icftypes.h.</summary>
[Flags]
public enum FirewallProfiles
{
    None = 0,
    Domain = 0x1,   // NET_FW_PROFILE2_DOMAIN
    Private = 0x2,  // NET_FW_PROFILE2_PRIVATE
    Public = 0x4,   // NET_FW_PROFILE2_PUBLIC
}

/// <summary>One rule of Windows Defender Firewall, the parts Coral reads.</summary>
public record FirewallRule(
    string? ApplicationName, int Protocol, string? LocalPorts, FirewallProfiles Profiles, bool Enabled, bool Inbound,
    bool Allow);

/// <summary>What Windows Defender Firewall does now: the network's profiles, where it is on, and its rules.</summary>
public record FirewallState(FirewallProfiles Current, FirewallProfiles Enabled, IReadOnlyList<FirewallRule> Rules);

/// <summary>
/// Reads Windows Defender Firewall with its COM object (HNetCfg.FwPolicy2), which works without admin rights.
/// Coral only reads: it never adds or changes a rule.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WindowsFirewall
{
    // icftypes.h
    private const int NET_FW_RULE_DIR_IN = 1;
    private const int NET_FW_ACTION_ALLOW = 1;

    /// <summary>The firewall now, or null when Windows doesn't answer (no firewall service, a policy forbids it).</summary>
    public static FirewallState? Read()
    {
        try
        {
            var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (type == null || Activator.CreateInstance(type) is not INetFwPolicy2 policy)
                return null;

            var current = (FirewallProfiles)policy.CurrentProfileTypes;
            var enabled = FirewallProfiles.None;
            foreach (var profile in new[] { FirewallProfiles.Domain, FirewallProfiles.Private, FirewallProfiles.Public })
            {
                if (policy.get_FirewallEnabled((int)profile))
                    enabled |= profile;
            }

            var rules = new List<FirewallRule>();
            foreach (var item in Each(policy.Rules))
            {
                if (item is not INetFwRule rule)
                    continue;
                rules.Add(new FirewallRule(rule.ApplicationName, rule.Protocol, rule.LocalPorts,
                    (FirewallProfiles)rule.Profiles, rule.Enabled, rule.Direction == NET_FW_RULE_DIR_IN,
                    rule.Action == NET_FW_ACTION_ALLOW));
            }

            return new FirewallState(current, enabled, rules);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // netfw.h. Every method is declared in the order of the header, also the ones Coral never calls, so each one has
    // its place in the interface.
    [ComImport, Guid("98325047-C671-4174-8D81-DEFCD3F03186"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetFwPolicy2
    {
        int CurrentProfileTypes { get; }
        [return: MarshalAs(UnmanagedType.VariantBool)]
        bool get_FirewallEnabled(int profileType);
        void put_FirewallEnabled(int profileType, [MarshalAs(UnmanagedType.VariantBool)] bool enabled);
        object get_ExcludedInterfaces(int profileType);
        void put_ExcludedInterfaces(int profileType, object interfaces);
        [return: MarshalAs(UnmanagedType.VariantBool)]
        bool get_BlockAllInboundTraffic(int profileType);
        void put_BlockAllInboundTraffic(int profileType, [MarshalAs(UnmanagedType.VariantBool)] bool block);
        [return: MarshalAs(UnmanagedType.VariantBool)]
        bool get_NotificationsDisabled(int profileType);
        void put_NotificationsDisabled(int profileType, [MarshalAs(UnmanagedType.VariantBool)] bool disabled);
        [return: MarshalAs(UnmanagedType.VariantBool)]
        bool get_UnicastResponsesToMulticastBroadcastDisabled(int profileType);
        void put_UnicastResponsesToMulticastBroadcastDisabled(int profileType, [MarshalAs(UnmanagedType.VariantBool)] bool disabled);
        INetFwRules Rules { get; }
    }

    [ComImport, Guid("9C4C6277-5027-441E-AFAE-CA1F542DA009"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetFwRules
    {
        int Count { get; }
        void Add(INetFwRule rule);
        void Remove([MarshalAs(UnmanagedType.BStr)] string name);
        INetFwRule Item([MarshalAs(UnmanagedType.BStr)] string name);
        object _NewEnum { [return: MarshalAs(UnmanagedType.IUnknown)] get; }
    }

    /// <summary>Every rule, from the rules' enumerator (IEnumVARIANT, oaidl.h).</summary>
    private static IEnumerable<object> Each(INetFwRules rules)
    {
        var enumerator = (IEnumVARIANT)rules._NewEnum;
        var one = new object[1];
        // Next's last parameter (how many it gave) may be null when it asks for one: Next answers S_OK (0) for one more
        while (enumerator.Next(1, one, IntPtr.Zero) == 0)
            yield return one[0];
    }

    [ComImport, Guid("AF230D27-BABA-4E42-ACED-F524F22CFCE2"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetFwRule
    {
        string? Name { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
        string? Description { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
        string? ApplicationName { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
        string? ServiceName { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
        int Protocol { get; set; }
        string? LocalPorts { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
        string? RemotePorts { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
        string? LocalAddresses { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
        string? RemoteAddresses { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
        string? IcmpTypesAndCodes { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
        int Direction { get; set; }
        object? Interfaces { get; set; }
        string? InterfaceTypes { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
        bool Enabled { [return: MarshalAs(UnmanagedType.VariantBool)] get; [param: MarshalAs(UnmanagedType.VariantBool)] set; }
        string? Grouping { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
        int Profiles { get; set; }
        bool EdgeTraversal { [return: MarshalAs(UnmanagedType.VariantBool)] get; [param: MarshalAs(UnmanagedType.VariantBool)] set; }
        int Action { get; set; }
    }
}

/// <summary>What Coral says about the firewall when it listens on the network. Coral never changes the firewall.</summary>
public static class FirewallCheck
{
    // icftypes.h: NET_FW_IP_PROTOCOL_TCP, NET_FW_IP_PROTOCOL_ANY
    private const int TcpProtocol = 6;
    private const int AnyProtocol = 256;

    /// <param name="program">The path of the running program, the one a firewall rule names.</param>
    public static List<string> Lines(FirewallState state, string program, int port)
    {
        var active = state.Current & state.Enabled;
        if (active == FirewallProfiles.None)
            return [];

        var rules = state.Rules
            .Where(r => r.Enabled && r.Inbound && (r.Profiles & active) != 0
                        && r.Protocol is TcpProtocol or AnyProtocol && HasPort(r.LocalPorts, port))
            .ToList();

        // "Cancel" in Windows' alert adds block rules for the program, and a block rule wins over every allow rule.
        if (rules.Any(r => !r.Allow && IsProgram(r.ApplicationName, program)))
        {
            return
            [
                "Windows Firewall blocks Coral. Other devices can't open it.",
                "To allow Coral, run this in PowerShell as administrator:",
                AllowCommand(program, port),
            ];
        }

        var allowed = rules
            .Where(r => r.Allow && (string.IsNullOrEmpty(r.ApplicationName) || IsProgram(r.ApplicationName, program)))
            .Aggregate(FirewallProfiles.None, (all, r) => all | (r.Profiles & active));
        if (allowed == active)
            return [];

        if (active.HasFlag(FirewallProfiles.Public) && !allowed.HasFlag(FirewallProfiles.Public))
        {
            return
            [
                "This network is set to Public. Other devices can't open Coral.",
                "Set the network to Private in Windows Settings › Network & internet.",
            ];
        }

        return ["Windows may ask if Coral can use the network. Pick \"Private networks\" and select Allow access."];
    }

    /// <summary>Removes the program's block rules, then allows it on private networks, for TCP on the port.</summary>
    public static string AllowCommand(string program, int port)
    {
        var path = $"'{program.Replace("'", "''")}'";
        return $"Get-NetFirewallApplicationFilter -Program {path} | Get-NetFirewallRule | Where-Object Action -eq Block | Remove-NetFirewallRule; " +
               $"New-NetFirewallRule -DisplayName \"Coral\" -Direction Inbound -Action Allow -Protocol TCP -LocalPort {port} -Program {path} -Profile Private";
    }

    private static bool IsProgram(string? rule, string program) =>
        !string.IsNullOrEmpty(rule)
        && string.Equals(Environment.ExpandEnvironmentVariables(rule), program, StringComparison.OrdinalIgnoreCase);

    /// <summary>A rule's local ports: empty or "*" for all, else numbers and ranges like "5000,8000-8100".</summary>
    private static bool HasPort(string? ports, int port)
    {
        if (string.IsNullOrWhiteSpace(ports) || ports.Trim() == "*")
            return true;
        foreach (var part in ports.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var range = part.Split('-', StringSplitOptions.TrimEntries);
            if (range.Length == 1 && int.TryParse(range[0], out var single) && single == port)
                return true;
            if (range.Length == 2 && int.TryParse(range[0], out var low) && int.TryParse(range[1], out var high)
                && port >= low && port <= high)
                return true;
        }

        return false;
    }
}
