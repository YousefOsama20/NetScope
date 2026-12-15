using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.Win32;
using Locale = NetScope.Language;

namespace NetScope
{
    public sealed class RuleDialog : Window
    {
        readonly Rule target;
        readonly List<Link> networks;
        readonly FrameworkElement layout;
        readonly ComboBox network;
        readonly RadioButton allApps;
        readonly CheckBox block;
        readonly CheckBox enabled;
        readonly CheckBox quota;
        readonly ComboBox action;
        readonly TextBlock error;
        string app;

        public RuleDialog(Rule rule, List<Link> networks)
        {
            this.networks = networks;
            target = rule;
            app = rule.App ?? "";
            Title = Locale.T("NetScope  ·  ضبط الاستهلاك", "NetScope  ·  Usage limits");
            Width = Math.Min(636, SystemParameters.WorkArea.Width - 16);
            MaxHeight = Math.Max(240, SystemParameters.WorkArea.Height - 20);
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
            FontSize = 14;
            UseLayoutRounding = true;
            SizeChanged += delegate(object sender, SizeChangedEventArgs e)
            {
                if (IsLoaded && e.HeightChanged && e.NewSize.Height > e.PreviousSize.Height)
                    Top = Math.Max(SystemParameters.WorkArea.Top, Math.Min(Top, SystemParameters.WorkArea.Bottom - e.NewSize.Height));
            };
            Theme.Attach(this);
            layout = (FrameworkElement)XamlReader.Parse(Markup);
            Content = layout;
            network = Find<ComboBox>("Network");
            allApps = Find<RadioButton>("AllApps");
            block = Find<CheckBox>("Block");
            enabled = Find<CheckBox>("Enabled");
            quota = Find<CheckBox>("Quota");
            action = Find<ComboBox>("Action");
            error = Find<TextBlock>("Error");

            Localize();
            bool byNetwork = app.Length == 0 && (!string.IsNullOrEmpty(rule.Network) || rule.Quota > 0);
            allApps.IsChecked = byNetwork;
            Find<RadioButton>("OneApp").IsChecked = !byNetwork;
            block.IsChecked = rule.Block;
            enabled.IsChecked = rule.Enabled;
            quota.IsChecked = byNetwork || rule.Quota > 0;
            SetSpeed("Down", rule.DownKbps);
            SetSpeed("Up", rule.UpKbps);
            SetSpeed("After", rule.AfterKbps);
            bool gigabytes = rule.Quota == 0 || rule.Quota >= 1000000000L;
            Find<ComboBox>("AmountUnit").SelectedIndex = gigabytes ? 0 : 1;
            Find<TextBox>("Amount").Text = Format(rule.Quota, gigabytes ? 1000000000 : 1000000);
            Find<ComboBox>("Period").SelectedIndex = Array.IndexOf(Periods.All,rule.Period);
            Find<ComboBox>("WeekStart").SelectedIndex = rule.WeekStart;
            Find<ComboBox>("Period").SelectionChanged += delegate { UpdateFields(); };
            action.SelectedIndex = rule.Action == "block" ? 2 : rule.Action == "slow" ? 1 : 0;
            DisplayApp();
            LoadNetworks(rule.Network);
            UpdateFields();
            allApps.Checked += SwitchScope;
            allApps.Unchecked += SwitchScope;
            block.Click += delegate { UpdateFields(); };
            quota.Click += delegate { UpdateFields(); };
            action.SelectionChanged += delegate { UpdateFields(); };
            Find<Button>("Browse").Click += delegate { Browse(); };
            Find<Button>("Save").Click += delegate { Save(); };
        }

        T Find<T>(string name) where T : FrameworkElement { return (T)layout.FindName(name); }

        void Localize()
        {
            layout.FlowDirection = FlowDirection.LeftToRight;
            foreach(var label in new[]{"SpeedHint","QuotaHint","Error"})
                Find<TextBlock>(label).FlowDirection=Locale.English ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
            Find<CheckBox>("Enabled").Content = Locale.T("تفعيل القاعدة", "Enable rule");
            Find<TextBlock>("Heading").Text = Locale.T("ضبط الاستهلاك", "Usage limits");
            Find<RadioButton>("OneApp").Content = Locale.T("برنامج محدد", "One app");
            Find<RadioButton>("AllApps").Content = Locale.T("إجمالي استهلاك الشبكة", "Entire network");
            Find<TextBlock>("AppLabel").Text = Locale.T("البرنامج", "App");
            Find<Button>("Browse").Content = Locale.T("تصفّح", "Browse");
            Find<TextBlock>("NetworkLabel").Text = Locale.T("الشبكة", "Network");
            Find<CheckBox>("Block").Content = Locale.T("حظر اتصال البرنامج بالإنترنت", "Block internet access for this app");
            Find<TextBlock>("SpeedsTitle").Text = Locale.T("سرعة الاتصال", "Speed limits");
            Find<TextBlock>("DownLabel").Text = Locale.T("حد التحميل", "Download limit");
            Find<TextBlock>("UpLabel").Text = Locale.T("حد الرفع", "Upload limit");
            Find<TextBlock>("SpeedHint").Text = Locale.T("اترك الخانة فارغة للسرعة المفتوحة.", "Leave a field blank for unlimited speed.");
            Find<CheckBox>("Quota").Content = Locale.T("تحديد حصة بيانات", "Set a data quota");
            Find<TextBlock>("NetworkTitle").Text = Locale.T("حصة الشبكة على هذا الجهاز", "Network quota on this device");
            Find<TextBlock>("AmountLabel").Text = Locale.T("حجم الحصة", "Data quota");
            Find<TextBlock>("PeriodLabel").Text = Locale.T("تجديد الحصة", "Reset quota");
            Find<TextBlock>("ActionLabel").Text = Locale.T("عند نفاد الحصة", "When the quota is reached");
            Find<TextBlock>("AfterLabel").Text = Locale.T("الحد الجديد للتحميل والرفع", "New download and upload limit");
            Find<Button>("Save").Content = Locale.T("حفظ القاعدة", "Save rule");
            Find<Button>("Cancel").Content = Locale.T("إلغاء", "Cancel");
            var period = Find<ComboBox>("Period");
            period.Items.Add(Locale.T("كل يوم", "Every day"));
            period.Items.Add(Locale.T("كل أسبوع", "Weekly"));
            period.Items.Add(Locale.T("أول كل شهر", "First day of each month"));
            Find<TextBlock>("WeekLabel").Text=Locale.T("بداية الأسبوع","Week starts on");
            Find<ComboBox>("WeekStart").ItemsSource=Locale.Days();
            action.Items.Add(Locale.T("تنبيه فقط", "Notify only"));
            action.Items.Add(Locale.T("خفض السرعة", "Reduce speed"));
            action.Items.Add(Locale.T("حظر الاتصال", "Block internet access"));
        }

        void DisplayApp()
        {
            var name = Find<TextBlock>("AppName");
            name.Text = app.Length == 0 ? Locale.T("اختر ملف البرنامج", "Choose an app") : Path.GetFileName(app);
            name.FlowDirection = app.Length == 0 ? layout.FlowDirection : FlowDirection.LeftToRight;
            name.TextAlignment = TextAlignment.Left;
            name.ToolTip = app.Length == 0 ? null : app;
        }

        void Browse()
        {
            var picker = new OpenFileDialog
            {
                Title = Locale.T("اختيار البرنامج", "Choose an app"),
                Filter = Locale.T("برامج ويندوز (*.exe)|*.exe", "Windows apps (*.exe)|*.exe"),
                CheckFileExists = true,
                Multiselect = false
            };
            if (picker.ShowDialog(this) != true) return;
            app = picker.FileName;
            DisplayApp();
            error.Text = "";
        }

        void LoadNetworks(string selected)
        {
            var choices = networks.ToList();
            if (allApps.IsChecked != true) choices.Insert(0, new Link { Id = "", Name = Locale.T("كل الشبكات", "All networks") });
            network.Items.Clear();
            foreach (var link in choices)
            {
                var item = new ComboBoxItem { Content = link.Id == "" ? link.Name : link.Caption, Tag = link.Id };
                network.Items.Add(item);
                if (link.Id == selected) network.SelectedItem = item;
            }
            if (network.SelectedIndex < 0 && choices.Count > 0 && string.IsNullOrEmpty(selected))
                network.SelectedIndex = 0;
        }

        void SwitchScope(object sender, RoutedEventArgs args)
        {
            var selected = network.SelectedItem as ComboBoxItem;
            LoadNetworks(selected == null ? "" : (string)selected.Tag);
            UpdateFields();
        }

        void UpdateFields()
        {
            bool networkOnly = allApps.IsChecked == true;
            bool blocked = !networkOnly && block.IsChecked == true;
            bool needsQuota = networkOnly || quota.IsChecked == true;
            Find<FrameworkElement>("AppField").Visibility = networkOnly ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumnSpan(Find<FrameworkElement>("NetworkField"), networkOnly ? 3 : 1);
            Grid.SetColumn(Find<FrameworkElement>("NetworkField"), networkOnly ? 0 : 2);
            Find<FrameworkElement>("SpeedCard").Visibility = networkOnly ? Visibility.Collapsed : Visibility.Visible;
            Find<FrameworkElement>("Speeds").Visibility = blocked ? Visibility.Collapsed : Visibility.Visible;
            quota.Visibility = networkOnly ? Visibility.Collapsed : Visibility.Visible;
            Find<FrameworkElement>("NetworkTitle").Visibility = networkOnly ? Visibility.Visible : Visibility.Collapsed;
            Find<FrameworkElement>("QuotaFields").Visibility = needsQuota ? Visibility.Visible : Visibility.Collapsed;
            Find<FrameworkElement>("WeekField").Visibility=Find<ComboBox>("Period").SelectedIndex==1 ? Visibility.Visible : Visibility.Collapsed;
            bool showActions = !networkOnly && !blocked;
            Find<FrameworkElement>("Actions").Visibility = showActions ? Visibility.Visible : Visibility.Collapsed;
            Find<FrameworkElement>("AfterField").Visibility = action.SelectedIndex == 1 ? Visibility.Visible : Visibility.Hidden;
            Find<TextBlock>("QuotaHint").Text = showActions
                ? Locale.T("الحصة تشمل التحميل والرفع من بداية الفترة.", "The quota includes downloads and uploads since the start of the period.")
                : Locale.T("تنبيه عند استهلاك 80% و100% من إجمالي التحميل والرفع.", "Alerts at 80% and 100% of the combined download and upload quota.");
            error.Text = networkOnly && network.Items.Count == 0 ? Locale.T("اتصل بشبكة أولًا لتحديد حصتها.", "Connect to a network to set its quota.") : "";
        }

        static string Format(long number, int divisor)
        {
            return number == 0 ? "" : (number / (decimal)divisor).ToString("0.#########", CultureInfo.InvariantCulture);
        }

        void SetSpeed(string name, int kbps)
        {
            bool megabits = kbps == 0 || kbps >= 1000;
            Find<ComboBox>(name+"Unit").SelectedIndex = megabits ? 0 : 1;
            Find<TextBox>(name).Text = Format(kbps, megabits ? 1000 : 1);
        }

        long ReadValue(string name, int factor, long max, bool optional)
        {
            var input = Find<TextBox>(name);
            string text = input.Text.Trim().Replace('٫', '.').Replace(',', '.');
            if (optional && text.Length == 0) return 0;
            for (int i = 0; i < 10; i++)
                text = text.Replace((char)('٠'+i),(char)('0'+i)).Replace((char)('۰'+i),(char)('0'+i));
            decimal value;
            if (decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
                && value > 0 && value <= max / (decimal)factor && decimal.Truncate(value*factor) == value*factor)
                return (long)(value*factor);
            input.Focus();
            input.SelectAll();
            throw new ArgumentException(name == "Amount"
                ? Locale.T("أدخل حجمًا موجبًا للحصة بالميجابايت أو الجيجابايت.", "Enter a quota greater than zero in MB or GB.")
                : Locale.T("أدخل سرعة من 1 إلى 10,000,000 كيلوبت/ثانية أو اترك الحد الاختياري فارغًا.", "Enter a speed between 1 and 10,000,000 Kbps. Optional limits can be left blank."));
        }

        int ReadSpeed(string name, bool optional)
        {
            int factor = Find<ComboBox>(name+"Unit").SelectedIndex == 0 ? 1000 : 1;
            return (int)ReadValue(name, factor, 10000000, optional);
        }

        void Save()
        {
            try
            {
                bool networkOnly = allApps.IsChecked == true;
                bool blocked = !networkOnly && block.IsChecked == true;
                bool hasQuota = networkOnly || quota.IsChecked == true;
                var selected = network.SelectedItem as ComboBoxItem;
                if (selected == null) throw new ArgumentException(Locale.T("اختر شبكة لتحديد حصتها.", "Select a network for this rule."));
                if (!networkOnly && app.Length == 0) throw new ArgumentException(Locale.T("اختر ملف البرنامج أولًا.", "Choose an app first."));
                int down = networkOnly || blocked ? 0 : ReadSpeed("Down", true);
                int up = networkOnly || blocked ? 0 : ReadSpeed("Up", true);
                if (!blocked && !hasQuota && down == 0 && up == 0)
                    throw new ArgumentException(Locale.T("حدّد سرعة التحميل أو الرفع، أو فعّل الحصة أو الحظر.", "Set a speed limit or quota, or block internet access."));
                int unit = Find<ComboBox>("AmountUnit").SelectedIndex == 0 ? 1000000000 : 1000000;
                long amount = hasQuota ? ReadValue("Amount", unit, 1000000000000000L, false) : 0;
                string effect = "notify";
                if (hasQuota && !networkOnly && !blocked)
                    effect = new[] { "notify", "slow", "block" }[action.SelectedIndex];
                int after = effect == "slow" ? ReadSpeed("After", false) : 256;
                if (string.IsNullOrEmpty(target.Id)) target.Id = Guid.NewGuid().ToString();
                target.App = networkOnly ? "" : app;
                target.Network = (string)selected.Tag;
                target.Enabled = enabled.IsChecked == true;
                target.Block = blocked;
                target.DownKbps = down;
                target.UpKbps = up;
                target.Quota = amount;
                target.Period = Periods.All[Find<ComboBox>("Period").SelectedIndex];
                target.WeekStart = Find<ComboBox>("WeekStart").SelectedIndex;
                target.Action = effect;
                target.AfterKbps = after;
                target.Validate();
                DialogResult = true;
            }
            catch (ArgumentException ex) { error.Text = ex.Message; }
        }

        const string Markup = @"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
      xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
      Background='{DynamicResource CanvasBrush}' TextElement.Foreground='{DynamicResource TextBrush}'>
  <Grid.Resources>
    <Style x:Key='Card' TargetType='Border'>
      <Setter Property='CornerRadius' Value='12'/>
      <Setter Property='Padding' Value='17,14'/>
      <Setter Property='Background' Value='{DynamicResource PanelBrush}'/>
      <Setter Property='BorderThickness' Value='1'/>
      <Setter Property='BorderBrush' Value='{DynamicResource StrokeBrush}'/>
      <Setter Property='Margin' Value='0,0,0,12'/>
    </Style>
    <Style x:Key='Label' TargetType='TextBlock'>
      <Setter Property='FontWeight' Value='SemiBold'/>
      <Setter Property='Foreground' Value='{DynamicResource MutedBrush}'/>
      <Setter Property='FontSize' Value='13'/>
      <Setter Property='Margin' Value='0,0,0,5'/>
    </Style>
    <Style TargetType='Button'>
      <Setter Property='Background' Value='{DynamicResource MintBrush}'/>
      <Setter Property='Foreground' Value='{DynamicResource AccentBrush}'/>
      <Setter Property='Padding' Value='18,5'/>
      <Setter Property='Height' Value='36'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='FontWeight' Value='SemiBold'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='Button'>
            <Border x:Name='Frame' Background='{TemplateBinding Background}' CornerRadius='7' Padding='{TemplateBinding Padding}'>
              <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Frame' Property='Opacity' Value='0.83'/></Trigger>
              <Trigger Property='IsPressed' Value='True'><Setter TargetName='Frame' Property='Opacity' Value='0.68'/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style TargetType='CheckBox'>
      <Setter Property='Foreground' Value='{DynamicResource TextBrush}'/>
      <Setter Property='VerticalContentAlignment' Value='Center'/>
      <Setter Property='VerticalAlignment' Value='Center'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Padding' Value='5,0'/>
    </Style>
    <Style TargetType='RadioButton'>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='Padding' Value='5,0'/>
      <Setter Property='FontWeight' Value='SemiBold'/>
      <Setter Property='Foreground' Value='{DynamicResource MutedBrush}'/>
      <Setter Property='VerticalContentAlignment' Value='Center'/>
      <Style.Triggers>
        <Trigger Property='IsChecked' Value='True'><Setter Property='Foreground' Value='{DynamicResource AccentBrush}'/></Trigger>
      </Style.Triggers>
    </Style>
    <Style TargetType='ComboBox'>
      <Setter Property='Height' Value='36'/>
      <Setter Property='Padding' Value='8,3'/>
      <Setter Property='VerticalContentAlignment' Value='Center'/>
      <Setter Property='Foreground' Value='{DynamicResource TextBrush}'/>
      <Setter Property='Background' Value='{DynamicResource FieldBrush}'/>
      <Setter Property='BorderBrush' Value='{DynamicResource FieldBorderBrush}'/>
      <Setter Property='Cursor' Value='Hand'/>
      <Setter Property='MaxDropDownHeight' Value='240'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='ComboBox'>
            <Grid>
              <ToggleButton Focusable='False' ClickMode='Press'
                            IsChecked='{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}'>
                <ToggleButton.Template>
                  <ControlTemplate TargetType='ToggleButton'>
                    <Border x:Name='Outline' Background='{DynamicResource FieldBrush}' BorderBrush='{DynamicResource FieldBorderBrush}' BorderThickness='1' CornerRadius='6'>
                      <Path Stroke='{DynamicResource MutedBrush}' StrokeThickness='1.5' Data='M 0 0 L 4 4 L 8 0' Margin='0,0,10,0'
                            HorizontalAlignment='Right' VerticalAlignment='Center'/>
                    </Border>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Outline' Property='BorderBrush' Value='{DynamicResource AccentBrush}'/></Trigger>
                      <Trigger Property='IsChecked' Value='True'><Setter TargetName='Outline' Property='BorderBrush' Value='{DynamicResource AccentBrush}'/></Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </ToggleButton.Template>
              </ToggleButton>
              <ContentPresenter Margin='10,0,24,0' VerticalAlignment='Center' IsHitTestVisible='False'
                                Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}'/>
              <Popup x:Name='PART_Popup' Placement='Bottom' AllowsTransparency='True' Focusable='False'
                     IsOpen='{TemplateBinding IsDropDownOpen}'>
                <Border Background='{DynamicResource PanelBrush}' CornerRadius='6' BorderThickness='1' BorderBrush='{DynamicResource FieldBorderBrush}' Padding='4'
                        MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}'
                        MaxHeight='{TemplateBinding MaxDropDownHeight}'>
                  <ScrollViewer VerticalScrollBarVisibility='Auto'><ItemsPresenter/></ScrollViewer>
                </Border>
              </Popup>
            </Grid>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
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
    <Style x:Key='Unit' TargetType='ComboBox' BasedOn='{StaticResource {x:Type ComboBox}}'>
      <Setter Property='Width' Value='82'/>
      <Setter Property='DockPanel.Dock' Value='Right'/>
      <Setter Property='FlowDirection' Value='LeftToRight'/>
      <Setter Property='Margin' Value='6,0,0,0'/>
    </Style>
    <Style TargetType='TextBox'>
      <Setter Property='FlowDirection' Value='LeftToRight'/>
      <Setter Property='Height' Value='36'/>
      <Setter Property='Padding' Value='9,2'/>
      <Setter Property='MaxLength' Value='20'/>
      <Setter Property='VerticalContentAlignment' Value='Center'/>
      <Setter Property='BorderBrush' Value='{DynamicResource FieldBorderBrush}'/>
      <Setter Property='Foreground' Value='{DynamicResource TextBrush}'/>
      <Setter Property='FontSize' Value='15'/>
      <Setter Property='Template'>
        <Setter.Value>
          <ControlTemplate TargetType='TextBox'>
            <Border x:Name='Frame' Background='{DynamicResource PanelBrush}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='6'>
              <ScrollViewer x:Name='PART_ContentHost'/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='Frame' Property='BorderBrush' Value='{DynamicResource AccentBrush}'/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </Grid.Resources>
  <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
  <DockPanel Margin='24,14,24,13'>
    <CheckBox x:Name='Enabled' DockPanel.Dock='Right' Foreground='{DynamicResource AccentBrush}' FontWeight='SemiBold'/>
    <TextBlock FontSize='22' FontWeight='SemiBold' x:Name='Heading'/>
  </DockPanel>
  <ScrollViewer Grid.Row='1' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Disabled'>
    <StackPanel Margin='20,0,20,0'>
      <Border Style='{StaticResource Card}'>
        <StackPanel>
          <StackPanel Orientation='Horizontal' Margin='0,0,0,11'>
            <RadioButton x:Name='OneApp' GroupName='Scope' Margin='0,0,20,0'/>
            <RadioButton x:Name='AllApps' GroupName='Scope'/>
          </StackPanel>
          <Grid>
            <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='16'/><ColumnDefinition/></Grid.ColumnDefinitions>
            <StackPanel x:Name='AppField'>
              <TextBlock Style='{StaticResource Label}' x:Name='AppLabel'/>
              <DockPanel>
                <Button DockPanel.Dock='Right' x:Name='Browse' Padding='12,4'/>
                <TextBlock x:Name='AppName' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='6,0'/>
              </DockPanel>
            </StackPanel>
            <StackPanel x:Name='NetworkField' Grid.Column='2'>
              <TextBlock Style='{StaticResource Label}' x:Name='NetworkLabel'/>
              <ComboBox x:Name='Network'/>
            </StackPanel>
          </Grid>
        </StackPanel>
      </Border>
      <Border x:Name='SpeedCard' Style='{StaticResource Card}'>
        <StackPanel>
          <DockPanel>
            <CheckBox x:Name='Block' DockPanel.Dock='Right'/>
            <TextBlock x:Name='SpeedsTitle' FontWeight='SemiBold' FontSize='16'/>
          </DockPanel>
          <StackPanel x:Name='Speeds'>
            <Grid Margin='0,9,0,0'>
              <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='16'/><ColumnDefinition/></Grid.ColumnDefinitions>
              <StackPanel>
                <TextBlock Style='{StaticResource Label}' x:Name='DownLabel'/>
                <DockPanel FlowDirection='LeftToRight'>
                  <ComboBox x:Name='DownUnit' Style='{StaticResource Unit}'><ComboBoxItem>Mbps</ComboBoxItem><ComboBoxItem>Kbps</ComboBoxItem></ComboBox>
                  <TextBox x:Name='Down'/>
                </DockPanel>
              </StackPanel>
              <StackPanel Grid.Column='2'>
                <TextBlock Style='{StaticResource Label}' x:Name='UpLabel'/>
                <DockPanel FlowDirection='LeftToRight'>
                  <ComboBox x:Name='UpUnit' Style='{StaticResource Unit}'><ComboBoxItem>Mbps</ComboBoxItem><ComboBoxItem>Kbps</ComboBoxItem></ComboBox>
                  <TextBox x:Name='Up'/>
                </DockPanel>
              </StackPanel>
            </Grid>
            <TextBlock x:Name='SpeedHint' Foreground='{DynamicResource MutedBrush}' FontSize='13' Margin='0,8,0,0'/>
          </StackPanel>
        </StackPanel>
      </Border>
      <Border Style='{StaticResource Card}'>
        <StackPanel>
          <CheckBox x:Name='Quota' FontWeight='SemiBold' FontSize='16'/>
          <TextBlock x:Name='NetworkTitle' FontWeight='SemiBold' FontSize='16'/>
          <StackPanel x:Name='QuotaFields'>
            <Grid Margin='0,9,0,0'>
              <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='16'/><ColumnDefinition/></Grid.ColumnDefinitions>
              <StackPanel>
                <TextBlock Style='{StaticResource Label}' x:Name='AmountLabel'/>
                <DockPanel FlowDirection='LeftToRight'>
                  <ComboBox x:Name='AmountUnit' Style='{StaticResource Unit}'><ComboBoxItem>GB</ComboBoxItem><ComboBoxItem>MB</ComboBoxItem></ComboBox>
                  <TextBox x:Name='Amount'/>
                </DockPanel>
              </StackPanel>
              <StackPanel Grid.Column='2'>
                <TextBlock Style='{StaticResource Label}' x:Name='PeriodLabel'/>
                <ComboBox x:Name='Period'/>
              </StackPanel>
            </Grid>
            <DockPanel x:Name='WeekField' Margin='0,9,0,0'>
              <ComboBox x:Name='WeekStart' Width='200' DockPanel.Dock='Right'/>
              <TextBlock Style='{StaticResource Label}' x:Name='WeekLabel' VerticalAlignment='Center'/>
            </DockPanel>
            <Grid x:Name='Actions' Margin='0,10,0,0'>
              <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='16'/><ColumnDefinition/></Grid.ColumnDefinitions>
              <StackPanel>
                <TextBlock Style='{StaticResource Label}' x:Name='ActionLabel'/>
                <ComboBox x:Name='Action'/>
              </StackPanel>
              <StackPanel x:Name='AfterField' Grid.Column='2'>
                <TextBlock Style='{StaticResource Label}' x:Name='AfterLabel'/>
                <DockPanel FlowDirection='LeftToRight'>
                  <ComboBox x:Name='AfterUnit' Style='{StaticResource Unit}'><ComboBoxItem>Mbps</ComboBoxItem><ComboBoxItem>Kbps</ComboBoxItem></ComboBox>
                  <TextBox x:Name='After'/>
                </DockPanel>
              </StackPanel>
            </Grid>
            <TextBlock x:Name='QuotaHint' Foreground='{DynamicResource MutedBrush}' FontSize='13' Margin='0,8,0,0' TextWrapping='Wrap'/>
          </StackPanel>
        </StackPanel>
      </Border>
    </StackPanel>
  </ScrollViewer>
  <Border Grid.Row='2' Background='{DynamicResource PanelBrush}' BorderThickness='0,1,0,0' BorderBrush='{DynamicResource StrokeBrush}' Padding='20,12'>
    <DockPanel>
      <StackPanel Orientation='Horizontal' DockPanel.Dock='Right'>
        <Button x:Name='Save' Foreground='White' Background='#08796D' IsDefault='True' Margin='0,0,8,0'/>
        <Button x:Name='Cancel' IsCancel='True' Background='{DynamicResource SubtleBrush}' Foreground='{DynamicResource MutedBrush}'/>
      </StackPanel>
      <TextBlock x:Name='Error' Foreground='{DynamicResource DangerBrush}' TextWrapping='Wrap' FontSize='13' VerticalAlignment='Center' Margin='0,0,8,0'/>
    </DockPanel>
  </Border>
</Grid>";
    }
}
