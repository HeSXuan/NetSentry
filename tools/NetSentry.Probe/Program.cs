using System.Text;
using System.Text.Json;
using NetSentry.Core.Models;
using NetSentry.Core.Services;

Console.OutputEncoding = Encoding.UTF8;
if (args.Length > 0 && args[0].Equals("guard", StringComparison.OrdinalIgnoreCase))
{
    var guard = new BackgroundGuardService();
    var status = guard.GetStatus();
    Console.WriteLine($"Enabled : {status.Enabled}");
    Console.WriteLine($"Task    : {status.TaskName}");
    Console.WriteLine($"Message : {status.Message}");
    return;
}

var processList = System.Diagnostics.Process.GetProcesses();
Console.WriteLine($"Visible processes: {processList.Length}");
Console.WriteLine("Sample: " + string.Join(", ", processList.Take(12).Select(p => $"{p.ProcessName}:{p.Id}")));
var monitor = new NetworkMonitorService();
var snapshot = monitor.Collect();

Console.WriteLine("=== NetSentry snapshot ===");
Console.WriteLine($"Time             : {snapshot.Timestamp:yyyy-MM-dd HH:mm:ss}");
Console.WriteLine($"Score            : {snapshot.ExposureScore} ({snapshot.RiskKey})");
Console.WriteLine($"Risk             : {snapshot.RiskTitle}");
Console.WriteLine($"Description      : {snapshot.RiskDescription}");
Console.WriteLine($"VPN detected     : {snapshot.VpnDetected}");
Console.WriteLine($"Proxy detected   : {snapshot.ProxyDetected}");
Console.WriteLine($"Default adapter  : {snapshot.DefaultAdapterName} / {snapshot.DefaultInterfaceIp} / GW {snapshot.DefaultGateway}");
Console.WriteLine($"VPN default route: {snapshot.VpnDefaultRoute}");
Console.WriteLine($"DNS              : {snapshot.DnsSummary}");
Console.WriteLine($"Connections      : established={snapshot.EstablishedCount}, listening={snapshot.ListeningCount}, suspicious={snapshot.SuspiciousConnectionCount}");
Console.WriteLine($"Traffic          : down={snapshot.DownloadRate:0} B/s, up={snapshot.UploadRate:0} B/s");
Console.WriteLine();

Console.WriteLine("--- Adapters ---");
foreach (var adapter in snapshot.Adapters)
{
    Console.WriteLine($"{adapter.Name} | {adapter.Description} | {adapter.StatusText} | {adapter.Category} | {adapter.Ipv4} | GW {adapter.Gateway} | DNS {adapter.Dns}");
}

Console.WriteLine();
Console.WriteLine("--- Default routes ---");
foreach (var route in snapshot.Routes.Where(r => r.IsDefault))
{
    Console.WriteLine($"{route.DestinationCidr} -> {route.Gateway} via {route.InterfaceName} metric={route.Metric} vpn={route.IsVpnInterface}");
}

Console.WriteLine();
Console.WriteLine("--- Proxy settings ---");
Console.WriteLine($"WinINET={snapshot.ProxySettings.WinInetEnabled} server={snapshot.ProxySettings.WinInetServer} pac={snapshot.ProxySettings.PacUrl} autoDetect={snapshot.ProxySettings.AutoDetect}");
Console.WriteLine($"WinHTTP={snapshot.ProxySettings.WinHttpConfigured} server={snapshot.ProxySettings.WinHttpServer}");
Console.WriteLine($"Env={string.Join(", ", snapshot.ProxySettings.EnvironmentVariables.Select(x => x.Name + "=" + x.Value))}");

Console.WriteLine();
Console.WriteLine("--- Connection owners (first 8) ---");
foreach (var connection in snapshot.Connections.Take(8))
{
    Console.WriteLine($"{connection.ProcessName} PID={connection.ProcessId} {connection.LocalEndpoint} -> {connection.RemoteEndpoint} {connection.StateText}");
}

Console.WriteLine();
Console.WriteLine("--- Proxy clients ---");
foreach (var client in snapshot.ProxyClients)
{
    Console.WriteLine($"{client.Name} ({client.ProcessName}, {client.ProcessId}) [{client.Category}]");
}

Console.WriteLine();
Console.WriteLine("--- Local listeners on proxy ports ---");
foreach (var connection in snapshot.Connections.Where(c => c.IsSuspiciousPort && c.IsListening).Take(20))
{
    Console.WriteLine($"{connection.LocalEndpoint} {connection.ProcessName} PID={connection.ProcessId} tag={connection.Tag}");
}

Console.WriteLine();
Console.WriteLine("--- Findings ---");
foreach (var finding in snapshot.Findings)
{
    Console.WriteLine($"[{finding.SeverityText}] {finding.Title} ({finding.Score}) :: {finding.Evidence}");
}

if (snapshot.Warnings.Count > 0)
{
    Console.WriteLine();
    Console.WriteLine("--- Warnings ---");
    foreach (var warning in snapshot.Warnings)
    {
        Console.WriteLine(warning);
    }
}

Console.WriteLine();
Console.WriteLine("--- JSON ---");
var json = JsonSerializer.Serialize(new
{
    snapshot.Timestamp,
    snapshot.ExposureScore,
    snapshot.RiskKey,
    snapshot.RiskTitle,
    snapshot.VpnDetected,
    snapshot.ProxyDetected,
    snapshot.VpnDefaultRoute,
    snapshot.DefaultAdapterName,
    snapshot.DefaultInterfaceIp,
    snapshot.DefaultGateway,
    snapshot.DnsSummary,
    snapshot.EstablishedCount,
    snapshot.ListeningCount,
    snapshot.SuspiciousConnectionCount,
    Adapters = snapshot.Adapters.Select(a => new { a.Name, a.Description, a.Category, a.StatusText, a.Ipv4, a.Gateway, a.Dns, a.IsVpn, a.IsUp }),
    Routes = snapshot.Routes.Where(r => r.IsDefault).Select(r => new { r.DestinationCidr, r.Gateway, r.InterfaceName, r.Metric, r.IsVpnInterface }),
    Proxy = snapshot.ProxySettings,
    Clients = snapshot.ProxyClients.Select(c => new { c.Name, c.ProcessName, c.ProcessId, c.Category }),
    Findings = snapshot.Findings.Select(f => new { f.Title, f.Severity, f.Score, f.Evidence })
}, new JsonSerializerOptions { WriteIndented = true });
Console.WriteLine(json);
