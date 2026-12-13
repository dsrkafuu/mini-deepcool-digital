using MiniDeepCoolDigital.Display;

namespace MiniDeepCoolDigital.Sensors;

internal sealed record GpuChoice(string Identifier, string Name);

internal interface ISensorSource : IDisposable
{
  void Open();
  IReadOnlyList<GpuChoice> Gpus { get; }
  DisplaySample Read(DisplayMode mode, string? gpuIdentifier);
  string Describe();
}
