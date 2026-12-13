using Microsoft.VisualStudio.TestTools.UnitTesting;
using MiniDeepCoolDigital.Tray;

namespace MiniDeepCoolDigital.Tests;

[TestClass]
public sealed class TrayAppContextTests
{
  [TestMethod]
  public void FormatTooltip_TruncatesToWinFormsLimit()
  {
    var tooltip = TrayAppContext.FormatTooltip(new string('A', 200));

    Assert.AreEqual(127, tooltip.Length);
    Assert.IsTrue(tooltip.EndsWith('…'));
  }

  [TestMethod]
  public void LoadTrayIcon_LoadsEmbeddedIcon()
  {
    using var icon = TrayAppContext.LoadTrayIcon();

    Assert.IsTrue(icon.Width > 0 && icon.Height > 0);
  }
}
