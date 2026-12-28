using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace UtilityFinder.Launcher;

public partial class MainWindow : Window
{
    private readonly Settings _settings = Settings.Load();
    private Paths _paths = null!;
    private ServerRunner _runner = null!;
    private CancellationTokenSource? _cts;
    private bool _playing;
    private readonly SpeedMeter _speed = new();

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => UseDarkTitleBar();
        Closing += (_, _) => { _cts?.Cancel(); _runner?.Stop(); };

        foreach (var map in Installer.Maps)
        {
            var chip = new RadioButton
            {
                Content = map.Replace("de_", ""),
                Tag = map,
                GroupName = "maps",
                Style = (Style)FindResource("Chip"),
                IsChecked = map == _settings.Map,
                ToolTip = map,
            };
            chip.Checked += (_, _) => { _settings.Map = map; _settings.Save(); };
            MapChips.Children.Add(chip);
        }
        UpdateToggle.IsChecked = _settings.UpdateOnPlay;
        FriendsToggle.IsChecked = _settings.AllowFriends;
        ConsoleToggle.IsChecked = _settings.ShowServerConsole;
        InternetToggle.IsChecked = _settings.AllowInternet;

        SetRoot(_settings.InstallRoot ?? SuggestRoot());
        if (_paths.ServerInstalled)
        {
            Legacy.MigrateInstall(_paths, Log);
            if (!_paths.FullyInstalled && Directory.Exists(Paths.BundledPluginDir))
                try { new Installer(_paths, _settings, MakeProgress(), Log).InstallPlugin(); } catch (Exception ex) { Log("ERROR: " + ex.Message); }
        }
        RefreshState();
        Loaded += (_, _) => DevScreenshot();
    }

    /// <summary>Developer aid: UtilityFinder.exe --shot out.png [--demo] renders the window to a PNG and exits.</summary>
    private async void DevScreenshot()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--shot");
        if (i < 0 || i + 1 >= args.Length) return;
        if (args.Contains("--internet")) // the panel and the line for friends, with made-up values that aren't saved
        {
            (_settings.AllowInternet, _settings.ServerPassword) = (true, "k7mpx4wdra");
            InternetToggle.IsChecked = true;
            ShowInternet();
            FriendPanel.Visibility = Visibility.Visible;
            FriendText.Text = FriendHelp;
            FriendBox.Text = "password k7mpx4wdra; connect [A:1:553745425:53251]";
        }
        if (args.Contains("--demo"))
        {
            ProgressPanel.Visibility = Visibility.Visible;
            InstallButton.Visibility = Visibility.Collapsed;
            StopButton.Visibility = Visibility.Visible;
            StopButton.Content = "Cancel";
            StatusText.Text = "Working…";
            StatusDot.Fill = Res("Accent");
            const long total = 34_359_738_368;
            for (int k = 0; k <= 6; k++)
            {
                ShowProgress(new StepProgress("Downloading the CS2 server", new Transfer(0.1 + k * 0.01, (long)(total * (0.1 + k * 0.01)), total, "downloading")));
                await Task.Delay(400);
            }
        }
        await Task.Delay(300);
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        var root = (FrameworkElement)Content;
        double w = root.ActualWidth + root.Margin.Left + root.Margin.Right, h = root.ActualHeight + root.Margin.Top + root.Margin.Bottom;
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)(w * dpi.DpiScaleX), (int)(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None }, null,
                new Rect(root.Margin.Left, root.Margin.Top, root.ActualWidth, root.ActualHeight));
        }
        bmp.Render(dv);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using (var f = File.Create(args[i + 1])) enc.Save(f);
        Close();
    }

    // ------------------------------------------------------------ look

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private void UseDarkTitleBar()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int on = 1;
        DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
    }

    private Brush Res(string key) => (Brush)FindResource(key);

    // ------------------------------------------------------------ state

    private static string SuggestRoot()
    {
        var best = DriveInfo.GetDrives()
            .Where(d => d is { DriveType: DriveType.Fixed, IsReady: true })
            .OrderByDescending(d => d.AvailableFreeSpace)
            .FirstOrDefault();
        return Path.Combine(best?.RootDirectory.FullName ?? "C:\\", "UtilityFinder");
    }

    private void SetRoot(string root)
    {
        _paths = new Paths(root) { ExistingSteamCmd = _settings.SteamCmdPath };
        _runner = new ServerRunner(_paths, _settings, Log);
        FolderText.Text = root;
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!);
            SpaceText.Text = $"{SpeedMeter.Size(drive.AvailableFreeSpace)} free on {drive.Name.TrimEnd('\\')}" +
                             (_paths.ServerInstalled ? "" : $" · the server needs about {Installer.RequiredBytes >> 30} GB");
        }
        catch
        {
            SpaceText.Text = "";
        }
    }

    private void RefreshState()
    {
        bool installed = _paths.FullyInstalled;
        bool running = _runner.IsRunning;
        bool busy = _cts is not null;

        InstallButton.Visibility = installed || busy ? Visibility.Collapsed : Visibility.Visible;
        PlayButton.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        PlayButton.IsEnabled = installed && !busy && !running;
        InstallButton.IsEnabled = !busy;
        StopButton.Visibility = busy || running ? Visibility.Visible : Visibility.Collapsed;
        StopButton.Content = busy ? "Cancel" : "Stop server";
        ConnectButton.Visibility = running && !busy ? Visibility.Visible : Visibility.Collapsed;
        ChangeFolderButton.IsEnabled = !installed && !busy;
        UpdateButton.IsEnabled = installed && !busy && !running;
        UninstallButton.IsEnabled = installed && !busy && !running;
        foreach (UIElement chip in MapChips.Children) chip.IsEnabled = !running && !busy;
        ProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        FriendPanel.Visibility = running && !busy && _internetServer ? Visibility.Visible : Visibility.Collapsed;
        ShowInternet();

        (string pill, string dot) = busy ? ("Working…", "Accent")
            : running ? ("Server running", "Good")
            : installed ? ("Ready", "Good")
            : ("Not installed", "Muted");
        StatusText.Text = pill;
        StatusDot.Fill = Res(dot);

        (HeroTitle.Text, HeroText.Text) = busy && !_playing ? ("Working…", "This window can stay open in the background.")
            : running ? ("Server running", $"CS2 should join on its own. If it doesn't, click Connect again, or open the CS2 console and type: {_runner.ConnectCommand}. Closing CS2 stops the server.")
            : installed ? ("Ready to play", "Starts the server in the background and opens CS2 already connected.")
            : ("Install UtilityFinder", "Downloads the CS2 dedicated server from Valve (about 60 GB) plus the plugin loaders, and sets everything up. Your normal CS2 install is not touched.");
    }

    private void Log(string line)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Log(line)); return; }
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
        LogBox.ScrollToEnd();
    }

    // ------------------------------------------------------------ progress

    private Progress<StepProgress> MakeProgress() => new(ShowProgress);

    private void ShowProgress(StepProgress p)
    {
        var t = p.Transfer;
        StepText.Text = t.Phase is { Length: > 0 } phase && !p.Step.Contains(phase, StringComparison.OrdinalIgnoreCase)
            ? $"{p.Step} — {phase}"
            : p.Step;
        Bar.Value = t.Fraction;
        PercentText.Text = t.Fraction > 0 ? $"{t.Fraction:P0}" : "";

        if (t.Done is { } done)
        {
            _speed.Add(p.Step + t.Phase, done, t.Total);
            var parts = new List<string>
            {
                t.Total is { } total ? $"{SpeedMeter.Size(done)} of {SpeedMeter.Size(total)}" : SpeedMeter.Size(done),
            };
            if (_speed.BytesPerSecond is { } bps && bps > 0) parts.Add($"{SpeedMeter.Size(bps)}/s");
            if (_speed.TimeLeft(done, t.Total) is { } left) parts.Add(SpeedMeter.Duration(left));
            else if (t.Total is not null) parts.Add("estimating time…");
            DetailText.Text = string.Join("  ·  ", parts);
        }
        else
        {
            _speed.Reset();
            DetailText.Text = t.Fraction > 0 ? "" : "Working…";
        }
    }

    private async Task RunBusyAsync(Func<CancellationToken, Task> work)
    {
        var cts = new CancellationTokenSource();
        _cts = cts;
        _speed.Reset();
        StepText.Text = "Starting…";
        DetailText.Text = "";
        Bar.Value = 0;
        PercentText.Text = "";
        RefreshState();
        try
        {
            await work(cts.Token);
        }
        catch (OperationCanceledException)
        {
            Log("Cancelled.");
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex.Message);
            MessageBox.Show(this, ex.Message, "UtilityFinder", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            cts.Dispose();
            if (_cts == cts) _cts = null;
            _playing = false;
            RefreshState();
        }
    }

    // ------------------------------------------------------------ actions

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        _settings.InstallRoot = _paths.Root;
        _settings.Save();
        await RunBusyAsync(ct => new Installer(_paths, _settings, MakeProgress(), Log).InstallAllAsync(ct));
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        await RunBusyAsync(async ct =>
        {
            var inst = new Installer(_paths, _settings, MakeProgress(), Log);
            var progress = MakeProgress();
            await SteamCmd.UpdateServerAsync(_paths, validate: true,
                new SyncProgress<Transfer>(t => ((IProgress<StepProgress>)progress).Report(new StepProgress("Verifying the CS2 server", t))), Log, ct);
            await inst.UpdateModsAsync(force: true, ct);
            inst.InstallPlugin();
            inst.PrepareServerFiles();
            await inst.UpdateMapDataAsync(ct);
            Log("Everything is up to date.");
        });
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (ServerRunner.PortInUse(_settings.Port) &&
            MessageBox.Show(this, $"Port {_settings.Port} is already in use — another server may be running. Start anyway?",
                "UtilityFinder", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        if (_settings.AllowFriends &&
            MessageBox.Show(this, "To let friends join, Windows Firewall needs a rule for the server port. Add it now? (Windows will ask for permission.)",
                "UtilityFinder", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            Log(ServerRunner.AddFirewallRule(_settings.Port) ? "Firewall rule added." : "Firewall rule was not added.");

        _playing = true;
        await RunBusyAsync(async ct =>
        {
            var progress = MakeProgress();
            await new Installer(_paths, _settings, progress, Log).PrepareForPlayAsync(ct);
            ShowProgress(new StepProgress($"Starting the server on {_settings.Map}", new Transfer(0)));
            _internetServer = _settings.AllowInternet;
            _runner.Start();
            await _runner.WaitUntilReadyAsync(TimeSpan.FromMinutes(3), ct);
            Log("Server is up. Launching CS2…");
            _runner.LaunchGameAndConnect();
            _cts = null; // playing: not "busy" any more
            RefreshState();
            if (_internetServer) _ = ShowFriendLineAsync();
            if (await _runner.WaitForPlayerAsync(CancellationToken.None))
                Log("You're connected. Have fun!");
            else if (_runner.IsRunning)
                Log($"CS2 did not join on its own. Click Connect again, or type in the CS2 console: {_runner.ConnectCommand}");
            await _runner.WaitForClientExitAsync(CancellationToken.None);
            _runner.Stop();
            Log("CS2 closed — server stopped.");
        });
    }

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        _runner.ConnectRunningGame();
        Clipboard.SetText(_runner.ConnectCommand);
        Log($"Asked CS2 to connect. The console command is also on your clipboard: {_runner.ConnectCommand}");
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        _runner.Stop();
        RefreshState();
    }

    private void Options_Changed(object sender, RoutedEventArgs e)
    {
        _settings.UpdateOnPlay = UpdateToggle.IsChecked == true;
        _settings.AllowFriends = FriendsToggle.IsChecked == true;
        _settings.ShowServerConsole = ConsoleToggle.IsChecked == true;
        _settings.AllowInternet = InternetToggle.IsChecked == true;
        if (_settings is { AllowInternet: true, ServerPassword.Length: 0 }) _settings.ServerPassword = Settings.NewPassword();
        _settings.Save();
        ShowInternet();
    }

    // ------------------------------------------------------------ friends over the internet

    private const string FriendHelp = "For your friends on the internet: they paste this into the CS2 console (Settings → Game → Enable Developer Console, then the key left of 1).";
    private bool _internetServer; // the running server was started for friends on the internet

    private void ShowInternet()
    {
        InternetPanel.Visibility = _settings.AllowInternet ? Visibility.Visible : Visibility.Collapsed;
        PasswordText.Text = $"Password: {_settings.ServerPassword}";
        InternetToggle.IsEnabled = NewPasswordButton.IsEnabled = !_runner.IsRunning && _cts is null; // what the server was started with counts
    }

    private void NewPassword_Click(object sender, RoutedEventArgs e)
    {
        _settings.ServerPassword = Settings.NewPassword();
        _settings.Save();
        ShowInternet();
    }

    private void FriendCopy_Click(object sender, RoutedEventArgs e) => Clipboard.SetText(FriendBox.Text);

    /// <summary>Steam gives the server its address a few seconds after the start.</summary>
    private async Task ShowFriendLineAsync()
    {
        FriendText.Text = "Waiting for Steam to give the server an address for your friends…";
        FriendBox.Text = "";
        FriendCopyButton.IsEnabled = false;
        for (int i = 0; i < 30 && _runner.IsRunning; i++)
        {
            if (await _runner.FriendCommandAsync(CancellationToken.None) is { } line)
            {
                FriendBox.Text = line;
                FriendCopyButton.IsEnabled = true;
                FriendText.Text = FriendHelp;
                return;
            }
            await Task.Delay(2000);
        }
        if (_runner.IsRunning) FriendText.Text = "Steam has given the server no address, so friends on the internet can't join. Stop the server and start it again.";
    }

    private void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Where should UtilityFinder install the CS2 server? (about 60 GB)" };
        if (dlg.ShowDialog(this) != true) return;
        var root = dlg.FolderName.EndsWith("UtilityFinder", StringComparison.OrdinalIgnoreCase)
            ? dlg.FolderName
            : Path.Combine(dlg.FolderName, "UtilityFinder");
        SetRoot(root);
        RefreshState();
    }

    private void Guides_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_paths.AnnotationsDir);
        System.Diagnostics.Process.Start("explorer.exe", $"\"{_paths.AnnotationsDir}\"");
    }

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(_runner.ReadLatestLog());
        Log("Server log copied to the clipboard.");
    }

    private void Details_Click(object sender, RoutedEventArgs e)
    {
        bool show = LogBox.Visibility != Visibility.Visible;
        LogBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        DetailsButton.Content = show ? "Hide details" : "Show details";
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            $"Delete UtilityFinder and the CS2 server in {_paths.Root}?\n\n" +
            "Yes — delete, but keep my saved lineups and guides (copied to Documents\\UtilityFinder-guides)\n" +
            "No — delete everything",
            "Uninstall UtilityFinder", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Cancel) return;
        try
        {
            var kept = new Installer(_paths, _settings, MakeProgress(), Log).Uninstall(keepGuides: answer == MessageBoxResult.Yes);
            Log(kept is null ? "Uninstalled." : $"Uninstalled. Your lineups and guides are in {kept}.");
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex.Message);
        }
        SetRoot(SuggestRoot());
        RefreshState();
    }
}
