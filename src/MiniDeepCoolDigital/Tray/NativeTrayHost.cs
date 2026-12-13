using System.Runtime.InteropServices;

namespace MiniDeepCoolDigital.Tray;

// The window stays hidden. Its handle receives shell broadcasts and dispatches UI work.
internal sealed class NativeTrayHost : Form
{
  private const int TrayMessage = 0x8001;
  private const int WmContextMenu = 0x007B;
  private const int WmRightButtonUp = 0x0205;
  private const int SmCxSmIcon = 49;
  private const int WmSettingChange = 0x001A;
  private const int WmDisplayChange = 0x007E;
  private const int WmDpiChanged = 0x02E0;
  private const uint NimAdd = 0, NimModify = 1, NimDelete = 2, NimSetVersion = 4;
  private const uint NifMessage = 1, NifIcon = 2, NifTip = 4, NifShowTip = 128;
  private static readonly int TaskbarCreated = RegisterWindowMessageW("TaskbarCreated");
  private readonly System.Windows.Forms.Timer _retry = new() { Interval = 3000 };
  private Icon? _image;
  private string _tip;
  private bool _registered;
  private bool _version4;
  private bool _stopped;

  public event Action<Point>? MenuRequested;

  public NativeTrayHost(string title)
  {
    _tip = title;
    ShowInTaskbar = false;
    // Explorer runs without elevation. Allow its taskbar recovery broadcast.
    if (TaskbarCreated != 0) ChangeWindowMessageFilterEx(Handle, TaskbarCreated, 1, 0);
    _retry.Tick += (_, _) => RegisterIcon();
    RegisterIcon();
  }

  public void UpdateTooltip(string text)
  {
    _tip = text;
    if (!_stopped && _registered && !Notify(NimModify, NifTip | NifShowTip))
      RegisterIcon();
  }

  private void RegisterIcon()
  {
    if (_stopped) return;
    ReloadImage();
    const uint flags = NifMessage | NifIcon | NifTip | NifShowTip;
    _registered = Notify(NimAdd, flags) || Notify(NimModify, flags);
    _version4 = _registered && Notify(NimSetVersion, 0);
    _retry.Enabled = !_registered;
  }

  private bool Notify(uint operation, uint flags)
  {
    var data = new NotifyIconData
    {
      Size = (uint)Marshal.SizeOf<NotifyIconData>(),
      Window = Handle, Id = 1, Flags = flags, Callback = TrayMessage,
      Image = _image?.Handle ?? 0, Tip = _tip, Version = 4
    };
    return Shell_NotifyIconW(operation, ref data);
  }

  private void ReloadImage()
  {
    var pixels = SystemInformation.SmallIconSize.Width;
    if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393))
    {
      var dpi = GetDpiForWindow(FindWindowW("Shell_TrayWnd", null));
      var width = dpi > 0 ? GetSystemMetricsForDpi(SmCxSmIcon, dpi) : 0;
      if (width > 0) pixels = width;
    }
    if (_image?.Width == pixels) return;
    var previous = _image;
    _image = LoadIcon(pixels);
    previous?.Dispose();
  }

  internal static Icon LoadIcon(int pixels)
  {
    using var stream = typeof(NativeTrayHost).Assembly.GetManifestResourceStream("MiniDeepCoolDigital.Assets.DeepCool.ico")
      ?? throw new InvalidOperationException("缺少托盘图标资源");
    var bytes = new byte[stream.Length];
    stream.ReadExactly(bytes);
    var handle = IcoFrameLoader.CreateIconHandle(bytes, pixels);
    try { return (Icon)System.Drawing.Icon.FromHandle(handle).Clone(); }
    finally { IcoFrameLoader.DestroyIcon(handle); }
  }

  protected override void WndProc(ref Message message)
  {
    if (message.Msg == TrayMessage)
    {
      var notification = message.LParam.ToInt64() & 0xffff;
      if (!_stopped && notification == (_version4 ? WmContextMenu : WmRightButtonUp))
        MenuRequested?.Invoke(MenuPosition());
      return;
    }
    base.WndProc(ref message);
    if (_stopped || _image is null) return;
    if (TaskbarCreated != 0 && message.Msg == TaskbarCreated)
      RegisterIcon();
    else if (message.Msg is WmSettingChange or WmDisplayChange or WmDpiChanged)
    {
      NativeTrayMenu.RefreshTheme();
      ReloadImage();
      if (_registered && !Notify(NimModify, NifIcon | NifShowTip)) RegisterIcon();
    }
  }

  private Point MenuPosition()
  {
    // WM_CONTEXTMENU does not guarantee coordinates in wParam, especially for keyboard activation.
    var id = new IconIdentifier { Size = (uint)Marshal.SizeOf<IconIdentifier>(), Window = Handle, Id = 1 };
    return Shell_NotifyIconGetRect(ref id, out var rect) == 0
      ? new Point((rect.Left + rect.Right) / 2, rect.Top)
      : Cursor.Position;
  }

  public void RemoveIcon()
  {
    if (_stopped) return;
    _stopped = true;
    _retry.Stop();
    if (_registered && IsHandleCreated) Notify(NimDelete, 0);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing)
    {
      RemoveIcon();
      _retry.Dispose();
      _image?.Dispose();
    }
    base.Dispose(disposing);
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct IconIdentifier
  {
    public uint Size;
    public nint Window;
    public uint Id;
    public Guid Guid;
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct Rect
  {
    public int Left, Top, Right, Bottom;
  }

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  private struct NotifyIconData
  {
    public uint Size;
    public nint Window;
    public uint Id, Flags, Callback;
    public nint Image;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
    public uint State, StateMask;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
    public uint Version;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
    public uint InfoFlags;
    public Guid Guid;
    public nint BalloonIcon;
  }

  [DllImport("shell32.dll", ExactSpelling = true)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool Shell_NotifyIconW(uint operation, ref NotifyIconData data);

  [DllImport("shell32.dll", ExactSpelling = true)]
  private static extern int Shell_NotifyIconGetRect(ref IconIdentifier identifier, out Rect rect);

  [DllImport("user32.dll")]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool ChangeWindowMessageFilterEx(nint window, int message, uint action, nint changeInfo);

  [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
  private static extern int RegisterWindowMessageW(string name);

  [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
  private static extern nint FindWindowW(string className, string? title);

  [DllImport("user32.dll")]
  private static extern uint GetDpiForWindow(nint window);

  [DllImport("user32.dll")]
  private static extern int GetSystemMetricsForDpi(int index, uint dpi);
}
