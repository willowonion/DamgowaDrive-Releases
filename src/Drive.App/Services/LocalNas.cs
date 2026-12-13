using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Drive.App.Services;

// Interfaces follow the Windows SDK netlistmgr.h vtable order, including the unused slots.
internal static class NetworkIdentity
{
    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IManager
    {
        void GetNetworks(int flags, out IntPtr enumerator);
        void GetNetwork(Guid id, out IntPtr network);
        [return: MarshalAs(UnmanagedType.Interface)] IConnections GetNetworkConnections();
    }

    [ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IConnections
    {
        void GetNewEnum(out IntPtr result);
        [PreserveSig] int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out IConnection connection, ref uint fetched);
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IConnection
    {
        [return: MarshalAs(UnmanagedType.Interface)] INetwork GetNetwork();
        void GetInternet(out short result);
        void GetConnected(out short result);
        void GetConnectivity(out int result);
        Guid GetConnectionId();
        Guid GetAdapterId();
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        [return: MarshalAs(UnmanagedType.BStr)] string GetName();
        void SetName([MarshalAs(UnmanagedType.BStr)] string value);
        [return: MarshalAs(UnmanagedType.BStr)] string GetDescription();
        void SetDescription([MarshalAs(UnmanagedType.BStr)] string value);
        Guid GetNetworkId();
        int GetDomainType();
        void GetNetworkConnections(out IntPtr result);
        void GetTimes(out uint a, out uint b, out uint c, out uint d);
        void GetInternet(out short result);
        void GetConnected(out short result);
        int GetConnectivity();
        int GetCategory();
    }

    public static Guid PrivateNetwork(Guid adapter)
    {
        var type = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"), true)!;
        var manager = (IManager)Activator.CreateInstance(type)!;
        var all = manager.GetNetworkConnections();
        uint fetched = 0;
        while (all.Next(1, out var item, ref fetched) == 0 && fetched == 1)
        {
            if (item.GetAdapterId() != adapter) continue;
            var network = item.GetNetwork();
            network.GetConnected(out var connected);
            if (connected == 0) continue;
            if (network.GetCategory() is 1 or 2) return network.GetNetworkId();
            throw new DriveException("LanPublic");
        }
        throw new DriveException("LanNetwork");
    }
}

internal static class LocalNas
{
    [DllImport("iphlpapi.dll")]
    private static extern uint GetBestInterface(uint address, out uint index);
    [DllImport("iphlpapi.dll")]
    private static extern uint SendARP(uint destination, uint source, [Out] byte[] bytes, ref uint size);

    private static uint V4(IPAddress address) => BitConverter.ToUInt32(address.GetAddressBytes());

    private static (Guid Network, IPAddress Local) Route(IPAddress target)
    {
        if (GetBestInterface(V4(target), out var best) != 0) throw new DriveException("LanNetwork");
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || !nic.Supports(NetworkInterfaceComponent.IPv4)
                || nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
                    or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT))
                continue;
            var props = nic.GetIPProperties();
            if (props.GetIPv4Properties().Index != best || !Guid.TryParse(nic.Id, out var id)) continue;
            if (props.GatewayAddresses.Any(g => g.Address.Equals(target))) throw new DriveException("LanNetwork");
            foreach (var local in props.UnicastAddresses)
            {
                if (local.Address.AddressFamily == AddressFamily.InterNetwork &&
                    LanBinding.OnLink(local.Address, local.PrefixLength, target))
                    return (NetworkIdentity.PrivateNetwork(id), local.Address);
            }
        }
        throw new DriveException("LanSubnet");
    }

    private static (LanBinding Device, IPAddress Local) Identify(string ip, string share, LanBinding? expected)
    {
        var target = LanBinding.PrivateIp(ip);
        LanBinding.ValidateShare(share);
        var (network, local) = Route(target);
        if (network == Guid.Empty) throw new DriveException("LanNetwork");
        if (expected != null && (expected.Ip != ip || expected.Network != network))
            throw new DriveException("LanChanged");
        var bytes = new byte[8];
        uint size = (uint)bytes.Length;
        if (SendARP(V4(target), V4(local), bytes, ref size) != 0 || size != 6)
            throw new DriveException("LanArp");
        var actual = new LanBinding(ip,network,Convert.ToHexString(bytes.AsSpan(0,6)),share);
        actual.Validate();
        if (expected != null && !expected.Matches(network, actual.Mac)) throw new DriveException("LanIdentity");
        return (actual,local);
    }

    // One configured endpoint only. No name discovery, broadcast search or remote SMB.
    public static async Task<LanBinding> CheckAsync(string ip, string share, LanBinding? expected)
    {
        try
        {
            var (device,local) = await Task.Run(() => Identify(ip,share,expected));
            using var client = new TcpClient(new IPEndPoint(local,0));
            using var cancel = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(2));
            await client.ConnectAsync(IPAddress.Parse(ip),445,cancel.Token);
            return device;
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException)
        { throw new DriveException("LanOffline"); }
        catch (Exception ex) when (ex is COMException or NetworkInformationException or InvalidCastException)
        { throw new DriveException("LanNetwork"); }
    }

    public static async Task<string?> ProblemAsync(LanBinding binding)
    {
        try { await CheckAsync(binding.Ip, binding.Share, binding); return null; }
        catch (DriveException problem) { return problem.Code; }
    }

    public static void VerifyImmediately(LanBinding expected)
    {
        try { Identify(expected.Ip,expected.Share,expected); }
        catch (Exception e) when (e is COMException or NetworkInformationException or InvalidCastException)
        { throw new DriveException("LanNetwork"); }
    }
}
