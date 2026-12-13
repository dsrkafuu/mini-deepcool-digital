using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MiniDeepCoolDigital.Tray;

internal sealed record TrayMenuItem(string Text, Action? Click = null, bool Checked = false,
  bool Enabled = true, IReadOnlyList<TrayMenuItem>? Children = null)
{
  public static readonly TrayMenuItem Separator = new("");
}

internal static class NativeTrayMenu
{
  private const uint MfString = 0x0000;
  private const uint MfGray = 0x0001;
  private const uint MfChecked = 0x0008;
  private const uint MfPopup = 0x0010;
  private const uint MfSeparator = 0x0800;
  private const uint TpmRightButton = 0x0002;
  private const uint TpmBottomAlign = 0x0020;
  private const uint TpmNoNotify = 0x0080;
  private const uint TpmReturnCommand = 0x0100;

  private const int PreferredAppModeAllowDark = 1;

  public static void EnableDarkMode()
  {
    try
    {
      _ = SetPreferredAppMode(PreferredAppModeAllowDark);
      FlushMenuThemes();
    }
    catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
    {
      // Older Windows builds do not expose uxtheme dark menu ordinals.
    }
  }

  public static void RefreshTheme()
  {
    try { FlushMenuThemes(); }
    catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException) { }
  }

  public static void Show(IntPtr owner, Point position, IReadOnlyList<TrayMenuItem> items)
  {
    var root = CreatePopupMenu();
    if (root == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());

    Action? chosen = null;
    try
    {
      var commands = new Dictionary<uint, Action>();
      uint nextId = 1;
      AppendItems(root, items, commands, ref nextId);
      SetForegroundWindow(owner);
      var id = TrackPopupMenuEx(root,
        TpmRightButton | TpmBottomAlign | TpmNoNotify | TpmReturnCommand,
        position.X, position.Y, owner, IntPtr.Zero);
      PostMessageW(owner, 0, IntPtr.Zero, IntPtr.Zero);
      commands.TryGetValue(id, out chosen);
    }
    finally
    {
      DestroyMenu(root);
    }

    chosen?.Invoke();
  }

  private static void AppendItems(IntPtr menu, IReadOnlyList<TrayMenuItem> items,
    Dictionary<uint, Action> commands, ref uint nextId)
  {
    foreach (var choice in items)
    {
      if (ReferenceEquals(choice, TrayMenuItem.Separator))
      {
        Append(menu, MfSeparator, 0, null);
        continue;
      }

      var state = choice.Enabled ? MfString : MfGray;
      if (choice.Checked) state |= MfChecked;
      var title = choice.Text.Replace("&", "&&");
      if (choice.Children is { Count: > 0 } children)
      {
        var child = CreatePopupMenu();
        if (child == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
          AppendItems(child, children, commands, ref nextId);
          Append(menu, state | MfPopup, (nuint)child, title);
        }
        catch
        {
          DestroyMenu(child);
          throw;
        }
      }
      else
      {
        var id = nextId++;
        if (choice.Enabled && choice.Click is not null) commands.Add(id, choice.Click);
        Append(menu, state, id, title);
      }
    }
  }

  private static void Append(IntPtr menu, uint flags, nuint id, string? title)
  {
    if (!AppendMenuW(menu, flags, id, title))
      throw new Win32Exception(Marshal.GetLastWin32Error());
  }

  [DllImport("user32.dll", SetLastError = true)]
  private static extern IntPtr CreatePopupMenu();

  [DllImport("user32.dll", SetLastError = true)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool DestroyMenu(IntPtr menu);

  [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool AppendMenuW(IntPtr menu, uint flags, nuint id, string? title);

  [DllImport("user32.dll", SetLastError = true)]
  private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y,
    IntPtr owner, IntPtr parameters);

  [DllImport("user32.dll")]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool SetForegroundWindow(IntPtr window);

  [DllImport("user32.dll", SetLastError = true)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool PostMessageW(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

  [DllImport("uxtheme.dll", EntryPoint = "#135")]
  private static extern int SetPreferredAppMode(int preferredAppMode);

  [DllImport("uxtheme.dll", EntryPoint = "#136")]
  private static extern void FlushMenuThemes();
}
