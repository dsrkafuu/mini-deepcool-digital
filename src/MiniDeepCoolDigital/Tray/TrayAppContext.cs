using Microsoft.Win32;
using MiniDeepCoolDigital.Configuration;
using MiniDeepCoolDigital.Devices;
using MiniDeepCoolDigital.Diagnostics;
using MiniDeepCoolDigital.Display;
using MiniDeepCoolDigital.Sensors;

namespace MiniDeepCoolDigital.Tray;

internal sealed class TrayAppContext : ApplicationContext
{
  private const string AppTitle = "Mini DeepCool Digital";
  private const int MaxTooltipLength = 127;

  private readonly NativeTrayHost _host;
  private readonly DisplayWorker _worker;
  private IReadOnlyList<DeviceChoice> _devices = [];
  private IReadOnlyList<GpuChoice> _gpus = [];
  private AppSettings _settings;
  private string _status = "正在初始化…";
  private DiagnosticsForm? _diagnosticsForm;
  private bool _menuOpen;
  private bool _startupEnabled;
  private bool _startupBusy;
  private bool _exiting;
  private bool _disposed;

  public TrayAppContext()
  {
    NativeTrayMenu.EnableDarkMode();
    _settings = SettingsStore.Load(out var warning);
    _host = new NativeTrayHost(AppTitle);
    _host.MenuRequested += ShowMenu;
    _worker = new DisplayWorker(_settings);
    _worker.StatusChanged += value => Post(() => SetStatus(value));
    _worker.ChoicesChanged += (devices, gpus) => Post(() => (_devices, _gpus) = (devices, gpus));
    SystemEvents.PowerModeChanged += OnPowerModeChanged;
    SystemEvents.SessionEnding += OnSessionEnding;
    if (warning is not null) SetStatus(warning);
    _worker.Start();
    UpdateStartupAsync(repairPath: true);
  }

  private void ShowMenu(Point position)
  {
    if (_menuOpen || _exiting) return;
    _menuOpen = true;
    try
    {
      var items = TrayMenu.Build(_settings, _status, _devices, _gpus, _startupEnabled, _startupBusy,
        Change, _worker.Rescan, () => UpdateStartupAsync(toggle: true), ShowDiagnosticsAsync, ExitAsync);
      NativeTrayMenu.Show(_host.Handle, position, items);
    }
    catch (Exception error)
    {
      SetStatus("菜单打开失败：" + error.Message);
    }
    finally
    {
      _menuOpen = false;
      UpdateStartupAsync();
    }
  }

  private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
  {
    if (e.Mode == PowerModes.Resume && !_exiting) _worker.Rescan();
  }

  private void OnSessionEnding(object? sender, SessionEndingEventArgs e) => Post(ExitAsync);

  private void SetStatus(string status)
  {
    if (_disposed) return;
    _status = status;
    _host.UpdateTooltip(FormatTooltip(status));
  }

  internal static string FormatTooltip(string status)
  {
    var combined = string.IsNullOrWhiteSpace(status) ? AppTitle : $"{AppTitle}\n{status}";
    return combined.Length <= MaxTooltipLength
      ? combined
      : combined[..(MaxTooltipLength - 1)] + "…";
  }

  private void Change(AppSettings settings)
  {
    _settings = settings.Validated();
    try { SettingsStore.Save(_settings); }
    catch (Exception error) { SetStatus("配置保存失败：" + error.Message); }
    _worker.Update(_settings);
  }

  private async void UpdateStartupAsync(bool toggle = false, bool repairPath = false)
  {
    if (_startupBusy || _exiting) return;
    _startupBusy = true;
    try
    {
      var desired = !_startupEnabled;
      _startupEnabled = await Task.Run(() =>
        toggle ? StartupTask.SetEnabled(desired) : StartupTask.Refresh(repairPath));
    }
    catch (Exception error)
    {
      if (_exiting || _disposed) return;
      if (toggle)
        MessageBox.Show(error.Message, "开机启动设置失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
      else if (repairPath)
        SetStatus("开机启动检查失败：" + error.Message);
    }
    finally { _startupBusy = false; }
  }

  private async void ShowDiagnosticsAsync()
  {
    try
    {
      var details = await _worker.DescribeAsync();
      Post(() => ShowDiagnosticsDialog(details));
    }
    catch (Exception error)
    {
      Post(() => MessageBox.Show($"获取诊断信息失败：{error.Message}", AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error));
    }
  }

  private void ShowDiagnosticsDialog(string details)
  {
    if (_disposed || _exiting) return;
    if (_diagnosticsForm is null)
    {
      _diagnosticsForm = new DiagnosticsForm(AppTitle, _worker.DescribeAsync);
      _diagnosticsForm.FormClosed += (_, _) => _diagnosticsForm = null;
    }
    _diagnosticsForm.ShowDetails(details);
  }

  private async void ExitAsync()
  {
    if (_exiting) return;
    _exiting = true;
    if (!_disposed)
    {
      _host.RemoveIcon();
      _diagnosticsForm?.Close();
    }
    try { await _worker.StopAsync(); }
    catch { /* Best effort shutdown. */ }
    finally { ExitThread(); }
  }

  protected override void Dispose(bool disposing)
  {
    if (!_disposed && disposing)
    {
      _disposed = true;
      SystemEvents.PowerModeChanged -= OnPowerModeChanged;
      SystemEvents.SessionEnding -= OnSessionEnding;
      _host.MenuRequested -= ShowMenu;
      _host.RemoveIcon();
      _diagnosticsForm?.Dispose();
      _diagnosticsForm = null;
      try { _worker.StopAsync().GetAwaiter().GetResult(); } catch { /* Best effort shutdown. */ }
      _host.Dispose();
    }
    base.Dispose(disposing);
  }

  private void Post(Action action)
  {
    if (_disposed || _host.IsDisposed || !_host.IsHandleCreated) return;
    try { _host.BeginInvoke(action); }
    catch (Exception error) when (error is InvalidOperationException or ObjectDisposedException) { /* UI is closing. */ }
  }
}
