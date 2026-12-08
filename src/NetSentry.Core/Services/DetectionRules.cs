using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

public static class DetectionRules
{
    /// <summary>
    /// Ports that are strongly associated with local proxy cores. General web
    /// ports such as 8080 or 8888 are deliberately excluded to avoid false alarms.
    /// </summary>
    public static readonly HashSet<int> StrongProxyPorts = new()
    {
        1080, 1081, 1086, 1087, 1088, 1089, 1090,
        2080, 2081, 3128, 3129,
        7890, 7891, 7892, 7893, 7897, 7898,
        8118, 8123,
        9050, 9051, 9090, 9091,
        10808, 10809, 10810,
        20170, 20171, 20172,
        20808, 20809
    };

    public static bool IsStrongProxyPort(int port) => StrongProxyPorts.Contains(port);
}
