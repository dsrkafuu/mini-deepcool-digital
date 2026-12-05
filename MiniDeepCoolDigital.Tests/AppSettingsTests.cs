using MiniDeepCoolDigital.Configuration;
using MiniDeepCoolDigital.Display;
using MiniDeepCoolDigital.Tray;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MiniDeepCoolDigital.Tests;

[TestClass]
public sealed class AppSettingsTests
{
  [TestMethod]
  public void Validated_ResetsUnsupportedUpdateInterval()
  {
    Assert.AreEqual(1, new AppSettings().UpdateSeconds);
    Assert.AreEqual(1, new AppSettings { UpdateSeconds = 7 }.Validated().UpdateSeconds);
    Assert.AreEqual(1, new AppSettings { UpdateSeconds = 10 }.Validated().UpdateSeconds);
  }

  [TestMethod]
  public void Validated_KeepsSupportedUpdateIntervals()
  {
    foreach (var seconds in new[] { 1, 3, 5 })
      Assert.AreEqual(seconds, new AppSettings { UpdateSeconds = seconds }.Validated().UpdateSeconds);
  }

  [TestMethod]
  public void Validated_ResetsUnsupportedMode()
  {
    Assert.AreEqual(DisplayMode.Cpu, new AppSettings { Mode = (DisplayMode)99 }.Validated().Mode);
  }

  [TestMethod]
  public void SettingsStore_RoundTripsValidSettings()
  {
    var path = Path.Combine(Path.GetTempPath(), $"MiniDeepCoolDigital-{Guid.NewGuid():N}", "config.json");
    try
    {
      var expected = new AppSettings
      {
        Mode = DisplayMode.Gpu,
        UpdateSeconds = 5,
        DisplayEnabled = false,
        DevicePath = @"\\?\hid#vid_3633&pid_0016",
        GpuIdentifier = "/gpu-nvidia/0"
      };
      SettingsStore.Save(path, expected);
      var loaded = SettingsStore.Load(path, out var warning);

      Assert.IsNull(warning);
      Assert.AreEqual(expected, loaded);
    }
    finally
    {
      var dir = Path.GetDirectoryName(path);
      if (dir is not null && Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }
  }

  [TestMethod]
  public void SettingsStore_ReturnsDefaultsWithWarningOnCorruptJson()
  {
    var path = Path.Combine(Path.GetTempPath(), $"MiniDeepCoolDigital-{Guid.NewGuid():N}.json");
    try
    {
      File.WriteAllText(path, "{ broken json");
      var loaded = SettingsStore.Load(path, out var warning);

      Assert.IsNotNull(warning);
      Assert.AreEqual(new AppSettings(), loaded);
    }
    finally
    {
      if (File.Exists(path)) File.Delete(path);
    }
  }

  [TestMethod]
  public void FormatTooltip_TruncatesToWinFormsLimit()
  {
    var longStatus = new string('A', 200);
    var tooltip = TrayAppContext.FormatTooltip(longStatus);

    Assert.IsTrue(tooltip.Length <= 127);
    Assert.IsTrue(tooltip.EndsWith('…'));
  }
}
