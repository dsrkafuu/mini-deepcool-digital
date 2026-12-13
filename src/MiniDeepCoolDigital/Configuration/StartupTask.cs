using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace MiniDeepCoolDigital.Configuration;

internal static class StartupTask
{
  private static readonly XNamespace TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";
  private const int CommandTimeoutMs = 10_000;

  public static string Name => @"\MiniDeepCoolDigital-" + GetCurrentUserSid();

  public static bool IsEnabled() => Run("/Query", "/TN", Name).ExitCode == 0;

  public static void Enable(string executablePath)
  {
    RequireAdministrator();
    var path = Path.GetFullPath(executablePath);
    if (!File.Exists(path)) throw new FileNotFoundException("应用程序文件不存在", path);

    var userId = GetCurrentUserSid();
    var temporary = Path.Combine(Path.GetTempPath(), $"MiniDeepCoolDigital-{Guid.NewGuid():N}.xml");
    try
    {
      WriteXml(temporary, BuildXml(path, userId));
      RunRequired("/Create", "/TN", Name, "/XML", temporary, "/F");
      RemoveLegacyRunEntry();
    }
    finally
    {
      if (File.Exists(temporary)) File.Delete(temporary);
    }
  }

  public static void Disable()
  {
    RequireAdministrator();
    if (IsEnabled()) RunRequired("/Delete", "/TN", Name, "/F");
    RemoveLegacyRunEntry();
  }

  internal static XDocument BuildXml(string executablePath, string userId)
  {
    var path = Path.GetFullPath(executablePath);
    var workingDirectory = Path.GetDirectoryName(path) ?? string.Empty;
    return new XDocument(new XDeclaration("1.0", "utf-16", null), new XElement(TaskNamespace + "Task",
      new XAttribute("version", "1.2"),
      new XElement(TaskNamespace + "RegistrationInfo",
        new XElement(TaskNamespace + "Description", "自动启动 MiniDeepCoolDigital 托盘数显软件。")),
      new XElement(TaskNamespace + "Triggers",
        new XElement(TaskNamespace + "LogonTrigger",
          new XElement(TaskNamespace + "Enabled", true),
          new XElement(TaskNamespace + "UserId", userId))),
      new XElement(TaskNamespace + "Principals",
        new XElement(TaskNamespace + "Principal",
          new XAttribute("id", "CurrentUser"),
          new XElement(TaskNamespace + "UserId", userId),
          new XElement(TaskNamespace + "LogonType", "InteractiveToken"),
          new XElement(TaskNamespace + "RunLevel", "HighestAvailable"))),
      new XElement(TaskNamespace + "Settings",
        new XElement(TaskNamespace + "MultipleInstancesPolicy", "IgnoreNew"),
        new XElement(TaskNamespace + "DisallowStartIfOnBatteries", false),
        new XElement(TaskNamespace + "StopIfGoingOnBatteries", false),
        new XElement(TaskNamespace + "ExecutionTimeLimit", "PT0S")),
      new XElement(TaskNamespace + "Actions",
        new XAttribute("Context", "CurrentUser"),
        new XElement(TaskNamespace + "Exec",
          new XElement(TaskNamespace + "Command", path),
          new XElement(TaskNamespace + "WorkingDirectory", workingDirectory)))));
  }

  internal static void WriteXml(string filePath, XDocument task)
  {
    using var writer = XmlWriter.Create(filePath, new XmlWriterSettings
    {
      Encoding = new UnicodeEncoding(false, true),
      Indent = true
    });
    task.Save(writer);
  }

  private static string GetCurrentUserSid()
  {
    using var identity = WindowsIdentity.GetCurrent();
    return identity.User?.Value ?? throw new InvalidOperationException("无法确定当前用户 SID");
  }

  private static void RequireAdministrator()
  {
    using var identity = WindowsIdentity.GetCurrent();
    if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
      throw new InvalidOperationException("请先以管理员身份运行程序，再设置开机启动");
  }

  private static void RemoveLegacyRunEntry()
  {
    using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
    key?.DeleteValue("MiniDeepCoolDigital", throwOnMissingValue: false);
  }

  private static void RunRequired(params string[] arguments)
  {
    var (exitCode, error) = Run(arguments);
    if (exitCode != 0)
    {
      var detail = string.IsNullOrWhiteSpace(error) ? $"错误码 {exitCode}" : $"错误码 {exitCode}：{error}";
      throw new InvalidOperationException($"计划任务操作失败，{detail}");
    }
  }

  private static (int ExitCode, string Error) Run(params string[] arguments)
  {
    var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
    {
      UseShellExecute = false,
      CreateNoWindow = true,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    };
    foreach (var argument in arguments) start.ArgumentList.Add(argument);
    using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动 Windows 任务计划程序工具");
    var stdoutTask = process.StandardOutput.ReadToEndAsync();
    var stderrTask = process.StandardError.ReadToEndAsync();
    if (!process.WaitForExit(CommandTimeoutMs))
    {
      try { process.Kill(entireProcessTree: true); } catch { /* Best effort cleanup. */ }
      throw new InvalidOperationException("Windows 任务计划程序操作超时");
    }
    Task.WaitAll([stdoutTask, stderrTask], 1000);
    var error = stderrTask.IsCompletedSuccessfully ? stderrTask.Result.Trim() : string.Empty;
    return (process.ExitCode, error);
  }
}
