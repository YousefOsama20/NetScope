using System;
using System.Windows;
using Microsoft.Win32;

namespace NetScope
{
    static class Language
    {
        const string Key=@"HKEY_CURRENT_USER\Software\NetScope";
        public static bool English { get; private set; }
        public static void Restore()
        {
            English=string.Equals(Registry.GetValue(Key,"Language","ar") as string,"en",StringComparison.Ordinal);
        }
        public static void Select(bool english)
        {
            Registry.SetValue(Key,"Language",english ? "en" : "ar",RegistryValueKind.String);
            English=english;
        }
        public static string T(string arabic,string english) { return English ? english : arabic; }
        public static string PeriodName(string period)
        {
            if(period=="week") return T("أسبوعي","Weekly");
            if(period=="month") return T("شهري","Monthly");
            return T("يومي","Daily");
        }
        public static string PeriodColor(string period)
        {
            return Theme.Get(period=="day" ? "Daily" : period=="week" ? "Weekly" : "Monthly").ToString();
        }
        public static string PeriodTint(string period)
        {
            return Theme.Get(period=="day" ? "DailyBg" : period=="week" ? "WeeklyBg" : "MonthlyBg").ToString();
        }
        public static string[] Days()
        {
            return English ? new[]{"Sunday","Monday","Tuesday","Wednesday","Thursday","Friday","Saturday"}
                : new[]{"الأحد","الاثنين","الثلاثاء","الأربعاء","الخميس","الجمعة","السبت"};
        }
        public static void Apply(FrameworkElement root)
        {
            // Keep the navigation, controls and column order anchored across languages.
            root.FlowDirection=FlowDirection.LeftToRight;
            root.Resources["ReadingDirection"]=English ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
            root.Language=System.Windows.Markup.XmlLanguage.GetLanguage(English ? "en-US" : "ar-EG");
            var labels=root.Resources;
            labels["InspectHint"]=T("عرض الاستهلاك حسب الشبكة وحدود التنبيه","View network breakdown and alert progress");
            labels["Connecting"]=T("جاري الاتصال","Connecting");
            labels["NavUsage"]=T("الاستهلاك","Usage");
            labels["NavNetworks"]=T("الشبكات","Networks");
            labels["NavLimits"]=T("الحدود","Limits");
            labels["AddLimit"]=T("＋  حد جديد","＋  New limit");
            labels["RefreshCaption"]=T("تحديث","Refresh");
            labels["HeadingCaption"]=T("استهلاك الإنترنت","Data usage");
            labels["HistoryHint"]=T("البيانات من سجل ويندوز وقد يتأخر ظهور أحدث استهلاك.","Windows usage history can take time to update.");
            labels["CalendarLabel"]=T("حدود التقويم","Calendar limits");
            labels["RangeLabel"]=T("فترة العرض","View range");
            labels["CalendarHint"]=T("كل حد يحسب استهلاك البرنامج على كل الشبكات من بداية اليوم أو الأسبوع أو الشهر.",
                "Each limit uses all networks since the start of the day, week or month.");
            labels["RangeHint"]=T("قارن إجمالي كل برنامج في الفترة والشبكة المعروضتين بكل حدود التنبيه المفعّلة.",
                "Compare the displayed total for each app with every enabled alert limit.");
            labels["ComparisonHintText"]=T("المقارنة حسب فترة العرض. التنبيهات والحظر حسب إعداداتك الأصلية.",
                "Comparing displayed totals. Alerts and blocking keep their original schedules.");
            labels["EnableLimitsHint"]=T("فعّل حدود البرامج من التنبيهات لبدء المقارنة.","Enable app limits in Alerts to compare usage.");
            labels["StartService"]=T("تثبيت الخدمة وتشغيلها","Start limits service");
            labels["Today"]=T("اليوم","Today");
            labels["Week"]=T("آخر ٧ أيام","Last 7 days");
            labels["ThirtyDays"]=T("آخر ٣٠ يومًا","Last 30 days");
            labels["ThisMonth"]=T("الشهر الحالي","This month");
            labels["LastMonth"]=T("الشهر السابق","Last month");
            labels["AllTime"]=T("كل السجل المتاح","All history");
            labels["Rolling"]=T("آخر عدد من الأيام","Last N days");
            labels["DayPrompt"]=T("عدد الأيام شامل اليوم","Days including today");
            labels["DayInvalid"]=T("اكتب عدد أيام صحيحًا موجبًا من سنة ٢٠٠٠ حتى اليوم","Enter a positive whole number of days within 2000 to today.");
            labels["ApplyDaysLabel"]=T("تطبيق","Apply");
            labels["Custom"]=T("فترة مخصصة","Custom range");
            labels["FromLabel"]=T("من","From");
            labels["ToLabel"]=T("إلى","To");
            labels["TotalUsage"]=T("إجمالي الاستهلاك","Total usage");
            labels["Received"]=T("↓   تحميل","↓   Download");
            labels["Sent"]=T("↑   رفع","↑   Upload");
            labels["FindApp"]=T("بحث عن برنامج","Search apps");
            labels["OverLabel"]=T("تخطّت الحد","Over limit");
            labels["OverHint"]=T("عرض البرامج اللي وصلت لحد التنبيه أو الحصة فقط","Show only apps that reached a usage alert or quota");
            labels["AppsLabel"]=T("البرامج","Apps");
            labels["AppLabel"]=T("البرنامج","App");
            labels["Downloaded"]=T("التحميل","Download");
            labels["Uploaded"]=T("الرفع","Upload");
            labels["TotalLabel"]=T("الإجمالي","Total");
            labels["WaitingLabel"]=T("في انتظار بيانات الاستهلاك","Waiting for data");
            labels["NoLinks"]=T("لم تُسجَّل أي شبكة حتى الآن","No network profiles found");
            labels["EditLabel"]=T("تعديل","Edit");
            labels["DeleteLabel"]=T("حذف","Delete");
            labels["NoLimits"]=T("اضغط «حد جديد» لتحديد سرعة برنامج أو حصة استهلاك","Choose New limit to set an app speed limit or data quota.");
        }

        // The Windows service runs under its own account. Localize messages at the client.
        public static string Message(string value)
        {
            if(!English) return value;
            switch(value)
            {
                case "خدمة الحدود غير متصلة. بيانات الاستهلاك متاحة من ويندوز.": return "Limits service offline. Windows usage history is available.";
                case "تعذرت قراءة بعض ملفات الشبكات من ويندوز.": return "Windows could not read some network profiles.";
                case "تعذرت قراءة تفاصيل بعض البرامج من ويندوز.": return "Some per-app usage details are unavailable.";
                case "تعذرت قراءة بعض إجماليات الشبكات من ويندوز.": return "Some network totals are unavailable.";
                case "طلب غير صالح.": return "Invalid request.";
                case "فيه حد بنفس الفترة على الشبكة دي. عدّله من الحدود أو اختار فترة تانية.": return "A limit already exists for this period and network. Edit it in Limits or choose another period.";
                case "تعذّر الاتصال بخدمة NetScope. شغّل الخدمة ثم حدّث البيانات.": return "NetScope service is offline. Start it and refresh.";
                default: return value;
            }
        }
    }
}
