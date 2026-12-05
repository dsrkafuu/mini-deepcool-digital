using MiniDeepCoolDigital.Tray;

namespace MiniDeepCoolDigital;

internal static class Program
{
  [STAThread]
  private static void Main()
  {
    using var instance = new Mutex(true, "Local\\MiniDeepCoolDigital", out var firstInstance);
    if (!firstInstance) return;
    ApplicationConfiguration.Initialize();
    try
    {
      using var context = new TrayAppContext();
      Application.Run(context);
    }
    catch (Exception error)
    {
      MessageBox.Show($"启动失败：{error.Message}", "Mini DeepCool Digital", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
  }
}
