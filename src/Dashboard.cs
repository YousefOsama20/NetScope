using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Locale = NetScope.Language;

namespace NetScope
{
    public class Dashboard : Window
    {
        readonly Grid root;
        readonly Func<Request,Snapshot> load;
        readonly DispatcherTimer quotaTimer = new DispatcherTimer { Interval=TimeSpan.FromMinutes(15) };
        readonly ComboBox scope, period;
        readonly List<SmoothScroll> scrolling=new List<SmoothScroll>();
        const int RollingIndex=7;
        int rollingDays=3;
        const string Preferences=@"HKEY_CURRENT_USER\Software\NetScope";
        bool compareRange;
        Request displayedRange;
        enum Column { App, Down, Up, Total }
        Column sorted=Column.Total;
        bool descending=true;
        string readTime, problemText, problemDetails;
        public event Action LanguageChanged;
        readonly DatePicker from, until;
        readonly TextBox search;
        readonly CheckBox overOnly;
        readonly RadioButton overview, networks, rules;
        readonly Dictionary<string,int> notices = new Dictionary<string,int>();
        readonly ObservableCollection<Row> apps = new ObservableCollection<Row>();
        readonly ObservableCollection<Row> links = new ObservableCollection<Row>();
        readonly ObservableCollection<Row> limits = new ObservableCollection<Row>();
        Snapshot latest = new Snapshot();
        AlertSettings alerts=AlertSettings.Load();
        readonly Dictionary<string,Dictionary<string,long>> periodUsage=new Dictionary<string,Dictionary<string,long>>();
        bool busy, updating, rerun, offline, closed;
        Request pending;
        string signature = "";
        string networkId = "";

        public class Badge
        {
            public decimal Percent { get; set; }
            public bool Reached { get { return Percent>=100; } }
            public string Label { get; set; }
            public string Color { get; set; }
            public string Tint { get; set; }
            public string Detail { get; set; }
        }

        public class Row : System.ComponentModel.INotifyPropertyChanged
        {
            public List<Badge> Badges { get; private set; }
            public Badge Highlight { get; private set; }
            public Row() {}
            public Row(List<Badge> badges)
            {
                Badges=badges;
                // AppBadges emits daily, weekly, monthly. The longest exceeded period wins.
                Highlight=badges.LastOrDefault(b=>b.Percent>100);
            }
            // Notifications fire at the threshold. Only usage beyond it colors the row.
            public bool Exceeded { get { return Highlight!=null; } }
            public string Accent { get { return Exceeded ? Highlight.Color : Theme.Get("Text").ToString(); } }
            public string Backdrop { get { return Exceeded ? Highlight.Tint : null; } }
            public string QuotaColor { get; set; }
            public string Share { get; set; }
            public double ShareFraction { get; set; }
            public string Title { get; set; }
            public string File { get; set; }
            public string Initial { get; set; }
            public string IconTint { get; set; }
            // Only rows realized by the virtualized list request an icon.
            static readonly Dictionary<string,ImageSource> icons=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
            static readonly System.Threading.SemaphoreSlim iconLock=new System.Threading.SemaphoreSlim(1);
            public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
            bool requested;
            ImageSource icon;
            public ImageSource Icon
            {
                get
                {
                    if(!requested && !string.IsNullOrEmpty(File) && File.Length>3 && File[1]==':' && File[2]=='\\'
                        && File.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                    {
                        requested=true;
                        if(!icons.TryGetValue(File,out icon)) ReadIcon(File);
                    }
                    return icon;
                }
            }
            async void ReadIcon(string path)
            {
                await iconLock.WaitAsync();
                try
                {
                    if(!icons.TryGetValue(path,out icon))
                    {
                        icon=await Task.Run<ImageSource>(()=>
                        {
                            try
                            {
                                if(new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed || !System.IO.File.Exists(path)) return null;
                                using(var item=System.Drawing.Icon.ExtractAssociatedIcon(path))
                                {
                                    if(item==null) return null;
                                    var image=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(item.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                                    image.Freeze();
                                    return image;
                                }
                            }
                            catch(Exception) { return null; }
                        });
                        if(icons.Count>=512) icons.Clear();
                        icons[path]=icon;
                    }
                    if(icon!=null && PropertyChanged!=null) PropertyChanged(this,new System.ComponentModel.PropertyChangedEventArgs("Icon"));
                }
                finally { iconLock.Release(); }
            }
            public string IconInk { get; set; }
            public string Connection { get; set; }
            public string Down { get; set; }
            public string Up { get; set; }
            public string Total { get; set; }
            public string Breakdown { get; set; }
            public string Action { get; set; }
            public string Details { get; set; }
            public string QuotaText { get; set; }
            public double Percent { get; set; }
            public Visibility QuotaVisible { get; set; }
            public Visibility Editable { get; set; }
            public Rule Rule;
            public string Id;
        }

        public Dashboard() : this(Client.Call) {}
        public Dashboard(Func<Request,Snapshot> load)
        {
            Theme.Attach(this);
            this.load = load;
            Title = Locale.T("NetScope  ·  استهلاك الإنترنت", "NetScope  ·  Data usage");
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            MinWidth = Math.Min(910,SystemParameters.WorkArea.Width);
            MinHeight = Math.Min(630,SystemParameters.WorkArea.Height);
            Width = Math.Min(1150,SystemParameters.WorkArea.Width);
            Height = Math.Min(790,SystemParameters.WorkArea.Height);
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Dashboard.xaml"))
                Content = root = (Grid)XamlReader.Load(stream);

            Locale.Apply(root);
            Get<Button>("ThemeSwitch").Click+=delegate { Theme.Toggle(); Render(); };
            scope = Get<ComboBox>("Scope");
            period = Get<ComboBox>("Period");
            compareRange=Registry.GetValue(Preferences,"CompareViewRange",0) as int? == 1;
            Get<RadioButton>(compareRange ? "RangeLimits" : "CalendarLimits").IsChecked=true;
            Get<RadioButton>("RangeLimits").Checked+=delegate { SetLimitBasis(true); };
            Get<RadioButton>("CalendarLimits").Checked+=delegate { SetLimitBasis(false); };
            Get<RadioButton>(Locale.English ? "English" : "Arabic").IsChecked=true;
            Get<RadioButton>("English").Checked+=delegate { SwitchLanguage(true); };
            Get<RadioButton>("Arabic").Checked+=delegate { SwitchLanguage(false); };
            foreach (Column column in Enum.GetValues(typeof(Column)))
            {
                Column selected=column;
                Get<Button>("Order"+column).Click+=delegate { SortBy(selected); };
            }
            search = Get<TextBox>("Search");
            overOnly = Get<CheckBox>("OverOnly");
            overview = Get<RadioButton>("Overview");
            networks = Get<RadioButton>("Networks");
            rules = Get<RadioButton>("Rules");
            from = Get<DatePicker>("From");
            until = Get<DatePicker>("Until");
            from.SelectedDate = DateTime.Today.AddDays(-6);
            until.SelectedDate = DateTime.Today;
            from.DisplayDateEnd = until.DisplayDateEnd = DateTime.Today;
            Get<ListBox>("Apps").ItemsSource = apps;
            Get<ListBox>("Links").ItemsSource = links;
            Get<ListBox>("Limits").ItemsSource = limits;
            foreach(string name in new[]{"Apps","Links","Limits"}) scrolling.Add(new SmoothScroll(Get<ListBox>(name)));
            foreach (var page in new[] { overview,networks,rules }) page.Checked += delegate { Render(); };
            period.SelectionChanged += delegate { RangeChanged(); };
            var days=Get<TextBox>("DayCount");
            days.TextChanged+=delegate { Show("DayError",false); };
            days.KeyDown+=(sender,e)=>{ if(e.Key==Key.Enter) { e.Handled=true; ApplyDays(); } };
            Get<Button>("ApplyDays").Click+=delegate { ApplyDays(); };
            from.SelectedDateChanged += delegate { RangeChanged(); };
            until.SelectedDateChanged += delegate { RangeChanged(); };

            search.TextChanged += delegate { Render(); };
            overOnly.Click += delegate { Render(); };
            scope.SelectionChanged += delegate {
                if (updating || scope.SelectedIndex < 0) return;
                networkId = scope.SelectedIndex == 0 ? "" : ((Link)scope.SelectedItem).Id;
                Render();
            };
            Get<Button>("DailyButton").Click+=delegate { EditAlerts(true); };
            Get<Button>("QuickAlerts").Click+=delegate { Get<Button>("AlertSettings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); };
            Get<Button>("AddFirst").Click+=delegate { Edit(null,"",""); };
            Get<Button>("ClearSearch").Click+=delegate { search.Clear(); search.Focus(); };
            PreviewKeyDown+=(sender,e)=>{
                if(e.Key==Key.F5) { if(!busy) Refresh(); }
                else if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control)
                {
                    overview.IsChecked=true;
                    search.Focus();
                    search.SelectAll();
                }
                else if(e.Key==Key.Escape && overview.IsChecked==true && search.Text.Length!=0) search.Clear();
                else return;
                e.Handled=true;
            };
            Get<Button>("AlertSettings").Click+=delegate { EditAlerts(false); };
            Get<Button>("NewRule").Click += delegate { Edit(null,"",""); };
            Get<Button>("Install").Click += async delegate {
                try { await Client.Install(); }
                catch (Exception e) { MessageBox.Show(this,e.Message,Title); }
                if (!closed) Refresh();
            };
            Get<Button>("Refresh").Click += delegate { Refresh(); };
            root.AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler(RowAction));
            quotaTimer.Tick += delegate { if (!busy) Refresh(); };
            IsVisibleChanged += delegate { if (IsVisible) Dispatcher.BeginInvoke(new Action(Refresh)); };
            Closed += delegate { closed=true; quotaTimer.Stop(); };
            Render();
        }

        T Get<T>(string name) where T : FrameworkElement { return (T)root.FindName(name); }
        void Show(string name,bool value) { Get<FrameworkElement>(name).Visibility = VisibleIf(value); }
        static Visibility VisibleIf(bool value) { return value ? Visibility.Visible : Visibility.Collapsed; }
        void Text(string name,string value) { Get<TextBlock>(name).Text = value; }

        void SetLimitBasis(bool useRange)
        {
            compareRange=useRange;
            Registry.SetValue(Preferences,"CompareViewRange",useRange ? 1 : 0,RegistryValueKind.DWord);
            // Only the presentation changes. Do not refresh or advance notification windows.
            Render();
        }

        void EditAlerts(bool focusDaily)
        {
            var edit=Json.Decode<AlertSettings>(Json.Encode(alerts));
            var dialog=new AlertDialog(edit) { Owner=this };
            if(focusDaily) dialog.Loaded+=delegate {
                var input=(TextBox)((Grid)dialog.Content).FindName("DailyGB");
                input.Focus();
                input.SelectAll();
            };
            if(dialog.ShowDialog()!=true) return;
            // A background read may have sent a notice while the dialog was open.
            if(edit.DailyTotal.Bytes==alerts.DailyTotal.Bytes)
                edit.DailyTotal.LastNotified=alerts.DailyTotal.LastNotified;
            edit.Save();
            alerts=edit;
            periodUsage.Clear();
            Render();
            Refresh();
        }

        void SwitchLanguage(bool english)
        {
            if (english==Locale.English) return;
            Locale.Select(english);
            updating=true;
            Locale.Apply(root);
            Title=Locale.T("NetScope  ·  استهلاك الإنترنت", "NetScope  ·  Data usage");
            int selected=period.SelectedIndex;
            period.SelectedIndex=-1;
            period.SelectedIndex=selected;
            updating=false;
            signature=null;
            UpdateScope();
            if(readTime!=null) Text("ReadTime",Locale.T("آخر قراءة  ", "Last read  ")+readTime);
            Text("RefreshLabel",busy ? Locale.T("جارٍ التحديث","Refreshing") : Locale.T("تحديث","Refresh"));
            SetStatus(problemText,problemDetails);
            Render();
            if(LanguageChanged!=null) LanguageChanged();
        }

        void SortBy(Column column)
        {
            descending=column==sorted ? !descending : column!=Column.App;
            sorted=column;
            Render();
            if(apps.Count>0) Get<ListBox>("Apps").ScrollIntoView(apps[0]);
        }
        void ApplyDays()
        {
            var input=Get<TextBox>("DayCount");
            int value;
            if(!Periods.TryDayCount(input.Text,DateTime.Today,out value))
            {
                Show("DayError",true);
                input.Focus();
                input.SelectAll();
                return;
            }
            rollingDays=value;
            input.Text=value.ToString(CultureInfo.InvariantCulture);
            Show("DayError",false);
            Refresh();
        }

        void RangeChanged()
        {
            if (updating) return;
            Show("DateRange",period.SelectedIndex == 6);
            Show("RollingRange",period.SelectedIndex==RollingIndex);
            if(period.SelectedIndex==RollingIndex)
            {
                var input=Get<TextBox>("DayCount");
                input.Text=rollingDays.ToString(CultureInfo.InvariantCulture);
                Show("DayError",false);
                Dispatcher.BeginInvoke(new Action(()=>{ if(input.IsVisible){ input.Focus(); input.SelectAll(); } }));
            }
            if (period.SelectedIndex == 6)
            {
                updating = true;
                if (!from.SelectedDate.HasValue) from.SelectedDate = DateTime.Today;
                if (!until.SelectedDate.HasValue) until.SelectedDate = DateTime.Today;
                if (from.SelectedDate > until.SelectedDate) until.SelectedDate = from.SelectedDate;
                updating = false;
            }
            Refresh();
        }
        void Range(Request req)
        {
            var first = DateTime.Today;
            var last = first;
            switch (period.SelectedIndex)
            {
                case RollingIndex: first=Periods.FirstDay(last,rollingDays); break;
                case 1: first = first.AddDays(-6); break;
                case 2: first = first.AddDays(-29); break;
                case 3: first = new DateTime(first.Year,first.Month,1); break;
                case 4:
                    last = first.AddDays(-first.Day);
                    first = new DateTime(last.Year,last.Month,1);
                    break;
                case 5: first = DateTime.MinValue; break;
                case 6:
                    first = from.SelectedDate ?? first;
                    last = until.SelectedDate ?? last;
                    break;
            }
            req.Start = Ledger.Date(first);
            req.End = Ledger.Date(last);
        }

        // Serialize the background requests so a slow read cannot undo a saved edit.
        async void Refresh()
        {
            if (closed) return;
            if (busy) { rerun = true; return; }
            busy = true;
            if(alerts.DailyTotal.Enabled) quotaTimer.Start();
            Get<Button>("Refresh").IsEnabled = false;
            Text("ReadTime",Locale.T("جارٍ قراءة سجل ويندوز…","Reading Windows history…"));
            Text("RefreshLabel",Locale.T("جارٍ التحديث", "Refreshing"));
            from.DisplayDateEnd = until.DisplayDateEnd = DateTime.Today;
            do
            {
                rerun = false;
                var req = pending ?? new Request();
                pending = null;
                Range(req);
                if(period.SelectedIndex==RollingIndex) Text("AppliedRange",req.Start+"   →   "+req.End);
                var selectedAlerts=alerts;
                req.IncludeDailyTotal=selectedAlerts.DailyTotal.Enabled;
                req.AlertPeriods=selectedAlerts.Limits.Where(a=>a.Enabled).Select(a=>a.Period).ToArray();
                req.WeekStart=selectedAlerts.Limits[1].WeekStart;
                Snapshot data;
                try { data = await Task.Run(()=>load(req)); }
                catch (Exception ex)
                {
                    if (closed) return;
                    offline = true;
                    SetStatus("تعذّر الاتصال بخدمة NetScope. شغّل الخدمة ثم حدّث البيانات.",ex.Message);
                    if (req.Operation != "read") MessageBox.Show(this,ex.Message,Title);
                    Render();
                    continue;
                }
                if (closed) return;
                if (!string.IsNullOrEmpty(data.Error))
                {
                    if (req.Operation != "read") MessageBox.Show(this,Locale.Message(data.Error),Title);
                    else SetStatus(data.Error,data.Error);
                    continue;
                }
                displayedRange=req;
                latest = data;
                offline = !data.Running;
                SetStatus(data.Status,data.Status);
                readTime=DateTime.Now.ToString("HH:mm:ss",CultureInfo.InvariantCulture);
                Text("ReadTime",Locale.T("آخر قراءة  ", "Last read  ") + readTime);
                UpdateScope();
                quotaTimer.IsEnabled = alerts.DailyTotal.Enabled || alerts.Limits.Any(a=>a.Enabled) || data.Rules.Any(r=>r.Enabled && r.Quota>0);
                if(selectedAlerts==alerts) CheckAppAlerts();
                Notify();
                Render();
            }
            while (rerun && !closed);
            busy = false;
            Text("ReadTime",readTime==null ? Locale.T("تعذّرت القراءة","Read failed") : Locale.T("آخر قراءة  ","Last read  ")+readTime);
            Get<Button>("Refresh").IsEnabled = true;
            Text("RefreshLabel",Locale.T("تحديث", "Refresh"));
        }

        void SetStatus(string problem,string details)
        {
            problemText=problem;
            problemDetails=details;
            problem=Locale.Message(problem);
            details=Locale.Message(details);
            bool warning = offline || !string.IsNullOrWhiteSpace(problem);
            Show("Warning",!string.IsNullOrWhiteSpace(problem));
            Show("Install",offline);
            Text("Problem",problem ?? "");
            Get<TextBlock>("Problem").ToolTip = details;
            Text("Service",Locale.T("سجل ويندوز", "Windows history"));
            Text("Mode",offline ? Locale.T("خدمة الحدود غير متصلة", "Limits service offline") : latest.Active ? Locale.T("التحكم مفعّل", "Limits active") : Locale.T("التحكم غير نشط", "Limits idle"));
            Get<Ellipse>("StatusDot").Fill = warning ? Brushes.Orange : Brushes.MediumAquamarine;
        }
        void UpdateScope()
        {
            string key = string.Join("\n",latest.Networks.Select(l=>l.Id+"|"+l.Caption));
            if (key == signature && scope.Items.Count != 0) return;
            signature = key;
            updating = true;
            scope.Items.Clear();
            scope.Items.Add(Locale.T("كل الشبكات", "All networks"));
            foreach (var link in latest.Networks) scope.Items.Add(link);
            scope.SelectedIndex = latest.Networks.FindIndex(l=>l.Id == networkId) + 1;
            if (scope.SelectedIndex == 0) networkId="";
            updating = false;
        }
        IEnumerable<Usage> Rows() { return latest.Rows.Where(u=>networkId == "" || networkId == u.Network); }

        static string ProgramName(string file)
        {
            if (string.IsNullOrEmpty(file)) return Locale.T("غير منسوب", "Unattributed");
            return file.Substring(file.LastIndexOf('\\')+1);
        }
        static string Unit(double n,string[] names)
        {
            int i = 0;
            while (n >= 1000 && i < names.Length-1) { n /= 1000; i++; }
            return n.ToString(n >= 100 ? "0" : "0.##",CultureInfo.InvariantCulture) + " " + names[i];
        }
        static string Size(long value) { return Unit(value,new[] { "B","KB","MB","GB","TB","PB" }); }
        static string Speed(int value) { return Unit(value,new[] { "Kbps","Mbps","Gbps" }); }
        string Label(string id)
        {
            if (id=="") return Locale.T("كل الشبكات", "All networks");
            var link = latest.Networks.FirstOrDefault(l=>l.Id==id);
            return link == null ? Locale.T("شبكة غير متصلة", "Offline network") : link.Name;
        }
        void CheckAppAlerts()
        {
            periodUsage.Clear();
            if(latest.AlertDate==DateTime.MinValue) return;
            var daily=alerts.DailyTotal;
            bool changed=daily.Crossed(latest.AlertDate,latest.DailyBytes);
            if(changed)
            {
                Client.Alert(Locale.T("بلغت حد استهلاك اليوم","Daily data limit reached"),
                    Locale.T("كل الشبكات","All networks")+"  ·  "+Size(latest.DailyBytes.Value)+" / "+Size(daily.Bytes));
            }
            foreach(var limit in alerts.Limits.Where(a=>a.Enabled))
            {
                List<Usage> totals;
                if(!latest.TotalsByPeriod.TryGetValue(limit.Period,out totals)) continue;
                var hits=totals.Where(u=>u.Total>=limit.Bytes).ToList();
                periodUsage[limit.Period]=totals.ToDictionary(u=>u.App,u=>u.Total,StringComparer.OrdinalIgnoreCase);
                int previousCount=limit.Notified.Count;
                string previousWindow=limit.Window;
                var fresh=limit.NewCrossings(hits,latest.AlertDate,latest.HistoricalPaths);
                changed|=previousCount!=limit.Notified.Count || previousWindow!=limit.Window;
                if(fresh.Count==0) continue;
                string title=Locale.PeriodName(limit.Period)+" · "+Locale.T("تنبيه استهلاك","Usage alert")+" · "+Size(limit.Bytes);
                var lines=fresh.Take(3).Select(u=>ProgramName(u.App)+"  ·  "+Size(u.Total)).ToList();
                if(fresh.Count>3) lines.Add(Locale.T("برامج أخرى","More apps")+"  +"+(fresh.Count-3));
                Client.Alert(title,string.Join("\n",lines));
            }
            if(changed) alerts.Save();
        }

        string PeriodDates(string period,int weekStart)
        {
            if(latest.AlertDate==DateTime.MinValue) return "";
            DateTime start=Periods.Start(period,latest.AlertDate,weekStart);
            return "\u200e"+Ledger.Date(start)+(start==latest.AlertDate ? "" : " – "+Ledger.Date(latest.AlertDate));
        }

        string ViewDates()
        {
            var range=displayedRange;
            if(range==null) return "";
            if(range.Start==Ledger.Date(DateTime.MinValue)) return Locale.T("كل السجل المتاح","All history");
            return "\u200e"+range.Start+(range.Start==range.End ? "" : " – "+range.End);
        }

        long? LimitUsage(AppAlerts limit,string app,long displayedTotal)
        {
            if(!limit.Enabled) return null;
            if(compareRange) return displayedTotal;
            Dictionary<string,long> totals;
            long used;
            if(!periodUsage.TryGetValue(limit.Period,out totals)) return null;
            return totals.TryGetValue(app,out used) ? used : 0L;
        }

        static string PercentLabel(decimal percent)
        {
            decimal rounded=Math.Round(percent,1,MidpointRounding.AwayFromZero);
            string value=rounded.ToString("0.#",CultureInfo.InvariantCulture);
            if(percent>0 && rounded==0) value="<0.1";
            if(rounded==100 && percent!=100) value=percent<100 ? "<100" : ">100";
            return "\u200e"+value+"%";
        }

        List<Badge> AppBadges(Usage displayed)
        {
            var result=new List<Badge>();
            string app=displayed.App;
            if(string.IsNullOrEmpty(app)) return result;
            foreach(var limit in alerts.Limits)
            {
                var details=new List<string>();
                long? used=LimitUsage(limit,app,displayed.Total);
                decimal percent=0;
                if(used>0)
                {
                    percent=100m*used.Value/limit.Bytes;
                    string dates=compareRange ? ViewDates() : PeriodDates(limit.Period,limit.WeekStart);
                    details.Add(dates+"\n"+Label(compareRange ? networkId : "")+"  ·  "+Size(used.Value)+" / "+Size(limit.Bytes));
                }
                // A rule's actual quota is calendar-based and must not override a comparison.
                if(!compareRange) foreach(var r in latest.Rules)
                    if(r.Enabled && r.Quota>0 && r.Used>0 && r.Period==limit.Period &&
                        string.Equals(r.App,app,StringComparison.OrdinalIgnoreCase) &&
                        (networkId=="" || r.Network=="" || r.Network==networkId))
                    {
                        percent=Math.Max(percent,100m*r.Used/r.Quota);
                        details.Add(PeriodDates(r.Period,r.WeekStart)+"\n"+Label(r.Network)+"  ·  "+Size(r.Used)+" / "+Size(r.Quota));
                    }
                if(percent<=0) continue;
                string label=Locale.PeriodName(limit.Period)+" "+PercentLabel(percent);
                result.Add(new Badge { Label=label,Percent=percent,Color=Locale.PeriodColor(limit.Period),
                    Tint=Locale.PeriodTint(limit.Period), Detail=string.Join("\n",details) });
            }
            return result;
        }

        void Notify()
        {
            foreach (Rule rule in latest.Rules.Where(r=>r.Enabled && r.Quota>0))
            {
                int alert = rule.Reached ? 100 : rule.Used >= rule.Quota*.8 ? 80 : 0;
                int previous;
                notices.TryGetValue(rule.Id,out previous);
                notices[rule.Id] = alert;
                if (alert <= previous) continue;
                var title = rule.App=="" ? Label(rule.Network) : ProgramName(rule.App);
                string message = Size(rule.Used)+" / "+Size(rule.Quota);
                if (rule.App=="")
                {
                    if (!string.IsNullOrEmpty(rule.TopApp)) message += Locale.T("\nالأعلى استهلاكًا في فترة الحصة  ", "\nTop app this period  ") + ProgramName(rule.TopApp);
                }
                Client.Alert(Locale.PeriodName(rule.Period)+" · "+title+"  ·  "+alert+"%",message);
            }
        }

        static void Update(ObservableCollection<Row> target, IEnumerable<Row> rows)
        {
            int i=0;
            foreach (Row row in rows)
            {
                if (i<target.Count) target[i]=row;
                else target.Add(row);
                i++;
            }
            while (target.Count>i) target.RemoveAt(target.Count-1);
        }

        void DrawRatio(string name,double ratio)
        {
            Text(name+"Ratio",ratio>0 && ratio<.001 ? "<0.1%" : (ratio*100).ToString("0.#",CultureInfo.InvariantCulture)+"%");
            var arc=Get<System.Windows.Shapes.Path>(name+"Arc");
            double angle=ratio*Math.PI*2;
            if(ratio<=0) arc.Data=null;
            else if(ratio>=1) arc.Data=new EllipseGeometry(new Point(30,30),27.5,27.5);
            else
            {
                var path=new StreamGeometry();
                using(var ctx=path.Open())
                {
                    ctx.BeginFigure(new Point(30,2.5),false,false);
                    ctx.ArcTo(new Point(30+27.5*Math.Sin(angle),30-27.5*Math.Cos(angle)),new System.Windows.Size(27.5,27.5),0,ratio>.5,SweepDirection.Clockwise,true,false);
                }
                path.Freeze();
                arc.Data=path;
            }
        }

        void DailyProgress()
        {
            var daily=alerts.DailyTotal;
            bool ready=daily.Enabled && latest.DailyBytes.HasValue && latest.AlertDate==DateTime.Today;
            long used=ready ? latest.DailyBytes.Value : 0;
            double ratio=(double)used/daily.Bytes;
            Text("DailyLabel",Locale.T("إجمالي اليوم","Daily total"));
            Text("DailyPercent",ready ? (Math.Floor(ratio*100).ToString("0",CultureInfo.InvariantCulture)+"%") : "＋");
            Text("DailyValue",!daily.Enabled ? Locale.T("تحديد حد يومي","Set a daily limit") :
                !ready ? "— / "+Size(daily.Bytes) : Size(used)+" / "+Size(daily.Bytes));
            Show("DailyTrack",ready);
            var ink=Brush(ratio>=1 ? "#FF92A4" : ratio>=.8 ? "#FFBD73" : "#69E5CF");
            Get<TextBlock>("DailyPercent").Foreground=ink;
            Get<Border>("DailyFill").Background=ink;
            Get<Border>("DailyFill").RenderTransform=new ScaleTransform(Math.Min(1,ratio),1);
            string hint=Locale.T("إجمالي اليوم على كل الشبكات","Today across all networks");
            if(ready) hint+="\n"+(used>=daily.Bytes ? Locale.T("بلغت الحد","Limit reached") :
                Locale.T("المتبقي  ","Remaining  ")+Size(daily.Bytes-used));
            Get<Button>("DailyButton").ToolTip=hint;
        }

        void Render()
        {
            foreach(var scroll in scrolling) scroll.Stop();
            DailyProgress();
            Text("ThemeLabel",Locale.T("الوضع الداكن","Dark mode"));
            Text("ThemeIcon",Theme.Dark ? "\uE708" : "\uE706");
            Get<Border>("ThemeTrack").Background=Brush(Theme.Dark ? "#088D7B" : "#466079");
            Get<Ellipse>("ThemeThumb").HorizontalAlignment=Theme.Dark ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            Get<Button>("ThemeSwitch").ToolTip=Theme.Dark ? Locale.T("الوضع الفاتح","Light mode") : Locale.T("الوضع الداكن","Dark mode");
            foreach (Column column in Enum.GetValues(typeof(Column)))
            {
                Text("Arrow"+column,column==sorted ? (descending ? "↓" : "↑") : "");
            }
            Text("QuickTitle",Locale.T("تنبيهات البرامج","App alerts"));
            foreach(var limit in alerts.Limits)
            {
                string prefix=limit.Period=="month" ? "Month" : limit.Period=="week" ? "Week" : "Day";
                Text(prefix+"Label",Locale.PeriodName(limit.Period));
                Text(prefix+"Value",limit.Enabled ? Size(limit.Bytes) : Locale.T("متوقف","Off"));
                Get<TextBlock>(prefix+"Value").Opacity=limit.Enabled ? 1 : .62;
            }
            Get<Button>("Refresh").ToolTip=Locale.T("تحديث","Refresh")+"  (F5)";
            Get<Button>("AddFirst").IsEnabled=!offline;
            int enabledCount=alerts.Limits.Count(a=>a.Enabled)+(alerts.DailyTotal.Enabled ? 1 : 0);
            Text("AlertLabel",Locale.T("التنبيهات","Alerts")+(enabledCount==0 ? "" : "  ·  "+enabledCount));
            Get<Button>("AlertSettings").ToolTip=Locale.T("تنبيه إجمالي اليوم وتنبيهات البرامج","Daily total and app alerts");
            bool usage = overview.IsChecked == true;
            bool history = networks.IsChecked == true;
            Show("UsageView",usage);
            Show("NetworkView",history);
            Show("RuleView",!usage && !history);
            Show("Scope",usage);
            Show("LimitBasis",usage);
            Show("ComparisonHint",usage && compareRange);
            Get<TextBlock>("ComparisonHint").SetResourceReference(TextBlock.TextProperty,
                alerts.Limits.Any(a=>a.Enabled) ? "ComparisonHintText" : "EnableLimitsHint");
            Show("Filters",usage || history);
            Get<Button>("NewRule").IsEnabled = !offline;
            Text("Heading",usage ? Locale.T("استهلاك الإنترنت", "Data usage") : history ? Locale.T("سجل الشبكات", "Network history") : Locale.T("الحدود والحصص", "Limits and quotas"));
            if (history)
            {
                Update(links,latest.Networks.Select(NetworkRow));
                Show("EmptyLinks",links.Count==0);
                return;
            }
            if (!usage)
            {
                Update(limits,latest.Rules.OrderByDescending(r=>r.Enabled).ThenBy(r=>ProgramName(r.App)).Select(RuleRow));
                Show("EmptyRules",limits.Count==0);
                return;
            }

            var rows=Rows().ToList();
            long total=rows.Sum(u=>u.Total);
            Text("Total",Size(total));
            Text("BinaryTotal","Windows   "+(total/1073741824d).ToString("0.00",CultureInfo.InvariantCulture)+" GiB");
            Get<TextBlock>("BinaryTotal").ToolTip=Locale.T("نفس الاستهلاك بالوحدة الثنائية للمقارنة مع ويندوز","Same usage in binary units for comparison with Windows");
            DrawRatio("Down",total==0 ? 0 : rows.Sum(u=>u.Down)/(double)total);
            DrawRatio("Up",total==0 ? 0 : rows.Sum(u=>u.Up)/(double)total);
            Show("ClearSearch",search.Text.Length>0);
            Text("Down",Size(rows.Sum(u=>u.Down)));
            Text("Up",Size(rows.Sum(u=>u.Up)));
            Show("SearchPrompt",search.Text.Length==0);
            var programs=WindowsUsage.ByApp(rows)
                .Where(u=>ProgramName(u.App).IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0);
            IOrderedEnumerable<Usage> ordered;
            if(sorted==Column.App)
            {
                ordered=descending ? programs.OrderByDescending(u=>ProgramName(u.App),StringComparer.CurrentCultureIgnoreCase)
                    : programs.OrderBy(u=>ProgramName(u.App),StringComparer.CurrentCultureIgnoreCase);
            }
            else
            {
                Func<Usage,long> bytes=u=>sorted==Column.Up ? u.Up : sorted==Column.Down ? u.Down : u.Total;
                ordered=descending ? programs.OrderByDescending(bytes) : programs.OrderBy(bytes);
            }
            var visible=ordered.ThenBy(u=>u.App).Select(u=>AppRow(u,total)).ToList();
            int overCount=visible.Count(row=>row.Exceeded);
            Text("OverCount",overCount.ToString(CultureInfo.InvariantCulture));
            Update(apps,visible.Where(row=>overOnly.IsChecked!=true || row.Exceeded));
            Text("AppsCount",apps.Count.ToString(CultureInfo.InvariantCulture));
            Show("EmptyApps",apps.Count==0);
            Text("EmptyApps",readTime==null ? Locale.T("جارٍ قراءة سجل ويندوز…","Reading Windows history…") : overOnly.IsChecked==true ? Locale.T("مفيش برامج متخطية الحد في العرض الحالي","No apps over the limit in this view") :
                search.Text.Length>0 ? Locale.T("لا توجد نتائج مطابقة", "No matching apps") : Locale.T("لا توجد بيانات استهلاك في الفترة المحددة", "No usage recorded for this period"));
        }
        static readonly string[] tints={"#DFEEFF","#E8E6FE","#DAF4F0","#FCEADA","#F9E3F1","#E1F1DD"};
        static readonly string[] inks={"#235DA0","#5E4AB2","#067667","#A24C0E","#9A366E","#337339"};
        Row AppRow(Usage u,long total)
        {
            Rule rule=latest.Rules.FirstOrDefault(r=>string.Equals(r.App,u.App,StringComparison.OrdinalIgnoreCase) && r.Network==networkId);
            string title=ProgramName(u.App);
            bool executable=!string.IsNullOrEmpty(u.App) && u.App.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) &&
                u.App.Length>3 && u.App[1]==':' && u.App[2]=='\\' && u.App.IndexOfAny(System.IO.Path.GetInvalidPathChars())<0;
            double share=total==0 ? 0 : u.Total/(double)total;
            string shareLabel=share>0 && share<.001 ? "<0.1%" : (share*100).ToString("0.#",CultureInfo.InvariantCulture)+"%";
            int color=(title.GetHashCode() & int.MaxValue)%tints.Length;
            return new Row(AppBadges(u)) { Title=title, IconTint=tints[color],IconInk=inks[color], Share=shareLabel, ShareFraction=share,
                Initial=title.Length>0 ? title.Substring(0,1).ToUpperInvariant() : "?",
                File=u.App, Down=Size(u.Down), Up=Size(u.Up), Total=Size(u.Total),
                Action=rule==null ? Locale.T("حد جديد", "New limit") : Locale.T("تعديل الحد", "Edit limit"),Rule=rule,Id=networkId,
                Editable=VisibleIf(!offline && executable) };
        }
        Row NetworkRow(Link link)
        {
            var data=latest.Rows.Where(u=>u.Network==link.Id).ToList();
            Rule rule=latest.Rules.FirstOrDefault(r=>r.Network==link.Id && r.App=="");
            return new Row { Initial=link.Type=="Wi-Fi" ? "\uE701" : "\uE839",IconTint=link.Online ? "#DBF6F0" : "#EEF3F8",IconInk=link.Online ? "#007764" : "#607A90",Title=link.Name, Id=link.Id, Connection=link.Type+"  ·  "+(link.Online ? Locale.T("متصلة", "Online") : Locale.T("غير متصلة", "Offline")),
                Total=Size(data.Sum(u=>u.Total)),Breakdown="↓ "+Size(data.Sum(u=>u.Down))+"     ↑ "+Size(data.Sum(u=>u.Up)),
                Rule=rule,Action=rule==null ? Locale.T("حصة", "Quota") : Locale.T("تعديل الحصة", "Edit quota") };
        }
        Row RuleRow(Rule rule)
        {
            var parts=new List<string>();
            bool needsBlock=rule.Block || (rule.Reached && rule.Action=="block");
            if (needsBlock)
            {
                bool online=rule.Network=="" || latest.Networks.Any(n=>n.Id==rule.Network && n.Online);
                parts.Add(!rule.Enabled ? Locale.T("الحظر متوقف","Block disabled") :
                    latest.BlockedIds.Contains(rule.Id) ? Locale.T("حظر الإنترنت نشط","Internet blocked") :
                    !online ? Locale.T("بانتظار اتصال الشبكة","Waiting for network") :
                    Locale.T("الحظر غير مؤكد","Block not confirmed"));
            }
            else
            {
                if (rule.DownKbps>0) parts.Add("↓ ‎"+Speed(rule.DownKbps));
                if (rule.UpKbps>0) parts.Add("↑ ‎"+Speed(rule.UpKbps));
                if (rule.Quota>0)
                {
                    parts.Add(Locale.PeriodName(rule.Period)+(rule.Period=="week" ? " ("+Locale.Days()[rule.WeekStart]+")" : ""));
                    parts.Add(rule.Action=="block" ? Locale.T("حظر", "Block") : rule.Action=="slow" ? Locale.T("تخفيض إلى ‎", "Slow to ")+Speed(rule.AfterKbps) : Locale.T("تنبيه", "Notify"));
                }
            }
            return new Row { Rule=rule, Title=rule.App=="" ? Locale.T("كل البرامج", "All apps") : ProgramName(rule.App),File=rule.App,
                Connection=Label(rule.Network)+"  ·  "+(rule.Enabled ? Locale.T("مفعّل", "Enabled") : Locale.T("متوقف", "Disabled")),
                Action=rule.Enabled ? Locale.T("إيقاف", "Disable") : Locale.T("تفعيل", "Enable"), Details=string.Join("  ·  ",parts),
                QuotaColor=Locale.PeriodColor(rule.Period), QuotaVisible=VisibleIf(rule.Quota>0),Percent=rule.Quota==0 ? 0 : Math.Min(100,100.0*rule.Used/rule.Quota),
                QuotaText="‎"+Size(rule.Used)+" / "+Size(rule.Quota)+(rule.Reached ? Locale.T("  ·  نفدت الحصة", "  ·  Quota reached") : "") };
        }

        void Inspect(Row row)
        {
            var panel=new StackPanel { Margin=new Thickness(22) };
            var dialog=new Window { Owner=this, Title=Locale.T("تفاصيل الاستهلاك","Usage details"),
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=Math.Min(490,SystemParameters.WorkArea.Width),
                MaxHeight=SystemParameters.WorkArea.Height-40,SizeToContent=SizeToContent.Height,ShowInTaskbar=false,
                Background=Theme.Get("Panel"),FontFamily=new FontFamily("Segoe UI"),FontSize=14,
                Content=new ScrollViewer {Background=Theme.Get("Panel"),Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto} };
            Theme.Attach(dialog);
            panel.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,Theme.Get("Text"));
            Action<string> heading=text=>panel.Children.Add(new TextBlock { Text=text,FontSize=16,FontWeight=FontWeights.SemiBold,
                Margin=new Thickness(0,16,0,6),Foreground=Theme.Get("Text"), TextWrapping=TextWrapping.Wrap });
            var title=new DockPanel();
            if(row.Icon!=null) title.Children.Add(new Image { Source=row.Icon, Width=32,Height=32,Margin=new Thickness(0,0,10,0) });
            title.Children.Add(new TextBlock {Text=row.Title,FontSize=21,Foreground=Theme.Get("Text"),FontWeight=FontWeights.Bold,TextWrapping=TextWrapping.Wrap});
            panel.Children.Add(title);
            if(!string.IsNullOrEmpty(row.File))
                panel.Children.Add(new TextBox { Text=row.File, IsReadOnly=true, BorderThickness=new Thickness(0), Background=Brushes.Transparent,
                    Foreground=Theme.Get("Muted"),TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,6,0,0),FontSize=13 });
            Action<string,string,double,string> meter=(label,value,fraction,color)=>{
                var line=new DockPanel { Margin=new Thickness(0,10,0,5) };
                var number=new TextBlock { Text=value,Foreground=Brush(color),FontWeight=FontWeights.SemiBold,Margin=new Thickness(10,0,0,0) };
                DockPanel.SetDock(number,Dock.Right);
                line.Children.Add(number);
                line.Children.Add(new TextBlock {Text=label,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=label});
                panel.Children.Add(line);
                panel.Children.Add(new Border {Height=6,CornerRadius=new CornerRadius(3),Background=Theme.Get("Track"),
                    Child=new Border { CornerRadius=new CornerRadius(3),Background=Brush(color),RenderTransform=new ScaleTransform(Math.Min(1,fraction),1) }});
            };
            var entries=(compareRange ? Rows() : latest.Rows).Where(u=>string.Equals(u.App,row.File,StringComparison.OrdinalIgnoreCase)).ToList();
            long total=entries.Sum(u=>u.Total);
            heading(Label(compareRange ? networkId : "")+"  ·  \u200E"+Size(total));
            panel.Children.Add(new TextBlock { Text=ViewDates(), Foreground=Theme.Get("Muted") });
            foreach(var g in entries.GroupBy(u=>u.Network).OrderByDescending(g=>g.Sum(u=>u.Total)))
            {
                var sum=g.Sum(u=>u.Total);
                meter(Label(g.Key),Size(sum),sum/(double)Math.Max(1,total),Theme.Get("Accent").ToString());
                panel.Children.Add(new TextBlock {Text="↓ "+Size(g.Sum(u=>u.Down))+"     ↑ "+Size(g.Sum(u=>u.Up)),FontSize=12,Foreground=Theme.Get("Muted"),Margin=new Thickness(0,4,0,0)});
            }
            if(!string.IsNullOrEmpty(row.File) && alerts.Limits.Any(a=>a.Enabled))
            {
                heading(compareRange ? Locale.T("مقارنة فترة العرض بالحدود","View range vs. app limits") :
                    Locale.T("تنبيهات البرنامج على كل الشبكات","App alerts across all networks"));
                foreach(var limit in alerts.Limits.Where(a=>a.Enabled))
                {
                    long? used=LimitUsage(limit,row.File,total);
                    if(!used.HasValue) continue;
                    string context=compareRange ? PercentLabel(100m*used.Value/limit.Bytes) : PeriodDates(limit.Period,limit.WeekStart);
                    meter(Locale.PeriodName(limit.Period)+"  ·  "+context,
                        Size(used.Value)+" / "+Size(limit.Bytes),used.Value/(double)limit.Bytes,Locale.PeriodColor(limit.Period));
                }
            }
            var close=new Button {Content=Locale.T("إغلاق","Close"),Style=(Style)root.FindResource("Primary"),IsCancel=true,Margin=new Thickness(0,24,0,0),HorizontalAlignment=HorizontalAlignment.Right};
            panel.Children.Add(close);
            dialog.ShowDialog();
        }
        static Brush Brush(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

        void RowAction(object sender,RoutedEventArgs args)
        {
            var button=args.OriginalSource as Button;
            if (button==null) return;
            var row=button.DataContext as Row;
            if(row!=null && button.Tag as string=="inspect") { Inspect(row); return; }
            if (row==null || (offline && (button.Tag as string)!="details")) return;
            switch (button.Tag as string)
            {
                case "details":
                    scope.SelectedIndex=latest.Networks.FindIndex(l=>l.Id==row.Id)+1;
                    overOnly.IsChecked=false;
                    search.Clear();
                    overview.IsChecked=true;
                    break;
                case "app": Edit(row.Rule,row.File,row.Id); break;
                case "quota": Edit(row.Rule,"",row.Id); break;
                case "edit": Edit(row.Rule,"",""); break;
                case "toggle":
                    var copy=Json.Decode<Rule>(Json.Encode(row.Rule));
                    copy.Enabled=!copy.Enabled;
                    Send(new Request { Operation="save", Save=copy });
                    break;
                case "remove":
                    if (MessageBox.Show(this,Locale.T("حذف الحد؟\n", "Delete this limit?\n")+row.Title+"  ·  "+Label(row.Rule.Network),
                        Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                        Send(new Request { Operation="remove",RemoveId=row.Rule.Id });
                    break;
            }
        }
        void Edit(Rule original,string app,string id)
        {
            var edit = original == null ? new Rule { Id=Guid.NewGuid().ToString(),App=app,Network=id } :
                Json.Decode<Rule>(Json.Encode(original));
            var dialog = new RuleDialog(edit,latest.Networks) { Owner=this };
            if (dialog.ShowDialog()==true) Send(new Request { Operation="save",Save=edit });
        }
        void Send(Request request)
        {
            if (pending!=null) { MessageBox.Show(this,Locale.T("انتظر حتى يتم حفظ التعديل الحالي.", "Wait for the current change to finish saving."),Title); return; }
            pending=request;
            Refresh();
        }
    }
}
