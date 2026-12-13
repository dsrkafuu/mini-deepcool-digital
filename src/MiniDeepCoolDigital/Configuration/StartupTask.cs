using System.Security.Principal;
using System.Xml.Linq;
using Microsoft.Win32;

namespace MiniDeepCoolDigital.Configuration;

internal static class StartupTask
{
  private static readonly XNamespace TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";
  private const int TaskUpdate = 4;
  private const int TaskCreateOrUpdate = 6;
  private const int InteractiveToken = 3;

  public static bool Refresh(bool repairPath = false) => Sync(null, repairPath);

  public static bool SetEnabled(bool enabled) => Sync(enabled, false);

  private static bool Sync(bool? enabled, bool repairPath)
  {
    var path = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定程序路径");
    var sid = GetCurrentUserSid();
    var name = "MiniDeepCoolDigital-" + sid;
    dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
    service.Connect();
    dynamic folder = service.GetFolder(@"\");
    if (enabled.HasValue)
    {
      RequireAdministrator();
      if (enabled.Value)
      {
        folder.RegisterTask(name, BuildXml(path, sid).ToString(), TaskCreateOrUpdate, sid, null, InteractiveToken);
      }
      else
      {
        folder.DeleteTask(name, 0);
      }
      RemoveLegacyRunEntry();
    }

    XDocument task;
    try { task = XDocument.Parse((string)folder.GetTask(name).Xml); }
    catch (Exception error) when (error.HResult == unchecked((int)0x80070002)) { return false; }

    if (!TryUpdatePath(task, path, out var changed)) return false;
    if (!changed) return true;
    if (!repairPath) return false;

    // Update only an existing task. Never recreate a task removed since the query.
    RequireAdministrator();
    folder.RegisterTask(name, task.ToString(), TaskUpdate, sid, null, InteractiveToken);
    return true;
  }

  internal static bool TryUpdatePath(XDocument task, string executablePath, out bool changed)
  {
    changed = false;
    var ns = TaskNamespace;
    var root = task.Root;
    var triggers = root?.Element(ns + "Triggers");
    var trigger = triggers?.Element(ns + "LogonTrigger");
    var actions = root?.Element(ns + "Actions");
    var exec = actions?.Element(ns + "Exec");
    if (trigger is null || triggers!.Elements().Count() != 1 ||
        (bool?)trigger.Element(ns + "Enabled") == false ||
        (bool?)root?.Element(ns + "Settings")?.Element(ns + "Enabled") == false ||
        exec is null || actions!.Elements().Count() != 1 ||
        !string.IsNullOrWhiteSpace(exec.Element(ns + "Arguments")?.Value) ||
        string.IsNullOrWhiteSpace(exec.Element(ns + "Command")?.Value))
      return false;

    var path = Path.GetFullPath(executablePath);
    var directory = Path.GetDirectoryName(path)!;
    var command = exec.Element(ns + "Command")!.Value;
    var workingDirectory = exec.Element(ns + "WorkingDirectory")?.Value ?? "";
    if (string.Equals(command, path, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Path.TrimEndingDirectorySeparator(workingDirectory), directory, StringComparison.OrdinalIgnoreCase))
      return true;

    exec.SetElementValue(ns + "Command", path);
    exec.SetElementValue(ns + "WorkingDirectory", directory);
    changed = true;
    return true;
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
}
