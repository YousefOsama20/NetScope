using System;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace NetScope
{
    // The database retains configuration. Windows owns all traffic history.
    sealed class Ledger : IDisposable
    {
        readonly Storage db;
        public static string Date(DateTime t) { return t.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture); }
        public Ledger(string path)
        {
            db=new Storage(path);
            var legacy=db.EarlierProfiles();
            var previous=db.LoadRules().Where(r=>legacy.Any(l=>l.Id==r.Network)).ToList();
            if(previous.Count==0) return;
            var profiles=new WindowsUsage().Links;
            foreach(var rule in previous)
            {
                var old=legacy.First(l=>l.Id==rule.Network);
                var matches=profiles.Where(l=>l.Name==old.Name && l.Type==old.Type).ToList();
                if(matches.Count!=1) continue;
                rule.Network=matches[0].Id;
                db.SaveRule(rule);
            }
        }
        public List<Rule> Rules() { return db.LoadRules(); }
        public void Change(Request request)
        {
            if(request.Operation=="remove") { db.Delete(request.RemoveId); return; }
            if(request.Operation!="save" || request.Save==null) throw new ArgumentException("طلب غير صالح.");
            var rule=request.Save.Copy();
            rule.Validate();
            if(Rules().Any(r=>r.Id!=rule.Id && r.Network==rule.Network &&
                string.Equals(r.App,rule.App,StringComparison.OrdinalIgnoreCase) &&
                ((r.Quota==0 && rule.Quota==0) || (r.Quota>0 && rule.Quota>0 && r.Period==rule.Period))))
                throw new ArgumentException("فيه حد بنفس الفترة على الشبكة دي. عدّله من الحدود أو اختار فترة تانية.");
            rule.Used=0;
            rule.TopApp=null;
            db.SaveRule(rule);
        }
        public void Dispose() { db.Dispose(); }
    }

    // Immutable rule inputs are replaced together after a settings or network change.
    sealed class LimitPlan
    {
        readonly List<Rule> rules;
        readonly Dictionary<int,string> networks;
        readonly Pacer pacer=new Pacer();
        public bool Active { get { return rules.Count!=0; } }

        public LimitPlan(IEnumerable<Rule> settings,IEnumerable<Link> profiles)
        {
            networks=profiles.Where(l=>l.Online && l.Index>0).GroupBy(l=>l.Index)
                .ToDictionary(g=>g.Key,g=>g.First().Id);
            rules=settings.Where(r=>r.Enforces && (r.Network=="" || networks.ContainsValue(r.Network)) &&
                (r.Block || r.DownKbps>0 || r.UpKbps>0 || r.Reached)).Select(r=>r.Copy()).ToList();
        }
        public long Due(int index,string app,bool upload,int size)
        {
            string network;
            networks.TryGetValue(index,out network);
            long now=Stopwatch.GetTimestamp();
            long due=pacer.Schedule(rules,app,network,upload,size,now);
            return due==now ? 0 : due;
        }
    }
}
