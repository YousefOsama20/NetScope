using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace NetScope
{
    public static class Periods
    {
        public static readonly string[] All={"day","week","month"};
        // Local calendar days, inclusive of today, matching the Windows history reader.
        public static DateTime FirstDay(DateTime today,int days)
        {
            return today.Date.AddDays(1-days);
        }
        public static bool TryDayCount(string text,DateTime today,out int days)
        {
            string digits=(text ?? "").Trim();
            for(int i=0;i<10;i++)
                digits=digits.Replace((char)('٠'+i),(char)('0'+i)).Replace((char)('۰'+i),(char)('0'+i));
            return int.TryParse(digits,NumberStyles.None,CultureInfo.InvariantCulture,out days) &&
                days>0 && days<=(today.Date-new DateTime(2000,1,1)).Days+1;
        }
        public static DateTime Start(string period,DateTime date,int weekStart)
        {
            if(period=="month") return new DateTime(date.Year,date.Month,1);
            if(period=="week") return date.Date.AddDays(-(((int)date.DayOfWeek-weekStart+7)%7));
            return date.Date;
        }
    }

    public sealed class DailyTotalAlert
    {
        public bool Enabled;
        public long Bytes=5000000000L;
        public string LastNotified="";

        public bool Crossed(DateTime today,long? used)
        {
            if(!Enabled || Bytes<=0 || !used.HasValue || used.Value<Bytes || today==DateTime.MinValue) return false;
            var date=Ledger.Date(today);
            if(LastNotified==date) return false;
            LastNotified=date;
            return true;
        }
    }

    public sealed class AlertSettings
    {
        const string Key=@"HKEY_CURRENT_USER\Software\NetScope";
        public DailyTotalAlert DailyTotal=new DailyTotalAlert();
        public AppAlerts[] Limits={
            new AppAlerts {Period="day",Bytes=1000000000L},
            new AppAlerts {Period="week",Bytes=5000000000L},
            new AppAlerts {Period="month",Bytes=20000000000L}
        };

        public static AlertSettings Load()
        {
            string saved=Registry.GetValue(Key,"AppAlertPeriods",null) as string;
            string legacy=Registry.GetValue(Key,"AppAlerts",null) as string;
            var settings=Parse(saved,legacy);
            var json=Registry.GetValue(Key,"DailyTotalAlert",null) as string;
            if(!string.IsNullOrEmpty(json))
            {
                try
                {
                    var value=Json.Decode<DailyTotalAlert>(json);
                    if(value!=null && value.Bytes>0) settings.DailyTotal=value;
                }
                catch(ArgumentException) { }
                catch(InvalidOperationException) { }
            }
            return settings;
        }

        // Preserve both the old limit and notices already shown during the current period.
        public static AlertSettings Parse(string saved,string legacy)
        {
            var settings=new AlertSettings();
            try
            {
                AppAlerts[] items;
                if(!string.IsNullOrEmpty(saved)) items=Json.Decode<AppAlerts[]>(saved);
                else if(!string.IsNullOrEmpty(legacy)) items=new[]{Json.Decode<AppAlerts>(legacy)};
                else return settings;
                foreach(var item in items ?? new AppAlerts[0])
                {
                    if(item==null || item.Bytes<=0 || item.Notified==null || item.WeekStart<0 || item.WeekStart>6) continue;
                    int slot=Array.IndexOf(Periods.All,item.Period);
                    if(slot>=0) settings.Limits[slot]=item;
                }
            }
            catch(ArgumentException) { }
            catch(InvalidOperationException) { }
            return settings;
        }
        public void Save()
        {
            Registry.SetValue(Key,"DailyTotalAlert",Json.Encode(DailyTotal),RegistryValueKind.String);
            Registry.SetValue(Key,"AppAlertPeriods",Json.Encode(Limits),RegistryValueKind.String);
        }
    }

    public sealed class AppAlerts
    {
        public bool Enabled;
        public long Bytes=1000000000;
        public int WeekStart=6;
        public string Period="month", Window="";
        public List<string> Notified=new List<string>();

        public static bool TryGigabytes(string input,out long bytes)
        {
            bytes=0;
            string normalized=input.Trim().Replace(',','.').Replace('٫','.');
            for(int i=0;i<10;i++)
                normalized=normalized.Replace((char)('٠'+i),(char)('0'+i)).Replace((char)('۰'+i),(char)('0'+i));
            decimal gb;
            if(!decimal.TryParse(normalized,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out gb) ||
                gb<0.000001m || gb>1000000m) return false;
            bytes=(long)decimal.Ceiling(gb*1000000000m);
            return true;
        }
        static string NoticeId(SHA256 hash,string path)
        {
            return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
        }
        public List<Usage> NewCrossings(IEnumerable<Usage> exceeded,DateTime today,
            IDictionary<string,string> historicalPaths=null)
        {
            string window=Ledger.Date(Periods.Start(Period,today,WeekStart));
            if(window!=Window)
            {
                Notified.Clear();
                Window=window;
            }
            var fresh=new List<Usage>();
            if(!Enabled) return fresh;
            var seen=new HashSet<string>(Notified);
            using(var hash=SHA256.Create())
            {
                foreach(var row in exceeded.OrderByDescending(u=>u.Total))
                {
                    if(string.IsNullOrEmpty(row.App) || row.Total<Bytes) continue;
                    string id=NoticeId(hash,row.App);
                    if(!seen.Add(id)) continue;
                    // A previous build may already have notified for one of the old volume IDs.
                    bool alreadyShown=historicalPaths!=null && historicalPaths.Any(p=>
                        !string.Equals(p.Key,p.Value,StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(p.Value,row.App,StringComparison.OrdinalIgnoreCase) && seen.Contains(NoticeId(hash,p.Key)));
                    Notified.Add(id);
                    if(!alreadyShown) fresh.Add(row);
                }
            }
            return fresh;
        }
    }
}
