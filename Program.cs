using System.Runtime.InteropServices;
using static Winmangrus.Native;

namespace Winmangrus;

static unsafe class Program
{
    const uint WM_TRAY = WM_APP + 1, WM_DESKTOPCHANGED = WM_APP + 2; // the latter is posted by VirtualDesktopAccessor.dll
    const int IdManage = 1, IdAutoRestore = 2, IdStartup = 3, IdExit = 4, IdReleases = 5, IdHotkeyBase = 100, IdProfileBase = 1000;
    const int MaxDesktops = 9;
    const nint TimerAutoRestore = 1, TimerReleaseCtrl = 2;
    public const string Title = "winmangrus";
    const string ReleasesUrl = "https://github.com/vdasus/winmangrus/releases";
    public static readonly string Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "?";
    public static readonly string About = $"{Title} {Version} by vdasus";

    const string Help = """
        Saves window positions into profiles and restores them.
        Without switches, runs in the system tray.

        Switches (prefix - or /):
          -saveall            Save all open windows to the "Default" profile
          -restore            Restore the "Default" profile
          -restore=<Name>     Restore profile <Name> (quote names with spaces)
          -autoexit           Exit after processing switches instead of staying in the tray
          -h, --help          Show this help

        Exit code: 0 on success, 2 on an unknown switch, otherwise the sum of:
          1  a requested profile does not exist
          4  -saveall found no windows (the saved profile is kept)
          8  the settings file could not be read or written
        Example: winmangrus.exe -restore="Home layout" -autoexit
        """;

    static nint _hwnd;
    static uint _taskbarCreated;
    static readonly HashSet<int> _hotkeys = []; // desktop numbers whose Ctrl+N is registered
    static readonly Dictionary<int, nint> _lastActive = []; // 0-based desktop number -> window active when a hotkey left it
    static bool _desktopHook, _switching; // _switching: the next WM_DESKTOPCHANGED comes from our hotkey
    public static nint Icon { get; private set; }

    static int Main(string[] args)
    {
        SetProcessDpiAwarenessContext(-4); // PerMonitorV2, in case the manifest is ignored
        CoInitializeEx(0, 2 /* COINIT_APARTMENTTHREADED */); // IVirtualDesktopManager

        var unknown = args.FirstOrDefault(a => !IsKnownSwitch(a.TrimStart('-', '/')));
        if (unknown != null)
        {
            bool isHelp = unknown.TrimStart('-', '/') is "h" or "H" or "?" || unknown.TrimStart('-', '/').Equals("help", StringComparison.OrdinalIgnoreCase);
            MessageBoxW(0, (isHelp ? "" : $"Unknown switch: {unknown}\n\n") + Help, About, MB_OK | (isHelp ? MB_ICONINFO : MB_ICONERROR));
            return isHelp ? 0 : 2;
        }

        bool autoExit = args.Any(a => a.TrimStart('-', '/').Equals("autoexit", StringComparison.OrdinalIgnoreCase));
        int exitCode = 0;
        try
        {
            foreach (var raw in args)
            {
                var arg = raw.TrimStart('-', '/');
                if (arg.Equals("saveall", StringComparison.OrdinalIgnoreCase)) exitCode |= Layout.SaveProfile("Default", Layout.Enumerate()) > 0 ? 0 : 4;
                else if (arg.Equals("restore", StringComparison.OrdinalIgnoreCase)) exitCode |= Layout.Restore("Default") ? 0 : 1;
                else if (arg.StartsWith("restore=", StringComparison.OrdinalIgnoreCase)) exitCode |= Layout.Restore(arg[8..].Trim('"')) ? 0 : 1;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            exitCode |= 8;
            if (!autoExit) MessageBoxW(0, ex.Message, About, MB_OK | MB_ICONERROR); // no dialog to block a scheduled task
        }
        if (autoExit) return exitCode;

        using var mutex = new Mutex(true, "winmangrus-single-instance", out bool firstInstance);
        if (!firstInstance) return exitCode;

        long icc = 8 | (1L /* ICC_LISTVIEW_CLASSES */ << 32); // INITCOMMONCONTROLSEX { dwSize = 8, dwICC }
        InitCommonControlsEx(&icc);
        Icon = LoadTrayIcon();
        _taskbarCreated = RegisterWindowMessageW("TaskbarCreated");

        RegisterClass("winmangrus.main", &MainProc, Icon);
        // Hidden top-level window (not message-only) so it receives WM_DISPLAYCHANGE and WM_POWERBROADCAST.
        _hwnd = CreateWindowExW(0, "winmangrus.main", Title, 0, 0, 0, 0, 0, 0, 0, Instance, 0);
        AddTrayIcon();
        RegisterSavedHotkeys();

        MSG msg;
        while (GetMessageW(&msg, 0, 0, 0) > 0)
        {
            if (ManageWindow.Handle != 0 && IsDialogMessageW(ManageWindow.Handle, &msg) != 0) continue;
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        return exitCode;
    }

    static bool IsKnownSwitch(string a) =>
        a.Equals("saveall", StringComparison.OrdinalIgnoreCase) || a.Equals("restore", StringComparison.OrdinalIgnoreCase)
        || a.StartsWith("restore=", StringComparison.OrdinalIgnoreCase) || a.Equals("autoexit", StringComparison.OrdinalIgnoreCase);

    static nint LoadTrayIcon()
    {
        uint dpi = GetDpiForSystem();
        int size = GetSystemMetricsForDpi(49 /* SM_CXSMICON */, dpi);
        // 32512 is the icon group id the SDK assigns to <ApplicationIcon>.
        var icon = LoadImageW(Instance, 32512, 1 /* IMAGE_ICON */, size, size, 0);
        if (icon == 0) ExtractIconExW(Environment.ProcessPath!, 0, null, &icon, 1);
        return icon;
    }

    static void AddTrayIcon()
    {
        var nid = new NOTIFYICONDATAW
        {
            Size = (uint)sizeof(NOTIFYICONDATAW), Hwnd = _hwnd, Id = 1,
            Flags = NIF_MESSAGE | NIF_ICON | NIF_TIP, CallbackMessage = WM_TRAY, Icon = Icon,
        };
        About.AsSpan().CopyTo(new Span<char>(nid.Tip, 127));
        Shell_NotifyIconW(NIM_ADD, &nid);
    }

    static void RemoveTrayIcon()
    {
        var nid = new NOTIFYICONDATAW { Size = (uint)sizeof(NOTIFYICONDATAW), Hwnd = _hwnd, Id = 1 };
        Shell_NotifyIconW(NIM_DELETE, &nid);
    }

    [UnmanagedCallersOnly]
    static nint MainProc(nint h, uint m, nint w, nint l)
    {
        try
        {
            switch (m)
            {
                case WM_TRAY when (uint)l == WM_LBUTTONUP:
                    ManageWindow.Show();
                    return 0;
                case WM_TRAY when (uint)l == WM_RBUTTONUP:
                    ShowMenu(h);
                    return 0;
                case WM_DISPLAYCHANGE:
                    SetTimer(h, TimerAutoRestore, 3000, 0); // debounce: several changes arrive in a burst
                    return 0;
                case WM_POWERBROADCAST when w == PBT_APMRESUMEAUTOMATIC:
                    SetTimer(h, TimerAutoRestore, 5000, 0);
                    return 1;
                case WM_HOTKEY:
                    SwitchDesktop((int)w - 1); // hotkey id is the 1-based desktop number
                    return 0;
                case WM_TIMER when w == TimerReleaseCtrl:
                    KillTimer(h, TimerReleaseCtrl);
                    ReleaseCtrl();
                    return 0;
                case WM_DESKTOPCHANGED when _switching:
                    _switching = false;
                    ActivateLast((int)l); // lParam is the new 0-based desktop number
                    return 0;
                case WM_TIMER when w == TimerAutoRestore:
                    KillTimer(h, TimerAutoRestore);
                    AutoRestore();
                    return 0;
                case WM_DESTROY:
                    RemoveTrayIcon();
                    PostQuitMessage(0);
                    return 0;
            }
            if (m == _taskbarCreated && m != 0) // Explorer restarted
            {
                AddTrayIcon();
                if (_desktopHook) RestartVirtualDesktopAccessor(); // otherwise it keeps talking to the dead Explorer
            }
        }
        catch (Exception ex)
        {
            MessageBoxW(0, ex.Message, Title, MB_OK | MB_ICONERROR);
        }
        return DefWindowProcW(h, m, w, l);
    }

    static void SwitchDesktop(int n)
    {
        if (!_desktopHook)
        {
            RegisterPostMessageHook(_hwnd, WM_DESKTOPCHANGED);
            _desktopHook = true;
        }
        int current = GetCurrentDesktopNumber();
        var active = GetForegroundWindow();
        if (active != 0 && IsPinnedWindow(active) != 1) _lastActive[current] = active;
        _switching = n != current && n < GetDesktopCount(); // otherwise no WM_DESKTOPCHANGED follows

        // Ctrl is still down: the window that saw Ctrl pressed loses focus and never gets its key-up, so Ctrl sticks.
        // Release it now and once more after the switch, as the former AutoHotkey script did.
        ReleaseCtrl();
        GoToDesktopNumber(n);
        SetTimer(_hwnd, TimerReleaseCtrl, 100, 0);
    }

    static void ReleaseCtrl()
    {
        INPUT* keys = stackalloc INPUT[2];
        keys[0] = new INPUT { Type = INPUT_KEYBOARD, Vk = VK_LCONTROL, Flags = KEYEVENTF_KEYUP };
        keys[1] = new INPUT { Type = INPUT_KEYBOARD, Vk = VK_RCONTROL, Flags = KEYEVENTF_KEYUP };
        SendInput(2, keys, sizeof(INPUT));
    }

    /// <summary>Focuses the window that was active when a hotkey last left desktop n, else the topmost one there.</summary>
    static void ActivateLast(int n)
    {
        var h = _lastActive.GetValueOrDefault(n);
        if (h == 0 || IsWindow(h) == 0 || IsWindowOnCurrentVirtualDesktop(h) != 1) h = Layout.TopWindowOnCurrentDesktop();
        if (h != 0) SetForegroundWindow(h);
    }

    static bool RegisterDesktopHotkey(int n) =>
        RegisterHotKey(_hwnd, n, MOD_CONTROL | MOD_NOREPEAT, (uint)('0' + n)) != 0 && _hotkeys.Add(n);

    static void RegisterSavedHotkeys()
    {
        var saved = Settings.Load().DesktopHotkeys.Where(n => n is >= 1 and <= MaxDesktops).ToList();
        // Without the DLL a registered hotkey would only swallow Ctrl+N and fail on every press.
        if (saved.Count == 0 || !VirtualDesktopsAvailable()) return;
        var failed = saved.Where(n => !RegisterDesktopHotkey(n)).ToList();
        if (failed.Count > 0)
            MessageBoxW(0, $"Already in use by another program: {string.Join(", ", failed.Select(n => $"Ctrl+{n}"))}", About, MB_OK | MB_ICONERROR);
    }

    /// <summary>Loads VirtualDesktopAccessor.dll; on failure tells the user and returns false.</summary>
    static bool VirtualDesktopsAvailable()
    {
        try
        {
            GetDesktopCount();
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            MessageBoxW(0, "Desktop hotkeys are off: VirtualDesktopAccessor.dll is missing next to winmangrus.exe or is not a compatible version.", About, MB_OK | MB_ICONERROR);
            return false;
        }
    }

    static void ToggleDesktopHotkey(int n)
    {
        var s = Settings.Load(); // fresh: another instance may have saved while the menu was open
        if (_hotkeys.Remove(n))
        {
            UnregisterHotKey(_hwnd, n);
            s.DesktopHotkeys.Remove(n);
        }
        else
        {
            if (!VirtualDesktopsAvailable()) return; // fail now rather than on the first key press
            if (!RegisterDesktopHotkey(n))
            {
                MessageBoxW(0, $"Ctrl+{n} is already in use by another program.", About, MB_OK | MB_ICONERROR);
                return;
            }
            if (!s.DesktopHotkeys.Contains(n)) s.DesktopHotkeys.Add(n);
        }
        s.Save();
    }

    static void AutoRestore()
    {
        var s = Settings.Load();
        if (s.AutoRestore && Layout.AutoProfile(s) is { } p) Layout.Restore(p);
    }

    static void ShowMenu(nint h)
    {
        var s = Settings.Load();
        var auto = Layout.AutoProfile(s);
        nint menu = CreatePopupMenu();
        int cmd;
        try
        {
            AppendMenuW(menu, MF_GRAYED, 0, About);
            AppendMenuW(menu, MF_SEPARATOR, 0, null);

            for (int i = 0; i < s.Profiles.Count; i++)
            {
                AppendMenuW(menu, MF_STRING, IdProfileBase + i, "Restore: " + s.Profiles[i].Name.Replace("&", "&&"));
                if (s.Profiles[i] == auto) SetMenuDefaultItem(menu, (uint)(IdProfileBase + i), 0); // bold = matches current monitors
            }
            if (s.Profiles.Count == 0) AppendMenuW(menu, MF_GRAYED, 0, "No saved profiles");
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            AppendMenuW(menu, MF_STRING, IdManage, "Manage profiles...");
            AppendMenuW(menu, s.AutoRestore ? MF_CHECKED : MF_STRING, IdAutoRestore, "Auto-restore on display change / wake");
            AppendMenuW(menu, Startup.Enabled ? MF_CHECKED : MF_STRING, IdStartup, "Start with Windows");
            nint hotkeys = CreatePopupMenu(); // destroyed together with the parent menu
            for (int n = 1; n <= MaxDesktops; n++)
                AppendMenuW(hotkeys, _hotkeys.Contains(n) ? MF_CHECKED : MF_STRING, IdHotkeyBase + n, $"Ctrl+{n}: desktop {n}");
            AppendMenuW(menu, MF_POPUP, hotkeys, "Desktop hotkeys");
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            AppendMenuW(menu, MF_STRING, IdReleases, "Releases page...");
            AppendMenuW(menu, MF_STRING, IdExit, "Exit");

            POINT pt;
            GetCursorPos(&pt);
            SetForegroundWindow(h); // required, otherwise the menu does not close on outside click
            cmd = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON | TPM_NONOTIFY, pt.X, pt.Y, h, 0);
            PostMessageW(h, 0, 0, 0);
        }
        finally
        {
            DestroyMenu(menu);
        }

        switch (cmd)
        {
            case >= IdProfileBase: Layout.Restore(s.Profiles[cmd - IdProfileBase]); break;
            case > IdHotkeyBase and <= IdHotkeyBase + MaxDesktops: ToggleDesktopHotkey(cmd - IdHotkeyBase); break;
            case IdManage: ManageWindow.Show(); break;
            case IdAutoRestore:
                var fresh = Settings.Load(); // another instance may have saved while the menu was open
                fresh.AutoRestore = !s.AutoRestore;
                fresh.Save();
                break;
            case IdStartup: Startup.Enabled = !Startup.Enabled; break;
            case IdReleases: ShellExecuteW(0, null, ReleasesUrl, null, null, SW_SHOW); break;
            case IdExit: DestroyWindow(h); break;
        }
    }
}
