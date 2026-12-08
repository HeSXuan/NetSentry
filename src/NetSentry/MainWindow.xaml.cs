using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Shell;
using NetSentry.Core.Services;
using NetSentry.ViewModels;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace NetSentry;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly bool _startHidden;
    private WinForms.NotifyIcon? _trayIcon;
    private WinForms.ToolStripMenuItem? _monitorMenuItem;
    private WinForms.ToolStripMenuItem? _statusMenuItem;
    private Drawing.Icon? _trayDrawingIcon;
    private bool _allowClose;
    private bool _trayInitialized;
    private bool _initialized;

    public MainWindow(bool startHidden = false)
    {
        InitializeComponent();
        _startHidden = startHidden;
        if (startHidden)
        {
            Opacity = 0;
            ShowInTaskbar = false;
            WindowState = WindowState.Minimized;
        }

        FitToWorkArea();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
        Loaded += OnLoaded;
    }

    private void FitToWorkArea()
    {
        try
        {
            // WinForms reports physical pixels for this DPI-aware process, while
            // WPF sizes the window in device-independent units. Convert explicitly
            // so the window also fits 125%/150% scaled laptop displays.
            var screen = WinForms.Screen.PrimaryScreen?.WorkingArea;
            var dpi = GetDpiForSystem();
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            if (screen is { Width: > 0, Height: > 0 })
            {
                var availableWidth = screen.Value.Width / scale;
                var availableHeight = screen.Value.Height / scale;
                Width = Math.Min(1280, Math.Max(1040, availableWidth - 32));
                Height = Math.Min(820, Math.Max(620, availableHeight - 32));
                StartupTrace.Write($"FitToWorkArea dpi={dpi} px={screen.Value.Width}x{screen.Value.Height} dip={availableWidth:0}x{availableHeight:0} window={Width:0}x{Height:0}");
                return;
            }
        }
        catch (Exception ex)
        {
            StartupTrace.Write("FitToWorkArea failed: " + ex.Message);
        }

        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(1280, Math.Max(1040, workArea.Width - 40));
        Height = Math.Min(820, Math.Max(620, workArea.Height - 40));
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        StartupTrace.Write("MainWindow.Loaded enter");
        _viewModel.NotificationRequested += OnNotificationRequested;
        InitializeTray();
        StartupTrace.Write("MainWindow tray initialized");

        try
        {
            await _viewModel.InitializeAsync();
            StartupTrace.Write("MainWindow initialization complete");
        }
        catch (Exception ex)
        {
            AppPaths.LogError("MainWindow.Initialize", ex);
            MessageBox.Show("初始化监测服务时遇到问题：" + ex.Message, "网络哨兵",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        if (!_startHidden && _viewModel.ShouldAskBackgroundGuard)
        {
            var result = MessageBox.Show(
                "是否启用后台守护？\n\n" +
                "会创建一个仅当前用户登录时运行的计划任务：\n" +
                "• 登录后自动启动到托盘\n" +
                "• 异常退出后自动重启\n\n" +
                "不会请求管理员权限，可随时在设置中关闭。",
                "网络哨兵 · 后台守护",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            await _viewModel.CompleteBackgroundGuardPromptAsync(result == MessageBoxResult.Yes);
        }

        if (_startHidden)
        {
            Hide();
            ShowInTaskbar = false;
            Opacity = 1;
            ShowBalloon("网络哨兵正在后台监测", "双击托盘图标可打开主界面。独立监测线程已启动。",
                WinForms.ToolTipIcon.Info);
        }
    }

    private void InitializeTray()
    {
        try
        {
            _trayDrawingIcon = LoadTrayIcon();
            _trayIcon = new WinForms.NotifyIcon
            {
                Icon = _trayDrawingIcon,
                Visible = true,
                Text = "网络哨兵 · 只读网络监测"
            };

            var menu = new WinForms.ContextMenuStrip
            {
                ShowImageMargin = false,
                BackColor = Drawing.Color.FromArgb(16, 24, 41),
                ForeColor = Drawing.Color.FromArgb(242, 246, 255),
                Renderer = new WinForms.ToolStripProfessionalRenderer(new DarkMenuColorTable())
            };

            _statusMenuItem = new WinForms.ToolStripMenuItem("状态：读取中") { Enabled = false };
            var showItem = new WinForms.ToolStripMenuItem("显示主界面");
            showItem.Click += (_, _) => ShowFromTray();

            var refreshItem = new WinForms.ToolStripMenuItem("立即刷新");
            refreshItem.Click += (_, _) =>
            {
                _ = _viewModel.RefreshAsync();
                ShowBalloon("网络哨兵", "已开始一次只读网络扫描。", WinForms.ToolTipIcon.Info);
            };

            _monitorMenuItem = new WinForms.ToolStripMenuItem("暂停监测");
            _monitorMenuItem.Click += (_, _) => _viewModel.SetMonitoring(!_viewModel.IsMonitoring);

            var exitItem = new WinForms.ToolStripMenuItem("退出");
            exitItem.Click += (_, _) => ExitFromTray();

            menu.Items.Add(_statusMenuItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add(showItem);
            menu.Items.Add(refreshItem);
            menu.Items.Add(_monitorMenuItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add(exitItem);

            menu.Opening += (_, _) => UpdateTrayMenu();
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.DoubleClick += (_, _) => ShowFromTray();
            _trayIcon.BalloonTipClicked += (_, _) => ShowFromTray();
            _trayInitialized = true;
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Tray.Initialize", ex);
        }
    }

    private static Drawing.Icon LoadTrayIcon()
    {
        try
        {
            var resource = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/app.ico"));
            if (resource?.Stream is not null)
            {
                return new Drawing.Icon(resource.Stream);
            }
        }
        catch
        {
            // Fall back to a system icon below.
        }

        return Drawing.SystemIcons.Application;
    }

    private void UpdateTrayMenu()
    {
        if (_statusMenuItem is not null)
        {
            _statusMenuItem.Text = _viewModel.IsMonitoring ? "状态：实时监测中" : "状态：监测已暂停";
        }

        if (_monitorMenuItem is not null)
        {
            _monitorMenuItem.Text = _viewModel.IsMonitoring ? "暂停监测" : "开始监测";
        }
    }

    private void OnNotificationRequested(string title, string message)
    {
        Dispatcher.BeginInvoke(() => ShowBalloon(title, message, WinForms.ToolTipIcon.Warning));
    }

    private void ShowBalloon(string title, string message, WinForms.ToolTipIcon icon)
    {
        if (_trayIcon is null || !_trayInitialized)
        {
            return;
        }

        try
        {
            _trayIcon.ShowBalloonTip(3500, title, message, icon);
        }
        catch
        {
            // Balloon notifications can be disabled by the OS.
        }
    }

    private void ShowFromTray()
    {
        ShowInTaskbar = true;
        Opacity = 1;
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void ExitFromTray()
    {
        _allowClose = true;
        Close();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (WindowState == WindowState.Maximized)
        {
            var mousePosition = e.GetPosition(this);
            var ratio = mousePosition.X / Math.Max(1, ActualWidth);
            WindowState = WindowState.Normal;
            Left = mousePosition.X + Left - ActualWidth * ratio;
            Top = Math.Max(0, mousePosition.Y + Top - 24);
        }

        try
        {
            DragMove();
        }
        catch
        {
            // DragMove can throw when the mouse is released early.
        }
    }

    private void ToggleMaximize()
    {
        if (WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(this);
        }
        else
        {
            SystemCommands.MaximizeWindow(this);
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (MaximizeGlyph is not null && RestoreGlyph is not null)
        {
            var maximized = WindowState == WindowState.Maximized;
            MaximizeGlyph.Visibility = maximized ? Visibility.Collapsed : Visibility.Visible;
            RestoreGlyph.Visibility = maximized ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        StartupTrace.Write($"MainWindow.Closing minimizeToTray={_viewModel.MinimizeToTray} allowClose={_allowClose}");
        if (!_allowClose && _viewModel.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
            ShowBalloon("网络哨兵仍在运行", "监测服务已转入后台，双击托盘图标可重新打开。", WinForms.ToolTipIcon.Info);
            return;
        }

        _allowClose = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        StartupTrace.Write("MainWindow.Closed");
        _viewModel.NotificationRequested -= OnNotificationRequested;
        _viewModel.Dispose();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _trayDrawingIcon?.Dispose();
        _trayDrawingIcon = null;

        base.OnClosed(e);
        if (!App.IsExiting)
        {
            App.ExitApplication();
        }
    }

    private sealed class DarkMenuColorTable : WinForms.ProfessionalColorTable
    {
        public override Drawing.Color ToolStripDropDownBackground => Drawing.Color.FromArgb(16, 24, 41);
        public override Drawing.Color ImageMarginGradientBegin => Drawing.Color.FromArgb(16, 24, 41);
        public override Drawing.Color ImageMarginGradientMiddle => Drawing.Color.FromArgb(16, 24, 41);
        public override Drawing.Color ImageMarginGradientEnd => Drawing.Color.FromArgb(16, 24, 41);
        public override Drawing.Color MenuBorder => Drawing.Color.FromArgb(35, 48, 74);
        public override Drawing.Color MenuItemBorder => Drawing.Color.FromArgb(35, 48, 74);
        public override Drawing.Color MenuItemSelected => Drawing.Color.FromArgb(27, 39, 64);
        public override Drawing.Color SeparatorDark => Drawing.Color.FromArgb(35, 48, 74);
        public override Drawing.Color SeparatorLight => Drawing.Color.FromArgb(35, 48, 74);
    }
}
