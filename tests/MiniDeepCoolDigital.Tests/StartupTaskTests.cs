using System.Xml.Linq;
using MiniDeepCoolDigital.Configuration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MiniDeepCoolDigital.Tests;

[TestClass]
public sealed class StartupTaskTests
{
  [TestMethod]
  public void TaskRunsForInteractiveUserAtHighestAvailablePrivilege()
  {
    var executable = Path.Combine(Path.GetTempPath(), "Mini DeepCool", "MiniDeepCoolDigital.exe");
    var task = StartupTask.BuildXml(executable, "S-1-5-21-123");
    var ns = (XNamespace)"http://schemas.microsoft.com/windows/2004/02/mit/task";

    Assert.AreEqual("S-1-5-21-123", task.Descendants(ns + "LogonTrigger").Elements(ns + "UserId").Single().Value);
    Assert.AreEqual("InteractiveToken", task.Descendants(ns + "LogonType").Single().Value);
    Assert.AreEqual("HighestAvailable", task.Descendants(ns + "RunLevel").Single().Value);
    Assert.AreEqual("IgnoreNew", task.Descendants(ns + "MultipleInstancesPolicy").Single().Value);
    Assert.AreEqual("PT0S", task.Descendants(ns + "ExecutionTimeLimit").Single().Value);
    Assert.AreEqual(Path.GetFullPath(executable), task.Descendants(ns + "Command").Single().Value);
  }

  [TestMethod]
  public void MovingExecutableUpdatesOnlyCommandAndWorkingDirectory()
  {
    const string path = @"D:\软件 & Tools\MiniDeepCoolDigital.exe";
    var task = StartupTask.BuildXml(@"C:\旧目录\MiniDeepCoolDigital.exe", "S-1-5-21-123");
    Assert.IsTrue(StartupTask.TryUpdatePath(task, path, out var changed));
    Assert.IsTrue(changed);
    Assert.IsTrue(XNode.DeepEquals(StartupTask.BuildXml(path, "S-1-5-21-123"), task));
    Assert.IsTrue(StartupTask.TryUpdatePath(task, path.ToUpperInvariant(), out changed));
    Assert.IsFalse(changed);
  }

  [TestMethod]
  public void RepairsMissingOrStaleWorkingDirectoryEvenIfCommandMatches()
  {
    const string path = @"C:\Apps\MiniDeepCoolDigital.exe";
    var task = StartupTask.BuildXml(path, "S-1-5-21-123");
    var ns = task.Root!.Name.Namespace;
    var directory = task.Descendants(ns + "WorkingDirectory").Single();
    directory.Value = @"C:\Old";
    Assert.IsTrue(StartupTask.TryUpdatePath(task, path, out var changed));
    Assert.IsTrue(changed);
    Assert.AreEqual(@"C:\Apps", directory.Value);
    directory.Remove();
    Assert.IsTrue(StartupTask.TryUpdatePath(task, path, out changed));
    Assert.IsTrue(changed);
    Assert.AreEqual(@"C:\Apps", task.Descendants(ns + "WorkingDirectory").Single().Value);
  }

  [TestMethod]
  [DataRow("Settings", "Enabled", "false")]
  [DataRow("LogonTrigger", "Enabled", "false")]
  [DataRow("Exec", "Arguments", "--custom")]
  public void DoesNotMigrateDisabledOrCustomTasks(string parent, string field, string value)
  {
    var task = StartupTask.BuildXml(@"C:\Old\MiniDeepCoolDigital.exe", "S-1-5-21-123");
    var ns = task.Root!.Name.Namespace;
    task.Descendants(ns + parent).Single().SetElementValue(ns + field, value);
    var before = task.ToString();
    Assert.IsFalse(StartupTask.TryUpdatePath(task, @"D:\App.exe", out var changed));
    Assert.IsFalse(changed);
    Assert.AreEqual(before, task.ToString());
  }
}
