namespace MiniDeepCoolDigital.Diagnostics;

internal sealed class DiagnosticsForm : Form
{
  private readonly Font _detailsFont = new("Consolas", 9.5f);
  private readonly Icon? _appIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
  private readonly TextBox _details = new()
  {
    Dock = DockStyle.Fill,
    Multiline = true,
    ReadOnly = true,
    ScrollBars = ScrollBars.Both,
    WordWrap = false
  };

  public DiagnosticsForm(string appTitle, Func<Task<string>> describeAsync)
  {
    Text = $"传感器诊断 - {appTitle}";
    Icon = _appIcon;
    StartPosition = FormStartPosition.CenterScreen;
    Size = new Size(640, 480);
    MinimumSize = new Size(460, 320);
    _details.Font = _detailsFont;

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
    CancelButton = closeButton;
    Controls.Add(_details);
    Controls.Add(buttons);

    refreshButton.Click += async (_, _) =>
    {
      refreshButton.Enabled = false;
      try
      {
        var updated = await describeAsync();
        if (!IsDisposed) _details.Text = updated;
      }
      catch (Exception error)
      {
        if (!IsDisposed) _details.Text = $"传感器诊断失败：{error.Message}";
      }
      finally
      {
        if (!IsDisposed) refreshButton.Enabled = true;
      }
    };
    copyButton.Click += (_, _) =>
    {
      try { Clipboard.SetText(_details.Text); }
      catch (Exception error) { MessageBox.Show(this, $"复制失败：{error.Message}", appTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    };
    closeButton.Click += (_, _) => Close();
  }

  public void ShowDetails(string details)
  {
    _details.Text = details;
    if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
    if (!Visible) Show();
    Activate();
  }

  protected override void Dispose(bool disposing)
  {
    base.Dispose(disposing);
    if (disposing)
    {
      _appIcon?.Dispose();
      _detailsFont.Dispose();
    }
  }
}
