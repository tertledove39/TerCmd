using System.Drawing;
using System.Windows.Forms;

namespace TerCmd.Shell.Interop;

/// <summary>Notification area icon: show/hide, restart backend, quit.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notifyIcon;

    public TrayIcon(Action show, Action hide, Action restartBackend, Action quit)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("显示终端 (双击 ~)", null, (_, _) => show());
        menu.Items.Add("隐藏 (ESC)", null, (_, _) => hide());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("重启后端", null, (_, _) => restartBackend());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出 TerCmd", null, (_, _) => quit());

        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "TerCmd - 常驻后台，双击 ~ 唤出",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _notifyIcon.DoubleClick += (_, _) => show();
    }

    public void ShowInfo(string title, string message)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(4000, title, message, ToolTipIcon.Info);
        }
        catch
        {
            // balloon tips may be disabled by the OS
        }
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
