using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using PcAccessControl.Shared;

namespace PcAccessControl.TrayApp;

public sealed class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _shieldIcon;

    public event Action? ShowStatusRequested;
    public event Action? RequestTimeRequested;

    public TrayIconManager()
    {
        _shieldIcon = CreateShieldIcon();
        _notifyIcon = new NotifyIcon
        {
            Icon = _shieldIcon,
            Visible = true,
            Text = "PC Erişim Kontrolü"
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("Durumu Göster", null, (_, _) => ShowStatusRequested?.Invoke());
        menu.Items.Add("Süre Talep Et", null, (_, _) => RequestTimeRequested?.Invoke());
        _notifyIcon.ContextMenuStrip = menu;
        _notifyIcon.DoubleClick += (_, _) => ShowStatusRequested?.Invoke();
    }

    public void UpdateTooltip(TrayStatePayload state)
    {
        var text = state.SessionState switch
        {
            SessionState.UnlimitedMode => "PC Kontrol: Süresiz Mod (Ben Oynuyorum)",
            SessionState.BrowserOnly => "PC Kontrol: Sadece Tarayıcı Modu",
            SessionState.PendingApproval => "PC Kontrol: Onay Bekleniyor...",
            SessionState.ShuttingDown => $"PC Kontrol: Kapanıyor ({state.GraceSecondsRemaining ?? 0} sn)",
            SessionState.ActiveApproved => $"PC Kontrol: Kalan Süre {FormatTime(state.RemainingSeconds)}",
            _ => "PC Erişim Kontrolü"
        };

        _notifyIcon.Text = text.Length > 63 ? text[..63] : text;
    }

    private static string FormatTime(int seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}";
    }

    private static Icon CreateShieldIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var brush = new SolidBrush(Color.FromArgb(59, 130, 246));
        var pts = new[]
        {
            new Point(16, 2),
            new Point(28, 7),
            new Point(26, 19),
            new Point(16, 30),
            new Point(6, 19),
            new Point(4, 7)
        };
        g.FillPolygon(brush, pts);

        using var pen = new Pen(Color.White, 2.5f);
        g.DrawLines(pen, new[] { new Point(10, 16), new Point(14, 21), new Point(22, 11) });

        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _shieldIcon.Dispose();
    }
}
