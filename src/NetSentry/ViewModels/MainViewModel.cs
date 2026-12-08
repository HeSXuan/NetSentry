using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using NetSentry.Commands;
using NetSentry.Core.Models;
using NetSentry.Core.Services;
using NetSentry.Models;
using NetSentry.Ui;

namespace NetSentry.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly BackgroundMonitoringService _engine;
    private readonly BackgroundGuardService _guardService = new();
    private readonly PublicEgressService _egressService = new();
    private readonly PingService _pingService = new();
    private readonly LanScanService _lanScanService = new();
    private readonly SettingsStore _settingsStore = new();
    private readonly HistoryStore _historyStore = new();
    private readonly ICollectionView _connectionsView;
    private readonly ICollectionView _historyView;

    private AppSettings _settings;
    private MonitoringSnapshot? _snapshot;
    private PublicEgressInfo? _egress;
    private MonitorEngineStatus _engineStatus = new(false, true, false, 3, 0, 0, 0, null, null, 0, null);
    private BackgroundGuardStatus _guardStatus = new(false, "后台守护未启用。", BackgroundGuardService.TaskName);
    private bool _backgroundGuardBusy;
    private bool _pauseAfterFirstScan;
    private CancellationTokenSource? _pingCancellation;
    private CancellationTokenSource? _lanCancellation;
    private bool _isPinging;
    private bool _isLanScanning;
    private string _pingHost = "223.5.5.5";
    private string _pingStatusText = "等待测试";
    private string _pingSummaryText = "输入域名或 IP，测试连通性和延迟";
    private string _pingSentText = "0";
    private string _pingReceivedText = "0";
    private string _pingLossText = "—";
    private string _pingAverageText = "—";
    private string _pingMinText = "—";
    private string _pingMaxText = "—";
    private string _pingCountText = "4";
    private string _pingPacketSizeText = "32";
    private string _pingTtlText = "128";
    private bool _pingResolveHostName;
    private bool _pingContinuous;
    private string _pingResolvedHostText = string.Empty;
    private int _pingSentCount;
    private int _pingReceivedCount;
    private LanSubnetInfo? _selectedSubnet;
    private string _lanStatusText = "选择网段后开始扫描";
    private string _lanSummaryText = "只扫描私有 IPv4 网段，最多 254 个地址";
    private string _lanProgressText = "0 / 0";
    private int _lanProgressValue;
    private string _lanScannedText = "0";
    private string _lanOnlineText = "0";
    private string _lanArpOnlyText = "0";
    private string _lanDurationText = "—";
    private Dictionary<string, DetectionFinding> _knownFindings = new(StringComparer.Ordinal);
    private HashSet<string> _knownFindingCodes = new(StringComparer.Ordinal);
    private string _connectionSignature = string.Empty;
    private string _lastRiskKey = "safe";
    private string _lastRiskTitle = string.Empty;
    private DateTime _lastEgressAttempt = DateTime.MinValue;
    private bool _isRefreshing;
    private bool _isEgressBusy;
    private bool _isLoading = true;
    private bool _isMonitoring;
    private bool _baselineCaptured;
    private bool _suppressSettingsSave;
    private bool _disposed;
    private string _currentPage = "Dashboard";
    private string _lastUpdatedText = "等待首次扫描";
    private string _connectionSearch = string.Empty;
    private string _connectionStateFilter = "全部状态";
    private bool _onlySuspiciousConnections;
    private string _historyFilter = "全部级别";

    public MainViewModel()
    {
        _settings = _settingsStore.Load();
        _engine = new BackgroundMonitoringService(new NetworkMonitorService());
        _engine.SnapshotAvailable += OnEngineSnapshot;
        _engine.StatusChanged += OnEngineStatusChanged;
        _engine.ScanFailed += OnEngineScanFailed;

        History = new ObservableCollection<HistoryEvent>(_historyStore.LoadRecent(300));
        RecentEvents = new ObservableCollection<HistoryEvent>(History.Take(5));
        Findings = new ObservableCollection<DetectionFinding>();
        OverviewFindings = new ObservableCollection<DetectionFinding>();
        Adapters = new ObservableCollection<NetworkAdapterInfo>();
        VpnAdapters = new ObservableCollection<NetworkAdapterInfo>();
        Routes = new ObservableCollection<RouteInfo>();
        DnsServers = new ObservableCollection<DnsServerInfo>();
        ProxyClients = new ObservableCollection<ProxyClientInfo>();
        OverviewClients = new ObservableCollection<ProxyClientInfo>();
        ProxyListeners = new ObservableCollection<TcpConnectionInfo>();
        Connections = new ObservableCollection<TcpConnectionInfo>();
        DownloadSeries = new ObservableCollection<double>();
        UploadSeries = new ObservableCollection<double>();
        PingReplies = new ObservableCollection<PingReplyInfo>();
        LanSubnets = new ObservableCollection<LanSubnetInfo>();
        LanHosts = new ObservableCollection<LanHostInfo>();
        ConnectionSlices = new ObservableCollection<ChartSlice>();
        TopProcessBars = new ObservableCollection<ProcessBar>();

        _connectionsView = CollectionViewSource.GetDefaultView(Connections);
        _connectionsView.Filter = FilterConnection;
        _historyView = CollectionViewSource.GetDefaultView(History);
        _historyView.Filter = FilterHistory;

        RefreshOptions = new[] { 2, 3, 5, 10, 30 };
        EgressIntervalOptions = new[] { 5, 10, 15, 30, 60 };
        ConnectionStateOptions = new[] { "全部状态", "已建立", "监听中", "其他" };
        HistoryLevelOptions = new[] { "全部级别", "高 / 严重", "中", "低 / 提示" };

        NavigateCommand = new RelayCommand(parameter => Navigate(parameter as string ?? "Dashboard"));
        ToggleMonitoringCommand = new RelayCommand(_ => SetMonitoring(!IsMonitoring));
        RefreshCommand = new RelayCommand(_ => _ = RefreshAsync(), _ => !IsRefreshing);
        CheckEgressCommand = new RelayCommand(_ => _ = CheckEgressAsync(false), _ => !IsEgressBusy);
        ExportConnectionsCommand = new RelayCommand(_ => ExportConnections());
        ExportReportCommand = new RelayCommand(_ => ExportReport());
        ExportHistoryCommand = new RelayCommand(_ => ExportHistory());
        ClearHistoryCommand = new RelayCommand(_ => ClearHistory());
        OpenDataFolderCommand = new RelayCommand(_ => OpenDataFolder());
        CopyPublicIpCommand = new RelayCommand(_ => CopyPublicIp());
        ResetSettingsCommand = new RelayCommand(_ => ResetSettings());
        StartPingCommand = new RelayCommand(_ => _ = StartPingAsync(),
            _ => !IsPinging && !string.IsNullOrWhiteSpace(PingHost));
        StopPingCommand = new RelayCommand(_ => _pingCancellation?.Cancel(), _ => IsPinging);
        RefreshLanSubnetsCommand = new RelayCommand(_ => RefreshLanSubnets());
        StartLanScanCommand = new RelayCommand(_ => _ = StartLanScanAsync(),
            _ => !IsLanScanning && SelectedSubnet is not null);
        StopLanScanCommand = new RelayCommand(_ => _lanCancellation?.Cancel(), _ => IsLanScanning);
    }

    public event Action<string, string>? NotificationRequested;

    public ObservableCollection<DetectionFinding> Findings { get; }
    public ObservableCollection<DetectionFinding> OverviewFindings { get; }
    public ObservableCollection<NetworkAdapterInfo> Adapters { get; }
    public ObservableCollection<NetworkAdapterInfo> VpnAdapters { get; }
    public ObservableCollection<RouteInfo> Routes { get; }
    public ObservableCollection<DnsServerInfo> DnsServers { get; }
    public ObservableCollection<ProxyClientInfo> ProxyClients { get; }
    public ObservableCollection<ProxyClientInfo> OverviewClients { get; }
    public ObservableCollection<TcpConnectionInfo> ProxyListeners { get; }
    public ObservableCollection<TcpConnectionInfo> Connections { get; }
    public ObservableCollection<HistoryEvent> History { get; }
    public ObservableCollection<HistoryEvent> RecentEvents { get; }
    public ObservableCollection<double> DownloadSeries { get; }
    public ObservableCollection<double> UploadSeries { get; }
    public ObservableCollection<PingReplyInfo> PingReplies { get; }
    public ObservableCollection<LanSubnetInfo> LanSubnets { get; }
    public ObservableCollection<LanHostInfo> LanHosts { get; }
    public ObservableCollection<ChartSlice> ConnectionSlices { get; }
    public ObservableCollection<ProcessBar> TopProcessBars { get; }

    public ICollectionView ConnectionsView => _connectionsView;
    public ICollectionView HistoryView => _historyView;

    public RelayCommand NavigateCommand { get; }
    public RelayCommand ToggleMonitoringCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand CheckEgressCommand { get; }
    public RelayCommand ExportConnectionsCommand { get; }
    public RelayCommand ExportReportCommand { get; }
    public RelayCommand ExportHistoryCommand { get; }
    public RelayCommand ClearHistoryCommand { get; }
    public RelayCommand OpenDataFolderCommand { get; }
    public RelayCommand CopyPublicIpCommand { get; }
    public RelayCommand ResetSettingsCommand { get; }
    public RelayCommand StartPingCommand { get; }
    public RelayCommand StopPingCommand { get; }
    public RelayCommand RefreshLanSubnetsCommand { get; }
    public RelayCommand StartLanScanCommand { get; }
    public RelayCommand StopLanScanCommand { get; }

    public int[] RefreshOptions { get; }
    public int[] EgressIntervalOptions { get; }
    public string[] ConnectionStateOptions { get; }
    public string[] HistoryLevelOptions { get; }

    public string CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (!SetProperty(ref _currentPage, value))
            {
                return;
            }

            OnPropertyChanged(string.Empty);
        }
    }

    public string PageTitle => CurrentPage switch
    {
        "Connections" => "连接监视",
        "ProxyVpn" => "代理与 VPN",
        "Network" => "网络详情",
        "Ping" => "Ping 测试",
        "LanScan" => "局域网扫描",
        "History" => "监测日志",
        "Settings" => "设置",
        _ => "网络总览"
    };

    public string PageSubtitle => CurrentPage switch
    {
        "Connections" => "只读查看本机 TCP 连接与疑似代理链路",
        "ProxyVpn" => "系统代理、隧道网卡与代理程序全景",
        "Network" => "网卡、路由、DNS 与公网出口诊断",
        "Ping" => "支持 -n 次数、-l 包大小、-a 主机名、-i TTL 和 -t 持续模式",
        "LanScan" => "ICMP + ARP 发现当前私有网段的在线设备",
        "History" => "记录代理环境变化，便于回溯",
        "Settings" => "调整刷新频率、后台守护、隐私与通知选项",
        _ => "一眼看清 VPN、代理与网络出口状态"
    };

    public bool IsDashboardPage => CurrentPage == "Dashboard";
    public bool IsConnectionsPage => CurrentPage == "Connections";
    public bool IsProxyVpnPage => CurrentPage == "ProxyVpn";
    public bool IsNetworkPage => CurrentPage == "Network";
    public bool IsPingPage => CurrentPage == "Ping";
    public bool IsLanScanPage => CurrentPage == "LanScan";
    public bool IsHistoryPage => CurrentPage == "History";
    public bool IsSettingsPage => CurrentPage == "Settings";

    public bool IsMonitoring => _isMonitoring;
    public string MonitorStatusText => IsMonitoring ? "后台监测中" : "监测已暂停";
    public string MonitorStatusHint => IsMonitoring ? $"独立后台 · 每 {RefreshSeconds} 秒" : "点击继续监测";
    public Brush MonitorDotBrush => IsMonitoring ? UiBrushes.Accent : UiBrushes.TextMuted;
    public string MonitorActionText => IsMonitoring ? "暂停监测" : "开始监测";
    public string MonitorActionIcon => IsMonitoring ? "\uE769" : "\uE768";

    public string EngineStatusText => _engineStatus.IsRunning
        ? _engineStatus.IsPaused ? "后台引擎已暂停" : "独立后台引擎运行中"
        : "后台引擎未启动";
    public string EngineDetailText => _engineStatus.LastScanAt is null
        ? "等待首次扫描"
        : $"上次扫描 {_engineStatus.LastScanDurationMs:0} ms · 累计 {_engineStatus.ScanCount} 次";
    public string EngineFailureText => _engineStatus.ConsecutiveFailures > 0
        ? $"连续失败 {_engineStatus.ConsecutiveFailures} 次：{_engineStatus.LastError}"
        : "扫描线程独立于窗口，最小化或隐藏时不会停止";
    public Brush EngineHealthBrush => _engineStatus.ConsecutiveFailures > 0
        ? UiBrushes.Warning
        : _engineStatus.IsRunning ? UiBrushes.Accent : UiBrushes.TextMuted;
    public string EngineIntervalText => $"{_engineStatus.IntervalSeconds} 秒";

    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set
        {
            if (!SetProperty(ref _isRefreshing, value))
            {
                return;
            }

            RefreshCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    public bool IsEgressBusy
    {
        get => _isEgressBusy;
        private set
        {
            if (!SetProperty(ref _isEgressBusy, value))
            {
                return;
            }

            OnPropertyChanged(nameof(PublicCheckButtonText));
            CheckEgressCommand.RaiseCanExecuteChanged();
        }
    }

    public string LastUpdatedText
    {
        get => _lastUpdatedText;
        private set => SetProperty(ref _lastUpdatedText, value);
    }

    public int RiskScoreValue => _snapshot?.ExposureScore ?? 0;
    public string RiskScoreText => _snapshot is null ? "—" : _snapshot.ExposureScore.ToString();
    public string RiskKey => _snapshot?.RiskKey ?? "safe";
    public Brush RiskBrush => UiBrushes.ForRisk(RiskKey);
    public Brush RiskTintBrush => UiBrushes.ForRiskTint(RiskKey);
    public string RiskTitle => _snapshot?.RiskTitle ?? "正在扫描网络";
    public string RiskDescription => _snapshot?.RiskDescription ?? "正在读取网卡、路由、代理设置与连接信息…";
    public string RiskLevelText => RiskKey switch
    {
        "safe" => "未发现",
        "low" => "低",
        "medium" => "中",
        "high" => "高",
        "critical" => "极高",
        _ => "—"
    };

    public string RiskBadgeText => $"代理暴露 · {RiskLevelText}";
    public string RiskCaption => "指数越高，代表检测到的 VPN / 代理特征越多";
    public string RiskIcon => RiskKey switch
    {
        "safe" => "\uE73E",
        "low" => "\uE946",
        "critical" => "\uE783",
        _ => "\uE7BA"
    };

    public string VpnMetricValue => _snapshot is null ? "—" : _snapshot.VpnAdapterCount.ToString();
    public string VpnMetricHint => _snapshot is null
        ? "正在读取"
        : _snapshot.VpnAdapterCount > 0
            ? _snapshot.AdapterNames
            : "无活动隧道";
    public string ProxyMetricValue => _snapshot is null ? "—" : _snapshot.ProxyClientCount.ToString();
    public string ProxyMetricHint => ProxyClients.Count == 0
        ? "未发现代理程序"
        : string.Join("、", ProxyClients.Select(x => x.Name).Distinct().Take(2));
    public string SystemProxyMetricValue => _snapshot is null
        ? "—"
        : _snapshot.ProxySettings.WinInetEnabled
            ? "已开启"
            : _snapshot.ProxySettings.PacConfigured
                ? "PAC"
                : _snapshot.ProxySettings.WinHttpConfigured
                    ? "WinHTTP"
                    : "未开启";
    public string SystemProxyMetricHint => _snapshot is null
        ? "正在读取"
        : _snapshot.ProxySettings.WinInetEnabled
            ? _snapshot.ProxySettings.WinInetServer
            : _snapshot.ProxySettings.PacConfigured
                ? "自动代理脚本"
                : "系统代理处于关闭状态";
    public string ConnectionMetricValue => _snapshot is null ? "—" : _snapshot.EstablishedCount.ToString();
    public string ConnectionMetricHint => _snapshot is null
        ? "正在读取"
        : $"监听 {_snapshot.ListeningCount} · 代理关联 {_snapshot.SuspiciousConnectionCount}";

    public string ConnectionTotalText => _snapshot is null
        ? "等待数据"
        : $"{_snapshot.Connections.Count} 条连接";
    public string ConnectionTotalValue => _snapshot is null ? "—" : _snapshot.Connections.Count.ToString();
    public bool HasTopProcessBars => TopProcessBars.Count > 0;
    public bool NoTopProcessBars => TopProcessBars.Count == 0;

    public string DownloadRateText => FormatRate(_snapshot?.DownloadRate ?? 0);
    public string UploadRateText => FormatRate(_snapshot?.UploadRate ?? 0);
    public string TrafficPeakText
    {
        get
        {
            var peak = Math.Max(DownloadSeries.DefaultIfEmpty(0).Max(), UploadSeries.DefaultIfEmpty(0).Max());
            return peak <= 0 ? "峰值 —" : $"峰值 {FormatRate(peak)}";
        }
    }

    public string SessionTrafficText => _snapshot is null
        ? "本次会话 —"
        : $"本次会话 ↓ {FormatBytes(_snapshot.SessionDownloaded)} · ↑ {FormatBytes(_snapshot.SessionUploaded)}";
    public string MonitorUptimeText => _snapshot?.MonitorUptime ?? "—";
    public string TrafficLegendDownload => "下载";
    public string TrafficLegendUpload => "上传";

    public string VpnStateText => _snapshot is null
        ? "读取中"
        : _snapshot.VpnAdapterCount > 0
            ? $"{_snapshot.VpnAdapterCount} 个活动隧道"
            : "未检测到";
    public string VpnHint => _snapshot is null
        ? "正在读取网卡信息"
        : !string.IsNullOrWhiteSpace(_snapshot.AdapterNames)
            ? _snapshot.AdapterNames
            : "没有活动的 VPN 隧道";
    public string ProxyClientStateText => ProxyClients.Count == 0 ? "未发现" : $"{ProxyClients.Count} 个进程";
    public string ProxyClientHint => ProxyClients.Count == 0
        ? "没有匹配到常见代理进程"
        : string.Join("、", ProxyClients.Select(x => x.Name).Distinct());
    public string SystemProxyStateText => _snapshot is null
        ? "读取中"
        : _snapshot.ProxySettings.WinInetEnabled
            ? "已启用"
            : _snapshot.ProxySettings.PacConfigured
                ? "PAC 已配置"
                : _snapshot.ProxySettings.WinHttpConfigured
                    ? "WinHTTP 已配置"
                    : "未启用";
    public string SystemProxyHint => _snapshot is null
        ? "正在读取注册表"
        : _snapshot.ProxySettings.WinInetEnabled
            ? _snapshot.ProxySettings.WinInetServer
            : _snapshot.ProxySettings.PacConfigured
                ? _snapshot.ProxySettings.PacUrl
                : "Windows 系统代理未启用";

    public string DefaultAdapterName => _snapshot?.DefaultAdapterName ?? "—";
    public string DefaultIpText => _snapshot?.DefaultInterfaceIp ?? "—";
    public string DefaultGatewayText => _snapshot?.DefaultGateway ?? "—";
    public string DnsSummaryText => _snapshot?.DnsSummary ?? "—";
    public string PrimaryDnsText => _snapshot?.PrimaryDns ?? "—";
    public string ActiveAdapterCountText => _snapshot is null ? "—" : _snapshot.ActiveAdapterCount.ToString();
    public string NetworkModeText => _snapshot is null
        ? "读取中"
        : _snapshot.VpnDefaultRoute
            ? "VPN 全局路由"
            : _snapshot.VpnSplitTunnel
                ? "VPN 分流模式"
                : "本地网络";
    public Brush NetworkModeBrush => _snapshot?.VpnDefaultRoute == true
        ? UiBrushes.High
        : _snapshot?.VpnSplitTunnel == true
            ? UiBrushes.Medium
            : UiBrushes.Safe;
    public string RouteCountText => $"{Routes.Count} 条路由";
    public string DefaultRouteStatusText => _snapshot?.VpnDefaultRoute == true
        ? "默认流量经 VPN"
        : "默认流量走本地网卡";

    public string FindingSummaryText => Findings.Count == 0
        ? "当前没有需要关注的发现"
        : $"共 {Findings.Count} 项检测发现";
    public string FindingCountText => Findings.Count == 0 ? "0 项" : $"{Findings.Count} 项";
    public bool HasFindings => Findings.Count > 0;
    public bool NoFindings => Findings.Count == 0;
    public string WarningCountText => _snapshot is null ? "—" : _snapshot.HighSeverityCount.ToString();

    public string ProxyServerText => _snapshot is null
        ? "—"
        : _snapshot.ProxySettings.WinInetEnabled
            ? _snapshot.ProxySettings.WinInetServer
            : !string.IsNullOrWhiteSpace(_snapshot.ProxySettings.WinInetServer)
                ? $"{_snapshot.ProxySettings.WinInetServer}（当前未启用）"
                : "—";
    public string ProxyBypassText => string.IsNullOrWhiteSpace(_snapshot?.ProxySettings.Bypass)
        ? "—"
        : _snapshot!.ProxySettings.Bypass;
    public string PacUrlText => string.IsNullOrWhiteSpace(_snapshot?.ProxySettings.PacUrl)
        ? "未配置"
        : _snapshot!.ProxySettings.PacUrl;
    public string WinHttpProxyText => _snapshot is null
        ? "—"
        : _snapshot.ProxySettings.WinHttpConfigured
            ? _snapshot.ProxySettings.WinHttpServer
            : "直接访问";
    public string EnvProxyText => _snapshot is null || _snapshot.ProxySettings.EnvironmentVariables.Count == 0
        ? "未设置"
        : string.Join("\n", _snapshot.ProxySettings.EnvironmentVariables.Select(x => $"{x.Name} = {x.Value}"));
    public string AutoDetectText => _snapshot?.ProxySettings.AutoDetect == true ? "已开启" : "未开启";
    public string ProxyListenersCountText => ProxyListeners.Count == 0 ? "0 个" : $"{ProxyListeners.Count} 个";
    public bool HasProxyListeners => ProxyListeners.Count > 0;
    public string ProxyPortsText => ProxyListeners.Count == 0
        ? string.Empty
        : "监听端口：" + string.Join("、", ProxyListeners.Select(x => x.LocalPort).Distinct());
    public string ClientCountText => ProxyClients.Count == 0 ? "0 个" : $"{ProxyClients.Count} 个";
    public bool HasProxyClients => ProxyClients.Count > 0;
    public bool HasNoProxyClients => ProxyClients.Count == 0;
    public bool HasOverviewClients => OverviewClients.Count > 0;
    public bool HasNoOverviewClients => OverviewClients.Count == 0;
    public string VpnAdapterCountText => VpnAdapters.Count == 0 ? "0 个" : $"{VpnAdapters.Count} 个";

    public bool EgressChecked => _egress?.Checked == true;
    public bool EgressSuccess => _egress?.Success == true;
    public string PublicIpText => !EgressChecked
        ? "尚未检测"
        : EgressSuccess
            ? _egress!.Ip
            : "检测失败";
    public string PublicLocationText => EgressSuccess && !string.IsNullOrWhiteSpace(_egress!.LocationText)
        ? _egress.LocationText
        : EgressChecked ? "无法获取位置" : "点击右侧按钮获取公网出口信息";
    public string PublicNetworkText => EgressSuccess && !string.IsNullOrWhiteSpace(_egress!.NetworkText)
        ? _egress.NetworkText
        : "—";
    public string PublicAsnText => EgressSuccess && !string.IsNullOrWhiteSpace(_egress!.Asn)
        ? _egress.Asn
        : "—";
    public string PublicWarpText => !EgressSuccess
        ? "—"
        : string.IsNullOrWhiteSpace(_egress!.Warp)
            ? "未知"
            : _egress.Warp.Equals("off", StringComparison.OrdinalIgnoreCase) ? "关闭" : _egress.Warp;
    public string PublicLatencyText => EgressChecked && _egress is { Success: true }
        ? $"{_egress.LatencyMs} ms"
        : "—";
    public string PublicCheckedAtText => EgressChecked && _egress is not null
        ? _egress.CheckedAt.ToString("HH:mm:ss")
        : "—";
    public string EgressStatusText => !EgressChecked
        ? "尚未检测"
        : EgressSuccess ? "检测完成" : "检测失败";
    public Brush EgressStatusBrush => !EgressChecked
        ? UiBrushes.TextSecondary
        : EgressSuccess ? UiBrushes.Safe : UiBrushes.Warning;
    public string EgressErrorText => EgressChecked && !EgressSuccess ? _egress?.Error ?? "未知错误" : string.Empty;
    public bool HasEgressError => EgressChecked && !EgressSuccess && !string.IsNullOrWhiteSpace(EgressErrorText);
    public string PublicCheckButtonText => IsEgressBusy ? "检测中…" : EgressChecked ? "重新检测" : "开始检测";

    public string ConnectionSearch
    {
        get => _connectionSearch;
        set
        {
            if (SetProperty(ref _connectionSearch, value))
            {
                RefreshConnectionView();
            }
        }
    }

    public string ConnectionStateFilter
    {
        get => _connectionStateFilter;
        set
        {
            if (SetProperty(ref _connectionStateFilter, value))
            {
                RefreshConnectionView();
            }
        }
    }

    public bool OnlySuspiciousConnections
    {
        get => _onlySuspiciousConnections;
        set
        {
            if (SetProperty(ref _onlySuspiciousConnections, value))
            {
                RefreshConnectionView();
            }
        }
    }

    public string ConnectionFilterSummary => $"{FilteredConnectionCount} / {Connections.Count} 条连接";
    public int FilteredConnectionCount => _connectionsView.Cast<object>().Count();
    public bool NoFilteredConnections => FilteredConnectionCount == 0;

    public string HistoryFilter
    {
        get => _historyFilter;
        set
        {
            if (SetProperty(ref _historyFilter, value))
            {
                _historyView.Refresh();
                OnPropertyChanged(nameof(HistoryCountText));
                OnPropertyChanged(nameof(NoHistoryEvents));
                OnPropertyChanged(nameof(FilteredHistoryCount));
                OnPropertyChanged(nameof(NoFilteredHistoryEvents));
                OnPropertyChanged(nameof(HistoryFilterSummary));
            }
        }
    }

    public string HistoryCountText => $"{History.Count} 条记录";
    public bool NoHistoryEvents => History.Count == 0;
    public int FilteredHistoryCount => _historyView.Cast<object>().Count();
    public bool NoFilteredHistoryEvents => FilteredHistoryCount == 0;
    public string HistoryFilterSummary => $"{FilteredHistoryCount} / {History.Count} 条";
    public string HistoryEmptyHint => History.Count == 0 ? "还没有监测事件" : "当前筛选下没有匹配记录";
    public bool NoRecentEvents => RecentEvents.Count == 0;
    public string RecentEventCountText => RecentEvents.Count == 0 ? "暂无事件" : $"{RecentEvents.Count} 条最近事件";
    public string DataFolderPath => AppPaths.DataDirectory;
    public string VersionText => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
    public string RuntimeText => $".NET {Environment.Version.Major} · Windows x64";

    // ------------------------------ Settings ------------------------------
    public int RefreshSeconds
    {
        get => _settings.RefreshSeconds;
        set
        {
            if (_settings.RefreshSeconds == value || value <= 0)
            {
                return;
            }

            _settings.RefreshSeconds = value;
            _engine.SetInterval(value);

            SaveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(MonitorStatusHint));
        }
    }

    public bool StartMonitoringOnLaunch
    {
        get => _settings.StartMonitoringOnLaunch;
        set
        {
            if (_settings.StartMonitoringOnLaunch == value)
            {
                return;
            }

            _settings.StartMonitoringOnLaunch = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool MinimizeToTray
    {
        get => _settings.MinimizeToTray;
        set
        {
            if (_settings.MinimizeToTray == value)
            {
                return;
            }

            _settings.MinimizeToTray = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool AutoEgressCheck
    {
        get => _settings.AutoEgressCheck;
        set
        {
            if (_settings.AutoEgressCheck == value)
            {
                return;
            }

            _settings.AutoEgressCheck = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public int EgressCheckMinutes
    {
        get => _settings.EgressCheckMinutes;
        set
        {
            if (_settings.EgressCheckMinutes == value || value <= 0)
            {
                return;
            }

            _settings.EgressCheckMinutes = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool NotifyOnChange
    {
        get => _settings.NotifyOnChange;
        set
        {
            if (_settings.NotifyOnChange == value)
            {
                return;
            }

            _settings.NotifyOnChange = value;
            SaveSettings();
            OnPropertyChanged();
        }
    }

    public bool ShowInformationalFindings
    {
        get => _settings.ShowInformationalFindings;
        set
        {
            if (_settings.ShowInformationalFindings == value)
            {
                return;
            }

            _settings.ShowInformationalFindings = value;
            SaveSettings();
            OnPropertyChanged();
            if (_snapshot is not null)
            {
                ApplyFindings(_snapshot);
                OnPropertyChanged(string.Empty);
            }
        }
    }

    public bool ShouldAskBackgroundGuard => !_settings.BackgroundGuardConfigured;

    public bool BackgroundGuard
    {
        get => _settings.BackgroundGuard;
        set
        {
            if (_backgroundGuardBusy || _settings.BackgroundGuard == value)
            {
                return;
            }

            _settings.BackgroundGuard = value;
            SaveSettings();
            OnPropertyChanged();
            _ = ApplyBackgroundGuardAsync(value);
        }
    }

    public bool IsBackgroundGuardBusy => _backgroundGuardBusy;
    public string BackgroundGuardStateText => _settings.BackgroundGuard ? "已开启" : "未开启";
    public string BackgroundGuardStatusText => _backgroundGuardBusy ? "正在配置计划任务…" : _guardStatus.Message;
    public Brush BackgroundGuardBrush => _settings.BackgroundGuard ? UiBrushes.Accent : UiBrushes.TextMuted;
    public string BackgroundGuardTaskText => BackgroundGuardService.TaskName;

    public async Task CompleteBackgroundGuardPromptAsync(bool enable)
    {
        _settings.BackgroundGuardConfigured = true;
        _settings.BackgroundGuard = enable;
        SaveSettings();
        OnPropertyChanged(nameof(BackgroundGuard));
        OnPropertyChanged(nameof(ShouldAskBackgroundGuard));
        if (enable)
        {
            await ApplyBackgroundGuardAsync(true);
        }
        else
        {
            _guardStatus = new BackgroundGuardStatus(false, "后台守护未启用。", BackgroundGuardService.TaskName);
            OnPropertyChanged(nameof(BackgroundGuardStatusText));
            OnPropertyChanged(nameof(BackgroundGuardBrush));
        }
    }

    private async Task ApplyBackgroundGuardAsync(bool enable)
    {
        if (_backgroundGuardBusy)
        {
            return;
        }

        _backgroundGuardBusy = true;
        OnPropertyChanged(nameof(IsBackgroundGuardBusy));
        OnPropertyChanged(nameof(BackgroundGuardStatusText));
        try
        {
            var status = await Task.Run(() => enable ? _guardService.Enable() : _guardService.Disable());
            _guardStatus = status;
            if (status.Enabled != enable)
            {
                _settings.BackgroundGuard = status.Enabled;
                OnPropertyChanged(nameof(BackgroundGuard));
            }

            _settings.BackgroundGuardConfigured = true;
            SaveSettings();
            OnPropertyChanged(nameof(BackgroundGuardStateText));
            OnPropertyChanged(nameof(BackgroundGuardStatusText));
            OnPropertyChanged(nameof(BackgroundGuardBrush));

            if ((enable && !status.Enabled) || (!enable && status.Enabled))
            {
                MessageBox.Show(status.Message, "后台守护", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("BackgroundGuard", ex);
            _settings.BackgroundGuard = false;
            SaveSettings();
            OnPropertyChanged(nameof(BackgroundGuard));
            OnPropertyChanged(nameof(BackgroundGuardStateText));
            OnPropertyChanged(nameof(BackgroundGuardBrush));
            MessageBox.Show("配置后台守护失败：" + ex.Message, "网络哨兵",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _backgroundGuardBusy = false;
            OnPropertyChanged(nameof(IsBackgroundGuardBusy));
            OnPropertyChanged(nameof(BackgroundGuardStatusText));
        }
    }

    private void RefreshBackgroundGuardStatus()
    {
        try
        {
            _guardStatus = _guardService.GetStatus();
            OnPropertyChanged(nameof(BackgroundGuardStatusText));
            OnPropertyChanged(nameof(BackgroundGuardBrush));
            OnPropertyChanged(nameof(BackgroundGuardStateText));
            if (_settings.BackgroundGuard && _settings.BackgroundGuardConfigured && !_guardStatus.Enabled)
            {
                // The user opted in earlier; restore the missing task.
                _ = ApplyBackgroundGuardAsync(true);
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("BackgroundGuard.Refresh", ex);
        }
    }

    // ------------------------------ Ping / LAN tools ------------------------------
    public string PingHost
    {
        get => _pingHost;
        set
        {
            if (SetProperty(ref _pingHost, value))
            {
                StartPingCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string PingCountText
    {
        get => _pingCountText;
        set
        {
            if (SetProperty(ref _pingCountText, value))
            {
                OnPropertyChanged(nameof(PingOptionsText));
            }
        }
    }

    public string PingPacketSizeText
    {
        get => _pingPacketSizeText;
        set
        {
            if (SetProperty(ref _pingPacketSizeText, value))
            {
                OnPropertyChanged(nameof(PingOptionsText));
            }
        }
    }

    public string PingTtlText
    {
        get => _pingTtlText;
        set
        {
            if (SetProperty(ref _pingTtlText, value))
            {
                OnPropertyChanged(nameof(PingOptionsText));
            }
        }
    }

    public bool PingResolveHostName
    {
        get => _pingResolveHostName;
        set
        {
            if (SetProperty(ref _pingResolveHostName, value))
            {
                OnPropertyChanged(nameof(PingOptionsText));
            }
        }
    }

    public bool PingContinuous
    {
        get => _pingContinuous;
        set
        {
            if (SetProperty(ref _pingContinuous, value))
            {
                OnPropertyChanged(nameof(PingCountInputEnabled));
                OnPropertyChanged(nameof(PingOptionsText));
            }
        }
    }

    public bool PingOptionsEnabled => !IsPinging;
    public bool PingCountInputEnabled => !IsPinging && !PingContinuous;
    public string PingOptionsText =>
        $"参数：{(PingContinuous ? "-t 持续" : $"-n {PingCountText}")} · -l {PingPacketSizeText} 字节 · -i TTL {PingTtlText}" +
        (PingResolveHostName ? " · -a 解析主机名" : string.Empty);

    public string PingResolvedHostText
    {
        get => _pingResolvedHostText;
        private set => SetProperty(ref _pingResolvedHostText, value);
    }

    public bool IsPinging
    {
        get => _isPinging;
        private set
        {
            if (!SetProperty(ref _isPinging, value))
            {
                return;
            }

            StartPingCommand.RaiseCanExecuteChanged();
            StopPingCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(PingStatusBrush));
            OnPropertyChanged(nameof(PingButtonText));
            OnPropertyChanged(nameof(PingOptionsEnabled));
            OnPropertyChanged(nameof(PingCountInputEnabled));
        }
    }

    public string PingStatusText
    {
        get => _pingStatusText;
        private set => SetProperty(ref _pingStatusText, value);
    }

    public string PingSummaryText
    {
        get => _pingSummaryText;
        private set => SetProperty(ref _pingSummaryText, value);
    }

    public string PingSentText
    {
        get => _pingSentText;
        private set => SetProperty(ref _pingSentText, value);
    }

    public string PingReceivedText
    {
        get => _pingReceivedText;
        private set => SetProperty(ref _pingReceivedText, value);
    }

    public string PingLossText
    {
        get => _pingLossText;
        private set => SetProperty(ref _pingLossText, value);
    }

    public string PingAverageText
    {
        get => _pingAverageText;
        private set => SetProperty(ref _pingAverageText, value);
    }

    public string PingMinText
    {
        get => _pingMinText;
        private set => SetProperty(ref _pingMinText, value);
    }

    public string PingMaxText
    {
        get => _pingMaxText;
        private set => SetProperty(ref _pingMaxText, value);
    }

    public bool HasPingReplies => PingReplies.Count > 0;
    public bool NoPingReplies => PingReplies.Count == 0;
    public string PingButtonText => IsPinging ? "正在 Ping…" : "开始 Ping";
    public Brush PingStatusBrush => IsPinging
        ? UiBrushes.AccentBlue
        : PingReplies.Any(x => x.Success) ? UiBrushes.Safe : UiBrushes.TextMuted;

    public string LanStatusText
    {
        get => _lanStatusText;
        private set => SetProperty(ref _lanStatusText, value);
    }

    public string LanSummaryText
    {
        get => _lanSummaryText;
        private set => SetProperty(ref _lanSummaryText, value);
    }

    public string LanProgressText
    {
        get => _lanProgressText;
        private set => SetProperty(ref _lanProgressText, value);
    }

    public int LanProgressValue
    {
        get => _lanProgressValue;
        private set => SetProperty(ref _lanProgressValue, value);
    }

    public string LanScannedText
    {
        get => _lanScannedText;
        private set => SetProperty(ref _lanScannedText, value);
    }

    public string LanOnlineText
    {
        get => _lanOnlineText;
        private set => SetProperty(ref _lanOnlineText, value);
    }

    public string LanArpOnlyText
    {
        get => _lanArpOnlyText;
        private set => SetProperty(ref _lanArpOnlyText, value);
    }

    public string LanDurationText
    {
        get => _lanDurationText;
        private set => SetProperty(ref _lanDurationText, value);
    }

    public LanSubnetInfo? SelectedSubnet
    {
        get => _selectedSubnet;
        set
        {
            if (SetProperty(ref _selectedSubnet, value))
            {
                StartLanScanCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(LanScopeText));
                if (value is not null && !IsLanScanning)
                {
                    LanProgressText = $"0 / {value.HostCount}";
                    LanStatusText = "就绪";
                    LanSummaryText = "准备扫描 " + value.Cidr;
                }
            }
        }
    }

    public string LanScopeText => SelectedSubnet is null
        ? "未发现可扫描的私有网段"
        : $"{SelectedSubnet.Cidr} · 本机 {SelectedSubnet.LocalAddress} · 网关 {SelectedSubnet.Gateway}";

    public bool IsLanScanning
    {
        get => _isLanScanning;
        private set
        {
            if (!SetProperty(ref _isLanScanning, value))
            {
                return;
            }

            StartLanScanCommand.RaiseCanExecuteChanged();
            StopLanScanCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(LanScanButtonText));
        }
    }

    public string LanScanButtonText => IsLanScanning ? "正在扫描…" : "扫描局域网";
    public bool HasLanSubnets => LanSubnets.Count > 0;
    public bool NoLanSubnets => LanSubnets.Count == 0;
    public bool HasLanHosts => LanHosts.Count > 0;
    public bool NoLanHosts => LanHosts.Count == 0;

    private async Task StartPingAsync()
    {
        var target = PingHost.Trim();
        if (string.IsNullOrWhiteSpace(target) || IsPinging)
        {
            return;
        }

        var continuous = PingContinuous;
        if (!int.TryParse(PingCountText.Trim(), out var count) || count is < 1 or > 1000)
        {
            if (!continuous)
            {
                PingStatusText = "参数无效";
                PingSummaryText = "Ping 次数需为 1–1000。";
                return;
            }

            count = 4;
        }

        if (!int.TryParse(PingPacketSizeText.Trim(), out var packetSize) ||
            packetSize is < 1 or > 65500)
        {
            PingStatusText = "参数无效";
            PingSummaryText = "数据包大小需为 1–65500 字节。";
            return;
        }

        if (!int.TryParse(PingTtlText.Trim(), out var ttl) || ttl is < 1 or > 255)
        {
            PingStatusText = "参数无效";
            PingSummaryText = "TTL 需为 1–255。";
            return;
        }

        _pingCancellation?.Cancel();
        _pingCancellation?.Dispose();
        _pingCancellation = new CancellationTokenSource();
        PingReplies.Clear();
        _pingSentCount = 0;
        _pingReceivedCount = 0;
        PingResolvedHostText = string.Empty;
        PingSentText = "0";
        PingReceivedText = "0";
        PingLossText = "—";
        PingAverageText = "—";
        PingMinText = "—";
        PingMaxText = "—";
        PingSummaryText = continuous
            ? "持续 Ping 中，点击“停止”结束…"
            : $"正在发送 {count} 个 ICMP 请求…";
        PingStatusText = continuous ? "持续 Ping 中" : "正在 Ping " + target;
        IsPinging = true;
        OnPropertyChanged(nameof(HasPingReplies));
        OnPropertyChanged(nameof(NoPingReplies));
        OnPropertyChanged(nameof(PingStatusBrush));

        var progress = new Progress<PingReplyInfo>(reply =>
        {
            PingReplies.Add(reply);
            while (PingReplies.Count > 500)
            {
                PingReplies.RemoveAt(0);
            }

            _pingSentCount = reply.Sequence;
            if (reply.Success)
            {
                _pingReceivedCount++;
            }

            PingSentText = _pingSentCount.ToString();
            PingReceivedText = _pingReceivedCount.ToString();
            var lost = Math.Max(0, _pingSentCount - _pingReceivedCount);
            PingLossText = _pingSentCount == 0 ? "—" : $"{lost * 100d / _pingSentCount:0}%";
            PingSummaryText = continuous
                ? $"持续 Ping 中… 已发送 {_pingSentCount} · 收到 {_pingReceivedCount}"
                : $"正在 Ping… {_pingSentCount}/{count}";
            OnPropertyChanged(nameof(HasPingReplies));
            OnPropertyChanged(nameof(NoPingReplies));
            OnPropertyChanged(nameof(PingStatusBrush));
        });

        try
        {
            var summary = await _pingService.PingAsync(
                target,
                continuous ? 0 : count,
                1000,
                packetSize,
                ttl,
                PingResolveHostName,
                continuous,
                progress,
                _pingCancellation.Token);

            if (!string.IsNullOrWhiteSpace(summary.HostName))
            {
                PingResolvedHostText = summary.HostName;
            }

            PingSummaryText = summary.SummaryText;
            PingStatusText = summary.Cancelled ? "Ping 已停止" : summary.Success ? "Ping 完成" : "Ping 失败";
            PingSentText = summary.Sent.ToString();
            PingReceivedText = summary.Received.ToString();
            PingLossText = summary.Sent == 0 ? "—" : $"{summary.LossPercent:0}%";
            PingAverageText = summary.Success ? $"{summary.AverageMs} ms" : "—";
            PingMinText = summary.Success ? $"{summary.MinMs} ms" : "—";
            PingMaxText = summary.Success ? $"{summary.MaxMs} ms" : "—";

            if (summary.Sent > 0)
            {
                AddHistory(new HistoryEvent
                {
                    Category = "网络工具",
                    Severity = summary.Success ? "info" : "low",
                    Title = $"Ping {target}：{(summary.Success ? "连通" : summary.Cancelled ? "已停止" : "失败")}",
                    Detail = summary.SummaryText
                });
            }
        }
        catch (OperationCanceledException)
        {
            PingStatusText = "Ping 已停止";
            PingSummaryText = "测试已停止";
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Ping", ex);
            PingStatusText = "Ping 失败";
            PingSummaryText = ex.Message;
        }
        finally
        {
            IsPinging = false;
            _pingCancellation?.Dispose();
            _pingCancellation = null;
            OnPropertyChanged(nameof(PingStatusBrush));
            OnPropertyChanged(nameof(HasPingReplies));
            OnPropertyChanged(nameof(NoPingReplies));
        }
    }

    public void RefreshLanSubnets()
    {
        var previous = SelectedSubnet?.Cidr;
        var subnets = _lanScanService.GetSubnets();
        LanSubnets.Clear();
        foreach (var subnet in subnets)
        {
            LanSubnets.Add(subnet);
        }

        SelectedSubnet = LanSubnets.FirstOrDefault(x => x.Cidr == previous) ?? LanSubnets.FirstOrDefault();
        OnPropertyChanged(nameof(HasLanSubnets));
        OnPropertyChanged(nameof(NoLanSubnets));
        OnPropertyChanged(nameof(LanScopeText));
        if (SelectedSubnet is not null)
        {
            LanProgressText = $"0 / {SelectedSubnet.HostCount}";
            if (!IsLanScanning)
            {
                LanStatusText = "就绪";
                LanSummaryText = "准备扫描 " + SelectedSubnet.Cidr;
            }
        }
        else
        {
            LanProgressText = "0 / 0";
            LanStatusText = "未发现可扫描的私有网段";
        }

        StartLanScanCommand.RaiseCanExecuteChanged();
    }

    private async Task StartLanScanAsync()
    {
        var subnet = SelectedSubnet;
        if (subnet is null || IsLanScanning)
        {
            return;
        }

        _lanCancellation?.Cancel();
        _lanCancellation?.Dispose();
        _lanCancellation = new CancellationTokenSource();
        LanHosts.Clear();
        LanProgressValue = 0;
        LanProgressText = $"0 / {subnet.HostCount}";
        LanScannedText = "0";
        LanOnlineText = "0";
        LanArpOnlyText = "0";
        LanDurationText = "—";
        LanSummaryText = "正在扫描 " + subnet.Cidr;
        LanStatusText = "正在探测局域网主机…";
        IsLanScanning = true;
        OnPropertyChanged(nameof(HasLanHosts));
        OnPropertyChanged(nameof(NoLanHosts));

        var progress = new Progress<LanScanProgress>(item =>
        {
            LanProgressValue = item.Percent;
            LanProgressText = $"{item.Scanned} / {item.Total}";
            LanScannedText = item.Scanned.ToString();
            LanOnlineText = item.Online.ToString();
            LanArpOnlyText = item.ArpOnly.ToString();
            LanStatusText = $"正在扫描 {item.CurrentIp}";
        });

        try
        {
            var result = await _lanScanService.ScanAsync(subnet, progress, _lanCancellation.Token);
            foreach (var host in result.Hosts)
            {
                LanHosts.Add(host);
            }

            LanProgressValue = result.Error == "扫描已停止。" ? LanProgressValue : 100;
            LanSummaryText = result.SummaryText;
            LanStatusText = result.Error == "扫描已停止。" ? "扫描已停止" : "扫描完成";
            LanScannedText = result.Scanned.ToString();
            LanOnlineText = result.Online.ToString();
            LanArpOnlyText = result.ArpOnly.ToString();
            LanDurationText = result.DurationMs.ToString("N0") + " ms";
            LanProgressText = $"{result.Scanned} / {subnet.HostCount}";
            OnPropertyChanged(nameof(HasLanHosts));
            OnPropertyChanged(nameof(NoLanHosts));

            if (!result.Error.Contains("停止", StringComparison.Ordinal) &&
                !result.Error.Contains("失败", StringComparison.Ordinal))
            {
                AddHistory(new HistoryEvent
                {
                    Category = "网络工具",
                    Severity = "info",
                    Title = $"局域网扫描 {subnet.Cidr}",
                    Detail = result.SummaryText
                });
            }
        }
        catch (OperationCanceledException)
        {
            LanStatusText = "扫描已停止";
            LanSummaryText = "扫描已停止";
        }
        catch (Exception ex)
        {
            AppPaths.LogError("LanScan", ex);
            LanStatusText = "扫描失败";
            LanSummaryText = ex.Message;
        }
        finally
        {
            IsLanScanning = false;
            _lanCancellation?.Dispose();
            _lanCancellation = null;
            OnPropertyChanged(nameof(HasLanHosts));
            OnPropertyChanged(nameof(NoLanHosts));
        }
    }

    // ------------------------------ Lifecycle ------------------------------
    public async Task InitializeAsync()
    {
        _engine.SetInterval(_settings.RefreshSeconds);
        _pauseAfterFirstScan = !_settings.StartMonitoringOnLaunch;
        _isMonitoring = true;
        _engine.SetPaused(false);
        _engine.Start();
        AddHistory(new HistoryEvent
        {
            Category = "系统",
            Severity = "info",
            Title = "网络哨兵已启动",
            Detail = "独立后台监测引擎已启动。监测线程与窗口分离，最小化或隐藏到托盘时仍会持续采集。"
        });

        UpdateEngineStatus(_engine.GetStatus());
        RefreshBackgroundGuardStatus();
        RefreshLanSubnets();
        _engine.RequestScan();
        await Task.CompletedTask;
    }

    public void SetMonitoring(bool value, bool writeHistory = true)
    {
        if (_isMonitoring == value)
        {
            return;
        }

        _isMonitoring = value;
        _engine.SetPaused(!value);
        if (value)
        {
            _engine.RequestScan();
        }

        if (writeHistory)
        {
            AddHistory(new HistoryEvent
            {
                Category = "系统",
                Severity = "info",
                Title = value ? "监测已恢复" : "监测已暂停",
                Detail = value ? "后台引擎已恢复网络状态采集。" : "已暂停后台采集，当前页面保留最后一次结果。"
            });
        }

        OnPropertyChanged(nameof(IsMonitoring));
        OnPropertyChanged(nameof(MonitorStatusText));
        OnPropertyChanged(nameof(MonitorStatusHint));
        OnPropertyChanged(nameof(MonitorDotBrush));
        OnPropertyChanged(nameof(MonitorActionText));
        OnPropertyChanged(nameof(MonitorActionIcon));
        OnPropertyChanged(nameof(EngineStatusText));
    }

    public Task RefreshAsync()
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        IsRefreshing = true;
        _engine.RequestScan();
        return Task.CompletedTask;
    }

    private bool IsEgressDue()
    {
        if (!_settings.AutoEgressCheck || IsEgressBusy)
        {
            return false;
        }

        return _lastEgressAttempt == DateTime.MinValue ||
               (DateTime.Now - _lastEgressAttempt).TotalMinutes >= _settings.EgressCheckMinutes;
    }

    private async Task CheckEgressAsync(bool silent)
    {
        if (IsEgressBusy || _disposed)
        {
            return;
        }

        await PerformEgressCheckAsync(silent);
    }

    private async Task PerformEgressCheckAsync(bool silent)
    {
        if (IsEgressBusy || _disposed)
        {
            return;
        }

        IsEgressBusy = true;
        try
        {
            var result = await _egressService.CheckAsync();
            _lastEgressAttempt = DateTime.Now;
            _engine.SetPublicEgress(result);

            if (!silent || result.Success)
            {
                AddHistory(new HistoryEvent
                {
                    Category = "出口检测",
                    Severity = result.Success ? "info" : "low",
                    Title = result.Success ? "公网出口检测完成" : "公网出口检测失败",
                    Detail = result.Success
                        ? $"{result.Ip} · {result.LocationText} · {result.NetworkText}"
                        : result.Error
                });
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Egress", ex);
        }
        finally
        {
            IsEgressBusy = false;
        }
    }

    private void OnEngineSnapshot(MonitoringSnapshot snapshot)
    {
        DispatchToUi(() => HandleSnapshot(snapshot));
    }

    private void OnEngineStatusChanged(MonitorEngineStatus status)
    {
        DispatchToUi(() => UpdateEngineStatus(status));
    }

    private void OnEngineScanFailed(Exception exception)
    {
        DispatchToUi(() =>
        {
            IsRefreshing = false;
            LastUpdatedText = "扫描失败";
            UpdateEngineStatus(_engine.GetStatus());
            AppPaths.Log("MonitorEngine", "Scan failed: " + exception.Message);
        });
    }

    private void HandleSnapshot(MonitoringSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        ApplySnapshot(snapshot);
        RecordChanges(snapshot);
        LastUpdatedText = snapshot.Timestamp.ToString("HH:mm:ss");
        IsLoading = false;
        IsRefreshing = false;
        UpdateEngineStatus(_engine.GetStatus());

        if (_pauseAfterFirstScan)
        {
            _pauseAfterFirstScan = false;
            SetMonitoring(false, false);
        }

        if (_settings.AutoEgressCheck && IsEgressDue())
        {
            _ = CheckEgressAsync(true);
        }
    }

    private void UpdateEngineStatus(MonitorEngineStatus status)
    {
        _engineStatus = status;
        OnPropertyChanged(nameof(EngineStatusText));
        OnPropertyChanged(nameof(EngineDetailText));
        OnPropertyChanged(nameof(EngineFailureText));
        OnPropertyChanged(nameof(EngineHealthBrush));
        OnPropertyChanged(nameof(EngineIntervalText));
        OnPropertyChanged(nameof(MonitorStatusText));
        OnPropertyChanged(nameof(MonitorStatusHint));
        OnPropertyChanged(nameof(MonitorDotBrush));
    }

    private static void DispatchToUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }

    // ------------------------------ Data application ------------------------------
    private void ApplySnapshot(MonitoringSnapshot snapshot)
    {
        _snapshot = snapshot;
        _egress = snapshot.PublicEgress;

        ApplyFindings(snapshot);
        AppendTrafficSeries(DownloadSeries, snapshot.DownloadRate);
        AppendTrafficSeries(UploadSeries, snapshot.UploadRate);
        UpdateDashboardVisuals(snapshot);

        ReplaceCollection(Adapters, snapshot.Adapters);
        ReplaceCollection(VpnAdapters, snapshot.Adapters.Where(a => a.IsVpn));
        ReplaceCollection(Routes, snapshot.Routes);
        ReplaceCollection(DnsServers, snapshot.DnsServers);
        ReplaceCollection(ProxyClients, snapshot.ProxyClients);
        ReplaceCollection(OverviewClients, snapshot.ProxyClients.Take(4));
        ReplaceCollection(ProxyListeners, snapshot.Connections
            .Where(c => c.IsSuspiciousPort && c.IsListening)
            .GroupBy(c => c.LocalPort)
            .Select(g => g.First())
            .OrderBy(c => c.LocalPort));

        var signature = string.Join("\n", snapshot.Connections.Select(c =>
            $"{c.Protocol}|{c.ProcessId}|{c.LocalEndpoint}|{c.RemoteEndpoint}|{c.State}|{c.Tag}"));
        if (!string.Equals(signature, _connectionSignature, StringComparison.Ordinal))
        {
            _connectionSignature = signature;
            ReplaceCollection(Connections, snapshot.Connections);
            RefreshConnectionView();
        }

        OnPropertyChanged(string.Empty);
    }

    private void UpdateDashboardVisuals(MonitoringSnapshot snapshot)
    {
        var established = snapshot.Connections.Count(c =>
            c.State.Equals("ESTABLISHED", StringComparison.OrdinalIgnoreCase));
        var listening = snapshot.Connections.Count(c => c.IsListening);
        var other = Math.Max(0, snapshot.Connections.Count - established - listening);

        ConnectionSlices.Clear();
        ConnectionSlices.Add(new ChartSlice
        {
            Label = "已建立",
            Value = established,
            Brush = UiBrushes.Accent
        });
        ConnectionSlices.Add(new ChartSlice
        {
            Label = "监听中",
            Value = listening,
            Brush = UiBrushes.AccentBlue
        });
        ConnectionSlices.Add(new ChartSlice
        {
            Label = "其他",
            Value = other,
            Brush = UiBrushes.Purple
        });

        var grouped = snapshot.Connections
            .Where(c => !string.IsNullOrWhiteSpace(c.ProcessName))
            .GroupBy(c => c.ProcessName, StringComparer.OrdinalIgnoreCase)
            .Select(g => new { Name = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Name)
            .Take(5)
            .ToList();

        TopProcessBars.Clear();
        var maximum = grouped.Count == 0 ? 1 : grouped[0].Count;
        var palette = new[] { UiBrushes.Accent, UiBrushes.AccentBlue, UiBrushes.Purple, UiBrushes.Warning };
        for (var index = 0; index < grouped.Count; index++)
        {
            var item = grouped[index];
            TopProcessBars.Add(new ProcessBar
            {
                Name = item.Name,
                Count = item.Count,
                BarWidth = Math.Max(10, item.Count * 188d / maximum),
                Brush = palette[index % palette.Length]
            });
        }

        OnPropertyChanged(nameof(ConnectionTotalText));
        OnPropertyChanged(nameof(HasTopProcessBars));
        OnPropertyChanged(nameof(NoTopProcessBars));
        OnPropertyChanged(nameof(TrafficPeakText));
    }

    private void ApplyFindings(MonitoringSnapshot snapshot)
    {
        var visible = snapshot.Findings
            .Where(f => _settings.ShowInformationalFindings || f.Severity != FindingSeverity.Info)
            .ToList();
        ReplaceCollection(Findings, visible);
        ReplaceCollection(OverviewFindings, visible.Take(4));
    }

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }

    private static void AppendTrafficSeries(ObservableCollection<double> series, double value)
    {
        series.Add(Math.Max(0, value));
        while (series.Count > 42)
        {
            series.RemoveAt(0);
        }
    }

    private static string FormatRate(double bytesPerSecond)
    {
        if (bytesPerSecond < 1024) return $"{bytesPerSecond:0} B/s";
        if (bytesPerSecond < 1024 * 1024) return $"{bytesPerSecond / 1024:0.0} KB/s";
        if (bytesPerSecond < 1024L * 1024 * 1024) return $"{bytesPerSecond / (1024 * 1024):0.0} MB/s";
        return $"{bytesPerSecond / (1024L * 1024 * 1024):0.0} GB/s";
    }

    private static string FormatBytes(double bytes)
    {
        if (bytes < 1024) return $"{bytes:0} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024:0.0} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024 * 1024):0.0} MB";
        return $"{bytes / (1024L * 1024 * 1024):0.0} GB";
    }

    private void RefreshConnectionView()
    {
        _connectionsView.Refresh();
        OnPropertyChanged(nameof(FilteredConnectionCount));
        OnPropertyChanged(nameof(ConnectionFilterSummary));
        OnPropertyChanged(nameof(NoFilteredConnections));
    }

    private bool FilterConnection(object item)
    {
        if (item is not TcpConnectionInfo connection)
        {
            return false;
        }

        if (OnlySuspiciousConnections && !connection.IsProxyRelated)
        {
            return false;
        }

        var state = ConnectionStateFilter;
        if (state == "已建立" && connection.State != "ESTABLISHED")
        {
            return false;
        }

        if (state == "监听中" && connection.State != "LISTEN")
        {
            return false;
        }

        if (state == "其他" && connection.State is "ESTABLISHED" or "LISTEN")
        {
            return false;
        }

        var search = ConnectionSearch.Trim();
        if (search.Length == 0)
        {
            return true;
        }

        return connection.ProcessName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               connection.LocalEndpoint.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               connection.RemoteEndpoint.Contains(search, StringComparison.OrdinalIgnoreCase) ||
               connection.ProcessId.ToString().Contains(search, StringComparison.OrdinalIgnoreCase) ||
               connection.Tag.Contains(search, StringComparison.OrdinalIgnoreCase);
    }

    private bool FilterHistory(object item)
    {
        if (item is not HistoryEvent historyEvent)
        {
            return false;
        }

        return HistoryFilter switch
        {
            "高 / 严重" => historyEvent.Severity is "high" or "critical",
            "中" => historyEvent.Severity == "medium",
            "低 / 提示" => historyEvent.Severity is "low" or "info",
            _ => true
        };
    }

    // ------------------------------ History ------------------------------
    private void RecordChanges(MonitoringSnapshot snapshot)
    {
        if (!_baselineCaptured)
        {
            _baselineCaptured = true;
            _knownFindings = snapshot.Findings.ToDictionary(f => f.Code, f => f, StringComparer.Ordinal);
            _knownFindingCodes = _knownFindings.Keys.ToHashSet(StringComparer.Ordinal);
            _lastRiskKey = snapshot.RiskKey;
            _lastRiskTitle = snapshot.RiskTitle;

            if (snapshot.Findings.Count > 0)
            {
                AddHistory(new HistoryEvent
                {
                    Category = "首次扫描",
                    Severity = snapshot.RiskKey,
                    Title = $"首次扫描：{snapshot.RiskTitle}",
                    Detail = $"发现 {snapshot.Findings.Count} 项特征，代理暴露指数 {snapshot.ExposureScore}。"
                });
            }

            return;
        }

        var currentCodes = snapshot.Findings.Select(f => f.Code).ToHashSet(StringComparer.Ordinal);
        var newCodes = currentCodes.Except(_knownFindingCodes, StringComparer.Ordinal).ToList();
        var removedCodes = _knownFindingCodes.Except(currentCodes, StringComparer.Ordinal).ToList();

        foreach (var code in newCodes)
        {
            var finding = snapshot.Findings.First(f => f.Code == code);
            if (finding.Severity < FindingSeverity.Medium)
            {
                continue;
            }

            AddHistory(new HistoryEvent
            {
                Category = finding.Category,
                Severity = finding.SeverityKey,
                Title = finding.Title,
                Detail = $"{finding.Description} {finding.Evidence}".Trim()
            });
        }

        foreach (var code in removedCodes)
        {
            if (!_knownFindings.TryGetValue(code, out var previous) || previous.Severity < FindingSeverity.Medium)
            {
                continue;
            }

            AddHistory(new HistoryEvent
            {
                Category = previous.Category,
                Severity = "low",
                Title = "特征已消失：" + previous.Title,
                Detail = "本次扫描未再匹配到该项代理/VPN 特征。"
            });
        }

        if (!string.Equals(snapshot.RiskKey, _lastRiskKey, StringComparison.Ordinal))
        {
            AddHistory(new HistoryEvent
            {
                Category = "状态变化",
                Severity = snapshot.RiskKey,
                Title = $"网络状态：{_lastRiskTitle} → {snapshot.RiskTitle}",
                Detail = snapshot.RiskDescription
            });

            if (_settings.NotifyOnChange && snapshot.RiskKey is "high" or "critical")
            {
                NotificationRequested?.Invoke("网络环境发生变化", snapshot.RiskTitle);
            }
        }
        else
        {
            foreach (var code in newCodes)
            {
                var finding = snapshot.Findings.First(f => f.Code == code);
                if (_settings.NotifyOnChange && finding.Severity >= FindingSeverity.High)
                {
                    NotificationRequested?.Invoke("检测到代理相关特征", finding.Title);
                    break;
                }
            }
        }

        _knownFindings = snapshot.Findings.ToDictionary(f => f.Code, f => f, StringComparer.Ordinal);
        _knownFindingCodes = currentCodes;
        _lastRiskKey = snapshot.RiskKey;
        _lastRiskTitle = snapshot.RiskTitle;
    }

    private void AddHistory(HistoryEvent historyEvent)
    {
        _historyStore.Append(historyEvent);
        History.Insert(0, historyEvent);
        RecentEvents.Insert(0, historyEvent);
        while (History.Count > 400)
        {
            History.RemoveAt(History.Count - 1);
        }

        while (RecentEvents.Count > 5)
        {
            RecentEvents.RemoveAt(RecentEvents.Count - 1);
        }

        _historyView.Refresh();
        OnPropertyChanged(nameof(HistoryCountText));
        OnPropertyChanged(nameof(NoHistoryEvents));
        OnPropertyChanged(nameof(FilteredHistoryCount));
        OnPropertyChanged(nameof(NoFilteredHistoryEvents));
        OnPropertyChanged(nameof(HistoryFilterSummary));
        OnPropertyChanged(nameof(HistoryEmptyHint));
        OnPropertyChanged(nameof(NoRecentEvents));
        OnPropertyChanged(nameof(RecentEventCountText));
    }

    // ------------------------------ Navigation & actions ------------------------------
    private void Navigate(string page)
    {
        if (page is not ("Dashboard" or "Connections" or "ProxyVpn" or "Network" or "Ping" or "LanScan" or "History" or "Settings"))
        {
            return;
        }

        CurrentPage = page;
        if (page == "LanScan")
        {
            RefreshLanSubnets();
        }
    }

    private void SaveSettings()
    {
        if (_suppressSettingsSave)
        {
            return;
        }

        _settingsStore.Save(_settings);
    }

    private void ResetSettings()
    {
        var hadBackgroundGuard = _guardStatus.Enabled;
        _suppressSettingsSave = true;
        _settings = new AppSettings();
        _engine.SetInterval(_settings.RefreshSeconds);
        _suppressSettingsSave = false;
        _settingsStore.Save(_settings);
        if (_snapshot is not null)
        {
            ApplyFindings(_snapshot);
        }

        OnPropertyChanged(string.Empty);
        if (hadBackgroundGuard)
        {
            _ = ApplyBackgroundGuardAsync(false);
        }

        AddHistory(new HistoryEvent
        {
            Category = "系统",
            Severity = "info",
            Title = "设置已恢复默认",
            Detail = "刷新间隔恢复为 3 秒，后台守护和自动出口检测已关闭。"
        });
    }

    private void CopyPublicIp()
    {
        if (EgressSuccess && !string.IsNullOrWhiteSpace(_egress?.Ip))
        {
            Clipboard.SetText(_egress.Ip);
        }
    }

    private void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.DataDirectory}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            AppPaths.LogError("OpenDataFolder", ex);
        }
    }

    private void ExportConnections()
    {
        if (_snapshot is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "导出网络连接",
            Filter = "CSV 文件 (*.csv)|*.csv",
            FileName = $"网络连接_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var builder = new StringBuilder();
            builder.AppendLine("进程,PID,协议,本地地址,远端地址,状态,代理关联,标签");
            foreach (var item in Connections)
            {
                builder.AppendLine(string.Join(",",
                    Csv(item.ProcessName),
                    item.ProcessId.ToString(),
                    Csv(item.Protocol),
                    Csv(item.LocalEndpoint),
                    Csv(item.RemoteEndpoint),
                    Csv(item.StateText),
                    item.IsProxyRelated ? "是" : "否",
                    Csv(item.Tag)));
            }

            File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(true));
            MessageBox.Show($"已导出 {Connections.Count} 条连接。", "网络哨兵", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppPaths.LogError("ExportConnections", ex);
            MessageBox.Show("导出失败：" + ex.Message, "网络哨兵", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportReport()
    {
        if (_snapshot is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "导出诊断报告",
            Filter = "文本文件 (*.txt)|*.txt",
            FileName = $"网络哨兵_诊断报告_{DateTime.Now:yyyyMMdd_HHmmss}.txt",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            File.WriteAllText(dialog.FileName, BuildReport(_snapshot), new UTF8Encoding(true));
            MessageBox.Show("诊断报告已导出。", "网络哨兵", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppPaths.LogError("ExportReport", ex);
            MessageBox.Show("导出失败：" + ex.Message, "网络哨兵", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportHistory()
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出监测日志",
            Filter = "CSV 文件 (*.csv)|*.csv",
            FileName = $"监测日志_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var builder = new StringBuilder();
            builder.AppendLine("时间,类别,级别,标题,详情");
            foreach (var item in History.OrderByDescending(x => x.Timestamp))
            {
                builder.AppendLine(string.Join(",",
                    Csv(item.DateTimeText),
                    Csv(item.Category),
                    Csv(item.SeverityText),
                    Csv(item.Title),
                    Csv(item.Detail)));
            }

            File.WriteAllText(dialog.FileName, builder.ToString(), new UTF8Encoding(true));
            MessageBox.Show($"已导出 {History.Count} 条日志。", "网络哨兵", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppPaths.LogError("ExportHistory", ex);
            MessageBox.Show("导出失败：" + ex.Message, "网络哨兵", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ClearHistory()
    {
        if (MessageBox.Show("确定要清空本机监测日志吗？此操作不会影响网络设置。", "网络哨兵",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _historyStore.Clear();
        History.Clear();
        RecentEvents.Clear();
        _historyView.Refresh();
        OnPropertyChanged(nameof(HistoryCountText));
        OnPropertyChanged(nameof(NoHistoryEvents));
        OnPropertyChanged(nameof(FilteredHistoryCount));
        OnPropertyChanged(nameof(NoFilteredHistoryEvents));
        OnPropertyChanged(nameof(HistoryFilterSummary));
        OnPropertyChanged(nameof(HistoryEmptyHint));
        OnPropertyChanged(nameof(NoRecentEvents));
        OnPropertyChanged(nameof(RecentEventCountText));
    }

    private static string Csv(string value)
    {
        return "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
    }

    private string BuildReport(MonitoringSnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.AppendLine("网络哨兵 NetSentry · 网络环境诊断报告");
        builder.AppendLine("生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        builder.AppendLine(new string('=', 62));
        builder.AppendLine($"代理暴露指数：{snapshot.ExposureScore} / 100（{RiskLevelText}）");
        builder.AppendLine($"状态：{snapshot.RiskTitle}");
        builder.AppendLine($"说明：{snapshot.RiskDescription}");
        builder.AppendLine($"VPN 检测：{(snapshot.VpnDetected ? "是" : "否")}   代理检测：{(snapshot.ProxyDetected ? "是" : "否")}");
        builder.AppendLine();
        builder.AppendLine("【网络概况】");
        builder.AppendLine($"默认网卡：{snapshot.DefaultAdapterName}");
        builder.AppendLine($"接口地址：{snapshot.DefaultInterfaceIp}");
        builder.AppendLine($"默认网关：{snapshot.DefaultGateway}");
        builder.AppendLine($"DNS：{snapshot.DnsSummary}");
        builder.AppendLine($"默认流量：{DefaultRouteStatusText}");
        builder.AppendLine($"活动连接：{snapshot.EstablishedCount}   监听：{snapshot.ListeningCount}   代理关联：{snapshot.SuspiciousConnectionCount}");
        builder.AppendLine();
        builder.AppendLine("【系统代理】");
        builder.AppendLine($"WinINET：{(snapshot.ProxySettings.WinInetEnabled ? "已启用" : "未启用")}  {snapshot.ProxySettings.WinInetServer}");
        builder.AppendLine($"PAC：{PacUrlText}");
        builder.AppendLine($"WinHTTP：{WinHttpProxyText}");
        builder.AppendLine($"代理环境变量：{EnvProxyText.Replace("\n", " | ")}");
        builder.AppendLine();
        builder.AppendLine("【VPN / 隧道网卡】");
        foreach (var adapter in snapshot.Adapters.Where(a => a.IsVpn))
        {
            builder.AppendLine($"- {adapter.Name} | {adapter.Description} | {adapter.StatusText} | {adapter.Ipv4} | {adapter.Gateway}");
        }

        if (snapshot.AdapterNames.Length == 0)
        {
            builder.AppendLine("- 无活动 VPN 隧道");
        }

        builder.AppendLine();
        builder.AppendLine("【识别到的代理 / VPN 程序】");
        if (snapshot.ProxyClients.Count == 0)
        {
            builder.AppendLine("- 未发现");
        }
        else
        {
            foreach (var client in snapshot.ProxyClients)
            {
                builder.AppendLine($"- {client.Name} ({client.ProcessName}.exe, PID {client.ProcessId}) [{client.Category}]");
            }
        }

        builder.AppendLine();
        builder.AppendLine("【检测发现】");
        if (snapshot.Findings.Count == 0)
        {
            builder.AppendLine("- 未发现代理/VPN 特征");
        }
        else
        {
            foreach (var finding in snapshot.Findings)
            {
                builder.AppendLine($"[{finding.SeverityText}] {finding.Title}（+{finding.Score}）");
                builder.AppendLine($"  {finding.Description}");
                builder.AppendLine($"  证据：{finding.Evidence}");
            }
        }

        builder.AppendLine();
        builder.AppendLine("【公网出口】");
        if (_egress is { Success: true })
        {
            builder.AppendLine($"IP：{_egress.Ip}");
            builder.AppendLine($"位置：{_egress.LocationText}");
            builder.AppendLine($"网络：{_egress.NetworkText}");
            builder.AppendLine($"WARP：{PublicWarpText}   数据源标记代理：{_egress.IsProxy}   数据中心：{_egress.IsDatacenter}");
        }
        else
        {
            builder.AppendLine(_egress?.Error ?? "尚未检测");
        }

        builder.AppendLine();
        builder.AppendLine(new string('-', 62));
        builder.AppendLine("说明：本工具只做本地只读监测，不会修改代理、路由、DNS 或 VPN 连接。");
        builder.AppendLine("检测基于本机网卡、路由表、TCP 表、注册表、进程与可选公网出口查询，");
        builder.AppendLine("无法覆盖路由器级透明代理、远程网关等完全不在本机留下痕迹的场景。");
        return builder.ToString();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _engine.SnapshotAvailable -= OnEngineSnapshot;
        _engine.StatusChanged -= OnEngineStatusChanged;
        _engine.ScanFailed -= OnEngineScanFailed;
        _engine.Dispose();
        _pingCancellation?.Cancel();
        _pingCancellation?.Dispose();
        _lanCancellation?.Cancel();
        _lanCancellation?.Dispose();
    }
}
