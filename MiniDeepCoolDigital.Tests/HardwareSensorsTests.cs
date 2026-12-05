using LibreHardwareMonitor.Hardware;
using MiniDeepCoolDigital.Display;
using MiniDeepCoolDigital.Sensors;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MiniDeepCoolDigital.Tests;

[TestClass]
public sealed class HardwareSensorsTests
{
  [TestMethod]
  public void BuildCpuSample_MatchesAmdSensors()
  {
    SensorReading[] readings =
    [
      new(SensorType.Temperature, "Core (Tctl/Tdie)", 52.5f),
      new(SensorType.Power, "Package", 65.2f),
      new(SensorType.Load, "CPU Total", 0f),
      new(SensorType.Clock, "Cores (Average)", 4750f)
    ];

    var sample = HardwareSensors.BuildCpuSample(readings);
    Assert.AreEqual(DisplayMode.Cpu, sample.Mode);
    Assert.AreEqual(52.5f, sample.TemperatureC);
    Assert.AreEqual(65.2f, sample.PowerW);
    Assert.AreEqual(0f, sample.UsagePercent);
    Assert.AreEqual(4750f, sample.FrequencyMhz);
  }

  [TestMethod]
  public void BuildCpuSample_AveragesCoreClocksAndIgnoresEffectiveClocks()
  {
    SensorReading[] readings =
    [
      new(SensorType.Temperature, "CPU Package", 61f),
      new(SensorType.Power, "CPU Package", 95f),
      new(SensorType.Load, "CPU Total", 35f),
      new(SensorType.Clock, "CPU Core #1", 5000f),
      new(SensorType.Clock, "CPU Core #2", 5200f),
      new(SensorType.Clock, "CPU Core #1 Effective", 1200f)
    ];

    var sample = HardwareSensors.BuildCpuSample(readings);
    Assert.AreEqual(5100f, sample.FrequencyMhz);
  }

  [TestMethod]
  public void BuildCpuSample_RejectsZeroTemperature()
  {
    SensorReading[] readings =
    [
      new(SensorType.Temperature, "Core (Tctl/Tdie)", 0f),
      new(SensorType.Power, "Package", 45f),
      new(SensorType.Load, "CPU Total", 10f),
      new(SensorType.Clock, "Cores (Average)", 4200f)
    ];

    Assert.ThrowsExactly<InvalidOperationException>(() => HardwareSensors.BuildCpuSample(readings));
  }

  [TestMethod]
  public void BuildGpuSample_MatchesExpectedMetrics()
  {
    SensorReading[] readings =
    [
      new(SensorType.Temperature, "GPU Core", 48f),
      new(SensorType.Power, "GPU Package", 120f),
      new(SensorType.Load, "GPU Core", 42f),
      new(SensorType.Clock, "GPU Core", 2610f)
    ];

    var sample = HardwareSensors.BuildGpuSample(readings);
    Assert.AreEqual(DisplayMode.Gpu, sample.Mode);
    Assert.AreEqual(48f, sample.TemperatureC);
    Assert.AreEqual(120f, sample.PowerW);
    Assert.AreEqual(42f, sample.UsagePercent);
    Assert.AreEqual(2610f, sample.FrequencyMhz);
  }

  [TestMethod]
  public void RankGpu_PrefersDiscreteGpusOverIntegrated()
  {
    var nvidia = HardwareSensors.RankGpu(HardwareType.GpuNvidia, "NVIDIA GeForce RTX 5080");
    var amdDiscrete = HardwareSensors.RankGpu(HardwareType.GpuAmd, "AMD Radeon RX 9070 XT");
    var amdIntegrated = HardwareSensors.RankGpu(HardwareType.GpuAmd, "AMD Radeon(TM) Graphics");
    var intel = HardwareSensors.RankGpu(HardwareType.GpuIntel, "Intel UHD Graphics");

    Assert.IsTrue(nvidia < amdDiscrete);
    Assert.IsTrue(amdDiscrete < amdIntegrated);
    Assert.IsTrue(amdIntegrated < intel);
  }
}
