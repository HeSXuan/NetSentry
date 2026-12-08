using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using NetSentry.Core.Models;

namespace NetSentry.Core.Services;

/// <summary>
/// Installs an opt-in per-user Task Scheduler entry that starts NetSentry at
/// logon with --background and restarts it after an unexpected exit.
/// </summary>
public sealed class BackgroundGuardService
{
    public const string TaskName = "NetSentry Background Monitor";

    public BackgroundGuardStatus GetStatus()
    {
        try
        {
            var taskFile = Path.Combine(Environment.SystemDirectory, "Tasks", TaskName);
            if (!File.Exists(taskFile))
            {
                return new BackgroundGuardStatus(false, "后台守护未启用。", TaskName);
            }

            try
            {
                var document = XDocument.Load(taskFile);
                var ns = XNamespace.Get("http://schemas.microsoft.com/windows/2004/02/mit/task");
                var command = document.Descendants(ns + "Command").FirstOrDefault()?.Value ?? string.Empty;
                var arguments = document.Descendants(ns + "Arguments").FirstOrDefault()?.Value ?? string.Empty;
                var workingDirectory = document.Descendants(ns + "WorkingDirectory").FirstOrDefault()?.Value ?? string.Empty;
                var expected = BuildLaunchCommand();

                if (!SamePath(command, expected.Command) ||
                    !string.Equals(arguments.Trim(), expected.Arguments.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    !SamePath(workingDirectory, expected.WorkingDirectory))
                {
                    return new BackgroundGuardStatus(
                        false,
                        "检测到旧版本后台任务；启用后台守护时会更新到当前程序。",
                        TaskName);
                }

                return new BackgroundGuardStatus(true, "后台守护已启用：登录时自动启动，异常退出后自动重启。", TaskName);
            }
            catch (UnauthorizedAccessException)
            {
                // Some hardened systems do not let a standard user read the
                // task XML. Do not churn the task just because we cannot audit it.
                return new BackgroundGuardStatus(true, "后台守护已启用。", TaskName);
            }
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Guard.Query", ex);
            return new BackgroundGuardStatus(false, "无法查询计划任务：" + ex.Message, TaskName);
        }
    }

    private static bool SamePath(string left, string right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    public BackgroundGuardStatus Enable()
    {
        try
        {
            var (command, arguments, workingDirectory) = BuildLaunchCommand();
            var user = GetCurrentUser();
            var xmlPath = Path.Combine(AppPaths.DataDirectory, "background-task.xml");
            var xml = BuildTaskXml(command, arguments, workingDirectory, user);
            File.WriteAllText(xmlPath, xml, Encoding.Unicode);

            var result = RunSchtasks($"/Create /TN {Quote(TaskName)} /XML {Quote(xmlPath)} /F");
            if (result.ExitCode != 0)
            {
                var message = $"创建计划任务失败（退出码 {result.ExitCode}）。{Trim(result.Output)}";
                AppPaths.Log("Guard.Enable", message);
                return new BackgroundGuardStatus(false, message, TaskName);
            }

            return new BackgroundGuardStatus(true, "后台守护已启用：登录时自动启动，异常退出后自动重启。", TaskName);
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Guard.Enable", ex);
            return new BackgroundGuardStatus(false, "启用后台守护失败：" + ex.Message, TaskName);
        }
    }

    public BackgroundGuardStatus Disable()
    {
        try
        {
            var result = RunSchtasks($"/Delete /TN {Quote(TaskName)} /F");
            if (result.ExitCode != 0 && !result.Output.Contains("找不到", StringComparison.OrdinalIgnoreCase) &&
                !result.Output.Contains("cannot find", StringComparison.OrdinalIgnoreCase))
            {
                return new BackgroundGuardStatus(true, $"删除计划任务失败（退出码 {result.ExitCode}）。{Trim(result.Output)}", TaskName);
            }

            return new BackgroundGuardStatus(false, "后台守护已关闭。", TaskName);
        }
        catch (Exception ex)
        {
            AppPaths.LogError("Guard.Disable", ex);
            return new BackgroundGuardStatus(false, "关闭后台守护失败：" + ex.Message, TaskName);
        }
    }

    private static string BuildTaskXml(string command, string arguments, string workingDirectory, string user)
    {
        var escapedUser = SecurityElement.Escape(user) ?? user;
        var escapedCommand = SecurityElement.Escape(command) ?? command;
        var escapedArguments = SecurityElement.Escape(arguments) ?? arguments;
        var escapedWorkingDirectory = SecurityElement.Escape(workingDirectory) ?? workingDirectory;

        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo>
    <Description>网络哨兵后台监测与异常自动恢复。由用户在设置中启用。</Description>
    <URI>\{SecurityElement.Escape(TaskName)}</URI>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{escapedUser}</UserId>
      <Delay>PT5S</Delay>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author">
      <UserId>{escapedUser}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
    <RestartOnFailure>
      <Interval>PT1M</Interval>
      <Count>3</Count>
    </RestartOnFailure>
  </Settings>
  <Actions Context="Author">
    <Exec>
      <Command>{escapedCommand}</Command>
      <Arguments>{escapedArguments}</Arguments>
      <WorkingDirectory>{escapedWorkingDirectory}</WorkingDirectory>
    </Exec>
  </Actions>
</Task>
""";
    }

    private static (string Command, string Arguments, string WorkingDirectory) BuildLaunchCommand()
    {
        var baseDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var appExe = Path.Combine(baseDirectory, "NetSentry.exe");
        if (File.Exists(appExe))
        {
            return (appExe, "--background", baseDirectory);
        }

        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) &&
            string.Equals(Path.GetFileName(processPath), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            var entryAssembly = Assembly.GetEntryAssembly()?.Location;
            if (!string.IsNullOrWhiteSpace(entryAssembly))
            {
                return (processPath, $"\"{entryAssembly}\" --background", baseDirectory);
            }
        }

        if (!string.IsNullOrWhiteSpace(processPath))
        {
            return (processPath, "--background", baseDirectory);
        }

        throw new InvalidOperationException("无法确定 NetSentry 的可执行文件路径。");
    }

    private static string GetCurrentUser()
    {
        try
        {
            return WindowsIdentity.GetCurrent().Name;
        }
        catch
        {
            return $"{Environment.UserDomainName}\\{Environment.UserName}";
        }
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        Encoding consoleEncoding;
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            consoleEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch
        {
            consoleEncoding = Encoding.UTF8;
        }

        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = consoleEncoding,
                StandardErrorEncoding = consoleEncoding,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            }
        };

        process.Start();
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(10000))
        {
            try
            {
                process.Kill(true);
            }
            catch
            {
                // Ignore termination failures.
            }

            return (-1, "计划任务命令超时。");
        }

        var output = outputTask.GetAwaiter().GetResult() + Environment.NewLine + errorTask.GetAwaiter().GetResult();
        return (process.ExitCode, output.Trim());
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    private static string Trim(string value)
    {
        var singleLine = string.Join(" ", value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        return singleLine.Length <= 300 ? singleLine : singleLine[..300] + "…";
    }
}
