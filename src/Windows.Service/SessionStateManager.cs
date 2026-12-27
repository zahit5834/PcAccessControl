using System.ServiceProcess;
using Microsoft.Extensions.Options;
using PcAccessControl.Shared;
using PcAccessControl.WindowsService.Native;

namespace PcAccessControl.WindowsService;

public sealed class SessionStateManager
{
    private readonly ServiceOptions _options;
    private readonly LocalStateStore _store;
    private readonly ILogger<SessionStateManager> _logger;
    private readonly object _lock = new();

    private Func<TrayStatePayload, CancellationToken, Task>? _sendState;
    private Func<ToastPayload, CancellationToken, Task>? _sendToast;
    private Func<LoginApprovalRequestDto, Task>? _requestLoginApproval;
    private Func<TimeExtensionRequestDto, Task>? _requestTimeExtension;
    private Func<AgentHeartbeatDto, Task>? _sendHeartbeat;
    private Func<string, string, Task>? _notifyShutdown;

    private SessionState _currentState = SessionState.Idle;
    private string? _activeUser;
    private uint _activeSessionId;
    private int _remainingSeconds;
    private int? _graceSecondsRemaining;
    private bool _unlimitedMode;
    private bool _isBackendConnected;
    private bool _pendingApprovalSentToBackend;
    private string _lockTitle = "Oturum Kilidi";
    private string _lockMessage = "Yönetici onayı bekleniyor...";
    private DateTimeOffset? _deniedAtUtc;

    private bool _warned30;
    private bool _warned15;
    private bool _warned5;
    private int _tickCounter;
    private string _remainingDate;

    public SessionStateManager(
        IOptions<ServiceOptions> options,
        LocalStateStore store,
        ILogger<SessionStateManager> logger)
    {
        _options = options.Value;
        _store = store;
        _logger = logger;

        var saved = _store.Snapshot();
        _unlimitedMode = saved.UnlimitedMode;
        _remainingDate = saved.TodayDate;
        _remainingSeconds = saved.RemainingSeconds;
        EnsureCurrentDateLocked();
    }

    public void SetIpcNotifier(
        Func<TrayStatePayload, CancellationToken, Task> sendState,
        Func<ToastPayload, CancellationToken, Task> sendToast)
    {
        _sendState = sendState;
        _sendToast = sendToast;
    }

    public void SetBackendCallbacks(
        Func<LoginApprovalRequestDto, Task> requestLoginApproval,
        Func<TimeExtensionRequestDto, Task> requestTimeExtension,
        Func<AgentHeartbeatDto, Task> sendHeartbeat,
        Func<string, string, Task> notifyShutdown)
    {
        _requestLoginApproval = requestLoginApproval;
        _requestTimeExtension = requestTimeExtension;
        _sendHeartbeat = sendHeartbeat;
        _notifyShutdown = notifyShutdown;
    }

    public void SetBackendConnected(bool connected)
    {
        string? resendUser = null;
        lock (_lock)
        {
            _isBackendConnected = connected;
            if (!connected)
            {
                _pendingApprovalSentToBackend = false;
            }
            else if (_currentState == SessionState.PendingApproval &&
                     !_pendingApprovalSentToBackend &&
                     !string.IsNullOrWhiteSpace(_activeUser))
            {
                _pendingApprovalSentToBackend = true;
                resendUser = _activeUser;
            }
        }
        _ = BroadcastTrayStateAsync();

        if (resendUser is not null && _requestLoginApproval is not null)
        {
            _ = _requestLoginApproval(new LoginApprovalRequestDto(_options.PcId, resendUser, "Windows oturumu açıldı"));
        }
    }

    public void InitializeFromCurrentSession()
    {
        var active = WtsInterop.GetActiveInteractiveSession();
        if (active is null)
        {
            lock (_lock)
            {
                _currentState = SessionState.Idle;
                _activeUser = null;
                _activeSessionId = 0;
            }
            return;
        }

        HandleUserSessionActive(active.SessionId, active.UserName);
    }

    public void OnSessionChange(SessionChangeReason reason, int sessionId)
    {
        var sid = (uint)sessionId;
        _logger.LogInformation("Windows SessionChange: {Reason} (Session {SessionId})", reason, sid);

        switch (reason)
        {
            case SessionChangeReason.SessionLogon:
            case SessionChangeReason.SessionUnlock:
            case SessionChangeReason.ConsoleConnect:
                var user = WtsInterop.QuerySessionUserName(sid) ?? WtsInterop.GetActiveInteractiveSession()?.UserName;
                if (!string.IsNullOrWhiteSpace(user))
                {
                    HandleUserSessionActive(sid, user);
                }
                break;

            case SessionChangeReason.SessionLock:
                lock (_lock)
                {
                    if (_currentState == SessionState.ActiveApproved)
                    {
                        _currentState = SessionState.Locked;
                    }
                }
                _ = BroadcastTrayStateAsync();
                _ = PushHeartbeatAsync();
                break;

            case SessionChangeReason.SessionLogoff:
                lock (_lock)
                {
                    if (_activeSessionId == sid)
                    {
                        _activeUser = null;
                        _activeSessionId = 0;
                        _graceSecondsRemaining = null;
                        _currentState = SessionState.Idle;
                    }
                }
                _ = BroadcastTrayStateAsync();
                _ = PushHeartbeatAsync();
                break;
        }
    }

    private void HandleUserSessionActive(uint sessionId, string userName)
    {
        var isBrowserUser = userName.Equals(_options.BrowserUserName, StringComparison.OrdinalIgnoreCase);

        bool shouldRequestLoginApproval = false;
        lock (_lock)
        {
            EnsureCurrentDateLocked();
            _activeSessionId = sessionId;
            _activeUser = userName;
            _deniedAtUtc = null;

            if (isBrowserUser)
            {
                _currentState = SessionState.BrowserOnly;
                _graceSecondsRemaining = null;
            }
            else if (_unlimitedMode)
            {
                _currentState = SessionState.UnlimitedMode;
                _graceSecondsRemaining = null;
            }
            else if (!_unlimitedMode && _remainingSeconds > 0 &&
                     _currentState != SessionState.Denied &&
                     _currentState != SessionState.Locked)
            {
                // Resume active countdown whenever remaining approved quota exists
                _currentState = SessionState.ActiveApproved;
                _graceSecondsRemaining = null;
            }
            else if (!_isBackendConnected && !EvaluateLocalScheduleFallback())
            {
                _currentState = SessionState.Denied;
                _lockTitle = "Kural Dışı Giriş Engellendi";
                _lockMessage = "Çevrimdışı kural kontrolüne göre şu anda bu kullanıcı için oturum izni bulunmuyor.";
                _deniedAtUtc = DateTimeOffset.UtcNow;
            }
            else
            {
                _currentState = SessionState.PendingApproval;
                _lockTitle = "Oturum Açma Onayı Bekleniyor";
                _lockMessage = "Ebeveyn / yönetici telefonundan onay bekleniyor. Onay verildiğinde ekran otomatik açılacaktır.";
                _pendingApprovalSentToBackend = _isBackendConnected;
                shouldRequestLoginApproval = _isBackendConnected;
            }
        }

        _ = BroadcastTrayStateAsync();
        _ = PushHeartbeatAsync();

        if (shouldRequestLoginApproval && _requestLoginApproval is not null)
        {
            _ = _requestLoginApproval(new LoginApprovalRequestDto(_options.PcId, userName, "Windows oturumu açıldı"));
        }
    }

    public async Task OnTickAsync(CancellationToken ct)
    {
        ToastPayload? toastToSend = null;
        bool shouldExecuteShutdown = false;
        bool shouldLogoffDenied = false;
        uint logoffSid = 0;
        bool shouldSendHeartbeat = false;
        string? shutdownUser = null;
        bool shouldReevaluateAfterRollover = false;
        uint rolloverSid = 0;
        string? rolloverUser = null;

        lock (_lock)
        {
            _tickCounter++;

            if (EnsureCurrentDateLocked() && _activeSessionId != 0 && !string.IsNullOrWhiteSpace(_activeUser))
            {
                shouldReevaluateAfterRollover = true;
                rolloverSid = _activeSessionId;
                rolloverUser = _activeUser;
                shouldSendHeartbeat = true;
            }

            if (_tickCounter % 5 == 0)
            {
                var live = WtsInterop.GetActiveInteractiveSession();
                if (live is not null &&
                    (live.SessionId != _activeSessionId ||
                     !string.Equals(live.UserName, _activeUser, StringComparison.OrdinalIgnoreCase)))
                {
                    _activeSessionId = live.SessionId;
                    _activeUser = live.UserName;
                }
            }

            if (_currentState == SessionState.Denied && _deniedAtUtc.HasValue)
            {
                if ((DateTimeOffset.UtcNow - _deniedAtUtc.Value).TotalSeconds >= 10 && _activeSessionId != 0)
                {
                    shouldLogoffDenied = true;
                    logoffSid = _activeSessionId;
                    _deniedAtUtc = null;
                }
            }

            if (_currentState == SessionState.ActiveApproved && !_unlimitedMode)
            {
                if (_remainingSeconds > 0)
                {
                    _remainingSeconds--;
                    IncrementUsageSecond();

                    if (_remainingSeconds == 1800 && !_warned30)
                    {
                        _warned30 = true;
                        toastToSend = new ToastPayload("Süre Uyarısı", "Kalan süren: 30 dakika.", false, "warn-30");
                    }
                    else if (_remainingSeconds == 900 && !_warned15)
                    {
                        _warned15 = true;
                        toastToSend = new ToastPayload("Süre Uyarısı", "Kalan süren: 15 dakika.", false, "warn-15");
                    }
                    else if (_remainingSeconds == 300 && !_warned5)
                    {
                        _warned5 = true;
                        toastToSend = new ToastPayload("Son 5 Dakika!", "Kalan süren 5 dakika. Ek süreye ihtiyacın varsa Süre Talep Et'i kullanabilirsin.", true, "warn-5");
                    }
                }

                if (_remainingSeconds <= 0)
                {
                    _remainingSeconds = 0;
                    _currentState = SessionState.ShuttingDown;
                    _graceSecondsRemaining = _options.ShutdownGraceSeconds;
                    shutdownUser = _activeUser ?? _options.MainUserName;
                    toastToSend = new ToastPayload(
                        "Süren Doldu — Bilgisayar Kapanacak!",
                        $"Süren doldu, açık işlemlerini kaydet. Bilgisayar {_options.ShutdownGraceSeconds} saniye içinde kapanacak.",
                        true,
                        "shutdown-grace");
                }
            }
            else if (_currentState == SessionState.ShuttingDown && !_unlimitedMode)
            {
                if (_graceSecondsRemaining is > 0)
                {
                    _graceSecondsRemaining--;
                    if (_graceSecondsRemaining == 15)
                    {
                        toastToSend = new ToastPayload(
                            "Son 15 Saniye!",
                            "Açık dosyalarını kaydet. Bilgisayar 15 saniye içinde kapanıyor.",
                            true,
                            "shutdown-15");
                    }
                }

                if (_graceSecondsRemaining is <= 0)
                {
                    shouldExecuteShutdown = true;
                    _graceSecondsRemaining = 0;
                }
            }

            if (_tickCounter % 15 == 0)
            {
                shouldSendHeartbeat = true;
                PersistRemainingLocked();
            }
        }

        if (shutdownUser is not null && _notifyShutdown is not null)
        {
            await _notifyShutdown(shutdownUser, "Süre doldu; 60 saniyelik kayıt süresi başlatıldı.");
        }

        if (toastToSend is not null && _sendToast is not null)
        {
            await _sendToast(toastToSend, ct);
        }

        await BroadcastTrayStateAsync(ct);

        if (shouldSendHeartbeat)
        {
            await PushHeartbeatAsync();
        }

        if (shouldLogoffDenied)
        {
            WtsInterop.LogoffSession(logoffSid);
        }

        if (shouldReevaluateAfterRollover && rolloverUser is not null)
        {
            HandleUserSessionActive(rolloverSid, rolloverUser);
        }

        if (shouldExecuteShutdown)
        {
            PersistRemainingSafe();
            _logger.LogWarning("Shutdown grace period expired. Executing shutdown /s /f /t 0");
            WtsInterop.ExecuteForceShutdown();
        }
    }

    public async Task ApplyGrantSessionAsync(SessionGrantCommand cmd)
    {
        ToastPayload toast;
        lock (_lock)
        {
            EnsureCurrentDateLocked();
            if (cmd.IsTimeAddition)
            {
                _remainingSeconds += cmd.GrantedMinutes * 60;
                if (_currentState == SessionState.ShuttingDown)
                {
                    _currentState = SessionState.ActiveApproved;
                    _graceSecondsRemaining = null;
                }
                toast = new ToastPayload(
                    "Ek Süre Onaylandı",
                    $"{cmd.ApprovedByAdminName ?? "Yönetici"} +{cmd.GrantedMinutes} dakika ekledi. Kalan süre: {FormatMinutes(_remainingSeconds)}.",
                    false,
                    "grant-add");
            }
            else
            {
                _remainingSeconds = cmd.GrantedMinutes * 60;
                _graceSecondsRemaining = null;
                _currentState = SessionState.ActiveApproved;
                _deniedAtUtc = null;
                toast = new ToastPayload(
                    "Oturum Onaylandı",
                    $"{cmd.ApprovedByAdminName ?? "Yönetici"} tarafından {cmd.GrantedMinutes} dakika kullanım süresi tanımlandı.",
                    false,
                    "grant-login");
            }

            ResetWarningFlagsLocked();
            PersistRemainingLocked();
        }

        await BroadcastTrayStateAsync();
        if (_sendToast is not null) await _sendToast(toast, CancellationToken.None);
        await PushHeartbeatAsync();
    }

    public async Task ApplyDenySessionAsync(SessionDenyCommand cmd)
    {
        lock (_lock)
        {
            if (cmd.SignOutUser)
            {
                _currentState = SessionState.Denied;
                _lockTitle = "Oturum Reddedildi";
                _lockMessage = cmd.Reason;
                _deniedAtUtc = DateTimeOffset.UtcNow;
            }
        }

        await BroadcastTrayStateAsync();
        if (_sendToast is not null)
        {
            await _sendToast(new ToastPayload("Talep Reddedildi", cmd.Reason, true, "deny"), CancellationToken.None);
        }
        await PushHeartbeatAsync();
    }

    public async Task ApplyAdjustTimeAsync(AdjustTimeCommand cmd)
    {
        ToastPayload toast;
        lock (_lock)
        {
            EnsureCurrentDateLocked();
            _remainingSeconds = Math.Max(0, _remainingSeconds + cmd.DeltaMinutes * 60);
            if (_remainingSeconds > 0 && !_unlimitedMode && _currentState != SessionState.BrowserOnly)
            {
                _currentState = SessionState.ActiveApproved;
                _graceSecondsRemaining = null;
                _deniedAtUtc = null;
            }
            ResetWarningFlagsLocked();
            PersistRemainingLocked();

            toast = new ToastPayload(
                "Süre Güncellendi",
                $"{cmd.ChangedByAdminName} süreyi {cmd.DeltaMinutes:+#;-#;0} dk güncelledi. Kalan: {FormatMinutes(_remainingSeconds)}.",
                false,
                "adjust-time");
        }

        await BroadcastTrayStateAsync();
        if (_sendToast is not null) await _sendToast(toast, CancellationToken.None);
        await PushHeartbeatAsync();
    }

    public async Task ApplySetRemainingTimeAsync(SetRemainingTimeCommand cmd)
    {
        ToastPayload toast;
        lock (_lock)
        {
            EnsureCurrentDateLocked();
            var mins = Math.Clamp(cmd.Minutes, 0, 720);
            _remainingSeconds = mins * 60;
            _deniedAtUtc = null;

            if (mins > 0 && !_unlimitedMode && _currentState != SessionState.BrowserOnly)
            {
                _currentState = SessionState.ActiveApproved;
                _graceSecondsRemaining = null;
            }
            else if (mins == 0 && !_unlimitedMode && _currentState == SessionState.ActiveApproved)
            {
                _currentState = SessionState.ShuttingDown;
                _graceSecondsRemaining = _options.ShutdownGraceSeconds;
            }

            ResetWarningFlagsLocked();
            PersistRemainingLocked();

            toast = new ToastPayload(
                "Kalan Süre Ayarlandı",
                $"{cmd.ChangedByAdminName} kalan süreyi {mins} dk olarak ayarladı.",
                mins == 0,
                "set-time");
        }

        await BroadcastTrayStateAsync();
        if (_sendToast is not null) await _sendToast(toast, CancellationToken.None);
        await PushHeartbeatAsync();
    }

    public async Task ApplyUnlimitedModeAsync(UnlimitedModeCommand cmd)
    {
        ToastPayload toast;
        bool shouldReevaluate = false;
        var live = WtsInterop.GetActiveInteractiveSession();
        lock (_lock)
        {
            if (live is not null)
            {
                _activeSessionId = live.SessionId;
                _activeUser = live.UserName;
            }

            _unlimitedMode = cmd.Enabled;
            _store.Update(s =>
            {
                s.UnlimitedMode = cmd.Enabled;
                s.UnlimitedModeByAdminName = cmd.ChangedByAdminName;
            });

            if (cmd.Enabled)
            {
                _currentState = SessionState.UnlimitedMode;
                _graceSecondsRemaining = null;
                _deniedAtUtc = null;
                toast = new ToastPayload(
                    "Süresiz Mod Aktif",
                    $"{cmd.ChangedByAdminName} 'Ben Oynuyorum' modunu açtı. Zaman sınırı devre dışı.",
                    false,
                    "unlimited-on");
            }
            else
            {
                toast = new ToastPayload(
                    "Süresiz Mod Kapatıldı",
                    $"{cmd.ChangedByAdminName} normal kontrol kurallarını yeniden etkinleştirdi.",
                    false,
                    "unlimited-off");

                if (_activeSessionId != 0 && !string.IsNullOrWhiteSpace(_activeUser))
                {
                    if (_activeUser.Equals(_options.BrowserUserName, StringComparison.OrdinalIgnoreCase))
                    {
                        _currentState = SessionState.BrowserOnly;
                    }
                    else if (_remainingSeconds > 0)
                    {
                        _currentState = SessionState.ActiveApproved;
                        _graceSecondsRemaining = null;
                        _deniedAtUtc = null;
                    }
                    else
                    {
                        shouldReevaluate = true;
                    }
                }
                else
                {
                    _currentState = SessionState.Idle;
                    _graceSecondsRemaining = null;
                }
            }
        }

        if (shouldReevaluate && live is not null)
        {
            HandleUserSessionActive(live.SessionId, live.UserName);
        }

        await BroadcastTrayStateAsync();
        if (_sendToast is not null) await _sendToast(toast, CancellationToken.None);
        await PushHeartbeatAsync();
    }

    public void ApplyUpdatedRules(List<ScheduleRuleDto> rules)
    {
        _store.Update(s => s.CachedRules = rules);
    }

    public async Task ApplyForceLockAsync(string reason)
    {
        var liveSession = WtsInterop.GetActiveInteractiveSession();
        uint sid;
        lock (_lock)
        {
            if (liveSession is not null)
            {
                _activeSessionId = liveSession.SessionId;
                _activeUser = liveSession.UserName;
            }

            _currentState = SessionState.Locked;
            _lockTitle = "Bilgisayar Kilitlendi";
            _lockMessage = reason;
            sid = _activeSessionId;
        }

        _logger.LogInformation("Applying force lock on session {SessionId}: {Reason}", sid, reason);
        await BroadcastTrayStateAsync();
        await PushHeartbeatAsync();

        if (sid != 0)
        {
            var locked = WtsInterop.LockSession(sid);
            _logger.LogInformation("LockSession({SessionId}) returned {Result}", sid, locked);
        }
    }

    public async Task ApplyForceShutdownAsync(string reason)
    {
        lock (_lock)
        {
            _currentState = SessionState.ShuttingDown;
            _graceSecondsRemaining = 15;
        }

        await BroadcastTrayStateAsync();
        if (_sendToast is not null)
        {
            await _sendToast(new ToastPayload("Uzaktan Kapatma!", $"{reason} (15 saniye içinde kapanıyor)", true, "force-shutdown"),
                CancellationToken.None);
        }
        await PushHeartbeatAsync();
    }

    public async Task HandleUserTimeExtensionRequestAsync(int requestedMinutes, string? note, CancellationToken ct)
    {
        string user;
        lock (_lock)
        {
            user = _activeUser ?? _options.MainUserName;
        }

        if (_requestTimeExtension is not null)
        {
            await _requestTimeExtension(new TimeExtensionRequestDto(_options.PcId, user, requestedMinutes, note));
        }

        if (_sendToast is not null)
        {
            await _sendToast(new ToastPayload(
                "Talep Gönderildi",
                $"{requestedMinutes} dakikalık ek süre talebin yöneticilere iletildi.",
                false,
                "req-sent"), ct);
        }
    }

    public async Task ResendPendingApprovalAsync(CancellationToken ct)
    {
        string? user;
        lock (_lock)
        {
            user = _activeUser;
        }

        if (!string.IsNullOrWhiteSpace(user) && _requestLoginApproval is not null)
        {
            await _requestLoginApproval(new LoginApprovalRequestDto(_options.PcId, user, "Kullanıcı tekrar onay talep etti"));
        }
    }

    public void SignOutActiveSession()
    {
        var liveSession = WtsInterop.GetActiveInteractiveSession();
        uint sid;
        lock (_lock)
        {
            sid = _activeSessionId != 0 ? _activeSessionId : (liveSession?.SessionId ?? 0);
        }
        if (sid != 0)
        {
            WtsInterop.LogoffSession(sid);
        }
    }

    public (SessionState State, string? ActiveUser, uint SessionId) GetWatchdogSnapshot()
    {
        lock (_lock)
        {
            return (_currentState, _activeUser, _activeSessionId);
        }
    }

    public TrayStatePayload GetCurrentTrayPayload()
    {
        lock (_lock)
        {
            var showLock = _currentState is SessionState.PendingApproval or SessionState.Locked or SessionState.Denied;
            var canRequest = _currentState is SessionState.ActiveApproved or SessionState.ShuttingDown;
            return new TrayStatePayload(
                _currentState,
                _remainingSeconds,
                _graceSecondsRemaining,
                _unlimitedMode,
                _activeUser,
                showLock,
                _lockTitle,
                _lockMessage,
                canRequest,
                _isBackendConnected);
        }
    }

    public AgentHeartbeatDto GetHeartbeatDto()
    {
        lock (_lock)
        {
            var saved = _store.Snapshot();
            return new AgentHeartbeatDto(
                _options.PcId,
                Environment.MachineName,
                _currentState,
                _activeUser,
                _remainingSeconds,
                _graceSecondsRemaining,
                _unlimitedMode,
                saved.TodayUsedSeconds / 60);
        }
    }

    private async Task BroadcastTrayStateAsync(CancellationToken ct = default)
    {
        if (_sendState is null)
        {
            return;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
            await _sendState(GetCurrentTrayPayload(), timeoutCts.Token);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "BroadcastTrayStateAsync failed or timed out.");
        }
    }

    private async Task PushHeartbeatAsync()
    {
        if (_sendHeartbeat is not null)
        {
            await _sendHeartbeat(GetHeartbeatDto());
        }
    }

    private void ResetWarningFlagsLocked()
    {
        _warned30 = _remainingSeconds <= 1800;
        _warned15 = _remainingSeconds <= 900;
        _warned5 = _remainingSeconds <= 300;
    }

    private void IncrementUsageSecond()
    {
        var todayKey = DateTime.Now.ToString("yyyy-MM-dd");
        _store.Update(s =>
        {
            if (s.TodayDate != todayKey)
            {
                s.TodayDate = todayKey;
                s.TodayUsedSeconds = 0;
            }
            s.TodayUsedSeconds++;
        });
    }

    private bool EnsureCurrentDateLocked()
    {
        var todayKey = DateTime.Now.ToString("yyyy-MM-dd");
        if (string.Equals(_remainingDate, todayKey, StringComparison.Ordinal))
        {
            return false;
        }

        var hadActiveQuota = _currentState == SessionState.ActiveApproved || _remainingSeconds > 0;
        _remainingDate = todayKey;
        _remainingSeconds = 0;
        _graceSecondsRemaining = null;
        _warned30 = false;
        _warned15 = false;
        _warned5 = false;
        if (_currentState == SessionState.ActiveApproved || _currentState == SessionState.ShuttingDown)
        {
            _currentState = SessionState.Idle;
        }

        _store.Update(s =>
        {
            s.TodayDate = todayKey;
            s.TodayUsedSeconds = 0;
            s.RemainingSeconds = 0;
        });

        _logger.LogInformation("Daily rollover detected; reset remaining and used seconds for {Today}", todayKey);
        return hadActiveQuota;
    }

    private void PersistRemainingLocked()
    {
        var rem = _remainingSeconds;
        var date = _remainingDate;
        _store.Update(s =>
        {
            s.TodayDate = date;
            s.RemainingSeconds = rem;
        });
    }

    private void PersistRemainingSafe()
    {
        lock (_lock)
        {
            PersistRemainingLocked();
        }
    }

    private bool EvaluateLocalScheduleFallback()
    {
        var saved = _store.Snapshot();
        if (saved.CachedRules.Count == 0)
        {
            return true;
        }

        var now = DateTime.Now;
        var rule = saved.CachedRules.FirstOrDefault(r => r.DayOfWeek == now.DayOfWeek);
        if (rule is null || !rule.IsAllowed || rule.DailyLimitMinutes <= 0)
        {
            return false;
        }

        var currentTime = TimeOnly.FromDateTime(now);
        if (TimeOnly.TryParse(rule.AllowedStartTime, out var s) && currentTime < s) return false;
        if (TimeOnly.TryParse(rule.AllowedEndTime, out var e) && currentTime > e) return false;
        return true;
    }

    private static string FormatMinutes(int seconds)
    {
        var ts = TimeSpan.FromSeconds(seconds);
        return $"{(int)ts.TotalMinutes} dk";
    }
}
