using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace NetScope
{
    // The diagnostic filter is scoped to a randomly allocated, local-only UDP port.
    static class LocalTransfer
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
        static extern IntPtr LoadLibrary(string path);
        public static void Run()
        {
            var result=new StringBuilder();
            try
            {
                if(LoadLibrary(Path.Combine(Setup.Folder,"WinDivert.dll"))==IntPtr.Zero)
                    throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
                using(var sink=new UdpClient(new IPEndPoint(IPAddress.Loopback,0)))
                using(var source=new UdpClient(new IPEndPoint(IPAddress.Loopback,0)))
                {
                    var target=(IPEndPoint)sink.Client.LocalEndPoint;
                    source.Connect(target);
                    sink.Client.ReceiveTimeout=2500;
                    var owners=new Owners();
                    owners.Refresh();
                    var clock=new Pacer();
                    string app=Owners.Image(Process.GetCurrentProcess().Id);
                    var rule=new Rule{ Id=Guid.NewGuid().ToString(), App=app, Network="", DownKbps=1600,UpKbps=800 };
                    int matched=0;
                    bool up=true;
                    using(var capture=new Capture(true,(flow,index,outbound,length)=>{
                        string owner=owners.Find(flow);
                        if (owner!=app) return 0;
                        Interlocked.Increment(ref matched);
                        return clock.Schedule(new[]{rule},owner,"local",up,length,Stopwatch.GetTimestamp());
                    },"loopback and udp and udp.DstPort == "+target.Port))
                    {
                        foreach (bool direction in new[]{true,false})
                        {
                            up=direction;
                            var packet=new byte[972];
                            var watch=Stopwatch.StartNew();
                            for(int i=0;i<40;i++) source.Send(packet,packet.Length);
                            int received=0;
                            for(int i=0;i<40;i++)
                            {
                                IPEndPoint remote=null;
                                received+=sink.Receive(ref remote).Length;
                            }
                            long elapsed=watch.ElapsedMilliseconds;
                            result.AppendLine(string.Format("{0}: {1} payload bytes in {2} ms, matched {3}",up?"800 Kbps":"1600 Kbps",received,elapsed,matched));
                            int expected=up ? 400 : 200;
                            if (received!=38880 || elapsed<expected-20 || elapsed>expected+300 || matched!=40)
                                throw new IOException("Timing or owner check failed.");
                            matched=0;
                        }
                    }
                }
                result.AppendLine("PASS");
            }
            catch(Exception ex) { result.AppendLine("FAIL "+ex.Message); }
            File.WriteAllText(Path.Combine(Setup.Folder,"diagnostic.txt"),result.ToString());
        }
    }
}
