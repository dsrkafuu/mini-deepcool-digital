using Microsoft.Win32;
using MiniDeepCoolDigital.Configuration;
using MiniDeepCoolDigital.Devices;
using MiniDeepCoolDigital.Display;
using MiniDeepCoolDigital.Sensors;

namespace MiniDeepCoolDigital.Tray;

internal sealed class TrayAppContext : ApplicationContext
{
  private const string AppTitle = "Mini DeepCool Digital";
  private const int MaxTooltipLength = 127;
  private static readonly object AutoChoiceTag = new();

  private readonly Form _dispatcher = new() { ShowInTaskbar = false };
  private readonly NotifyIcon _icon;
  private readonly Icon _trayIcon;
  private readonly ContextMenuStrip _menu = new();
  private readonly DisplayWorker _worker;
  private readonly ToolStripMenuItem _status = new("正在初始化…") { Enabled = false };
  private readonly ToolStripMenuItem _devices = new("设备");
  private readonly ToolStripMenuItem _gpus = new("GPU 来源");
  private readonly ToolStripMenuItem _display = new("持续更新数显");
  private readonly ToolStripMenuItem _cpu = new("CPU");
  private readonly ToolStripMenuItem _gpu = new("GPU");
  private readonly ToolStripMenuItem _startup = new("开机启动");
  private readonly Dictionary<int, ToolStripMenuItem> _intervals = [];
  private IReadOnlyList<DeviceChoice>? _shownDevices;
  private IReadOnlyList<GpuChoice>? _shownGpus;
  private AppSettings _settings;
  private Form? _diagnosticsForm;
  private TextBox? _diagnosticsBox;
  private bool _menuOpen;
  private bool _startupBusy;
  private bool _exiting;
  private bool _disposed;

  public TrayAppContext()
  {
    NativeTrayMenu.EnableDarkMode();
    _ = _dispatcher.Handle;
    _settings = SettingsStore.Load(out var warning);
    _worker = new DisplayWorker(_settings);
    _worker.StatusChanged += value => Post(() => SetStatus(value));
    _worker.ChoicesChanged += (devices, gpus) => Post(() => UpdateChoices(devices, gpus));

    _menu.Items.Add(_status);
    _menu.Items.Add(new ToolStripSeparator());
    _menu.Items.Add(_devices);
    _menu.Items.Add(_gpus);
    _menu.Items.Add(new ToolStripSeparator());
    _menu.Items.Add(_display);
    _display.Click += (_, _) => Change(_settings with { DisplayEnabled = !_settings.DisplayEnabled });

    var modes = new ToolStripMenuItem("显示模式");
    modes.DropDownItems.AddRange([_cpu, _gpu]);
    _cpu.Click += (_, _) => Change(_settings with { Mode = DisplayMode.Cpu });
    _gpu.Click += (_, _) => Change(_settings with { Mode = DisplayMode.Gpu });
    _menu.Items.Add(modes);

    var frequencies = new ToolStripMenuItem("更新频率");
    foreach (var seconds in new[] { 1, 3, 5 })
    {
      var item = new ToolStripMenuItem($"{seconds} 秒");
      item.Click += (_, _) => Change(_settings with { UpdateSeconds = seconds });
      _intervals.Add(seconds, item);
      frequencies.DropDownItems.Add(item);
    }
    _menu.Items.Add(frequencies);
    _menu.Items.Add(new ToolStripSeparator());
    _startup.Click += (_, _) => ToggleStartupAsync();
    _menu.Items.Add(_startup);
    _menu.Items.Add(new ToolStripMenuItem("诊断信息…", null, (_, _) => ShowDiagnosticsAsync()));
    _menu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) => ExitAsync()));

    RebuildDeviceChoices([]);
    RebuildGpuChoices([]);
    SyncChecks();

    try
    {
      _trayIcon = LoadTrayIcon();
    }
    catch
    {
      _menu.Dispose();
      _dispatcher.Dispose();
      throw;
    }

    _icon = new NotifyIcon
    {
      Icon = _trayIcon,
      Text = AppTitle,
      Visible = true
    };
    _icon.MouseUp += OnTrayMouseUp;

    SystemEvents.PowerModeChanged += OnPowerModeChanged;
    SystemEvents.SessionEnding += OnSessionEnding;
    SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

    if (warning is not null) SetStatus(warning);
    _worker.Start();
    RefreshStartupStateAsync();
  }

  private void OnTrayMouseUp(object? sender, MouseEventArgs e)
  {
    if (e.Button != MouseButtons.Right || _menuOpen || _exiting) return;
    _menuOpen = true;
    try
    {
      NativeTrayMenu.Show(_dispatcher.Handle, Cursor.Position, _menu.Items);
    }
    catch (Exception error)
    {
      SetStatus("菜单打开失败：" + error.Message);
    }
    finally
    {
      _menuOpen = false;
      if (!_exiting) RefreshStartupStateAsync();
    }
  }

  private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
  {
    if (e.Mode == PowerModes.Resume && !_exiting) _worker.Rescan();
  }

  private void OnSessionEnding(object? sender, SessionEndingEventArgs e) => Post(ExitAsync);

  private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
  {
    if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
      Post(NativeTrayMenu.RefreshTheme);
  }

  private void SetStatus(string status)
  {
    if (_disposed) return;
    _status.Text = status;
    _icon.Text = FormatTooltip(status);
  }

  internal static string FormatTooltip(string status)
  {
    var combined = string.IsNullOrWhiteSpace(status) ? AppTitle : $"{AppTitle}\n{status}";
    return combined.Length <= MaxTooltipLength
      ? combined
      : combined[..(MaxTooltipLength - 1)] + "…";
  }

  private void UpdateChoices(IReadOnlyList<DeviceChoice> devices, IReadOnlyList<GpuChoice> gpus)
  {
    if (_disposed) return;
    if (_shownDevices is null || !_shownDevices.SequenceEqual(devices))
    {
      _shownDevices = devices.ToArray();
      RebuildDeviceChoices(devices);
    }
    if (_shownGpus is null || !_shownGpus.SequenceEqual(gpus))
    {
      _shownGpus = gpus.ToArray();
      RebuildGpuChoices(gpus);
    }
  }

  private void RebuildDeviceChoices(IReadOnlyList<DeviceChoice> devices)
  {
    ClearChoices(_devices);
    var automatic = new ToolStripMenuItem("自动选择")
    {
      Checked = _settings.DevicePath is null,
      Tag = AutoChoiceTag
    };
    automatic.Click += (_, _) => Change(_settings with { DevicePath = null });
    _devices.DropDownItems.Add(automatic);
    for (var index = 0; index < devices.Count; index++)
    {
      var device = devices[index];
      var item = new ToolStripMenuItem($"{device.Name} · {index + 1}")
      {
        Checked = _settings.DevicePath == device.Path,
        Tag = device.Path
      };
      item.Click += (_, _) => Change(_settings with { DevicePath = device.Path });
      _devices.DropDownItems.Add(item);
    }
    _devices.DropDownItems.Add(new ToolStripSeparator());
    _devices.DropDownItems.Add(new ToolStripMenuItem("重新扫描", null, (_, _) => _worker.Rescan()));
  }

  private void RebuildGpuChoices(IReadOnlyList<GpuChoice> gpus)
  {
    ClearChoices(_gpus);
    var autoGpu = new ToolStripMenuItem("自动选择")
    {
      Checked = _settings.GpuIdentifier is null,
      Tag = AutoChoiceTag
    };
    autoGpu.Click += (_, _) => Change(_settings with { GpuIdentifier = null });
    _gpus.DropDownItems.Add(autoGpu);
    foreach (var gpu in gpus)
    {
      var item = new ToolStripMenuItem(gpu.Name)
      {
        Checked = _settings.GpuIdentifier == gpu.Identifier,
        Tag = gpu.Identifier
      };
      item.Click += (_, _) => Change(_settings with { GpuIdentifier = gpu.Identifier });
      _gpus.DropDownItems.Add(item);
    }
  }

  private static void ClearChoices(ToolStripMenuItem menu)
  {
    var oldItems = menu.DropDownItems.Cast<ToolStripItem>().ToArray();
    menu.DropDownItems.Clear();
    foreach (var item in oldItems) item.Dispose();
  }

  private void Change(AppSettings settings)
  {
    _settings = settings.Validated();
    SyncChecks();
    foreach (var item in _devices.DropDownItems.OfType<ToolStripMenuItem>())
    {
      if (ReferenceEquals(item.Tag, AutoChoiceTag)) item.Checked = _settings.DevicePath is null;
      else if (item.Tag is string path) item.Checked = path == _settings.DevicePath;
    }
    foreach (var item in _gpus.DropDownItems.OfType<ToolStripMenuItem>())
    {
      if (ReferenceEquals(item.Tag, AutoChoiceTag)) item.Checked = _settings.GpuIdentifier is null;
      else if (item.Tag is string id) item.Checked = id == _settings.GpuIdentifier;
    }
    try { SettingsStore.Save(_settings); }
    catch (Exception error) { SetStatus("配置保存失败：" + error.Message); }
    _worker.Update(_settings);
  }

  private void SyncChecks()
  {
    _display.Checked = _settings.DisplayEnabled;
    _cpu.Checked = _settings.Mode == DisplayMode.Cpu;
    _gpu.Checked = _settings.Mode == DisplayMode.Gpu;
    foreach (var (seconds, item) in _intervals) item.Checked = _settings.UpdateSeconds == seconds;
  }

  private static Icon LoadTrayIcon()
  {
    using var resource = typeof(TrayAppContext).Assembly.GetManifestResourceStream("MiniDeepCoolDigital.Assets.DeepCool.ico")
      ?? throw new InvalidOperationException("缺少托盘图标资源");
    return new Icon(resource, SystemInformation.SmallIconSize);
  }

  private async void RefreshStartupStateAsync()
  {
    if (_startupBusy || _exiting) return;
    try
    {
      var enabled = await Task.Run(StartupTask.IsEnabled);
      Post(() =>
      {
        if (!_disposed && !_startupBusy) _startup.Checked = enabled;
      });
    }
    catch
    {
      // Keep the last known menu state if Task Scheduler query fails transiently.
    }
  }

  private async void ToggleStartupAsync()
  {
    if (_startupBusy || _exiting) return;
    _startupBusy = true;
    _startup.Enabled = false;
    try
    {
      var enabled = await Task.Run(() =>
      {
        if (StartupTask.IsEnabled()) StartupTask.Disable();
        else StartupTask.Enable(Environment.ProcessPath ?? throw new InvalidOperationException("无法确定程序路径"));
        return StartupTask.IsEnabled();
      });
      if (!_disposed) _startup.Checked = enabled;
    }
    catch (Exception error)
    {
      MessageBox.Show(error.Message, "开机启动设置失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
    finally
    {
      _startupBusy = false;
      if (!_disposed) _startup.Enabled = true;
    }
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
    if (_diagnosticsForm is not null && !_diagnosticsForm.IsDisposed)
    {
      if (_diagnosticsBox is not null) _diagnosticsBox.Text = details;
      if (_diagnosticsForm.WindowState == FormWindowState.Minimized)
        _diagnosticsForm.WindowState = FormWindowState.Normal;
      _diagnosticsForm.Activate();
      return;
    }

    var font = new Font("Consolas", 9.5f);
    var textBox = new TextBox
    {
      Dock = DockStyle.Fill,
      Multiline = true,
      ReadOnly = true,
      ScrollBars = ScrollBars.Both,
      WordWrap = false,
      Font = font,
      Text = details
    };

    var refreshButton = new Button { Text = "刷新", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
    var copyButton = new Button { Text = "复制", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
    var closeButton = new Button { Text = "关闭", AutoSize = true, Padding = new Padding(8, 2, 8, 2) };

    var buttons = new FlowLayoutPanel
    {
      Dock = DockStyle.Bottom,
      FlowDirection = FlowDirection.RightToLeft,
      AutoSize = true,
      Padding = new Padding(8)
    };
    buttons.Controls.AddRange([closeButton, copyButton, refreshButton]);

    var form = new Form
    {
      Text = $"传感器诊断 - {AppTitle}",
      Icon = _trayIcon,
      StartPosition = FormStartPosition.CenterScreen,
      Size = new Size(640, 480),
      MinimumSize = new Size(460, 320),
      CancelButton = closeButton
    };
    form.Controls.Add(textBox);
    form.Controls.Add(buttons);

    refreshButton.Click += async (_, _) =>
    {
      refreshButton.Enabled = false;
      try
      {
        var updated = await _worker.DescribeAsync();
        if (!form.IsDisposed) textBox.Text = updated;
      }
      catch (Exception error)
      {
        if (!form.IsDisposed) textBox.Text = $"传感器诊断失败：{error.Message}";
      }
      finally
      {
        if (!form.IsDisposed) refreshButton.Enabled = true;
      }
    };
    copyButton.Click += (_, _) =>
    {
      try { Clipboard.SetText(textBox.Text); }
      catch (Exception error) { MessageBox.Show(form, $"复制失败：{error.Message}", AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    };
    closeButton.Click += (_, _) => form.Close();
    form.FormClosed += (_, _) =>
    {
      _diagnosticsForm = null;
      _diagnosticsBox = null;
      font.Dispose();
      form.Dispose();
    };

    _diagnosticsForm = form;
    _diagnosticsBox = textBox;
    form.Show();
    form.Activate();
  }

  private async void ExitAsync()
  {
    if (_exiting) return;
    _exiting = true;
    if (!_disposed)
    {
      _icon.Visible = false;
      if (_diagnosticsForm is not null && !_diagnosticsForm.IsDisposed) _diagnosticsForm.Close();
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
      SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
      _icon.MouseUp -= OnTrayMouseUp;
      _icon.Visible = false;
      if (_diagnosticsForm is not null && !_diagnosticsForm.IsDisposed) _diagnosticsForm.Dispose();
      _diagnosticsForm = null;
      _diagnosticsBox = null;
      try { _worker.StopAsync().GetAwaiter().GetResult(); } catch { /* Best effort shutdown. */ }
      _icon.Dispose();
      _trayIcon.Dispose();
      _menu.Dispose();
      _dispatcher.Dispose();
    }
    base.Dispose(disposing);
  }

  private void Post(Action action)
  {
    if (_disposed || _dispatcher.IsDisposed || !_dispatcher.IsHandleCreated) return;
    try { _dispatcher.BeginInvoke(action); }
    catch (Exception error) when (error is InvalidOperationException or ObjectDisposedException) { /* UI is closing. */ }
  }
}
