using System;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Net.NetworkInformation;
using Windows.Foundation;
using Windows.Networking.Connectivity;
using Profiles = Windows.Networking.Connectivity.NetworkInformation;

namespace NetScope
{
    // A short-lived view of Windows' own history. No background sampling or persistent byte counters.
    sealed class WindowsUsage
    {
        sealed class Source
        {
            public Link Link;
            public ConnectionProfile Profile;
        }
        readonly List<Source> sources = new List<Source>();
        readonly Dictionary<string,List<Usage>> periods = new Dictionary<string,List<Usage>>();
        readonly Dictionary<string,string> drives = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly DateTimeOffset now = DateTimeOffset.Now;
        public string Warning;

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern uint QueryDosDevice(string device,StringBuilder target,int length);

        public WindowsUsage()
        {
            foreach (string root in Environment.GetLogicalDrives())
            {
                var device = new StringBuilder(1024);
                string letter = root.Substring(0,2);
                if (QueryDosDevice(letter,device,device.Capacity)>0) drives[device.ToString()] = letter;
            }
            var adapters = NetworkInterface.GetAllNetworkInterfaces();
            foreach (ConnectionProfile profile in Profiles.GetConnectionProfiles())
            {
                try
                {
                    var adapter = profile.NetworkAdapter;
                    if (adapter==null) continue;
                    string name = profile.ProfileName;
                    string kind = profile.IsWlanConnectionProfile ? "Wi-Fi" :
                        profile.IsWwanConnectionProfile ? "Mobile" : adapter.IanaInterfaceType==6 ? "Ethernet" : "Other";
                    Guid guid = adapter.NetworkAdapterId;
                    var link = new Link { Id=Identity(guid,name), Name=name, Type=kind,
                        Online=profile.GetNetworkConnectivityLevel()!=NetworkConnectivityLevel.None };
                    if (link.Online)
                    {
                        var nic = adapters.FirstOrDefault(a=>a.Id.Trim('{','}').Equals(guid.ToString(),StringComparison.OrdinalIgnoreCase));
                        if (nic!=null)
                        {
                            var properties=nic.GetIPProperties();
                            link.Index=nic.Supports(NetworkInterfaceComponent.IPv4)
                                ? properties.GetIPv4Properties().Index : properties.GetIPv6Properties().Index;
                        }
                    }
                    if (!sources.Any(s=>s.Link.Id==link.Id)) sources.Add(new Source { Link=link, Profile=profile });
                }
                catch (Exception) { Warning="تعذرت قراءة بعض ملفات الشبكات من ويندوز."; }
            }
        }
        static string Identity(Guid adapter,string name)
        {
            // Profiles can share an interface (e.g. home Wi-Fi and a phone hotspot).
            using(var hash=System.Security.Cryptography.SHA256.Create())
                return adapter.ToString("N")+"-"+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(name))).Replace("-","");
        }
        public List<Link> Links
        {
            get { return sources.Select(s=>s.Link).OrderByDescending(l=>l.Online).ThenBy(l=>l.Name).ToList(); }
        }
        string ApplicationId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            if (id.StartsWith(@"\Device\",StringComparison.OrdinalIgnoreCase))
            {
                int separator=id.IndexOf('\\',8);
                string letter;
                if (separator>0 && drives.TryGetValue(id.Substring(0,separator),out letter))
                    return letter+id.Substring(separator);
            }
            return id;
        }
        static T Result<T>(IAsyncOperation<T> operation)
        {
            // The Windows 10 metadata is consumed directly by the framework compiler.
            var completion=new System.Threading.Tasks.TaskCompletionSource<bool>();
            operation.Completed=(op,status)=>completion.TrySetResult(true);
            if (!completion.Task.Wait(5000)) { operation.Cancel(); throw new TimeoutException(); }
            try { return operation.GetResults(); }
            finally { operation.Close(); }
        }
        List<Usage> Query(Source source,DateTimeOffset first,DateTimeOffset last)
        {
            var rows=new List<Usage>();
            var states=new NetworkUsageStates();
            string id=source.Link.Id;
            try
            {
                var entries=Result(source.Profile.GetAttributedNetworkUsageAsync(first,last,states));
                foreach(var entry in entries ?? new AttributedNetworkUsage[0])
                {
                    if (entry.BytesReceived==0 && entry.BytesSent==0) continue;
                    rows.Add(new Usage { Network=id, App=ApplicationId(entry.AttributionId),
                        Down=checked((long)entry.BytesReceived), Up=checked((long)entry.BytesSent) });
                }
            }
            catch (Exception) { Warning="تعذرت قراءة تفاصيل بعض البرامج من ويندوز."; }
            try
            {
                // Windows can return null for aggregate requests over 60 days. Reconcile the
                // overlapping interval only, leaving older attributed records intact.
                var totalStart=last-first>TimeSpan.FromDays(60) ? last.AddDays(-60) : first;
                var totals=Result(source.Profile.GetNetworkUsageAsync(totalStart,last,DataUsageGranularity.Total,states));
                if (totals==null) return rows;
                long knownDown=rows.Sum(u=>u.Down), knownUp=rows.Sum(u=>u.Up);
                if(totalStart!=first)
                {
                    var recent=Result(source.Profile.GetAttributedNetworkUsageAsync(totalStart,last,states));
                    if(recent==null) return rows;
                    knownDown=recent.Sum(a=>checked((long)a.BytesReceived));
                    knownUp=recent.Sum(a=>checked((long)a.BytesSent));
                }
                long down=Math.Max(0,totals.Sum(t=>checked((long)t.BytesReceived))-knownDown);
                long up=Math.Max(0,totals.Sum(t=>checked((long)t.BytesSent))-knownUp);
                if (down>0 || up>0) rows.Add(new Usage { Network=id,App="",Down=down,Up=up });
            }
            catch (Exception) { Warning="تعذرت قراءة بعض إجماليات الشبكات من ويندوز."; }
            return rows;
        }
        public List<Usage> Read(DateTime first,DateTime through)
        {
            var start=new DateTimeOffset(first.Date.Year<2000 ? new DateTime(2000,1,1) : first.Date);
            var end=through.Date>=now.Date ? now : new DateTimeOffset(through.Date.AddDays(1));
            if(start>=end) return new List<Usage>();
            string key=Ledger.Date(first)+"|"+Ledger.Date(through);
            List<Usage> rows;
            if(!periods.TryGetValue(key,out rows))
            {
                rows=sources.SelectMany(s=>Query(s,start,end)).ToList();
                periods.Add(key,rows);
            }
            return rows;
        }
        public void SetQuotas(IEnumerable<Rule> rules)
        {
            foreach (Rule rule in rules.Where(r=>r.Quota>0))
            {
                DateTime start=Periods.Start(rule.Period,now.Date,rule.WeekStart);
                var entries=Read(start,now.Date).Where(u=>rule.Applies(u.App,u.Network)).ToList();
                rule.Used=entries.Sum(u=>u.Total);
                rule.TopApp=entries.Where(u=>u.App!="").GroupBy(u=>u.App,StringComparer.OrdinalIgnoreCase)
                    .OrderByDescending(g=>g.Sum(u=>u.Total)).Select(g=>g.Key).FirstOrDefault();
            }
        }
        static DateTime Parse(string input)
        {
            DateTime value;
            return DateTime.TryParseExact(input,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out value)
                ? value : DateTime.Today;
        }
        public void Populate(Snapshot state,Request request)
        {
            state.Networks=Links;
            state.Rows=Read(Parse(request.Start),Parse(request.End));
            SetQuotas(state.Rules);
            state.AlertDate=now.Date;
            // Sum every profile, including traffic that has no app attribution.
            // Read reuses the same snapshot as Today and the daily app thresholds.
            if(request.IncludeDailyTotal) state.DailyBytes=Read(now.Date,now.Date).Sum(u=>u.Total);
            foreach(string period in request.AlertPeriods)
            {
                var start=Periods.Start(period,now.Date,request.WeekStart);
                state.TotalsByPeriod[period]=Read(start,now.Date).Where(u=>!string.IsNullOrEmpty(u.App))
                    .GroupBy(u=>u.App,StringComparer.OrdinalIgnoreCase)
                    .Select(g=>new Usage { App=g.Key, Down=g.Sum(u=>u.Down), Up=g.Sum(u=>u.Up) }).ToList();
            }
            state.Status=state.Status ?? Warning;
        }
    }
}
