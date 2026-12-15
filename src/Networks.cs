using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Diagnostics;

namespace NetScope
{
    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IProfile
    {
        string GetName();
        void SetName(string name);
        string GetDescription();
        void SetDescription(string description);
        Guid GetNetworkId();
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IConnection
    {
        IProfile GetNetwork();
        bool IsConnectedToInternet();
        bool IsConnected();
        int GetConnectivity();
        Guid GetConnectionId();
        Guid GetAdapterId();
    }

    static class Networks
    {
        public static List<Link> Read()
        {
            var result = new List<Link>();
            var names = new Dictionary<Guid,KeyValuePair<string,string>>();
            try
            {
                dynamic manager = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")));
                foreach (dynamic network in manager.GetNetworks(1))
                {
                    foreach (dynamic connection in network.GetNetworkConnections())
                    {
                        Guid adapter = ((IConnection)(object)connection).GetAdapterId();
                        Guid id = ((IProfile)(object)network).GetNetworkId();
                        names[adapter] = new KeyValuePair<string,string>(id.ToString(), (string)network.GetName());
                    }
                }
            }
            catch (COMException) { }
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                try
                {
                    var ip = adapter.GetIPProperties();
                    Guid key;
                    KeyValuePair<string,string> profile;
                    bool wireless = adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                    if (!Guid.TryParse(adapter.Id, out key) || !names.TryGetValue(key, out profile))
                    {
                        if (ip.GatewayAddresses.Count == 0) continue;
                        profile = new KeyValuePair<string,string>("adapter-" + adapter.Id, adapter.Name);
                    }
                    var v4 = adapter.Supports(NetworkInterfaceComponent.IPv4) ? ip.GetIPv4Properties() : null;
                    int index = v4 != null ? v4.Index : ip.GetIPv6Properties().Index;
                    string type = wireless ? "Wi-Fi" : adapter.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? "Ethernet" : adapter.NetworkInterfaceType.ToString();
                    result.Add(new Link { Id = profile.Key + "-" + type, Index = index, Name = profile.Value, Type = type, Online = true });
                }
                catch (NetworkInformationException) { }
            }
            return result;
        }
    }

    struct Flow : IEquatable<Flow>
    {
        public IPAddress Local, Remote;
        public int LocalPort, RemotePort, Protocol;
        public bool Equals(Flow f)
        {
            return LocalPort == f.LocalPort && RemotePort == f.RemotePort && Protocol == f.Protocol &&
                Equals(Local, f.Local) && Equals(Remote, f.Remote);
        }
        public override bool Equals(object o) { return o is Flow && Equals((Flow)o); }
        public override int GetHashCode()
        {
            return (LocalPort * 397) ^ RemotePort ^ Protocol ^ Local.GetHashCode() ^ (Remote == null ? 0 : Remote.GetHashCode());
        }

        public bool Internet
        {
            get
            {
                var b = Remote.GetAddressBytes();
                if (IPAddress.IsLoopback(Remote)) return false;
                if (b.Length == 16) return !Remote.IsIPv6LinkLocal && !Remote.IsIPv6Multicast &&
                    (b[0] & 254) != 252 && !Remote.Equals(IPAddress.IPv6Any);
                return b[0] != 0 && b[0] != 10 && b[0] < 224 &&
                    !(b[0] == 192 && b[1] == 168) && !(b[0] == 172 && b[1] >= 16 && b[1] <= 31) &&
                    !(b[0] == 169 && b[1] == 254) && !(b[0] == 100 && b[1] >= 64 && b[1] <= 127);
            }
        }

        public static IPAddress Address(byte[] data, int offset, int count, bool reverse)
        {
            if (count == 4) return new IPAddress(BitConverter.ToUInt32(data,offset));
            byte[] bytes = new byte[16];
            Buffer.BlockCopy(data,offset,bytes,0,16);
            if (reverse) Array.Reverse(bytes);
            var ip = new IPAddress(bytes);
            return ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
        }

        public static Flow FromEvent(byte[] address)
        {
            return new Flow { Local = Address(address,36,16,true), Remote = Address(address,52,16,true),
                LocalPort = BitConverter.ToUInt16(address,68), RemotePort = BitConverter.ToUInt16(address,70), Protocol = address[72] };
        }
        public static int Port(byte[] bytes, int offset) { return bytes[offset] * 256 + bytes[offset+1]; }

        public static bool Parse(byte[] bytes, int length, bool upload, out Flow flow)
        {
            flow = new Flow();
            if (length < 20) return false;
            bool ipv6 = (bytes[0] >> 4) == 6;
            int offset = ipv6 ? 40 : (bytes[0] & 15) * 4;
            if (offset < 20 || offset + 4 > length) return false;
            int protocol = bytes[ipv6 ? 6 : 9];
            while (ipv6 && (protocol == 0 || protocol == 43 || protocol == 60 || protocol == 44 || protocol == 51))
            {
                int size = protocol == 44 ? 8 : protocol == 51 ? (bytes[offset+1] + 2)*4 : (bytes[offset+1] + 1)*8;
                protocol = bytes[offset];
                offset += size;
                if (offset + 4 > length) return false;
            }
            if (protocol != 6 && protocol != 17) return false;
            int start = ipv6 ? 8 : 12, width = ipv6 ? 16 : 4;
            flow.Protocol = protocol;
            flow.Local = Address(bytes,upload ? start : start+width,width,false);
            flow.Remote = Address(bytes,upload ? start+width : start,width,false);
            flow.LocalPort = Port(bytes,upload ? offset : offset+2);
            flow.RemotePort = Port(bytes,upload ? offset+2 : offset);
            return true;
        }
    }

    // IP Helper fills the gap for sockets already open when the service starts.
    class Owners
    {
        [DllImport("iphlpapi.dll")] static extern int GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int kind, int reserved);
        [DllImport("iphlpapi.dll")] static extern int GetExtendedUdpTable(IntPtr table, ref int size, bool order, int family, int kind, int reserved);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int rights, bool inherit, int pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr handle,int flags,StringBuilder name,ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        public static string Image(int pid)
        {
            if (pid == 4) return "System";
            IntPtr handle = OpenProcess(0x1000,false,pid);
            if (handle == IntPtr.Zero) return "";
            try
            {
                int length = 4096;
                var name = new StringBuilder(length);
                return QueryFullProcessImageName(handle,0,name,ref length) ? name.ToString() : "";
            }
            finally { CloseHandle(handle); }
        }

        volatile Dictionary<Flow,string> snapshot = new Dictionary<Flow,string>();
        readonly System.Collections.Concurrent.ConcurrentDictionary<Flow,string> events =
            new System.Collections.Concurrent.ConcurrentDictionary<Flow,string>();
        class Opening
        {
            public long Time;
            public string Path;
        }
        readonly System.Collections.Concurrent.ConcurrentDictionary<Flow,Opening> starting =
            new System.Collections.Concurrent.ConcurrentDictionary<Flow,Opening>();
        public void SocketEvent(byte[] address)
        {
            Flow f=Flow.FromEvent(address);
            Opening ignored;
            if (address[9]==7) starting.TryRemove(f,out ignored);
            else if (f.RemotePort != 0)
                starting[f] = new Opening { Path=Image(BitConverter.ToInt32(address,32)), Time=Stopwatch.GetTimestamp() };
        }
        public void Update(byte[] address)
        {
            Flow f = Flow.FromEvent(address);
            string ignored;
            if (address[9] == 2) events.TryRemove(f,out ignored);
            else if (address[9] == 1) events[f] = Image(BitConverter.ToInt32(address,32));
        }
        public string Find(Flow flow)
        {
            string path;
            Opening early;
            if (starting.TryGetValue(flow,out early) && early.Path != "") return early.Path;
            if (events.TryGetValue(flow,out path) && path != "") return path;
            var table = snapshot;
            if (table.TryGetValue(flow,out path)) return path;
            if (flow.Protocol != 17) return "";
            flow.Remote = null;
            flow.RemotePort = 0;
            if (table.TryGetValue(flow,out path)) return path;
            flow.Local = flow.Local.AddressFamily == AddressFamily.InterNetwork ? IPAddress.Any : IPAddress.IPv6Any;
            return table.TryGetValue(flow,out path) ? path : "";
        }
        public void Refresh()
        {
            var table = new Dictionary<Flow,string>();
            var processes = new Dictionary<int,string>();
            foreach (bool v6 in new[] { false, true })
            foreach (bool tcp in new[] { true, false })
            {
                int family = v6 ? 23 : 2, size = 0;
                Func<IntPtr,int> read = p => tcp ? GetExtendedTcpTable(p,ref size,false,family,5,0) : GetExtendedUdpTable(p,ref size,false,family,1,0);
                if (read(IntPtr.Zero) != 122) continue;
                IntPtr ptr = Marshal.AllocHGlobal(size + 8192);
                size += 8192;
                try
                {
                    if (read(ptr) != 0) continue;
                    byte[] data = new byte[size];
                    Marshal.Copy(ptr,data,0,size);
                    int count = BitConverter.ToInt32(data,0), stride = tcp ? (v6 ? 56 : 24) : (v6 ? 28 : 12);
                    for (int i=0; i<count; i++)
                    {
                        int row = 4 + i*stride;
                        int pid = BitConverter.ToInt32(data,row+stride-4);
                        if (pid == 0) continue;
                        int start = row + (tcp && !v6 ? 4 : 0);
                        int width = v6 ? 16 : 4, port = start + (v6 ? 20 : 4);
                        Flow key = new Flow { Local = Flow.Address(data,start,width,false), LocalPort = Flow.Port(data,port), Protocol = tcp ? 6 : 17 };
                        if (tcp)
                        {
                            key.Remote = Flow.Address(data,port+4,width,false);
                            key.RemotePort = Flow.Port(data,port+(v6 ? 24 : 8));
                            if (key.RemotePort == 0) continue;
                        }
                        string path, other;
                        if (!processes.TryGetValue(pid,out path)) processes[pid] = path = Image(pid);
                        table[key] = table.TryGetValue(key,out other) && other != path ? "" : path;
                    }
                }
                finally { Marshal.FreeHGlobal(ptr); }
            }
            snapshot = table;
            long cutoff=Stopwatch.GetTimestamp()-Stopwatch.Frequency*3;
            foreach(var entry in starting)
            {
                Opening ignored;
                if (entry.Value.Time < cutoff) starting.TryRemove(entry.Key,out ignored);
            }
        }
    }
}
