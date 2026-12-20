namespace PcAccessControl.Installer;

internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var opts = ParseArgs(args);

        try
        {
            if (opts.ContainsKey("uninstall"))
            {
                var browserUser = opts.GetValueOrDefault("browser-user", "BrowserUser");
                var deleteUser = opts.ContainsKey("delete-browser-user");
                Console.WriteLine("Kaldırma işlemi başlatılıyor...");
                ServiceInstaller.UninstallServiceAndHardening(browserUser, deleteUser);
                Console.WriteLine("Servis ve Watchdog kaldırıldı.");
                return 0;
            }

            if (opts.ContainsKey("lockdown-only"))
            {
                var browserUser = opts.GetValueOrDefault("browser-user", "BrowserUser");
                var kiosk = opts.ContainsKey("kiosk-shell");
                Console.WriteLine($"'{browserUser}' kullanıcısı oluşturuluyor / güncelleniyor...");
                var sid = BrowserUserProvisioner.EnsureBrowserUser(browserUser);
                Console.WriteLine($"SID: {sid}");
                Console.WriteLine("Chrome-only izolasyonu uygulanıyor...");
                ChromeLockdownManager.ApplyChromeOnlyLockdown(browserUser, kiosk);
                Console.WriteLine("İzolasyon tamamlandı.");
                return 0;
            }

            var installRoot = opts.GetValueOrDefault("install-dir", @"C:\Program Files\PcAccessControl");
            var dataDir = opts.GetValueOrDefault("data-dir", @"C:\ProgramData\PcAccessControl");
            var serverUrl = opts.GetValueOrDefault("server-url", "http://156.233.71.74:5858");
            var hubUrl = opts.GetValueOrDefault("hub-url", $"{serverUrl.TrimEnd('/')}/hubs/control");
            var apiKey = opts.GetValueOrDefault("api-key", PromptIfMissing("API Key (X-Api-Key)"));
            var pcId = opts.GetValueOrDefault("pc-id", "ev-oyun-pc");
            var agentSecret = opts.GetValueOrDefault("agent-secret", PromptIfMissing("Agent Secret"));
            var mainUser = opts.GetValueOrDefault("main-user", "MainUser");
            var browser = opts.GetValueOrDefault("browser-user", "BrowserUser");
            var kioskShell = opts.ContainsKey("kiosk-shell");

            Console.WriteLine("[1/3] BrowserUser oluşturuluyor...");
            var userSid = BrowserUserProvisioner.EnsureBrowserUser(browser);
            Console.WriteLine($"      BrowserUser hazır (SID: {userSid})");

            Console.WriteLine("[2/3] Chrome-only AppLocker & Registry izolasyonu uygulanıyor...");
            ChromeLockdownManager.ApplyChromeOnlyLockdown(browser, kioskShell);
            Console.WriteLine("      İzolasyon kuralları uygulandı.");

            Console.WriteLine("[3/3] Windows Servisi, ACL koruması ve Watchdog kuruluyor...");
            ServiceInstaller.InstallAndHardenService(
                installRoot, dataDir, serverUrl, hubUrl, apiKey, pcId, agentSecret, mainUser, browser);
            Console.WriteLine("Kurulum başarıyla tamamlandı!");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"HATA: {ex.Message}");
            return 1;
        }
    }

    private static string PromptIfMissing(string label)
    {
        Console.Write($"{label}: ");
        return Console.ReadLine()?.Trim() ?? string.Empty;
    }

    private static Dictionary<string, string> ParseArgs(string[] args)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) continue;
            var key = args[i][2..];
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                dict[key] = args[++i];
            }
            else
            {
                dict[key] = "true";
            }
        }
        return dict;
    }
}
