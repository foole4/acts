using System.Runtime.InteropServices;

namespace POE2Radar.Research;

/// <summary>
/// Fully transparent window over the game client, plus a low-level mouse hook.
/// The window is click-through, so the game still sees hover and left clicks.
/// A right click inside the client is swallowed and remembered as client coordinates.
/// Memory is never read here — the DevTree listener thread resolves the element.
/// </summary>
internal sealed class ClickInspector : IDisposable
{
    private const int WhMouseLl = 14;
    private const int WmRButtonDown = 0x0204;
    private const int WmRButtonUp = 0x0205;
    private const int LlkhfInjected = 1;
    private const int GwlExstyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExLayered = 0x00080000;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int LwaAlpha = 0x2;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private static readonly nint HwndTopmost = -1;

    private readonly int _pid;
    private readonly object _gate = new();
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private HookProc? _hookProc;
    private nint _hook;
    private InspectorForm? _form;
    private ApplicationContext? _ctx;
    private volatile bool _armed;
    private volatile bool _wantHook;
    private volatile bool _covering;
    private volatile bool _ateDown;
    private int _originX, _originY, _width, _height;
    private bool _pending;
    private int _clickX, _clickY, _clickW, _clickH, _seq;

    private delegate nint HookProc(int nCode, nint wParam, nint lParam);
    private delegate bool EnumProc(nint hWnd, nint lParam);

    public ClickInspector(int pid)
    {
        _pid = pid;
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "POE2Radar.ClickInspector",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(4000);
    }

    public bool Armed => _armed;
    public bool Covering => _covering;

    public void SetArmed(bool on)
    {
        _armed = on;
        _wantHook = on;
        var form = _form;
        if (form is { IsHandleCreated: true })
            form.BeginInvoke(SyncHook);
    }

    /// <summary>Client-relative point of the latest unconsumed right click. False when nothing new arrived.</summary>
    public bool TryConsume(out int x, out int y, out int width, out int height, out int seq)
    {
        lock (_gate)
        {
            if (!_pending) { x = y = width = height = seq = 0; return false; }
            _pending = false;
            x = _clickX;
            y = _clickY;
            width = _clickW;
            height = _clickH;
            seq = _seq;
            return true;
        }
    }

    public bool TryClient(out int width, out int height)
    {
        width = _width;
        height = _height;
        return _covering && width > 50 && height > 50;
    }

    public void Dispose()
    {
        _armed = false;
        try
        {
            var form = _form;
            if (form is { IsHandleCreated: true })
                form.BeginInvoke(Shutdown);
        }
        catch { /* the UI thread is already gone */ }
        _thread.Join(1500);
        _ready.Dispose();
    }

    private void Run()
    {
        _ctx = new ApplicationContext();
        _form = new InspectorForm();
        _form.CreateControl();
        var style = GetWindowLong(_form.Handle, GwlExstyle);
        SetWindowLong(_form.Handle, GwlExstyle, style | WsExTransparent | WsExLayered | WsExNoActivate | WsExToolWindow);
        SetLayeredWindowAttributes(_form.Handle, 0, 1, LwaAlpha);
        _hookProc = OnMouse;
        var timer = new System.Windows.Forms.Timer { Interval = 120 };
        timer.Tick += (_, _) => Track();
        timer.Start();
        _ready.Set();
        Application.Run(_ctx);
        timer.Stop();
        timer.Dispose();
        DropHook();
        _form.Dispose();
    }

    private void Shutdown()
    {
        _ctx?.ExitThread();
    }

    private void SyncHook()
    {
        if (_wantHook)
        {
            if (_hook == 0 && _hookProc != null)
                _hook = SetWindowsHookEx(WhMouseLl, _hookProc, GetModuleHandle(null), 0);
        }
        else DropHook();
        Track();
    }

    /// <summary>
    /// Take the hook out of the system chain and release a right button the game may still
    /// consider held. Swallowing only the down event left the client with a stuck button
    /// until the game process was restarted.
    /// </summary>
    private void DropHook()
    {
        if (_hook != 0)
        {
            UnhookWindowsHookEx(_hook);
            _hook = 0;
        }
        var ate = _ateDown;
        _ateDown = false;
        if (!ate) return;
        if ((GetAsyncKeyState(0x02) & 0x8000) != 0) return;
        var input = new INPUT
        {
            type = 0,
            mi = new MOUSEINPUT { dwFlags = 0x0010 },
        };
        SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    private void Track()
    {
        var form = _form;
        if (form == null) return;
        if (!_armed || !TryGameClient(_pid, out var x, out var y, out var w, out var h))
        {
            _covering = false;
            if (form.Visible) form.Hide();
            return;
        }
        _originX = x;
        _originY = y;
        _width = w;
        _height = h;
        _covering = true;
        if (!form.Visible)
        {
            var style = GetWindowLong(form.Handle, GwlExstyle);
            SetWindowLong(form.Handle, GwlExstyle, style | WsExTransparent | WsExLayered | WsExNoActivate | WsExToolWindow);
            SetLayeredWindowAttributes(form.Handle, 0, 1, LwaAlpha);
            form.Show();
        }
        SetWindowPos(form.Handle, HwndTopmost, x, y, w, h, SwpNoActivate | SwpShowWindow);
    }

    private nint OnMouse(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && _armed && _covering && (wParam == WmRButtonDown || wParam == WmRButtonUp))
        {
            var info = Marshal.PtrToStructure<MsllHook>(lParam);
            var inside = (info.Flags & LlkhfInjected) == 0
                && info.X >= _originX && info.Y >= _originY
                && info.X < _originX + _width && info.Y < _originY + _height;
            if (inside && wParam == WmRButtonDown)
            {
                lock (_gate)
                {
                    _clickX = info.X - _originX;
                    _clickY = info.Y - _originY;
                    _clickW = _width;
                    _clickH = _height;
                    _seq++;
                    _pending = true;
                }
                _ateDown = true;
                return 1;
            }
            if (inside && wParam == WmRButtonUp && _ateDown)
            {
                _ateDown = false;
                return 1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static bool TryGameClient(int pid, out int x, out int y, out int w, out int h)
    {
        nint best = 0;
        var bestArea = 0;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var owner);
            if (owner != (uint)pid || !IsWindowVisible(hwnd) || GetWindow(hwnd, 4) != 0) return true;
            if (!GetClientRect(hwnd, out var rc)) return true;
            var area = rc.Right * rc.Bottom;
            if (area > bestArea) { bestArea = area; best = hwnd; }
            return true;
        }, 0);
        if (best == 0 || !GetClientRect(best, out var client))
        {
            x = y = w = h = 0;
            return false;
        }
        var origin = new Point { X = 0, Y = 0 };
        if (!ClientToScreen(best, ref origin) || client.Right < 50 || client.Bottom < 50)
        {
            x = y = w = h = 0;
            return false;
        }
        x = origin.X;
        y = origin.Y;
        w = client.Right;
        h = client.Bottom;
        return true;
    }

    private sealed class InspectorForm : Form
    {
        public InspectorForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            MinimumSize = new Size(1, 1);
        }

        protected override bool ShowWithoutActivation => true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsllHook
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X, Y;
    }

    [DllImport("user32.dll")]
    private static extern nint SetWindowsHookEx(int idHook, HookProc lpfn, nint hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hhk);

    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint hWnd, ref Point lpPoint);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(nint hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(nint hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public int type;
        public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public nint dwExtraInfo;
    }
}
