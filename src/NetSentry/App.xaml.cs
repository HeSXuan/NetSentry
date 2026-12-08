using System.Threading;
using System.Windows;
using System.Windows.Threading;
using NetSentry.Core.Services;

namespace NetSentry;

public partial class App : Application
{
    private Mutex? _instanceMutex;
    private bool _ownsMutex;
    private DateTime _lastErrorDialog = DateTime.MinValue;

    public static bool IsExiting { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        StartupTrace.Write("App.OnStartup enter");
        BindingTrace.StartIfRequested();
        base.OnStartup(e);

        var startHidden = e.Args.Any(arg =>
            string.Equals(arg, "--background", StringComparison.OrdinalIgnoreCase));
        _instanceMutex = new Mutex(true, @"Local\NetSentry.SingleInstance.7A3E2D10", out _ownsMutex);
        StartupTrace.Write($"mutex acquired={_ownsMutex} background={startHidden}");
        if (!_ownsMutex)
        {
            if (!startHidden)
            {
                MessageBox.Show("网络哨兵已经在后台运行，请从任务栏通知区域打开。", "网络哨兵",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }

            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                AppPaths.LogError("AppDomain", exception);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppPaths.LogError("Task", args.Exception);
            args.SetObserved();
        };

        StartupTrace.Write("creating MainWindow");
        var window = new MainWindow(startHidden);
        StartupTrace.Write("showing MainWindow");
        MainWindow = window;
        try
        {
            window.Show();
            StartupTrace.Write("MainWindow shown");
        }
        catch (Exception ex)
        {
            StartupTrace.Write("Show failed: " + ex);
            AppPaths.LogError("App.Show", ex);
            MessageBox.Show("窗口初始化失败：\n\n" + ex, "网络哨兵", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppPaths.LogError("Dispatcher", e.Exception);
        e.Handled = true;

        // A broken layout can raise the same exception on every measure pass.
        // Throttle the dialog so it cannot flood the desktop with message boxes.
        if (DateTime.Now - _lastErrorDialog < TimeSpan.FromSeconds(20))
        {
            return;
        }

        _lastErrorDialog = DateTime.Now;
        MessageBox.Show(
            "程序遇到一个未预期的问题，但监测服务仍会尽量保持运行。\n\n" +
            e.Exception.Message + "\n\n详细信息已写入日志。",
            "网络哨兵",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    public static void ExitApplication()
    {
        IsExiting = true;
        if (Current is App app)
        {
            app.Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        StartupTrace.Write($"App.OnExit code={e.ApplicationExitCode}");
        if (_ownsMutex)
        {
            try
            {
                _instanceMutex?.ReleaseMutex();
            }
            catch
            {
                // Ignore mutex release failures during shutdown.
            }
        }

        _instanceMutex?.Dispose();
        base.OnExit(e);
    }
}
