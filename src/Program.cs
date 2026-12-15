using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Principal;
using System.ComponentModel;
using System.Diagnostics;
using System.ServiceProcess;
using System.Windows;
using Forms=System.Windows.Forms;

namespace NetScope
{
    static class Client
    {
        public static Forms.NotifyIcon Tray;
        public static Snapshot Call(Request request)
        {
            Snapshot state;
            try { state=Control(request); }
            catch(Exception)
            {
                if (request.Operation!="read") throw;
                state=new Snapshot { Status="خدمة الحدود غير متصلة. بيانات الاستهلاك متاحة من ويندوز." };
            }
            if (state.Error==null)
            {
                try { new WindowsUsage().Populate(state,request); }
                catch(Exception ex) { state.Status=Language.T("تعذّرت قراءة سجل ويندوز. ","Unable to read Windows usage history. ")+ex.Message; }
            }
            return state;
        }
        static Snapshot Control(Request request)
        {
            using(var pipe=new NamedPipeClientStream(".",Wire.Name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification))
            {
                pipe.Connect(800);
                Wire.Send(pipe,request).GetAwaiter().GetResult();
                return Wire.Wait(Wire.Read(pipe,16777216).ContinueWith(t=>Json.Decode<Snapshot>(t.GetAwaiter().GetResult())));
            }
        }
        static int installing;
        public static async Task Install()
        {
            if (Interlocked.Exchange(ref installing,1)!=0) return;
            try
            {
                int exit=await Task.Run(()=>Setup.LaunchInstall());
                if(exit==0 && !string.Equals(Setup.Source,Setup.Installed,StringComparison.OrdinalIgnoreCase))
                {
                    Process.Start(Setup.Installed);
                    Application.Current.Shutdown();
                }
            }
            catch(Win32Exception ex)
            {
                if(ex.NativeErrorCode!=1223) MessageBox.Show(ex.Message,"NetScope");
            }
            finally { Interlocked.Exchange(ref installing,0); }
        }
        // Windows can replace a previous balloon when several periods cross at once.
        static readonly System.Collections.Generic.Queue<Tuple<string,string>> pendingAlerts=
            new System.Collections.Generic.Queue<Tuple<string,string>>();
        static readonly Forms.Timer spacing=new Forms.Timer { Interval=10000 };
        static Client() { spacing.Tick+=delegate { ShowNextAlert(); }; }
        public static void Alert(string title,string text)
        {
            if(Tray==null) return;
            pendingAlerts.Enqueue(Tuple.Create(title,text));
            if(!spacing.Enabled) ShowNextAlert();
        }
        static void ShowNextAlert()
        {
            if(pendingAlerts.Count==0) { spacing.Stop(); return; }
            var alert=pendingAlerts.Dequeue();
            Tray.ShowBalloonTip(9000,alert.Item1,alert.Item2,Forms.ToolTipIcon.Info);
            spacing.Start();
        }
    }

    static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            string mode=args.Length==0 ? "" : args[0];
            try
            {
                if(mode=="--service") { ServiceBase.Run(new MonitorService()); return 0; }
                if(mode=="--install")
                {
                    Setup.Install(args[1]);
                    return 0;
                }
                if(mode=="--remove") { Setup.Remove(); return 0; }
                Language.Restore();
                if(mode=="--uninstall")
                {
                    if (MessageBox.Show(Language.T("إزالة NetScope وإيقاف خدمة الحدود؟ ستظل الإعدادات محفوظة على الجهاز.",
                        "Uninstall NetScope and stop the limits service? Your settings will stay on this PC."),
                        "NetScope",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
                        return Setup.Elevate("--remove");
                    return 0;
                }
                if(mode=="" && Path.GetFileName(Setup.Source).StartsWith("NetScope-Setup",StringComparison.OrdinalIgnoreCase))
                {
                    int exit=Setup.LaunchInstall();
                    if(exit==0) Process.Start(Setup.Installed);
                    return exit;
                }
                ShowDashboard();
                return 0;
            }
            catch(Win32Exception ex)
            {
                if(ex.NativeErrorCode!=1223) MessageBox.Show(ex.Message,"NetScope");
                return ex.NativeErrorCode;
            }
            catch(Exception ex)
            {
                if(mode!="--service") MessageBox.Show(ex.GetBaseException().Message,"NetScope",MessageBoxButton.OK,MessageBoxImage.Error);
                return 1;
            }
        }
        static void ShowDashboard()
        {
            bool first;
            using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\NetScope.Show",out first))
            {
                if(!first) { signal.Set(); return; }
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                var window=new Dashboard();
                bool quitting=false;
                Action reveal=()=>{
                    window.Show();
                    if (window.WindowState==WindowState.Minimized) window.WindowState=WindowState.Normal;
                    window.Activate();
                };
                using(var tray=new Forms.NotifyIcon())
                using(var menu=new Forms.ContextMenuStrip())
                {
                    Client.Tray=tray;
                    tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Setup.Source);
                    tray.Text="NetScope";
                    var open=menu.Items.Add("",null,(s,e)=>reveal());
                    var check=menu.Items.Add("",null);
                    var automatic=new Forms.ToolStripMenuItem { CheckOnClick=true, Checked=Updates.Automatic };
                    menu.Items.Add(automatic);
                    menu.Items.Add(new Forms.ToolStripSeparator());
                    Action<string> report=tag=>{
                        if(quitting) return;
                        if(string.IsNullOrEmpty(tag))
                        {
                            MessageBox.Show(tag==null ? Language.T("تعذّر الاتصال بصفحة الإصدارات. حاول لاحقًا.","Could not check releases. Try again later.") :
                                Language.T("لديك أحدث إصدار.","You are up to date."),"NetScope "+Updates.Current);
                            return;
                        }
                        if(MessageBox.Show(Language.T("يتوفر إصدار جديد. فتح صفحة التحميل على GitHub؟","An update is available. Open the download page on GitHub?"),
                            "NetScope "+tag,MessageBoxButton.YesNo,MessageBoxImage.Information)==MessageBoxResult.Yes)
                            Process.Start(new ProcessStartInfo(Updates.Page){UseShellExecute=true});
                    };
                    check.Click+=async delegate { await Updates.Check(true,report); };
                    automatic.CheckedChanged+=delegate { Updates.Automatic=automatic.Checked; };
                    var daily=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromHours(24) };
                    daily.Tick+=async delegate { await Updates.Check(false,report); };
                    window.Loaded+=async delegate { daily.Start(); await Updates.Check(false,report); };
                    var quit=menu.Items.Add("",null,(s,e)=>{quitting=true; app.Shutdown();});
                    Action localize=()=>{
                        menu.RightToLeft=Language.English ? Forms.RightToLeft.No : Forms.RightToLeft.Yes;
                        check.Text=Language.T("البحث عن تحديثات","Check for updates")+"  ·  "+Updates.Current;
                        automatic.Text=Language.T("فحص التحديثات تلقائيًا","Check for updates automatically");
                        open.Text=Language.T("فتح NetScope","Open NetScope");
                        quit.Text=Language.T("إغلاق الواجهة والإشعارات","Exit dashboard and notifications");
                    };
                    window.LanguageChanged+=localize;
                    localize();
                    tray.ContextMenuStrip=menu;
                    tray.DoubleClick+=(s,e)=>reveal();
                    tray.Visible=true;
                    window.Closing+=(s,e)=>{if(!quitting) {e.Cancel=true; window.Hide();}};
                    var wait=ThreadPool.RegisterWaitForSingleObject(signal,(o,t)=>app.Dispatcher.BeginInvoke(reveal),null,-1,false);
                    app.SessionEnding+=(s,e)=>quitting=true;
                    app.Run(window);
                    daily.Stop();
                    wait.Unregister(null);
                    tray.Visible=false;
                }
            }
        }
    }
}
