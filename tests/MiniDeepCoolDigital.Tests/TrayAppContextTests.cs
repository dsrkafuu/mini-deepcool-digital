using MiniDeepCoolDigital.Configuration;
using MiniDeepCoolDigital.Display;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MiniDeepCoolDigital.Tray;

namespace MiniDeepCoolDigital.Tests;

[TestClass]
public sealed class TrayAppContextTests
{
  [TestMethod]
  public void FormatTooltip_TruncatesToShellLimit()
  {
    var tooltip = TrayAppContext.FormatTooltip(new string('A', 200));

    Assert.AreEqual(127, tooltip.Length);
    Assert.IsTrue(tooltip.EndsWith('…'));
  }

  [TestMethod]
  [DataRow(16)]
  [DataRow(20)]
  [DataRow(28)]
  [DataRow(32)]
  [DataRow(44)]
  [DataRow(64)]
  public void LoadsEmbeddedIconAtTaskbarSize(int pixels)
  {
    using var icon = NativeTrayHost.LoadIcon(pixels);
    Assert.AreEqual(pixels, icon.Width);
    Assert.AreEqual(pixels, icon.Height);
  }

  [TestMethod]
  public void MenuReflectsSelectionAndKeepsDeviceActionsSeparate()
  {
    var settings = new AppSettings { Mode = DisplayMode.Gpu, UpdateSeconds = 3, DevicePath = "dev2" };
    var scans = 0;
    var items = TrayMenu.Build(settings, "在线", [new("dev1", "CH270"), new("dev2", "CH270")],
      [new("gpu1", "A & B")], true, true, s => settings = s, () => scans++, () => {}, () => {}, () => {});

    Assert.IsTrue(items.Single(i => i.Text == "GPU").Checked);
    var startup = items.Single(i => i.Text == "开机启动");
    Assert.IsTrue(startup.Checked);
    Assert.IsFalse(startup.Enabled);
    Assert.AreEqual("3 秒", items.Single(i => i.Text == "更新频率").Children!.Single(i => i.Checked).Text);
    var devices = items.Single(i => i.Text == "设备").Children!;
    Assert.AreEqual("CH270 · 2", devices.Single(i => i.Checked).Text);
    devices.Single(i => i.Text == "重新扫描").Click!();
    Assert.AreEqual(1, scans);
    items.Single(i => i.Text == "CPU").Click!();
    Assert.AreEqual(DisplayMode.Cpu, settings.Mode);
    Assert.AreEqual("dev2", settings.DevicePath);
    Assert.AreEqual(3, settings.UpdateSeconds);
  }
}
