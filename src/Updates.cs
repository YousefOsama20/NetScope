using System;
using System.Net;
using System.IO;
using System.Threading.Tasks;
using System.Text.RegularExpressions;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyVersion(NetScope.Updates.Current)]
[assembly: System.Reflection.AssemblyFileVersion(NetScope.Updates.Current)]

namespace NetScope
{
    static class Updates
    {
        public const string Current="1.9.2";
        public const string Page="https://github.com/YousefOsama20/NetScope/releases/latest";
        const string Endpoint="https://api.github.com/repos/YousefOsama20/NetScope/releases/latest";
        const string Key=@"HKEY_CURRENT_USER\Software\NetScope";
        // Registry.GetValue returns null when the entire key is missing on first run.
        internal static bool ReadAutomatic(string key)
        {
            return (Registry.GetValue(key,"CheckUpdates",null) as int? ?? 1)==1;
        }
        internal static long ReadLastCheck(string key)
        {
            return Registry.GetValue(key,"LastUpdateCheck",null) as long? ?? 0L;
        }
        public static bool Automatic
        {
            get { return ReadAutomatic(Key); }
            set { Registry.SetValue(Key,"CheckUpdates",value ? 1 : 0); }
        }
        public static string Parse(string json)
        {
            var release=Json.Decode<System.Collections.Generic.Dictionary<string,object>>(json);
            var tag=release["tag_name"] as string;
            Version version;
            if(tag==null || !Regex.IsMatch(tag,@"\Av[0-9]+\.[0-9]+\.[0-9]+\z") ||
                !Version.TryParse(tag.Substring(1),out version)) throw new InvalidDataException();
            return version>new Version(Current) ? tag : "";
        }

        static string Latest()
        {
            // Framework csc otherwise defaults to legacy protocols on some desktops.
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            var request=(HttpWebRequest)WebRequest.Create(Endpoint);
            request.UserAgent="NetScope/"+Current;
            request.Accept="application/vnd.github+json";
            request.AllowAutoRedirect=false;
            request.Timeout=request.ReadWriteTimeout=8000;
            using(var response=(HttpWebResponse)request.GetResponse())
            using(var reader=new StreamReader(response.GetResponseStream()))
            {
                var chars=new char[262144];
                int count=reader.ReadBlock(chars,0,chars.Length);
                if(count==chars.Length) throw new InvalidDataException();
                return Parse(new string(chars,0,count));
            }
        }

        static bool checking;
        public static async Task Check(bool manual,Action<string> report)
        {
            if(checking) return;
            checking=true;
            try
            {
                long now=DateTime.UtcNow.Ticks;
                long previous=ReadLastCheck(Key);
                if(!manual && (!Automatic || (previous<=now && now-previous<TimeSpan.TicksPerDay))) return;
                var result=await Task.Run(()=>Latest());
                Registry.SetValue(Key,"LastUpdateCheck",now,RegistryValueKind.QWord);
                if(manual || (Automatic && result.Length>0)) report(result);
            }
            catch(Exception) { if(manual) report(null); }
            finally { checking=false; }
        }
    }
}
