using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace NetScope
{
    static class Theme
    {
        const string Key=@"HKEY_CURRENT_USER\Software\NetScope";
        public static bool Dark {get; private set;}
        static bool loaded;

        public static void Attach(Window window)
        {
            if(!loaded) Apply(Registry.GetValue(Key,"DarkMode",0) as int? == 1);
            window.SetResourceReference(Window.BackgroundProperty,"CanvasBrush");
            window.SetResourceReference(Window.ForegroundProperty,"TextBrush");
            window.SourceInitialized+=delegate { TitleBar(window); };
        }

        public static void Toggle()
        {
            Apply(!Dark);
            Registry.SetValue(Key,"DarkMode",Dark ? 1 : 0,RegistryValueKind.DWord);
        }

        static void Set(string key,string light,string dark)
        {
            var brush=(SolidColorBrush)new BrushConverter().ConvertFromString(Dark ? dark : light);
            brush.Freeze();
            Application.Current.Resources[key+"Brush"]=brush;
        }

        public static Brush Get(string key)
        {
            return (Brush)Application.Current.Resources[key+"Brush"];
        }

        public static void Apply(bool dark)
        {
            loaded=true;
            Dark=dark;
            Set("Canvas","#F3F6F9","#0E1623");
            Set("Panel","#FFFFFF","#172436");
            Set("Stroke","#DAE4EB","#2A3C50");
            Set("FieldBorder","#CEDCE5","#3B5067");
            Set("Text","#11273B","#EDF4FD");
            Set("Muted","#5F7486","#A9BDD3");
            Set("Subtle","#EEF3F8","#25364A");
            Set("Field","#F7F9FB","#101D2D");
            Set("Hover","#F6FAFC","#203249");
            Set("Track","#DDE6EC","#34465C");
            Set("Accent","#08796D","#63E4CC");
            Set("Mint","#E9F6F3","#153E40");
            Set("Active","#E2F3F0","#205053");
            Set("Upload","#5942C4","#BBA7FF");
            Set("Lavender","#ECEAFD","#39355B");
            Set("Danger","#B32C44","#FF9BAA");
            Set("DangerBg","#FFF0F2","#482434");
            Set("Notice","#FFF2DC","#402F23");
            Set("NoticeInk","#86410B","#FFD19A");
            Set("NoticeEdge","#EFDAAF","#785431");
            Set("NavBg","#102439","#0A111C");
            Set("NavCard","#19344B","#18293D");
            Set("NavRail","#0B1F30","#131F30");
            Set("Daily","#AE4506","#FFB467");
            Set("DailyBg","#FFF1DF","#3B2C24");
            Set("Weekly","#6940B4","#C3A7FF");
            Set("WeeklyBg","#EFE9FF","#32294B");
            Set("Monthly","#BC213B","#FF91A3");
            Set("MonthlyBg","#FFE4E9","#432533");
            foreach(Window window in Application.Current.Windows) TitleBar(window);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr handle,int attribute,ref int value,int size);
        static void TitleBar(Window window)
        {
            var handle=new WindowInteropHelper(window).Handle;
            if(handle==IntPtr.Zero) return;
            int value=Dark ? 1 : 0;
            if(DwmSetWindowAttribute(handle,20,ref value,4)!=0)
                DwmSetWindowAttribute(handle,19,ref value,4);
        }
    }
}
