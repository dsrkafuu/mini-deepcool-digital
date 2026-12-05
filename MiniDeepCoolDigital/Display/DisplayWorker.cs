using System.Threading.Channels;
using MiniDeepCoolDigital.Configuration;
using MiniDeepCoolDigital.Devices;
using MiniDeepCoolDigital.Sensors;

namespace MiniDeepCoolDigital.Display;

internal interface ISensorSource : IDisposable
{
  void Open();
  IReadOnlyList<GpuChoice> Gpus { get; }
  DisplaySample Read(DisplayMode mode, string? gpuIdentifier);
  string Describe();
}

internal interface IDisplaySink : IDisposable
{
  void Write(byte[] report);
}

internal sealed class DisplayWorker
{
  private readonly Channel<WorkerCommand> _commands = Channel.CreateUnbounded<WorkerCommand>(
    new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
  private readonly CancellationTokenSource _stop = new();
  private readonly Func<ISensorSource> _createSensors;
  private readonly Func<IReadOnlyList<DeviceChoice>> _enumerateDevices;
  private readonly Func<string, IDisplaySink> _openDevice;
  private readonly TimeSpan _scanInterval;
  private Task? _runTask;
  private AppSettings _settings;
  private string? _lastStatus;
  private int _stopped;

  public event Action<string>? StatusChanged;
  public event Action<IReadOnlyList<DeviceChoice>, IReadOnlyList<GpuChoice>>? ChoicesChanged;

  public DisplayWorker(AppSettings initial)
    : this(initial, () => new HardwareSensors(), Ch270Device.Enumerate, Ch270Device.Open, TimeSpan.FromSeconds(10))
  {
  }

  internal DisplayWorker(
    AppSettings initial,
    Func<ISensorSource> createSensors,
    Func<IReadOnlyList<DeviceChoice>> enumerateDevices,
    Func<string, IDisplaySink> openDevice,
    TimeSpan scanInterval)
  {
    _settings = initial.Validated();
    _createSensors = createSensors;
    _enumerateDevices = enumerateDevices;
    _openDevice = openDevice;
    _scanInterval = scanInterval;
  }

  public void Start()
  {
    if (_runTask is not null) return;
    _runTask = Task.Run(RunAsync);
  }

  public void Update(AppSettings settings) => _commands.Writer.TryWrite(new UpdateCommand(settings.Validated()));
  public void Rescan() => _commands.Writer.TryWrite(new RescanCommand());

  public Task<string> DescribeAsync()
  {
    var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    if (!_commands.Writer.TryWrite(new DescribeCommand(result))) result.SetResult("工作者已停止");
    return result.Task;
  }

  public async Task StopAsync()
  {
    if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
    _stop.Cancel();
    _commands.Writer.TryComplete();
    if (_runTask is not null) await _runTask;
    else DrainPendingCommands();
    _stop.Dispose();
  }

  private async Task RunAsync()
  {
    using var sensors = _createSensors();
    IDisplaySink? device = null;
    string? openedPath = null;
    IReadOnlyList<DeviceChoice> devices = [];
    var lastScan = DateTimeOffset.MinValue;
    var forceScan = true;
    var scanFailed = false;

    try
    {
      while (!_stop.IsCancellationRequested)
      {
        var shouldScan = forceScan ||
          (_settings.DisplayEnabled && (device is null || scanFailed) &&
           DateTimeOffset.UtcNow - lastScan >= _scanInterval);

        if (shouldScan)
        {
          try
          {
            sensors.Open();
            devices = _enumerateDevices();
            lastScan = DateTimeOffset.UtcNow;
            forceScan = false;
            scanFailed = false;
            ChoicesChanged?.Invoke(devices, sensors.Gpus);
          }
          catch (Exception error)
          {
            lastScan = DateTimeOffset.UtcNow;
            forceScan = false;
            scanFailed = true;
            devices = [];
            CloseDevice(ref device, ref openedPath);
            Publish($"设备或传感器初始化失败：{error.Message}");
          }
        }

        TimeSpan? waitDelay;
        if (!_settings.DisplayEnabled)
        {
          CloseDevice(ref device, ref openedPath);
          if (!scanFailed) Publish("已暂停更新");
          waitDelay = null;
        }
        else if (scanFailed)
        {
          waitDelay = _scanInterval;
        }
        else
        {
          var selected = _settings.DevicePath is null
            ? devices.FirstOrDefault()
            : devices.FirstOrDefault(candidate => candidate.Path == _settings.DevicePath);
          if (selected?.Path != openedPath) CloseDevice(ref device, ref openedPath);

          if (selected is null)
          {
            Publish("未找到 CH270 DIGITAL");
            var elapsed = DateTimeOffset.UtcNow - lastScan;
            var remaining = _scanInterval - elapsed;
            waitDelay = remaining > TimeSpan.FromMilliseconds(200) ? remaining : _scanInterval;
          }
          else
          {
            try
            {
              var sample = sensors.Read(_settings.Mode, _settings.GpuIdentifier);
              var report = Ch270Protocol.Encode(sample);
              if (device is null)
              {
                device = _openDevice(selected.Path);
                openedPath = selected.Path;
              }
              device.Write(report);
              Publish($"CH270 · {_settings.Mode.ToString().ToUpperInvariant()} · {_settings.UpdateSeconds} 秒更新");
            }
            catch (IOException error)
            {
              CloseDevice(ref device, ref openedPath);
              forceScan = true;
              Publish($"更新失败：{error.Message}");
            }
            catch (Exception error)
            {
              CloseDevice(ref device, ref openedPath);
              Publish($"更新失败：{error.Message}");
            }

            waitDelay = TimeSpan.FromSeconds(_settings.UpdateSeconds);
          }
        }

        await WaitForNextCycleAsync(waitDelay, sensors, () => forceScan = true);
      }
    }
    finally
    {
      CloseDevice(ref device, ref openedPath);
      DrainPendingCommands();
    }
  }

  private async Task WaitForNextCycleAsync(TimeSpan? waitDelay, ISensorSource sensors, Action requestScan)
  {
    var deadline = waitDelay is { } duration ? DateTimeOffset.UtcNow + duration : (DateTimeOffset?)null;
    while (!_stop.IsCancellationRequested)
    {
      WorkerCommand command;
      if (deadline is { } until)
      {
        var remaining = until - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        timeout.CancelAfter(remaining);
        try { command = await _commands.Reader.ReadAsync(timeout.Token); }
        catch (OperationCanceledException) { return; }
        catch (ChannelClosedException) { return; }
      }
      else
      {
        try { command = await _commands.Reader.ReadAsync(_stop.Token); }
        catch (OperationCanceledException) { return; }
        catch (ChannelClosedException) { return; }
      }

      var wake = ApplyCommand(command, sensors, requestScan);
      while (_commands.Reader.TryRead(out var pending))
        wake |= ApplyCommand(pending, sensors, requestScan);
      if (wake) return;
    }
  }

  private bool ApplyCommand(WorkerCommand command, ISensorSource sensors, Action requestScan)
  {
    switch (command)
    {
      case UpdateCommand update:
        if (!_settings.DisplayEnabled && update.Settings.DisplayEnabled) requestScan();
        _settings = update.Settings;
        return true;
      case RescanCommand:
        requestScan();
        return true;
      case DescribeCommand describe:
        try { describe.Result.TrySetResult(sensors.Describe()); }
        catch (Exception error) { describe.Result.TrySetResult($"传感器诊断失败：{error.Message}"); }
        return false;
      default:
        return false;
    }
  }

  private void DrainPendingCommands()
  {
    while (_commands.Reader.TryRead(out var pending))
      if (pending is DescribeCommand describe)
        describe.Result.TrySetResult("工作者已停止");
  }

  private static void CloseDevice(ref IDisplaySink? device, ref string? openedPath)
  {
    device?.Dispose();
    device = null;
    openedPath = null;
  }

  private void Publish(string status)
  {
    if (status == _lastStatus) return;
    _lastStatus = status;
    StatusChanged?.Invoke(status);
  }

  private abstract record WorkerCommand;
  private sealed record UpdateCommand(AppSettings Settings) : WorkerCommand;
  private sealed record RescanCommand : WorkerCommand;
  private sealed record DescribeCommand(TaskCompletionSource<string> Result) : WorkerCommand;
}
