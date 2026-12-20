using System.ComponentModel;
using System.Windows;

namespace PcAccessControl.TrayApp;

public partial class RequestTimeWindow : Window
{
    private readonly Func<int, string?, Task> _submitRequest;

    public RequestTimeWindow(Func<int, string?, Task> submitRequest)
    {
        InitializeComponent();
        _submitRequest = submitRequest;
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

        var note = string.IsNullOrWhiteSpace(NoteBox.Text) ? null : NoteBox.Text.Trim();
        await _submitRequest(mins, note);
        NoteBox.Text = string.Empty;
        Hide();
    }
}
