using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PcAccessControl.WindowsService.Native;

public sealed record InteractiveSessionInfo(uint SessionId, string UserName);

public static class WtsInterop
{
    private const int WTS_CURRENT_SERVER_HANDLE = 0;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
    private const uint CREATE_NEW_CONSOLE = 0x00000010;
    private const int STARTF_USESHOWWINDOW = 0x00000001;
    private const short SW_SHOW = 5;

    private enum WTS_INFO_CLASS
    {
        WTSUserName = 5,
        WTSConnectState = 8
    }

    private enum WTS_CONNECTSTATE_CLASS
    {
        WTSActive = 0,
        WTSConnected = 1,
        WTSConnectQuery = 2,
        WTSShadow = 3,
        WTSDisconnected = 4,
        WTSIdle = 5,
        WTSListen = 6,
        WTSReset = 7,
        WTSDown = 8,
        WTSInit = 9
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WTS_SESSION_INFO
    {
        public uint SessionId;
        public IntPtr pWinStationName;
        public WTS_CONNECTSTATE_CLASS State;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSEnumerateSessions(
        IntPtr hServer,
        int Reserved,
        int Version,
        out IntPtr ppSessionInfo,
        out int pCount);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr pMemory);

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool WTSQuerySessionInformation(
        IntPtr hServer,
        uint sessionId,
        WTS_INFO_CLASS wtsInfoClass,
        out IntPtr ppBuffer,
        out int pBytesReturned);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSDisconnectSession(IntPtr hServer, uint sessionId, bool bWait);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSLogoffSession(IntPtr hServer, uint sessionId, bool bWait);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr phToken);

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out IntPtr lpEnvironment, IntPtr hToken, bool bInherit);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool DestroyEnvironmentBlock(IntPtr lpEnvironment);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessAsUser(
        IntPtr hToken,
        string? lpApplicationName,
        string? lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static InteractiveSessionInfo? GetActiveInteractiveSession()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        if (WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var pSessionInfo, out var count))
        {
            try
            {
                var structSize = Marshal.SizeOf<WTS_SESSION_INFO>();
                for (var i = 0; i < count; i++)
                {
                    var current = IntPtr.Add(pSessionInfo, i * structSize);
                    var info = Marshal.PtrToStructure<WTS_SESSION_INFO>(current);
                    if (info.SessionId == 0 || info.State != WTS_CONNECTSTATE_CLASS.WTSActive)
                    {
                        continue;
                    }

                    var user = QuerySessionUserName(info.SessionId);
                    if (!string.IsNullOrWhiteSpace(user))
                    {
                        return new InteractiveSessionInfo(info.SessionId, user);
                    }
                }
            }
            finally
            {
                WTSFreeMemory(pSessionInfo);
            }
        }

        var consoleId = WTSGetActiveConsoleSessionId();
        if (consoleId != 0xFFFFFFFF && consoleId != 0)
        {
            var user = QuerySessionUserName(consoleId);
            if (!string.IsNullOrWhiteSpace(user))
            {
                return new InteractiveSessionInfo(consoleId, user);
            }
        }

        return null;
    }

    public static string? QuerySessionUserName(uint sessionId)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        if (WTSQuerySessionInformation(IntPtr.Zero, sessionId, WTS_INFO_CLASS.WTSUserName, out var buffer, out _))
        {
            try
            {
                return Marshal.PtrToStringUni(buffer);
            }
            finally
            {
                WTSFreeMemory(buffer);
            }
        }

        return null;
    }

    public static bool DisconnectSession(uint sessionId)
    {
        if (!OperatingSystem.IsWindows() || sessionId == 0)
        {
            return false;
        }

        return WTSDisconnectSession(IntPtr.Zero, sessionId, false);
    }

    public static bool LogoffSession(uint sessionId)
    {
        if (!OperatingSystem.IsWindows() || sessionId == 0)
        {
            return false;
        }

        return WTSLogoffSession(IntPtr.Zero, sessionId, false);
    }

    public static bool LockSession(uint sessionId)
    {
        if (!OperatingSystem.IsWindows() || sessionId == 0)
        {
            return false;
        }

        var rundll = Path.Combine(Environment.SystemDirectory, "rundll32.exe");
        var locked = LaunchCommandInSession(sessionId, rundll, $"\"{rundll}\" user32.dll,LockWorkStation");
        if (!locked)
        {
            locked = WTSDisconnectSession(IntPtr.Zero, sessionId, false);
        }
        return locked;
    }

    public static bool LaunchProcessInSession(uint sessionId, string exePath)
    {
        if (!File.Exists(exePath))
        {
            return false;
        }

        return LaunchCommandInSession(sessionId, exePath, $"\"{exePath}\"");
    }

    public static bool LaunchCommandInSession(uint sessionId, string applicationPath, string commandLine)
    {
        if (!OperatingSystem.IsWindows() || sessionId == 0)
        {
            return false;
        }

        if (!WTSQueryUserToken(sessionId, out var userToken))
        {
            return false;
        }

        var env = IntPtr.Zero;
        try
        {
            if (!CreateEnvironmentBlock(out env, userToken, false))
            {
                env = IntPtr.Zero;
            }

            var si = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                lpDesktop = @"winsta0\default",
                dwFlags = STARTF_USESHOWWINDOW,
                wShowWindow = SW_SHOW
            };

            var workDir = Path.GetDirectoryName(applicationPath);
            var flags = CREATE_NEW_CONSOLE | (env != IntPtr.Zero ? CREATE_UNICODE_ENVIRONMENT : 0);

            var ok = CreateProcessAsUser(
                userToken,
                applicationPath,
                commandLine,
                IntPtr.Zero,
                IntPtr.Zero,
                false,
                flags,
                env,
                workDir,
                ref si,
                out var pi);

            if (ok)
            {
                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
            }

            return ok;
        }
        finally
        {
            if (env != IntPtr.Zero)
            {
                DestroyEnvironmentBlock(env);
            }
            CloseHandle(userToken);
        }
    }

    public static void ExecuteForceShutdown()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "shutdown.exe"),
            Arguments = "/s /f /t 0",
            CreateNoWindow = true,
            UseShellExecute = false
        });
    }
}
