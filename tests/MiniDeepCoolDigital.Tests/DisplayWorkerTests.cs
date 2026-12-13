using System.Collections.Concurrent;
using MiniDeepCoolDigital.Configuration;
using MiniDeepCoolDigital.Devices;
using MiniDeepCoolDigital.Display;
using MiniDeepCoolDigital.Sensors;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MiniDeepCoolDigital.Tests;

[TestClass]
public sealed class DisplayWorkerTests
{
  [TestMethod]
  public async Task InitError_IsNotOverwrittenByDeviceNotFound()
  {
    var sensors = new FakeSensorSource { ThrowOnOpen = new InvalidOperationException("驱动异常") };
    var statuses = new ConcurrentQueue<string>();
    var firstStatus = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    var worker = new DisplayWorker(
      new AppSettings { Mode = DisplayMode.Cpu, UpdateSeconds = 1 },
      () => sensors,
      () => [],
      _ => throw new InvalidOperationException("should not open"),
      TimeSpan.FromSeconds(10));

    worker.StatusChanged += status =>
    {
      statuses.Enqueue(status);
      firstStatus.TrySetResult();
    };

    worker.Start();
    await firstStatus.Task.WaitAsync(TimeSpan.FromSeconds(2));
    await Task.Delay(50);
    await worker.StopAsync();

    var recorded = statuses.ToArray();
    Assert.AreEqual(1, recorded.Length);
    StringAssert.Contains(recorded[0], "设备或传感器初始化失败：驱动异常");
  }

  [TestMethod]
  public async Task ModeSwitchAndPause_CancelWaitImmediatelyAndStopWritingWhenPaused()
  {
    var sensors = new FakeSensorSource();
    var sink = new FakeDisplaySink();
    var firstCpuFrame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var firstGpuFrame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var pausedStatus = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    sink.Written += report =>
    {
      if (report[6] == 2) firstCpuFrame.TrySetResult();
      if (report[6] == 4) firstGpuFrame.TrySetResult();
    };

    var enumerateCount = 0;
    var worker = new DisplayWorker(
      new AppSettings { Mode = DisplayMode.Cpu, UpdateSeconds = 5, DisplayEnabled = true },
      () => sensors,
      () =>
      {
        Interlocked.Increment(ref enumerateCount);
        return [new DeviceChoice("dev-1", "CH270 DIGITAL")];
      },
      _ => sink,
      TimeSpan.FromSeconds(10));

    worker.StatusChanged += status =>
    {
      if (status == "已暂停更新") pausedStatus.TrySetResult();
    };

    worker.Start();
    await firstCpuFrame.Task.WaitAsync(TimeSpan.FromSeconds(2));

    worker.Update(new AppSettings { Mode = DisplayMode.Gpu, UpdateSeconds = 5, DisplayEnabled = true });
    await firstGpuFrame.Task.WaitAsync(TimeSpan.FromSeconds(2));

    worker.Update(new AppSettings { Mode = DisplayMode.Gpu, UpdateSeconds = 1, DisplayEnabled = false });
    await pausedStatus.Task.WaitAsync(TimeSpan.FromSeconds(2));

    Assert.IsTrue(sink.Disposed);
    var writesAfterPause = sink.Reports.Count;
    var description = await worker.DescribeAsync().WaitAsync(TimeSpan.FromSeconds(2));
    Assert.AreEqual("fake-diagnostics", description);
    Assert.AreEqual(writesAfterPause, sink.Reports.Count);
    Assert.AreEqual(1, enumerateCount);

    await worker.StopAsync();
  }

  [TestMethod]
  public async Task DescribeAsync_ReturnsStoppedAfterWorkerStops()
  {
    var worker = new DisplayWorker(
      new AppSettings { DisplayEnabled = false },
      () => new FakeSensorSource(),
      () => [],
      _ => new FakeDisplaySink(),
      TimeSpan.FromSeconds(10));

    await worker.StopAsync();
    var result = await worker.DescribeAsync().WaitAsync(TimeSpan.FromSeconds(2));
    Assert.AreEqual("工作者已停止", result);
    await worker.StopAsync(); // Idempotent stop
  }

  [TestMethod]
  public async Task WriteIoException_TriggersRescanAndReconnects()
  {
    var sensors = new FakeSensorSource();
    var firstSink = new FakeDisplaySink { ThrowOnWrite = new IOException("device unplugged") };
    var secondSink = new FakeDisplaySink();
    var reconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    secondSink.Written += _ => reconnected.TrySetResult();

    var openCount = 0;
    var scanCount = 0;
    var worker = new DisplayWorker(
      new AppSettings { Mode = DisplayMode.Cpu, UpdateSeconds = 1, DisplayEnabled = true },
      () => sensors,
      () =>
      {
        Interlocked.Increment(ref scanCount);
        return [new DeviceChoice("dev-1", "CH270 DIGITAL")];
      },
      _ => Interlocked.Increment(ref openCount) == 1 ? firstSink : secondSink,
      TimeSpan.FromSeconds(30));

    worker.Start();
    await reconnected.Task.WaitAsync(TimeSpan.FromSeconds(3));
    await worker.StopAsync();

    Assert.IsTrue(firstSink.Disposed);
    Assert.IsTrue(scanCount >= 2);
    Assert.IsTrue(secondSink.Reports.Count >= 1);
  }

  private sealed class FakeSensorSource : ISensorSource
  {
    public Exception? ThrowOnOpen { get; init; }
    public IReadOnlyList<GpuChoice> Gpus { get; } = [new("/gpu-nvidia/0", "RTX 5080")];

    public void Open()
    {
      if (ThrowOnOpen is not null) throw ThrowOnOpen;
    }

    public DisplaySample Read(DisplayMode mode, string? gpuIdentifier) =>
      new(mode, 50f, 60f, 25f, 4500f);

    public string Describe() => "fake-diagnostics";
    public void Dispose() { }
  }

  private sealed class FakeDisplaySink : IDisplaySink
  {
    public ConcurrentQueue<byte[]> Reports { get; } = new();
    public Exception? ThrowOnWrite { get; init; }
    public bool Disposed { get; private set; }
    public event Action<byte[]>? Written;

    public void Write(byte[] report)
    {
      if (ThrowOnWrite is not null) throw ThrowOnWrite;
      Reports.Enqueue(report);
      Written?.Invoke(report);
    }

    public void Dispose() => Disposed = true;
  }
}
