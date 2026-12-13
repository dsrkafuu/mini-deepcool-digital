using MiniDeepCoolDigital.Configuration;
using MiniDeepCoolDigital.Devices;
using MiniDeepCoolDigital.Display;
using MiniDeepCoolDigital.Sensors;

namespace MiniDeepCoolDigital.Tray;

internal static class TrayMenu
{
  public static IReadOnlyList<TrayMenuItem> Build(
    AppSettings settings, string status, IReadOnlyList<DeviceChoice> devices, IReadOnlyList<GpuChoice> gpus,
    bool startupEnabled, bool startupBusy, Action<AppSettings> change, Action rescan,
    Action toggleStartup, Action diagnostics, Action exit)
  {
    TrayMenuItem Device(string text, string? path) =>
      new(text, () => change(settings with { DevicePath = path }), settings.DevicePath == path);
    TrayMenuItem Gpu(string text, string? id) =>
      new(text, () => change(settings with { GpuIdentifier = id }), settings.GpuIdentifier == id);
    TrayMenuItem Mode(DisplayMode mode) =>
      new(mode == DisplayMode.Cpu ? "CPU" : "GPU", () => change(settings with { Mode = mode }), settings.Mode == mode);
    TrayMenuItem Interval(int seconds) =>
      new($"{seconds} 秒", () => change(settings with { UpdateSeconds = seconds }), settings.UpdateSeconds == seconds);

    return
    [
      new(status, Enabled: false),
      TrayMenuItem.Separator,
      Mode(DisplayMode.Cpu),
      Mode(DisplayMode.Gpu),
      new("持续更新数显", () => change(settings with { DisplayEnabled = !settings.DisplayEnabled }), settings.DisplayEnabled),
      new("更新频率", Children: [Interval(1), Interval(3), Interval(5)]),
      TrayMenuItem.Separator,
      new("设备", Children:
      [
        Device("自动选择", null),
        .. devices.Select((d, i) => Device($"{d.Name} · {i + 1}", d.Path)),
        TrayMenuItem.Separator,
        new("重新扫描", rescan)
      ]),
      new("GPU 来源", Children: [Gpu("自动选择", null), .. gpus.Select(g => Gpu(g.Name, g.Identifier))]),
      TrayMenuItem.Separator,
      new("开机启动", toggleStartup, startupEnabled, Enabled: !startupBusy),
      new("诊断信息…", diagnostics),
      new("退出", exit)
    ];
  }
}
