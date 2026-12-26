// The small window that installs Pill Hub, and the one that takes it away. It looks like the hub: the desktop's lower edge
// with the pills along the top, and under it one question and its button.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

class SetupWindow : Window
{
    static readonly FontFamily Display = new FontFamily("Bahnschrift, Segoe UI");
    readonly TextBlock title, text, problem;
    readonly CheckBox choice;
    readonly Button main, other;
    readonly StackPanel body = new StackPanel { Margin = new Thickness(28, 22, 28, 24) };
    readonly Border stage;
    bool busy;

    // "there" is the version that is installed already, if any
    public static SetupWindow ToInstall(Version there, Version own, bool withWindows, IEnumerable<byte[]> pills)
    {
        bool update = there != null && there < own;
        return new SetupWindow(there == null ? "Install Pill Hub" : update ? "Update Pill Hub to " + own : "Install Pill Hub again",
            there == null ? "Small, light pills for your Windows taskbar. Switch on the ones you like, drag them into place and lock them there."
                : "You have version " + there + ". Your pills, settings and history stay as they are.",
            "Start with Windows", "Your pills are there when you sign in. You can change it later in Hub settings.", withWindows,
            there == null ? "Install" : update ? "Update" : "Install again", null, pills);
    }

    public static SetupWindow ToRemove(IEnumerable<byte[]> pills)
    {
        return new SetupWindow("Remove Pill Hub?", "Your pills close, and the programs are deleted from this PC. If you install Pill Hub again, your settings and history are back.",
            "Delete my settings and history too", "They cannot be brought back. What PhoneSend and Interlude keep elsewhere on this PC stays.", false, "Remove", "Cancel", pills);
    }

    public SetupWindow(string heading, string words, string option, string help, bool chosen, string action, string way, IEnumerable<byte[]> pills)
    {
        var theme = (ResourceDictionary)System.Windows.Markup.XamlReader.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"));
        Look.Put(theme);
        Resources = theme;
        Title = heading;
        Width = 580;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Page");
        SetResourceReference(ForegroundProperty, "Ink");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("hub.ico"))
            Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 72, GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), ResizeBorderThickness = new Thickness(0), UseAeroCaptionButtons = false });

        // ---- the desktop's lower edge ----
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var data in pills)
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.StreamSource = new MemoryStream(data);
            picture.EndInit();
            var image = new Image { Source = picture, Height = 34, Margin = new Thickness(8, 0, 8, 0) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            bar.Children.Add(image);
        }
        var strip = new Border { Height = 48, VerticalAlignment = VerticalAlignment.Bottom, Background = new SolidColorBrush(Color.FromArgb(0xB4, 0, 0, 0)), Child = new Viewbox { Child = bar, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(12, 0, 12, 0) } };
        var close = new Button { Content = "\uE8BB", Style = (Style)theme["Caption"], Tag = "close", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, IsCancel = true };
        close.Click += delegate { Close(); };
        AutomationProperties.SetName(close, "Close");
        WindowChrome.SetIsHitTestVisibleInChrome(close, true);
        var over = new Grid();
        over.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0xB0, 0, 0, 0), Color.FromArgb(0x40, 0, 0, 0), 90) });
        over.Children.Add(new TextBlock { Text = "Pill Hub", FontSize = 22, Foreground = Brushes.White, FontFamily = Display, FontWeight = FontWeights.SemiBold, Margin = new Thickness(28, 15, 0, 0) });
        over.Children.Add(strip);
        over.Children.Add(close);

        // ---- the question ----
        title = new TextBlock { Text = heading, FontSize = 26, FontFamily = Display, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        text = new TextBlock { Text = words, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 21, Margin = new Thickness(0, 8, 0, 0) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        problem = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 21, Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Collapsed };
        problem.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
        AutomationProperties.SetLiveSetting(problem, AutomationLiveSetting.Assertive);
        choice = new CheckBox { Style = (Style)theme["Switch"], IsChecked = chosen, Margin = new Thickness(24, 0, 0, 0) };
        AutomationProperties.SetName(choice, option ?? "");
        var said = new StackPanel();
        said.Children.Add(new TextBlock { Text = option, FontSize = 14 });
        var more = new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        more.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        said.Children.Add(more);
        var row = new DockPanel { Margin = new Thickness(0, 22, 0, 0), Visibility = option == null ? Visibility.Collapsed : Visibility.Visible };
        DockPanel.SetDock(choice, Dock.Right);
        row.Children.Add(choice);
        row.Children.Add(said);
        main = new Button { Content = action, Style = (Style)theme["Main"], FontSize = 14, Padding = new Thickness(26, 8, 26, 9), IsDefault = true };
        main.Click += delegate { if (Asked != null) Asked(choice.IsChecked == true); };
        other = new Button { Content = way, Style = (Style)theme["Plain"], FontSize = 14, Padding = new Thickness(20, 8, 20, 9), Margin = new Thickness(0, 0, 10, 0), Visibility = way == null ? Visibility.Collapsed : Visibility.Visible };
        other.Click += delegate { Close(); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 26, 0, 0) };
        buttons.Children.Add(other);
        buttons.Children.Add(main);
        foreach (var part in new UIElement[] { title, text, row, problem, buttons }) body.Children.Add(part);

        var all = new DockPanel();
        stage = new Border { Height = 120, Child = over, Background = Look.Wallpaper() ?? SystemColors.DesktopBrush };
        DockPanel.SetDock(stage, Dock.Top);
        all.Children.Add(stage);
        all.Children.Add(body);
        Content = all;
        Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) { e.Cancel = busy; }; // half an installation helps nobody
        Loaded += delegate { main.Focus(); };
    }

    public event Action<bool> Asked;

    // does the work beside the window, so that it stays alive meanwhile
    public void Work(string label, Action<Action<int>> work, Action done)
    {
        object before = main.Content;
        busy = true;
        main.IsEnabled = other.IsEnabled = choice.IsEnabled = false;
        main.Content = label;
        problem.Visibility = Visibility.Collapsed;
        var worker = new Thread(delegate()
        {
            string wrong = null;
            try { work(delegate(int part) { Dispatcher.BeginInvoke(new Action(delegate { if (busy) main.Content = label + ", " + part + "%"; })); }); }
            catch (HubException e) { wrong = Installed.Words(e); }
            catch (IOException e) { wrong = Installed.Words(e); }
            catch (UnauthorizedAccessException e) { wrong = Installed.Words(e); }
            Dispatcher.BeginInvoke(new Action(delegate
            {
                busy = false;
                main.IsEnabled = other.IsEnabled = choice.IsEnabled = true;
                main.Content = before;
                if (wrong == null) { done(); return; }
                problem.Text = wrong;
                problem.Visibility = Visibility.Visible;
            }));
        });
        worker.SetApartmentState(ApartmentState.STA); // shortcuts are shell objects
        worker.IsBackground = true;
        worker.Start();
    }

    // the last thing it says
    public void Finish(string heading, string words)
    {
        title.Text = Title = heading;
        text.Text = words;
        body.Children[2].Visibility = other.Visibility = Visibility.Collapsed;
        main.Content = "Close";
        Asked = delegate { Close(); };
    }
}
