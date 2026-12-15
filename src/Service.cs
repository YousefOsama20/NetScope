using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using System.Net.NetworkInformation;
using System.Text;

namespace NetScope
{
    sealed class Meter : IDisposable
    {
        readonly Ledger ledger;
        readonly object gate=new object();
        readonly Timer timer;
        volatile LimitPlan plan;
        Owners owners;
        Capture flows, packets, sockets;
        string problem;
        bool closed, watching;

        public Meter(string database)
        {
            ledger=new Ledger(database);
            timer=new Timer(Refresh,null,Timeout.Infinite,Timeout.Infinite);
        }
        public void Start() { lock(gate) Configure(); }

        void Reconnect(object sender,EventArgs args)
        {
            lock(gate) if(!closed && watching) timer.Change(500,Timeout.Infinite);
        }
        void Refresh(object state)
        {
            lock(gate) if(!closed) Configure();
        }
        long Decide(Flow flow,int index,bool upload,int size)
        {
            if(!flow.Internet) return 0;
            return plan.Due(index,owners.Find(flow),upload,size);
        }
        void Release()
        {
            if(packets!=null) { packets.Dispose(); packets=null; }
            if(flows!=null) { flows.Dispose(); flows=null; }
            if(sockets!=null) { sockets.Dispose(); sockets=null; }
            owners=null;
            plan=null;
        }
        void Configure()
        {
            timer.Change(Timeout.Infinite,Timeout.Infinite);
            problem=null;
            try
            {
                var rules=ledger.Rules().Where(r=>r.Enforces).ToList();
                if(rules.Count==0)
                {
                    if(watching) NetworkChange.NetworkAddressChanged-=Reconnect;
                    watching=false;
                    Release();
                    return;
                }
                if(!watching) NetworkChange.NetworkAddressChanged+=Reconnect;
                watching=true;
                var windows=new WindowsUsage();
                var profiles=windows.Links;
                windows.SetQuotas(rules);
                problem=windows.Warning;
                var next=new LimitPlan(rules,profiles);
                if(!next.Active)
                {
                    Release();
                    if(rules.Any(r=>r.Quota>0)) timer.Change(TimeSpan.FromMinutes(5),Timeout.InfiniteTimeSpan);
                    return;
                }
                if(packets==null || packets.Error!=null || flows.Error!=null || sockets.Error!=null)
                {
                    Release();
                    owners=new Owners();
                    owners.Refresh();
                    plan=next;
                    flows=new Capture(owners.Update);
                    sockets=new Capture(owners.SocketEvent,true);
                    packets=new Capture(true,Decide);
                }
                else
                {
                    owners.Refresh();
                    plan=next;
                }
                timer.Change(TimeSpan.FromMinutes(1),Timeout.InfiniteTimeSpan);
            }
            catch(Exception ex)
            {
                Release();
                problem=ex.Message;
                timer.Change(TimeSpan.FromMinutes(1),Timeout.InfiniteTimeSpan);
            }
        }
        public Snapshot Respond(Request request)
        {
            lock(gate)
            {
                if(request.Operation!="read")
                {
                    ledger.Change(request);
                    Configure();
                }
                string error=problem;
                if(packets!=null) error=error ?? packets.Error ?? flows.Error ?? sockets.Error;
                return new Snapshot { Running=true,Active=packets!=null && packets.Error==null,
                    Status=error,Rules=ledger.Rules() };
            }
        }
        public void Dispose()
        {
            lock(gate)
            {
                closed=true;
                if(watching) NetworkChange.NetworkAddressChanged-=Reconnect;
                timer.Dispose();
                Release();
                ledger.Dispose();
            }
        }
    }

    static class Wire
    {
        public const string Name="NetScope.Usage.v1";
        public static async Task<string> Read(Stream stream,int max)
        {
            byte[] size = new byte[4];
            await Fill(stream,size).ConfigureAwait(false);
            int length=BitConverter.ToInt32(size,0);
            if (length<=0 || length>max) throw new InvalidDataException("Invalid message length.");
            byte[] body = new byte[length];
            await Fill(stream,body).ConfigureAwait(false);
            return Encoding.UTF8.GetString(body);
        }
        static async Task Fill(Stream stream,byte[] buffer)
        {
            int position=0;
            while (position<buffer.Length)
            {
                int n=await stream.ReadAsync(buffer,position,buffer.Length-position).ConfigureAwait(false);
                if (n==0) throw new EndOfStreamException();
                position+=n;
            }
        }
        public static async Task Send(Stream stream,object value)
        {
            byte[] body=Encoding.UTF8.GetBytes(Json.Encode(value));
            await stream.WriteAsync(BitConverter.GetBytes(body.Length),0,4).ConfigureAwait(false);
            await stream.WriteAsync(body,0,body.Length).ConfigureAwait(false);
        }
        public static T Wait<T>(Task<T> task)
        {
            if (Task.WhenAny(task,Task.Delay(5000)).GetAwaiter().GetResult()!=task) throw new System.TimeoutException();
            return task.GetAwaiter().GetResult();
        }
    }

    class MonitorService : ServiceBase
    {
        public const string Key="NetScopeMeter";
        Meter meter;
        NamedPipeServerStream server;
        Thread listener;
        volatile bool closing;
        readonly object gate=new object();
        PipeSecurity permissions;
        public MonitorService()
        {
            ServiceName=Key;
            CanShutdown=true;
        }
        protected override void OnStart(string[] args)
        {
            permissions = new PipeSecurity();
            permissions.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
            permissions.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),PipeAccessRights.FullControl,AccessControlType.Allow));
            var owner=new SecurityIdentifier(File.ReadAllText(Path.Combine(Setup.Folder,"owner.sid")).Trim());
            permissions.AddAccessRule(new PipeAccessRule(owner,PipeAccessRights.ReadWrite,AccessControlType.Allow));
            meter=new Meter(Path.Combine(Setup.DataFolder,"traffic.db"));
            meter.Start();
            listener=new Thread(Accept) { IsBackground=true };
            listener.Start();
        }
        void Accept()
        {
            while (!closing)
            {
                try
                {
                    lock (gate)
                    {
                        if (closing) return;
                        server=new NamedPipeServerStream(Wire.Name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,8192,8192,permissions);
                    }
                    using (server)
                    {
                        server.WaitForConnection();
                        Snapshot response;
                        try
                        {
                            var body=Wire.Wait(Wire.Read(server,131072));
                            response=meter.Respond(Json.Decode<Request>(body));
                        }
                        catch (Exception ex) { response=new Snapshot{Error=ex.Message}; }
                        Wire.Send(server,response).Wait(5000);
                    }
                }
                catch (Exception ex)
                {
                    if (closing) return;
                    Trace.WriteLine(ex.Message);
                    Thread.Sleep(100);
                }
            }
        }
        protected override void OnShutdown() { OnStop(); }
        protected override void OnStop()
        {
            lock(gate)
            {
                closing=true;
                if(server!=null) server.Dispose();
            }
            if(listener!=null) listener.Join();
            if(meter!=null) meter.Dispose();
        }
    }
}
