using System.ComponentModel;
using System.Windows;
using PcAccessControl.Shared;

namespace PcAccessControl.TrayApp;

public partial class LockOverlayWindow : Window
{
    private readonly KeyboardBlocker _keyboardBlocker = new();
    private readonly Func<Task> _resendApproval;
    private readonly Func<Task> _signOut;
    private bool _allowClose;

    public LockOverlayWindow(Func<Task> resendApproval, Func<Task> signOut)
    {
        InitializeComponent();
        _resendApproval = resendApproval;
        _signOut = signOut;
    }

    public void UpdateAndSyncVisibility(TrayStatePayload state)
    {
        TitleText.Text = state.LockTitle;
        MessageText.Text = state.LockMessage;
        PendingBar.Visibility = state.SessionState == SessionState.PendingApproval
            ? Visibility.Visible
            : Visibility.Collapsed;
        ResendButton.Visibility = state.SessionState == SessionState.PendingApproval
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (state.ShowLockOverlay)
        {
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;

            if (!IsVisible)
            {
                Show();
            }
            Activate();
            Focus();
            _keyboardBlocker.Enable();
        }
        else
        {
            _keyboardBlocker.Disable();
            if (IsVisible)
            {
                Hide();
            }
        }
    }

    public void ForceAllowClose()
    {
        _allowClose = true;
        _keyboardBlocker.Disable();
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
        }
        base.OnClosing(e);
    }

    private async void ResendButton_Click(object sender, RoutedEventArgs e)
    {
        await _resendApproval();
    }

    private async void SignOutButton_Click(object sender, RoutedEventArgs e)
    {
        await _signOut();
    }
}
