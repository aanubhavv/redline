using System.Windows;
using Redline.Views;
using Forms = System.Windows.Forms;

namespace Redline;

sealed class Tray : IDisposable
{
    readonly Forms.NotifyIcon _icon;

    public Tray(MainWindow window)
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Redline", null, (_, _) => window.BringUp());
        var fans = new Forms.ToolStripMenuItem("Fan mode");
        foreach (var choice in Enum.GetValues<FanChoice>()) fans.DropDownItems.Add(new Forms.ToolStripMenuItem(FansView.NameOf(choice), null, (_, _) => window.PickFan(choice)) { Tag = choice });
        var power = new Forms.ToolStripMenuItem("Power mode");
        foreach (var mode in Enum.GetValues<Hardware.PowerMode>()) power.DropDownItems.Add(new Forms.ToolStripMenuItem(Hardware.PowerModes.NameOf(mode), null, (_, _) => window.PickPower(mode)) { Tag = mode });
        menu.Items.AddRange([fans, power, new Forms.ToolStripSeparator()]);
        menu.Items.Add("Exit", null, (_, _) => window.RequestExit());
        menu.Opening += (_, _) =>
        {
            fans.Enabled = window.Connected;
            foreach (Forms.ToolStripMenuItem i in fans.DropDownItems) i.Checked = window.Connected && (FanChoice)i.Tag! == window.FanInUse;
            foreach (Forms.ToolStripMenuItem i in power.DropDownItems) i.Checked = (Hardware.PowerMode)i.Tag! == Hardware.PowerModes.Current();
        };
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Redline.ico")).Stream;
        _icon = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize), Text = "Redline", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) window.BringUp(); };
        window.HiddenToTray += () => _icon.ShowBalloonTip(4000, "Redline is still running", "It keeps looking after your fans. To close it fully, right-click this icon and choose Exit.", Forms.ToolTipIcon.None);
    }

    public void Dispose() { _icon.Visible = false; _icon.Dispose(); }
}
