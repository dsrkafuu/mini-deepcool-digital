namespace MiniDeepCoolDigital.Devices;

internal sealed record DeviceChoice(string Path, string Name);

internal interface IDisplaySink : IDisposable
{
  void Write(byte[] report);
}
