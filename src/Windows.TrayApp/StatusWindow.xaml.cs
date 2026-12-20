using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using PcAccessControl.Shared;

namespace PcAccessControl.TrayApp;

public partial class StatusWindow : Window
{
    private readonly Action _openRequestDialog;

    public StatusWindow(Action openRequestDialog)
    {
        InitializeComponent();
        _openRequestDialog = openRequestDialog;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }

    public void SetServiceDisconnected(string? detail = null)
    {
        ModeTitleText.Text = "Servis Bağlantısı Bekleniyor...";
        UserSubText.Text = $"Kullanıcı: {Environment.UserName}";
        TimerCaptionText.Text = "DURUM";
        CountdownText.Text = "--:--:--";
        CountdownText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184));
        ConnectionText.Text = string.IsNullOrWhiteSpace(detail)
            ? "Yerel servis (PcAccessControlService) ile bağlantı kurulamadı."
            : $"Servis bağlantı hatası: {detail}";
        RequestTimeButton.IsEnabled = false;
    }

    public void UpdateState(TrayStatePayload state)
    {
        UserSubText.Text = $"Kullanıcı: {state.ActiveUser ?? "-"}";
        ConnectionText.Text = state.IsBackendConnected
            ? "Sunucu: Bağlı (Gerçek Zamanlı)"
            : "Sunucu: Çevrimdışı (Yerel Kural Modu)";

        switch (state.SessionState)
        {
            case SessionState.UnlimitedMode:
                ModeTitleText.Text = "Ben Oynuyorum (Süresiz Mod)";
                TimerCaptionText.Text = "SÜRE SINIRI";
                CountdownText.Text = "SINIRSIZ";
                CountdownText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(52, 211, 153));
                RequestTimeButton.IsEnabled = false;
                break;

            case SessionState.ShuttingDown:
                ModeTitleText.Text = "Süre Doldu — Kapatılıyor!";
                TimerCaptionText.Text = "KAPATMA GERİ SAYIMI";
                CountdownText.Text = $"{state.GraceSecondsRemaining ?? 0} sn";
                CountdownText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 113, 113));
                RequestTimeButton.IsEnabled = true;
                break;

            case SessionState.ActiveApproved:
                ModeTitleText.Text = "Oturum Aktif";
                TimerCaptionText.Text = "KALAN SÜRE";
                var ts = TimeSpan.FromSeconds(Math.Max(0, state.RemainingSeconds));
                CountdownText.Text = $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}";
                CountdownText.Foreground = state.RemainingSeconds <= 300
                    ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(251, 191, 36))
                    : new SolidColorBrush(System.Windows.Media.Color.FromRgb(56, 189, 248));
                RequestTimeButton.IsEnabled = true;
                break;

            case SessionState.BrowserOnly:
                ModeTitleText.Text = "Tarayıcı Modu (Chrome)";
                TimerCaptionText.Text = "MOD";
                CountdownText.Text = "SERBEST";
                CountdownText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184));
                RequestTimeButton.IsEnabled = false;
                break;

            default:
                ModeTitleText.Text = state.LockTitle;
                TimerCaptionText.Text = "DURUM";
                CountdownText.Text = "KİLİTLİ";
                CountdownText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 113, 113));
                RequestTimeButton.IsEnabled = false;
                break;
        }
    }

    private void RequestTimeButton_Click(object sender, RoutedEventArgs e)
    {
        _openRequestDialog();
    }
}
