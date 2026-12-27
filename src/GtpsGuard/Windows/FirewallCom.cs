using System.Runtime.InteropServices;

namespace GtpsGuard.Windows;

// urutan isinya harus sama persis dengan netfw.h
internal static class FirewallCom
{
    public const int Inbound = 1;
    public const int Block = 0;
    public const int Allow = 1;
    public const int AllProfiles = int.MaxValue;

    public static INetFwPolicy2 CreatePolicy() => (INetFwPolicy2)Create("HNetCfg.FwPolicy2");

    public static INetFwRule CreateRule() => (INetFwRule)Create("HNetCfg.FWRule");

    private static object Create(string name) =>
        Activator.CreateInstance(Type.GetTypeFromProgID(name, throwOnError: true)!)!;

    [ComImport, Guid("98325047-C671-4174-8D81-DEFCD3F03186"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface INetFwPolicy2
    {
        int CurrentProfileTypes { get; }

        [return: MarshalAs(UnmanagedType.VariantBool)]
        bool GetFirewallEnabled(int profile);

        void SetFirewallEnabled(int profile, [MarshalAs(UnmanagedType.VariantBool)] bool enabled);

        object GetExcludedInterfaces(int profile);

        void SetExcludedInterfaces(int profile, object interfaces);

        [return: MarshalAs(UnmanagedType.VariantBool)]
        bool GetBlockAllInboundTraffic(int profile);

        void SetBlockAllInboundTraffic(int profile, [MarshalAs(UnmanagedType.VariantBool)] bool block);

        [return: MarshalAs(UnmanagedType.VariantBool)]
        bool GetNotificationsDisabled(int profile);

        void SetNotificationsDisabled(int profile, [MarshalAs(UnmanagedType.VariantBool)] bool disabled);

        [return: MarshalAs(UnmanagedType.VariantBool)]
        bool GetUnicastResponsesToMulticastBroadcastDisabled(int profile);

        void SetUnicastResponsesToMulticastBroadcastDisabled(int profile, [MarshalAs(UnmanagedType.VariantBool)] bool disabled);

        INetFwRules Rules { get; }

        object ServiceRestriction { [return: MarshalAs(UnmanagedType.IUnknown)] get; }

        void EnableRuleGroup(int profiles, [MarshalAs(UnmanagedType.BStr)] string group, [MarshalAs(UnmanagedType.VariantBool)] bool enable);

        [return: MarshalAs(UnmanagedType.VariantBool)]
        bool IsRuleGroupEnabled(int profiles, [MarshalAs(UnmanagedType.BStr)] string group);

        void RestoreLocalFirewallDefaults();

        int GetDefaultInboundAction(int profile);

        void SetDefaultInboundAction(int profile, int action);

        int GetDefaultOutboundAction(int profile);

        void SetDefaultOutboundAction(int profile, int action);

        [return: MarshalAs(UnmanagedType.VariantBool)]
        bool GetIsRuleGroupCurrentlyEnabled([MarshalAs(UnmanagedType.BStr)] string group);

        int LocalPolicyModifyState { get; }
    }

    [ComImport, Guid("9C4C6277-5027-441E-AFAE-CA1F542DA009"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface INetFwRules
    {
        int Count { get; }

        void Add(INetFwRule rule);

        void Remove([MarshalAs(UnmanagedType.BStr)] string name);

        INetFwRule Item([MarshalAs(UnmanagedType.BStr)] string name);

        object Enumerator { [return: MarshalAs(UnmanagedType.IUnknown)] get; }
    }

    [ComImport, Guid("AF230D27-BABA-4E42-ACED-F524F22CFCE2"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    public interface INetFwRule
    {
        string Name { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }

        string Description { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }

        string? ApplicationName { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }

        string ServiceName { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }

        int Protocol { get; set; }

        string LocalPorts { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }

        string RemotePorts { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }

        string LocalAddresses { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }

        string RemoteAddresses { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }

        string IcmpTypesAndCodes { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }

        int Direction { get; set; }

        object? Interfaces { get; set; }

        string InterfaceTypes { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }

        bool Enabled { [return: MarshalAs(UnmanagedType.VariantBool)] get; [param: MarshalAs(UnmanagedType.VariantBool)] set; }

        string Grouping { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }

        int Profiles { get; set; }

        bool EdgeTraversal { [return: MarshalAs(UnmanagedType.VariantBool)] get; [param: MarshalAs(UnmanagedType.VariantBool)] set; }

        int Action { get; set; }
    }
}
