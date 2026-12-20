using System.ComponentModel;
using System.Windows;

namespace PcAccessControl.TrayApp;

public partial class RequestTimeWindow : Window
{
    private readonly Func<int, string?, Task> _submitRequest;
    private readonly Func<bool> _isConnected;

    public RequestTimeWindow(Func<int, string?, Task> submitRequest, Func<bool> isConnected)
    {
        InitializeComponent();
        _submitRequest = submitRequest;
        _isConnected = isConnected;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Hide();
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string s)
        {
            MinutesBox.Text = s;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(MinutesBox.Text.Trim(), out var mins) || mins < 5 || mins > 480)
        {
            System.Windows.MessageBox.Show(this, "Lütfen 5 ile 480 arasında geçerli bir dakika girin.",
                "Geçersiz Süre", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!_isConnected())
        {
            System.Windows.MessageBox.Show(this,
                "Arka plan servisi (PcAccessControlService) ile bağlantı kurulamadı. Lütfen servisin çalıştığından emin olun.",
                "Bağlantı Yok", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var note = string.IsNullOrWhiteSpace(NoteBox.Text) ? null : NoteBox.Text.Trim();
        await _submitRequest(mins, note);
        NoteBox.Text = string.Empty;
        Hide();
    }
}
