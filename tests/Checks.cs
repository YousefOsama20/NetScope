using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Diagnostics;
using System.Net.Sockets;
using NetScope;

class Checks
{
    static void Check(bool condition,string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS  "+name);
    }
    static void CheckAppHistory()
    {
        var drives=new[]{"C:","E:"};
        const string first=@"\Device\HarddiskVolume4\Apps\Browser\browser.exe";
        const string second=@"\device\harddiskvolume5\apps\browser\browser.exe";
        const string current=@"C:\Apps\Browser\browser.exe";
        Func<string,bool> installed=p=>current.Equals(p,StringComparison.OrdinalIgnoreCase);
        Func<string,string> resolve=id=>WindowsUsage.MatchHistoricalPath(id,drives,installed);
        Check(resolve(first)==current && resolve(second).Equals(current,StringComparison.OrdinalIgnoreCase),
            "historical volume IDs resolve to a unique installation");
        string other=first.Replace("Browser","Portable");
        Check(resolve(other)==other && WindowsUsage.MatchHistoricalPath(first,drives,p=>true)==first,
            "same filename or ambiguous drive is not sufficient");
        var rows=new[]{
            new Usage{App=current, Network="A", Down=3200000000L,Up=400000000},
            new Usage{App=resolve(first),Network="B",Down=3000000000L},
            new Usage{App=resolve(second),Network="A",Down=2500000000L},
            new Usage{App="",Network="A",Down=42}};
        var grouped=WindowsUsage.ByApp(rows);
        var browser=grouped.Single(u=>u.App==current);
        Check(grouped.Count==2 && browser.Total==9100000000L && grouped.Sum(u=>u.Total)==rows.Sum(u=>u.Total),
            "combine download and upload across networks once, preserve unattributed bytes");
        var today=new DateTime(2026,12,22);
        var week=new AppAlerts {Enabled=true,Period="week",Bytes=5000000000L,WeekStart=6};
        var month=new AppAlerts {Enabled=true,Period="month",Bytes=week.Bytes};
        var aliases=new System.Collections.Generic.Dictionary<string,string>{{first,current},{second,resolve(second)}};
        month.NewCrossings(new[]{new Usage{App=second,Down=20000000000L}},today);
        Check(week.NewCrossings(grouped,today,aliases).Count==1 && week.NewCrossings(grouped,today,aliases).Count==0 &&
            month.NewCrossings(grouped,today,aliases).Count==0 && month.NewCrossings(grouped,today).Count==0,
            "new weekly crossing, no duplicate of monthly notice sent under old path");
        Check(week.Window=="2026-12-19" && month.Window=="2026-12-01" &&
            week.NewCrossings(grouped,new DateTime(2026,12,26),aliases).Count==1 &&
            month.NewCrossings(grouped,new DateTime(2026,12,26),aliases).Count==0,
            "equal week and month limits use independent calendar windows");
    }
    static void Main()
    {
        string freshKey=@"HKEY_CURRENT_USER\Software\NetScopeTest-"+Guid.NewGuid().ToString("N");
        Check(Updates.ReadAutomatic(freshKey) && Updates.ReadLastCheck(freshKey)==0L,
            "first launch defaults before the user settings key exists");
        CheckAppHistory();
        Check(Updates.Parse("{\"tag_name\":\"v99.0.0\"}")=="v99.0.0" &&
            Updates.Parse("{\"tag_name\":\"v1.0.0\"}")=="","newer stable versions only");
        bool invalidTag=false;
        try { Updates.Parse("{\"tag_name\":\"v1.2.3-beta\"}"); } catch(InvalidDataException) { invalidTag=true; }
        Check(invalidTag,"reject invalid release tags");
        IntPtr error;
        int pos;
        Check(Divert.WinDivertHelperCompileFilter(Capture.Filter,0,IntPtr.Zero,0,out error,out pos),"WinDivert network filter");
        Check(Divert.WinDivertHelperCompileFilter(Capture.Events,2,IntPtr.Zero,0,out error,out pos),"WinDivert events filter");
        Check(Divert.WinDivertHelperCompileFilter(Capture.Sockets,3,IntPtr.Zero,0,out error,out pos),"WinDivert socket filter");
        var networks=Networks.Read();
        Check(networks.All(l=>l.Id.Length>0),"network identities ("+networks.Count+")");
        using (var udp=new UdpClient(0))
        using (var tcp=new TcpClient())
        {
            var listener=new TcpListener(IPAddress.Loopback,0);
            listener.Start();
            tcp.Connect((IPEndPoint)listener.LocalEndpoint);
            using(var server=listener.AcceptTcpClient())
            {
                var owners=new Owners();
                owners.Refresh();
                var f=new Flow { Local=IPAddress.Loopback,Remote=IPAddress.Loopback,Protocol=6,
                    LocalPort=((IPEndPoint)tcp.Client.LocalEndPoint).Port,RemotePort=((IPEndPoint)listener.LocalEndpoint).Port };
                Check(owners.Find(f)==Owners.Image(Process.GetCurrentProcess().Id),"TCP attribution");
                f.Protocol=17;
                f.LocalPort=((IPEndPoint)udp.Client.LocalEndPoint).Port;
                Check(owners.Find(f)==Owners.Image(Process.GetCurrentProcess().Id),"UDP attribution");
            }
            listener.Stop();
        }
        var bytes = new byte[48];
        bytes[0]=96; bytes[6]=17; bytes[8]=32; bytes[24]=36; bytes[40]=1; bytes[43]=80;
        Flow v6;
        Check(Flow.Parse(bytes,48,true,out v6) && v6.LocalPort==256 && v6.RemotePort==80 && v6.Internet,"IPv6 UDP parsing");
        bytes[0]=69; bytes[9]=6; bytes[12]=10; bytes[16]=8; bytes[20]=1; bytes[23]=80;
        Flow v4;
        Check(Flow.Parse(bytes,48,true,out v4) && v4.Internet && v4.Protocol==6 && v4.LocalPort==256,"IPv4 TCP parsing");
        Check(Flow.Parse(bytes,48,false,out v4) && !v4.Internet && v4.RemotePort==256,"LAN exclusion");
        string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".db");
        string app=@"C:\Apps\Test.exe";
        var rule=new Rule { Id=Guid.NewGuid().ToString(), Network="wifi", App=app, DownKbps=800, UpKbps=400,
            Quota=5000,Action="block" };
        var pacer=new Pacer();
        long now=Stopwatch.GetTimestamp();
        var rules=new[]{rule};
        long down=pacer.Schedule(rules,app,"wifi",false,1000,now);
        long second=pacer.Schedule(rules,app,"wifi",false,1000,now);
        long up=pacer.Schedule(rules,app,"wifi",true,1000,now);
        Check(Math.Abs((down-now)/(double)Stopwatch.Frequency-.01)<.00001 && Math.Abs(second-up)<3,"800 / 400 Kbps shared pacing");
        Check(pacer.Schedule(rules,app,"hotspot",true,1000,now)==now && pacer.Schedule(rules,"other","wifi",true,1000,now)==now,"app and network isolation");
        var wifi=new Link {Id="wifi",Name="شبكة البيت",Type="Wi-Fi",Online=true,Index=4};
        var hotspot=new Link {Id="hotspot",Name="Phone",Type="Wi-Fi",Online=true,Index=9};
        Check(InternetBlock.LayoutValid(),"x64 Windows filter layout");
        var testBlock=rule.Copy();
        testBlock.Block=true;
        Check(BlockSet.InterfaceFor(testBlock,new[]{wifi})==4 && BlockSet.InterfaceFor(testBlock,new[]{hotspot})<0,
            "block only on the selected profile");
        var otherProfile=hotspot.Copy();
        otherProfile.Index=wifi.Index;
        Check(BlockSet.InterfaceFor(testBlock,new[]{otherProfile})<0,"different Wi-Fi on the same adapter");
        testBlock.Network="";
        Check(BlockSet.InterfaceFor(testBlock,new[]{wifi})==0,"global block has no interface condition");
        testBlock.Enabled=false;
        Check(BlockSet.InterfaceFor(testBlock,new[]{wifi})<0,"disabled block removed");
        testBlock.Enabled=true;
        testBlock.Block=false;
        testBlock.Action="block";
        Check(BlockSet.InterfaceFor(testBlock,new[]{wifi})<0,"unreached quota leaves internet open");
        testBlock.Used=testBlock.Quota;
        Check(BlockSet.InterfaceFor(testBlock,new[]{wifi})==0,"quota activates block");
        using(var ledger=new Ledger(path))
        {
            ledger.Change(Json.Decode<Request>(Json.Encode(new Request { Operation="save",Save=rule })));
            var plan=new LimitPlan(ledger.Rules(),new[]{hotspot});
            Check(!plan.Active,"rule on a disconnected network stays dormant");
            plan=new LimitPlan(ledger.Rules(),new[]{wifi,hotspot});
            Check(plan.Active && plan.Due(4,app,true,500)>0,"speed rule active");
            Check(plan.Due(9,app,true,500)==0,"other network unaffected");
        }
        using(var ledger=new Ledger(path))
        {
            var saved=ledger.Rules().Single();
            Check(saved.App==app && saved.Quota==5000,"settings restored from SQLite");
            saved.DownKbps=saved.UpKbps=0;
            var plan=new LimitPlan(new[]{saved},new[]{wifi});
            Check(!plan.Active,"unreached quota needs no traffic capture");
            saved.Used=5000;
            plan=new LimitPlan(new[]{saved},new[]{wifi});
            Check(plan.Active && plan.Due(4,app,true,500)==-1,"block once Windows usage reaches quota");
            saved.Action="notify";
            Check(!new LimitPlan(new[]{saved},new[]{wifi}).Active,"alert only keeps capture off");
            ledger.Change(new Request{ Operation="remove",RemoveId=rule.Id });
            Check(ledger.Rules().Count==0,"limits removed");
        }
        var windows=new WindowsUsage();
        var state=new Snapshot();
        windows.Populate(state,new Request {Start=Ledger.Date(DateTime.Today.AddDays(-29)),End=Ledger.Date(DateTime.Today)});
        Check(state.Networks.All(l=>l.Id.Length>0) && state.Rows.All(u=>state.Networks.Any(n=>n.Id==u.Network)),"Windows profile attribution");
        Check(state.Rows.All(u=>u.Down>=0 && u.Up>=0),"nonnegative native usage");
        // Hosted Windows Server VMs may not provide desktop usage history.
        if(state.Status!=null && Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT")=="github-hosted")
            Console.WriteLine("SKIP  desktop usage history unavailable on hosted VM: "+state.Status);
        else Check(state.Status==null,"native usage query");
        Console.WriteLine("Windows profiles {0}, usage rows {1}",state.Networks.Count,state.Rows.Count);
        var quota=new Rule {App="", Network="", Quota=100, Period="day"};
        windows.SetQuotas(new[]{quota});
        Check(quota.Used==windows.Read(DateTime.Today,DateTime.Today).Sum(u=>u.Total),"native quota totals");
        long amount;
        Check(AppAlerts.TryGigabytes("٠٫٥",out amount) && amount==500000000L,"Arabic decimal GB");
        Check(!AppAlerts.TryGigabytes("0",out amount) && !AppAlerts.TryGigabytes("-4",out amount),"invalid thresholds");
        var daily=new DailyTotalAlert{Bytes=100};
        var day=new DateTime(2026,12,16);
        Check(!daily.Crossed(day,150),"device alert off by default");
        daily.Enabled=true;
        Check(!daily.Crossed(day,null) && !daily.Crossed(day,99) && daily.Crossed(day,100),"device alert at exact threshold");
        daily=Json.Decode<DailyTotalAlert>(Json.Encode(daily));
        Check(!daily.Crossed(day,150) && !daily.Crossed(day.AddDays(1),5) && daily.Crossed(day.AddDays(1),110),"one device alert per local day across restarts");
        var combined=new Snapshot();
        windows.Populate(combined,new Request{IncludeDailyTotal=true,Start=Ledger.Date(DateTime.Today.AddDays(-6))});
        Check(combined.DailyBytes==windows.Read(DateTime.Today,DateTime.Today).Sum(u=>u.Total) && state.DailyBytes==null,
            "device total ignores display range and includes unattributed traffic");
        var settings=new AppAlerts { Enabled=true, Period="month", Bytes=1000000000 };
        var hits=new[] {
            new Usage { App=app,Down=800000000,Up=200000000 },
            new Usage { App=@"C:\app2.exe",Down=2000000000 },
            new Usage { App="small",Down=200 },
            new Usage { App="",Down=2000000000 } };
        var date=new DateTime(2026,12,15);
        Check(settings.NewCrossings(hits,date).Count==2,"each named app at threshold");
        settings=Json.Decode<AppAlerts>(Json.Encode(settings));
        Check(settings.NewCrossings(hits,date.AddDays(1)).Count==0,"no repeat after reopen");
        Check(settings.NewCrossings(hits,date.AddMonths(1)).Count==2,"monthly alert resets");
        settings.Period="day";
        Check(settings.NewCrossings(hits,date).Count==2 && settings.NewCrossings(hits,date.AddDays(1)).Count==2,"daily alerts");
        settings.Enabled=false;
        Check(settings.NewCrossings(hits,date).Count==0,"disabled alerts stay silent");
        var anchor=new DateTime(2026,12,15,20,30,0);
        int count;
        Check(Periods.FirstDay(anchor,1)==anchor.Date && Periods.FirstDay(anchor,2)==new DateTime(2026,12,14) &&
            Periods.FirstDay(anchor,3)==new DateTime(2026,12,13) && Periods.FirstDay(anchor,29)==new DateTime(2026,11,17),"inclusive last N days");
        Check(Periods.FirstDay(new DateTime(2024,3,1),2)==new DateTime(2024,2,29) &&
            Periods.FirstDay(new DateTime(2027,1,1),3)==new DateTime(2026,12,30),"leap day and year boundary");
        Check(Periods.TryDayCount("٢٩",anchor,out count) && count==29 && !Periods.TryDayCount("0",anchor,out count)
            && !Periods.TryDayCount("1.5",anchor,out count) && !Periods.TryDayCount("999999",anchor,out count),"Arabic and invalid day counts");
        var legacy=new AppAlerts { Period="day", Enabled=true,Bytes=1000000000 };
        legacy.NewCrossings(hits,date);
        var migrated=AlertSettings.Parse(null,Json.Encode(legacy));
        Check(migrated.Limits[0].Enabled && migrated.Limits[0].Bytes==1000000000 &&
            migrated.Limits[0].NewCrossings(hits,date).Count==0 && migrated.Limits.Count(a=>a.Enabled)==1,
            "preserve legacy daily setting and notifications");
        Check(Periods.Start("week",new DateTime(2027,1,1),6)==new DateTime(2026,12,26) &&
            Periods.Start("week",new DateTime(2027,1,2),6)==new DateTime(2027,1,2),"Saturday week across years");
        Check(Periods.Start("week",new DateTime(2026,12,15),1)==new DateTime(2026,12,14),"Monday start");
        var parallel=new AlertSettings();
        foreach(var limit in parallel.Limits)
        {
            limit.Bytes=1000000000;
            limit.Enabled=true;
            Check(limit.NewCrossings(hits,date).Count==2,"independent "+limit.Period+" alert");
        }
        var restored=AlertSettings.Parse(Json.Encode(parallel.Limits),null);
        Check(restored.Limits.All(a=>a.Enabled && a.NewCrossings(hits,date).Count==0),"independent persistent notices");
        var weekly=restored.Limits[1];
        Check(weekly.NewCrossings(hits,date.AddDays(3)).Count==0 &&
            weekly.NewCrossings(hits,date.AddDays(4)).Count==2,"weekly threshold resets Saturday");
        var native=new Snapshot();
        var calendar=new WindowsUsage();
        calendar.Populate(native,new Request {AlertPeriods=Periods.All,WeekStart=6});
        Check(native.TotalsByPeriod.Count==3 && native.TotalsByPeriod.All(p=>p.Value.All(row=>row.App!="")),
            "three native periods, only identified apps");
        var ordered=Periods.All.OrderByDescending(p=>Periods.Start(p,native.AlertDate,6)).ToArray();
        var cumulative=native.TotalsByPeriod[ordered[0]].Sum(u=>u.Total);
        for(int i=1;i<ordered.Length;i++)
        {
            var start=Periods.Start(ordered[i],native.AlertDate,6);
            var prior=Periods.Start(ordered[i-1],native.AlertDate,6);
            if(start<prior) cumulative+=calendar.Read(start,prior.AddDays(-1)).Where(u=>u.App!="").Sum(u=>u.Total);
            Check(cumulative==native.TotalsByPeriod[ordered[i]].Sum(u=>u.Total),"reuse current usage once for "+ordered[i]);
        }
        using(var store=new Ledger(path))
        {
            foreach(string period in Periods.All)
            {
                var other=rule.Copy();
                other.Id=Guid.NewGuid().ToString();
                other.Period=period;
                store.Change(new Request{Operation="save",Save=other});
            }
            bool rejected=false;
            try {store.Change(new Request{Operation="save",Save=rule});}
            catch(ArgumentException) {rejected=true;}
            Check(store.Rules().Count==3 && rejected,"coexisting periods and duplicate rejection");
        }
        File.Delete(path);
    }
}
