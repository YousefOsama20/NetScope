using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;
using System.Net;
using System.IO;

namespace NetScope
{
    // WFP classifies an app at connection authorization, including browsers that
    // create many sockets before WinDivert has delivered their owner events.
    // Each rule owns a dynamic session. Closing its handle removes only its filters.
    sealed class InternetBlock : IDisposable
    {
        static readonly Guid Connect4=new Guid("c38d57d1-05a7-4c33-904f-7fbceee60e82");
        static readonly Guid Connect6=new Guid("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
        static readonly Guid Universal=new Guid("eebecc03-ced4-4380-819a-2734397b2b74");
        static readonly Guid ApplicationId=new Guid("d78e1e87-8644-4ea5-9437-d809ecefc971");
        static readonly Guid InterfaceLuid=new Guid("4cd62a49-59c3-4969-b7f3-bda5d32890a4");
        static readonly Guid RemoteAddress=new Guid("b235ae9a-1d64-49b8-a44c-5ff3d9095045");

        // FWPM_*0 structures from fwpmtypes.h. NetScope is x64 only.
        [StructLayout(LayoutKind.Sequential)]
        struct Session
        {
            public Guid Key;
            public IntPtr Name,Description;
            public uint Flags,Timeout,Pid;
            public IntPtr Sid,User;
            public int Kernel;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Value
        {
            public uint Type;
            public IntPtr Data;
            public Value(uint type,IntPtr data) { Type=type; Data=data; }
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Condition
        {
            public Guid Field;
            public uint Match;
            public Value Value;
            public Condition(Guid key,uint match,uint type,IntPtr data)
            { Field=key; Match=match; Value=new Value(type,data); }
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Filter
        {
            public Guid Key;
            public IntPtr Name,Description;
            public uint Flags;
            public IntPtr Provider;
            public uint BlobSize;
            public IntPtr Blob;
            public Guid Layer,Sublayer;
            public Value Weight;
            public uint Count;
            public IntPtr Conditions;
            public uint Action;
            public Guid ActionKey;
            public ulong ContextLow,ContextHigh;
            public IntPtr Reserved;
            public ulong Id;
            public Value EffectiveWeight;
        }
        const string Wfp="fwpuclnt.dll";
        const uint UInt32Type=3, UInt64Type=4, BlobType=12, V6MaskType=257, RangeType=258;
        const uint Equal=0, InRange=5, BlockAction=0x1001;
        [DllImport(Wfp)] static extern uint FwpmEngineOpen0(IntPtr server,uint auth,IntPtr identity,ref Session session,out IntPtr engine);
        [DllImport(Wfp)] static extern uint FwpmEngineClose0(IntPtr engine);
        [DllImport(Wfp)] static extern uint FwpmTransactionBegin0(IntPtr engine,uint flags);
        [DllImport(Wfp)] static extern uint FwpmTransactionCommit0(IntPtr engine);
        [DllImport(Wfp)] static extern uint FwpmFilterAdd0(IntPtr engine,ref Filter filter,IntPtr security,out ulong id);
        [DllImport(Wfp,CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern uint FwpmGetAppIdFromFileName0(string path,out IntPtr appId);
        [DllImport(Wfp)] static extern void FwpmFreeMemory0(ref IntPtr memory);
        [DllImport("iphlpapi.dll")] static extern uint ConvertInterfaceIndexToLuid(uint index,out ulong luid);

        // Inclusive host-order IPv4 ranges. Leave loopback, private, link-local,
        // shared address space and multicast outside the internet block.
        internal static readonly uint[,] Public4={
            {0x01000000,0x09ffffff},{0x0b000000,0x643fffff},{0x64800000,0x7effffff},
            {0x80000000,0xa9fdffff},{0xa9ff0000,0xac0fffff},{0xac200000,0xc0a7ffff},
            {0xc0a90000,0xdfffffff}
        };

        static void Check(uint status,string operation)
        {
            if(status!=0) throw new InvalidOperationException("WFP "+operation+" (0x"+status.ToString("X8")+")");
        }
        internal static bool LayoutValid()
        {
            return IntPtr.Size==8 && Marshal.SizeOf(typeof(Condition))==40 &&
                Marshal.SizeOf(typeof(Filter))==200 && Marshal.SizeOf(typeof(Session))==72;
        }
        public readonly string App,Network;
        public readonly int Index;
        IntPtr engine;

        public InternetBlock(Rule rule,int index)
        {
            if(!LayoutValid()) throw new PlatformNotSupportedException("WFP x64");
            if(string.IsNullOrEmpty(rule.App) || rule.App.Length<4 || !char.IsLetter(rule.App[0]) ||
                rule.App[1]!=':' || rule.App[2]!='\\' || !rule.App.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) ||
                new DriveInfo(rule.App.Substring(0,3)).DriveType!=DriveType.Fixed)
                throw new ArgumentException("Select a local executable.");
            if(index<0 || (index==0)!=(rule.Network=="")) throw new ArgumentException("Missing network interface.");
            App=rule.App;
            Network=rule.Network;
            Index=index;
            IntPtr appId=IntPtr.Zero,buffer=IntPtr.Zero,name=IntPtr.Zero;
            try
            {
                Check(FwpmGetAppIdFromFileName0(App,out appId),"app");
                name=Marshal.StringToHGlobalUni("NetScope - "+Path.GetFileName(App));
                var session=new Session {Name=name,Flags=1,Timeout=3000};
                Check(FwpmEngineOpen0(IntPtr.Zero,10,IntPtr.Zero,ref session,out engine),"session");
                Check(FwpmTransactionBegin0(engine,0),"transaction");
                int stride=Marshal.SizeOf(typeof(Condition));
                buffer=Marshal.AllocHGlobal(3*stride+40);
                IntPtr remote=buffer+3*stride;
                IntPtr adapter=remote+32;
                int n=0;
                Marshal.StructureToPtr(new Condition(ApplicationId,Equal,BlobType,appId),buffer+stride*n++,false);
                if(index!=0)
                {
                    ulong luid;
                    Check(ConvertInterfaceIndexToLuid((uint)index,out luid),"adapter");
                    Marshal.WriteInt64(adapter,(long)luid);
                    Marshal.StructureToPtr(new Condition(InterfaceLuid,Equal,UInt64Type,adapter),buffer+stride*n++,false);
                }
                IntPtr last=buffer+n*stride;
                var filter=new Filter {Name=name,Layer=Connect4,Sublayer=Universal,Action=BlockAction,
                    Conditions=buffer,Count=(uint)n+1};
                ulong id;
                Marshal.StructureToPtr(new Condition(RemoteAddress,InRange,RangeType,remote),last,false);
                for(int i=0;i<Public4.GetLength(0);i++)
                {
                    Marshal.StructureToPtr(new Value(UInt32Type,new IntPtr((long)Public4[i,0])),remote,false);
                    Marshal.StructureToPtr(new Value(UInt32Type,new IntPtr((long)Public4[i,1])),remote+16,false);
                    Check(FwpmFilterAdd0(engine,ref filter,IntPtr.Zero,out id),"IPv4");
                }
                filter.Layer=Connect6;
                Marshal.StructureToPtr(new Condition(RemoteAddress,Equal,V6MaskType,remote),last,false);
                foreach(string prefix in new[]{"2000::","64:ff9b::"})
                {
                    Marshal.Copy(IPAddress.Parse(prefix).GetAddressBytes(),0,remote,16);
                    Marshal.WriteByte(remote,16,(byte)(prefix=="2000::" ? 3 : 96));
                    Check(FwpmFilterAdd0(engine,ref filter,IntPtr.Zero,out id),"IPv6");
                }
                Check(FwpmTransactionCommit0(engine),"commit");
            }
            catch { Dispose(); throw; }
            finally
            {
                if(appId!=IntPtr.Zero) FwpmFreeMemory0(ref appId);
                if(buffer!=IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                if(name!=IntPtr.Zero) Marshal.FreeHGlobal(name);
            }
        }
        public void Dispose()
        {
            if(engine==IntPtr.Zero) return;
            FwpmEngineClose0(engine);
            engine=IntPtr.Zero;
        }
    }

    sealed class BlockSet : IDisposable
    {
        readonly Dictionary<string,InternetBlock> active=new Dictionary<string,InternetBlock>();
        public List<string> Ids { get { return active.Keys.ToList(); } }
        public bool Active { get { return active.Count>0; } }

        internal static int InterfaceFor(Rule r,IEnumerable<Link> links)
        {
            if(!r.Enabled || !(r.Block || (r.Action=="block" && r.Reached))) return -1;
            if(r.Network=="") return 0;
            var online=links.FirstOrDefault(n=>n.Online && n.Id==r.Network && n.Index>0);
            return online==null ? -1 : online.Index;
        }
        public string Sync(IEnumerable<Rule> rules,List<Link> links)
        {
            string error=null;
            var keep=new HashSet<string>();
            foreach(var rule in rules)
            {
                int index=InterfaceFor(rule,links);
                if(index<0) continue;
                InternetBlock old;
                if(!active.TryGetValue(rule.Id,out old) || old.Index!=index ||
                    old.Network!=rule.Network || !string.Equals(old.App,rule.App,StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var next=new InternetBlock(rule,index);
                        if(old!=null) old.Dispose();
                        active[rule.Id]=next;
                    }
                    catch(Exception ex)
                    {
                        error="NetScope: "+ex.Message;
                        continue;
                    }
                }
                keep.Add(rule.Id);
            }
            foreach(string id in active.Keys.Where(id=>!keep.Contains(id)).ToList())
            {
                active[id].Dispose();
                active.Remove(id);
            }
            return error;
        }
        public void Dispose()
        {
            foreach(var block in active.Values) block.Dispose();
            active.Clear();
        }
    }
}
