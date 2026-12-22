using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Globalization;
using Locale=NetScope.Language;

namespace NetScope
{
    sealed class AlertDialog : Window
    {
        readonly AlertSettings settings;
        readonly Grid panel;
        readonly ComboBox weekStart;
        readonly TextBox[] amounts=new TextBox[3];
        readonly CheckBox[] enabled=new CheckBox[3];
        T Find<T>(string name) where T : FrameworkElement { return (T)panel.FindName(name); }

        public AlertDialog(AlertSettings source)
        {
            Theme.Attach(this);
            settings=source;
            Title=Locale.T("NetScope  ·  تنبيهات الاستهلاك","NetScope  ·  Usage alerts");
            MaxHeight=SystemParameters.WorkArea.Height-16;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;
            ShowInTaskbar=false;
            Width=Math.Min(505,SystemParameters.WorkArea.Width-20);
            ResizeMode=ResizeMode.NoResize;
            SizeToContent=SizeToContent.Height;
            Content=panel=(Grid)XamlReader.Parse(Layout);
            var daily=source.DailyTotal;
            var box=Find<TextBox>("DailyGB");
            var toggle=Find<CheckBox>("DailyEnabled");
            toggle.Content=Locale.T("إجمالي اليوم للجهاز","Device daily total");
            toggle.IsChecked=daily.Enabled;
            box.Text=(daily.Bytes/1000000000m).ToString("0.#########",CultureInfo.InvariantCulture);
            System.Windows.Automation.AutomationProperties.SetName(box,toggle.Content+" GB");
            box.TextChanged+=delegate { toggle.IsChecked=true; };
            Find<TextBlock>("DailyHint").Text=Locale.T("إشعار واحد عند بلوغ مجموع التحميل والرفع على كل الشبكات الحدّ اليومي. يبدأ يوم جديد عند منتصف الليل.",
                "One alert when downloads and uploads across all networks reach this limit. Resets at local midnight.");
            Find<TextBlock>("Heading").Text=Locale.T("حدود التنبيه لكل برنامج","Usage alerts per app");
            Find<TextBlock>("Description").Text=Locale.T(
                "فعّل أي فترة أو الثلاثة معًا. كل حد يجمع التحميل والرفع للبرنامج على كل الشبكات، وله إشعار مستقل.",
                "Enable any combination. Each limit counts the app’s downloads and uploads across all networks and sends a separate alert.");
            Find<TextBlock>("Hint").Text=Locale.T(
                "نراجع سجل ويندوز كل ١٥ دقيقة وقت تشغيل الواجهة أو وجودها بجوار الساعة. للتحكم في السرعة أو الحظر، اختار «حد جديد».",
                "Windows history is checked every 15 minutes while open or in the tray. Use New limit to slow or block an app.");
            foreach(var name in new[]{"Description","Hint","Error","DailyHint"})
                Find<TextBlock>(name).FlowDirection=Locale.English ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
            Find<TextBlock>("Starts").Text=Locale.T("بداية الأسبوع","Week starts on");
            weekStart=Find<ComboBox>("WeekStart");
            if(Application.Current.MainWindow is Dashboard) weekStart.Style=(Style)((FrameworkElement)Application.Current.MainWindow.Content).FindResource(typeof(ComboBox));
            weekStart.ItemsSource=Locale.Days();
            weekStart.SelectedIndex=source.Limits[1].WeekStart;
            var rows=Find<StackPanel>("Thresholds");
            for(int i=0;i<source.Limits.Length;i++) rows.Children.Add(LimitRow(i));
            weekStart.SelectionChanged+=delegate { enabled[1].IsChecked=true; };
            Find<Button>("Save").Content=Locale.T("حفظ","Save");
            Find<Button>("Cancel").Content=Locale.T("إلغاء","Cancel");
            Find<Button>("Save").Click+=Save;
        }

        Border LimitRow(int i)
        {
            AppAlerts limit=settings.Limits[i];
            var converter=new System.Windows.Media.BrushConverter();
            var color=(System.Windows.Media.Brush)converter.ConvertFromString(Locale.PeriodColor(limit.Period));
            var content=new DockPanel { LastChildFill=true };
            var unit=new TextBlock { Text="GB", VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(9,0,0,0) };
            DockPanel.SetDock(unit,Dock.Right);
            content.Children.Add(unit);
            var amount=new TextBox { Background=Theme.Get("Field"),Foreground=Theme.Get("Text"), Width=115, Height=34, Padding=new Thickness(8,0,8,0),
                VerticalContentAlignment=VerticalAlignment.Center, BorderBrush=System.Windows.Media.Brushes.LightSlateGray,
                Text=(limit.Bytes/1000000000m).ToString("0.#########",CultureInfo.InvariantCulture) };
            System.Windows.Automation.AutomationProperties.SetName(amount,Locale.PeriodName(limit.Period)+" GB");
            amounts[i]=amount;
            DockPanel.SetDock(amount,Dock.Right);
            content.Children.Add(amount);
            var check=new CheckBox { Content=Locale.PeriodName(limit.Period), IsChecked=limit.Enabled,
                VerticalContentAlignment=VerticalAlignment.Center, VerticalAlignment=VerticalAlignment.Center,
                FontWeight=FontWeights.SemiBold, FontSize=16, Foreground=color };
            enabled[i]=check;
            content.Children.Add(check);
            amount.TextChanged+=delegate { check.IsChecked=true; };
            return new Border { Background=(System.Windows.Media.Brush)converter.ConvertFromString(Locale.PeriodTint(limit.Period)),
                Child=content, Padding=new Thickness(14,10,14,10), CornerRadius=new CornerRadius(8),Margin=new Thickness(0,0,0,8) };
        }
        void Save(object sender,RoutedEventArgs args)
        {
            var input=Find<TextBox>("DailyGB");
            bool on=Find<CheckBox>("DailyEnabled").IsChecked==true;
            long total;
            if(!AppAlerts.TryGigabytes(input.Text,out total))
            {
                if(on)
                {
                    Find<TextBlock>("Error").Text=Locale.T("أدخل حدًا يوميًا موجبًا بالجيجابايت، مثل ٢٫٥.","Enter a positive daily limit in GB, such as 2.5.");
                    input.Focus();
                    input.SelectAll();
                    return;
                }
                total=settings.DailyTotal.Bytes;
            }
            var values=new long[3];
            for(int i=0;i<values.Length;i++)
            {
                if(AppAlerts.TryGigabytes(amounts[i].Text,out values[i])) continue;
                if(enabled[i].IsChecked==true)
                {
                    Find<TextBlock>("Error").Text=Locale.T("اكتب عدد جيجابايت موجب، مثل ٠٫٥ أو ٢.",
                        "Enter a positive amount in GB, such as 0.5 or 2.");
                    amounts[i].Focus();
                    amounts[i].SelectAll();
                    return;
                }
                values[i]=settings.Limits[i].Bytes;
            }
            for(int i=0;i<values.Length;i++)
            {
                var limit=settings.Limits[i];
                if(limit.Bytes!=values[i] || (limit.Period=="week" && weekStart.SelectedIndex!=limit.WeekStart))
                    limit.Notified.Clear();
                if(limit.Period=="week") limit.WeekStart=weekStart.SelectedIndex;
                limit.Bytes=values[i];
                limit.Enabled=enabled[i].IsChecked==true;
            }
            if(settings.DailyTotal.Bytes!=total) settings.DailyTotal.LastNotified="";
            settings.DailyTotal.Enabled=on;
            settings.DailyTotal.Bytes=total;
            DialogResult=true;
        }
        const string Layout=@"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
      Background='{DynamicResource CanvasBrush}' TextElement.FontFamily='Segoe UI' TextElement.FontSize='14' TextElement.Foreground='{DynamicResource TextBrush}'>
  <Grid.Resources>
    <Style TargetType='ComboBoxItem'>
      <Setter Property='Foreground' Value='{DynamicResource TextBrush}'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='ComboBoxItem'>
            <Border Name='shell' Background='Transparent' CornerRadius='7' Padding='10,8' Margin='0,1'>
              <DockPanel>
                <TextBlock Name='check' DockPanel.Dock='Right' FontFamily='Segoe MDL2 Assets' Text='&#xE73E;' Margin='10,0,0,0' FontSize='13' VerticalAlignment='Center' Visibility='Hidden'/>

                <ContentPresenter VerticalAlignment='Center'/>
              </DockPanel>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='shell' Property='Background' Value='{DynamicResource HoverBrush}'/></Trigger>
              <Trigger Property='IsSelected' Value='True'>
                <Setter TargetName='shell' Property='Background' Value='{DynamicResource ActiveBrush}'/>
                <Setter TargetName='check' Property='Visibility' Value='Visible'/>
                <Setter Property='Foreground' Value='{DynamicResource AccentBrush}'/>
                <Setter Property='FontWeight' Value='SemiBold'/>
              </Trigger>

            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType='Button'>
      <Setter Property='Foreground' Value='{DynamicResource TextBrush}'/>
      <Setter Property='MinWidth' Value='86'/><Setter Property='Background' Value='{DynamicResource SubtleBrush}'/>
      <Setter Property='Cursor' Value='Hand'/><Setter Property='FontWeight' Value='SemiBold'/>
      <Setter Property='Template'><Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border CornerRadius='7' Padding='14,9' Background='{TemplateBinding Background}'>
            <ContentPresenter HorizontalAlignment='Center'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter Property='Opacity' Value='0.82'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value></Setter>
    </Style>
  </Grid.Resources>
  <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'>
  <StackPanel Margin='20,16'>
    <Border Background='{DynamicResource MintBrush}' CornerRadius='10' Padding='14,12' Margin='0,0,0,15'>
      <StackPanel>
        <DockPanel>
          <TextBlock DockPanel.Dock='Right' VerticalAlignment='Center' Margin='9,0,0,0' Text='GB'/>
          <TextBox DockPanel.Dock='Right' Name='DailyGB' Background='{DynamicResource FieldBrush}' Foreground='{DynamicResource TextBrush}' BorderBrush='{DynamicResource FieldBorderBrush}' Width='115' Height='34' Padding='8,0' VerticalContentAlignment='Center'/>
          <CheckBox Name='DailyEnabled' VerticalAlignment='Center' VerticalContentAlignment='Center' Foreground='{DynamicResource AccentBrush}' FontWeight='SemiBold' FontSize='16'/>
        </DockPanel>
        <TextBlock Name='DailyHint' Margin='0,8,0,0' TextWrapping='Wrap' FontSize='13'/>
      </StackPanel>
    </Border>
    <TextBlock Name='Heading' FontSize='20' FontWeight='SemiBold'/>
    <TextBlock Name='Description' TextWrapping='Wrap' Margin='0,9,0,16' Foreground='{DynamicResource MutedBrush}'/>
    <StackPanel Name='Thresholds'/>
    <DockPanel Margin='0,5,0,0'>
      <ComboBox Name='WeekStart' Tag='&#xE787;' Width='175' Height='33' Padding='7,3' VerticalContentAlignment='Center' DockPanel.Dock='Right'/>
      <TextBlock Name='Starts' VerticalAlignment='Center' FontWeight='SemiBold'/>
    </DockPanel>
    <TextBlock Name='Hint' TextWrapping='Wrap' FontSize='13' Foreground='{DynamicResource MutedBrush}' Margin='0,12,0,0'/>
    <TextBlock Name='Error' TextWrapping='Wrap' Foreground='{DynamicResource DangerBrush}' Margin='0,7,0,6'/>
    <StackPanel Orientation='Horizontal' HorizontalAlignment='Right'>
      <Button Name='Cancel' IsCancel='True' Margin='0,0,8,0'/>
      <Button Name='Save' IsDefault='True' Background='#08796D' Foreground='White'/>
    </StackPanel>
  </StackPanel>
  </ScrollViewer>
</Grid>";
    }
}
