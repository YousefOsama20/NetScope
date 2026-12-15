using System;
using System.Collections.Generic;
using System.Threading;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.ComponentModel;

namespace NetScope
{
    static class Divert
    {
        const string Library = "WinDivert.dll";
        [DllImport(Library,SetLastError=true,CallingConvention=CallingConvention.Cdecl)]
        public static extern IntPtr WinDivertOpen(string filter,int layer,short priority,ulong flags);
        [DllImport(Library,SetLastError=true,CallingConvention=CallingConvention.Cdecl)]
        public static extern bool WinDivertRecv(IntPtr handle, [Out] byte[] data, int capacity, out int length, [Out] byte[] address);
        [DllImport(Library,SetLastError=true,CallingConvention=CallingConvention.Cdecl)]
        public static extern bool WinDivertSend(IntPtr handle,byte[] data,int length,IntPtr sent,byte[] address);
        [DllImport(Library,SetLastError=true,CallingConvention=CallingConvention.Cdecl)]
        public static extern bool WinDivertShutdown(IntPtr handle,int how);
        [DllImport(Library,SetLastError=true,CallingConvention=CallingConvention.Cdecl)]
        public static extern bool WinDivertClose(IntPtr handle);
        [DllImport(Library,SetLastError=true,CallingConvention=CallingConvention.Cdecl)]
        public static extern bool WinDivertHelperCompileFilter(string filter,int layer,IntPtr buffer,int length,out IntPtr error,out int pos);
        public static IntPtr Open(string filter,int layer, bool passive)
        {
            IntPtr handle = WinDivertOpen(filter,layer,0,passive ? 5UL : 0UL);
            if (handle == new IntPtr(-1)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return handle;
        }
    }

    class Capture : IDisposable
    {
        public const string Filter = "!loopback and !impostor and (tcp or udp)";
        public const string Events = "true";
        public const string Sockets = "event == CONNECT or event == ACCEPT or event == CLOSE";
        readonly IntPtr handle;
        readonly Thread reader, sender;
        readonly Action<byte[]> flowEvent;
        readonly Func<Flow,int,bool,int,long> decide;
        readonly bool passive;
        public volatile string Error;
        volatile bool closing;

        class Item
        {
            public byte[] Data, Address;
        }
        readonly SortedDictionary<long,Queue<Item>> pending = new SortedDictionary<long,Queue<Item>>();
        int queuedBytes, queuedCount;

        public Capture(Action<byte[]> update, bool sockets = false)
        {
            passive = true;
            flowEvent = update;
            handle = sockets ? Divert.Open(Sockets,3,true) : Divert.Open(Events,2,true);
            reader = Start(Read);
        }
        public Capture(bool limit, Func<Flow,int,bool,int,long> decision,string filter = Filter)
        {
            passive = !limit;
            decide = decision;
            handle = Divert.Open(filter,0,passive);
            if (limit) sender = Start(SendPending);
            reader = Start(Read);
        }
        static Thread Start(ThreadStart action)
        {
            var worker = new Thread(action) { IsBackground = true };
            worker.Start();
            return worker;
        }
        void Read()
        {
            byte[] data = flowEvent != null ? null : new byte[65575];
            byte[] address = new byte[80];
            try
            {
                while (!closing)
                {
                    int length;
                    if (!Divert.WinDivertRecv(handle,data,data == null ? 0 : data.Length,out length,address))
                    {
                        if (closing) return;
                        int code = Marshal.GetLastWin32Error();
                        if (code == 122) continue;
                        throw new Win32Exception(code);
                    }
                    if (flowEvent != null) { flowEvent(address); continue; }
                    bool upload = (address[10] & 2) != 0;
                    Flow flow;
                    long due = 0;
                    if (Flow.Parse(data,length,upload,out flow))
                        due = decide(flow,BitConverter.ToInt32(address,16),upload,length);
                    if (passive || due < 0) continue;
                    if (due == 0) Send(data,length,address);
                    else Enqueue(data,length,address,due);
                }
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                Divert.WinDivertShutdown(handle,1);
            }
        }
        void Send(byte[] buffer,int size,byte[] address)
        {
            if (!Divert.WinDivertSend(handle,buffer,size,IntPtr.Zero,address) && !closing)
            {
                int code = Marshal.GetLastWin32Error();
                Trace.WriteLine("Send: " + new Win32Exception(code).Message);
            }
        }
        void Enqueue(byte[] data,int size,byte[] address,long due)
        {
            lock (pending)
            {
                if (queuedBytes + size > 16777216 || queuedCount >= 16384) return;
                var item = new Item { Data = new byte[size], Address = (byte[])address.Clone() };
                Buffer.BlockCopy(data,0,item.Data,0,size);
                Queue<Item> queue;
                if (!pending.TryGetValue(due,out queue)) pending.Add(due,queue = new Queue<Item>());
                queue.Enqueue(item);
                queuedBytes += size;
                queuedCount++;
                Monitor.Pulse(pending);
            }
        }
        void SendPending()
        {
            while (true)
            {
                Item item;
                lock (pending)
                {
                    if (closing) return;
                    if (pending.Count == 0) { Monitor.Wait(pending); continue; }
                    var first = System.Linq.Enumerable.First(pending);
                    long remaining = first.Key - Stopwatch.GetTimestamp();
                    if (remaining > 0)
                    {
                        Monitor.Wait(pending,(int)Math.Ceiling(remaining*1000.0 / Stopwatch.Frequency));
                        continue;
                    }
                    item = first.Value.Dequeue();
                    if (first.Value.Count == 0) pending.Remove(first.Key);
                    queuedBytes -= item.Data.Length;
                    queuedCount--;
                }
                Send(item.Data,item.Data.Length,item.Address);
            }
        }
        public void Dispose()
        {
            closing = true;
            Divert.WinDivertShutdown(handle,1);
            lock (pending) Monitor.PulseAll(pending);
            reader.Join();
            if (sender != null) sender.Join();
            Divert.WinDivertClose(handle);
        }
    }
}
