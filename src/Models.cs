using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Web.Script.Serialization;

namespace NetScope
{
    public class Link
    {
        public string Id, Name, Type;
        public int Index;
        public bool Online;
        public string Caption { get { return Name + "  ·  " + Type; } }
        public override string ToString() { return Caption; }
        public Link Copy() { return (Link)MemberwiseClone(); }
    }

    public class Usage
    {
        public string Network, App, Day;
        public long Down, Up, DownloadRate, UploadRate;
        public long Total { get { return Down + Up; } }
    }

    public class Rule
    {
        public string Id, App, Network, Period = "day", Action = "notify";
        public int DownKbps, UpKbps, AfterKbps = 256, WeekStart = 6;
        public long Quota, Used;
        public string TopApp;
        public bool Block, Enabled = true;
        public bool Reached { get { return Quota > 0 && Used >= Quota; } }
        public bool Enforces { get { return Enabled && (Block || DownKbps > 0 || UpKbps > 0 || (Quota > 0 && Action != "notify")); } }
        public Rule Copy() { return (Rule)MemberwiseClone(); }
        public void Validate()
        {
            Guid key;
            if (!Guid.TryParse(Id, out key) || Network == null || Network.Length > 200 || App == null ||
                App.Length > 32767 || (App.Length != 0 && (!Path.IsPathRooted(App) || !App.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) ||
                (App.Length == 0 && (Network.Length == 0 || Quota == 0 || Block || Action != "notify" || DownKbps != 0 || UpKbps != 0)) ||
                DownKbps < 0 || UpKbps < 0 || AfterKbps < 1 || AfterKbps > 10000000 ||
                DownKbps > 10000000 || UpKbps > 10000000 || Quota < 0 || Quota > 1000000000000000L ||
                (!Periods.All.Contains(Period) || WeekStart<0 || WeekStart>6) || (Action != "notify" && Action != "block" && Action != "slow") ||
                (!Block && DownKbps == 0 && UpKbps == 0 && Quota == 0))
                throw new ArgumentException("Check the app, scope and limits.");
        }
        public bool Applies(string app, string network)
        {
            return (Network == "" || Network == network) && (App == "" || string.Equals(App, app, StringComparison.OrdinalIgnoreCase));
        }
    }

    public class Request
    {
        public string Operation = "read", Start, End, RemoveId;
        public bool IncludeDailyTotal;
        public string[] AlertPeriods = new string[0];
        public int WeekStart=6;
        public Rule Save;
    }

    public class Snapshot
    {
        public List<Link> Networks = new List<Link>();
        public List<Usage> Rows = new List<Usage>();
        public List<Rule> Rules = new List<Rule>();
        public Dictionary<string,List<Usage>> TotalsByPeriod = new Dictionary<string,List<Usage>>();
        internal Dictionary<string,string> HistoricalPaths;
        public DateTime AlertDate;
        public long? DailyBytes;
        public string Error, Status;
        public bool Running, Active;
        public List<string> BlockedIds=new List<string>();
    }

    static class Json
    {
        static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength = 16777216 }; }
        public static string Encode(object value) { return Serializer().Serialize(value); }
        public static T Decode<T>(string value) { return Serializer().Deserialize<T>(value); }
    }

    // Reservations use a monotonic clock. All connections for the same rule share a budget.
    class Pacer
    {
        readonly Dictionary<string,long> next = new Dictionary<string,long>();
        public void Clear() { next.Clear(); }
        public long Schedule(IList<Rule> rules, string app, string network, bool upload, int size, long now)
        {
            long due = now;
            for (int i=0;i<rules.Count;i++)
            {
                Rule r=rules[i];
                if (!r.Enabled || !r.Applies(app, network)) continue;
                if (r.Block || (r.Reached && r.Action == "block")) return -1;
                int limit = Speed(r, upload);
                if (limit == 0) continue;
                long previous;
                next.TryGetValue(r.Id + (upload ? "U" : "D"), out previous);
                long cost = (long)Math.Ceiling(size * 8.0 * Stopwatch.Frequency / (limit * 1000.0));
                long finish = Math.Max(previous, now) + cost;
                // Bound buffering. A single large datagram must still be able to pass.
                if (finish - now > Math.Max(Stopwatch.Frequency / 2, cost)) return -1;
                due = Math.Max(due, finish);
            }
            if (due > now)
            {
                for (int i=0;i<rules.Count;i++)
                {
                    Rule r=rules[i];
                    if (!r.Enabled || !r.Applies(app,network)) continue;
                    int limit=Speed(r,upload);
                    if (limit==0) continue;
                    string key=r.Id + (upload ? "U" : "D");
                    long previous;
                    next.TryGetValue(key,out previous);
                    next[key]=Math.Max(previous,now)+(long)Math.Ceiling(size * 8.0 * Stopwatch.Frequency / (limit * 1000.0));
                }
            }
            return due;
        }
        static int Speed(Rule r, bool upload)
        {
            int speed = upload ? r.UpKbps : r.DownKbps;
            if (r.Reached && r.Action == "slow") return speed == 0 ? r.AfterKbps : Math.Min(speed, r.AfterKbps);
            return speed;
        }
    }
}
