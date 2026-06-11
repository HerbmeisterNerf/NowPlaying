using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Media.Control;
using Windows.Storage.Streams;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new System.Threading.Mutex(true, "NowPlayingWidgetSingleInstance", out bool isNew);
        if (!isNew) return;
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new OverlayForm());
    }
}

// Scrolling marquee label
class MarqueeLabel : Control
{
    private string _text = "";
    private float _offset = 0;
    private int _pauseTicks = 0;
    private readonly System.Windows.Forms.Timer _scrollTimer;
    private bool _needsScroll = false;
    private float _textWidth = 0;

    public new string Text
    {
        get => _text;
        set { if (_text == value) return; _text = value; _offset = 0; _pauseTicks = 60; Invalidate(); }
    }

    public MarqueeLabel()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor |
                 ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint, true);
        BackColor = Color.Transparent;
        _scrollTimer = new System.Windows.Forms.Timer { Interval = 16 }; // ~60fps
        _scrollTimer.Tick += (_, _) =>
        {
            if (!_needsScroll) return;
            if (_pauseTicks > 0) { _pauseTicks--; return; }
            _offset += 0.7f;
            // Seamless loop: cycle exactly one repeat-unit (text + gap)
            float loopLen = _textWidth + 50f;
            if (_offset >= loopLen) _offset -= loopLen;
            Invalidate();
        };
        _scrollTimer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        _textWidth = e.Graphics.MeasureString(_text, Font).Width;
        _needsScroll = _textWidth > Width;

        var size = e.Graphics.MeasureString(_text, Font);
        float y = (Height - size.Height) / 2f;
        using var brush = new SolidBrush(ForeColor);
        if (_needsScroll)
        {
            float loopLen = _textWidth + 50f;
            // Draw two copies so the second seamlessly follows the first
            e.Graphics.DrawString(_text, Font, brush, -_offset, y);
            e.Graphics.DrawString(_text, Font, brush, loopLen - _offset, y);
        }
        else
            e.Graphics.DrawString(_text, Font, brush, 0, y);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _scrollTimer.Dispose();
        base.Dispose(disposing);
    }
}

class OverlayForm : Form
{
    private readonly PictureBox _art;
    private readonly MarqueeLabel _title;
    private readonly MarqueeLabel _artist;
    private readonly NotifyIcon _tray;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private readonly System.Windows.Forms.Timer _timer;
    private Image? _currentArt;

    const int W = 320;
    int H;

    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr FindWindow(string cls, string? name);
    [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? name);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint eMin, uint eMax, IntPtr hLib, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time);

    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
    [StructLayout(LayoutKind.Sequential)] struct AccentPolicy { public int State, Flags, Color, AnimId; }
    [StructLayout(LayoutKind.Sequential)] struct WindowCompositionAttributeData { public int Attr; public IntPtr Data; public int Size; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    static readonly IntPtr HWND_TOPMOST = new(-1);

    private IntPtr _eventHook;
    private WinEventProc? _eventProc; // hold reference to prevent GC

    public OverlayForm()
    {
        H = DetectTaskbarHeight();
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        BackColor = Color.Black;
        TransparencyKey = Color.Black; // punch out entire background
        Size = new Size(W, H);
        StartPosition = FormStartPosition.Manual;

        _art = new PictureBox
        {
            Size = new Size(H, H),
            Location = new Point(0, 0),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.FromArgb(40, 40, 50)
        };

        int textX = H + 8, textW = W - H - 14;
        var aFont = new Font("Segoe UI", Math.Max(7f, H * 0.155f));
        var tFont = new Font("Segoe UI", aFont.Size, FontStyle.Bold);

        // Centre each label on its own third of the taskbar height
        int artistY = H / 4 - aFont.Height / 2;
        int titleY  = H * 7 / 12 - tFont.Height / 2;

        _artist = new MarqueeLabel
        {
            Location = new Point(textX, artistY),
            Size = new Size(textW, aFont.Height + 2),
            ForeColor = Color.FromArgb(190, 190, 210),
            Font = aFont
        };

        _title = new MarqueeLabel
        {
            Location = new Point(textX, titleY),
            Size = new Size(textW, tFont.Height + 2),
            ForeColor = Color.White,
            Font = tFont
        };
        _title.Text = "Nothing playing";

        Controls.AddRange([_art, _artist, _title]);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Quit", null, (_, _) => { _tray!.Visible = false; Application.Exit(); });
        _tray = new NotifyIcon { Icon = SystemIcons.Application, Visible = true, Text = "Now Playing", ContextMenuStrip = menu };

        _timer = new System.Windows.Forms.Timer { Interval = 2000 };
        _timer.Tick += (_, _) => _ = RefreshAsync();
        Load += OnLoad;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int ex = GetWindowLong(Handle, -20);
        // TOOLWINDOW (hide from alt-tab) + NOACTIVATE (never steal focus/z-order)
        SetWindowLong(Handle, -20, ex | 0x80 | 0x08000000);

        // Hook shell events: foreground change, popup show/hide, menu end
        // Covers Start menu, Search, taskbar thumbnails closing
        _eventProc = (_, _, hwnd, _, _, _, _) => { if (hwnd != Handle) SnapToBottomRight(); };
        _eventHook = SetWinEventHook(0x0001, 0x8000, IntPtr.Zero, _eventProc, 0, 0, 0);
    }

    static int DetectTaskbarHeight()
    {
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero && GetWindowRect(tray, out var r))
            return r.Bottom - r.Top;
        return 48; // Windows 11 default
    }

    static RECT GetTaskbarRECT()
    {
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero && GetWindowRect(tray, out var r)) return r;
        return new RECT { Left = 0, Top = 1032, Right = 1920, Bottom = 1080 };
    }

    void SnapToBottomRight()
    {
        var tb = GetTaskbarRECT();
        int targetY = tb.Top;
        int rightEdge = tb.Right;
        try
        {
            var tray = FindWindow("Shell_TrayWnd", null);
            var notify = FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
            if (notify != IntPtr.Zero && GetWindowRect(notify, out var nr))
                rightEdge = nr.Left - 2;
        }
        catch { }
        int targetX = rightEdge - W;

        const uint SWP_NOSIZE     = 0x0001;
        const uint SWP_NOMOVE     = 0x0002;
        const uint SWP_NOACTIVATE = 0x0010;

        GetWindowRect(Handle, out var cur);
        if (cur.Left == targetX && cur.Top == targetY)
            // Already in place — just silently re-assert topmost, no repaint
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        else
            SetWindowPos(Handle, HWND_TOPMOST, targetX, targetY, W, H, SWP_NOACTIVATE);
    }

    private async void OnLoad(object? sender, EventArgs e)
    {
        SnapToBottomRight();
        var snapTimer = new System.Windows.Forms.Timer { Interval = 100 };
        snapTimer.Tick += (_, _) => SnapToBottomRight();
        snapTimer.Start();
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) => Invoke(() => SubscribeToSession());
            SubscribeToSession();
        }
        catch (Exception ex) { _title.Text = "Error: " + ex.Message; return; }
        _timer.Start(); // fallback poll every 2s
        await RefreshAsync();
    }

    private GlobalSystemMediaTransportControlsSession? _session;

    private void SubscribeToSession()
    {
        // Unsubscribe from old session
        if (_session != null)
            _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;

        _session = _manager?.GetCurrentSession();

        if (_session != null)
            _session.MediaPropertiesChanged += OnMediaPropertiesChanged;

        _ = RefreshAsync();
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e)
        => Invoke(() => _ = RefreshAsync());

    private async Task RefreshAsync()
    {
        try
        {
            var session = _session ?? _manager?.GetCurrentSession();
            if (session == null) { _title.Text = "Nothing playing"; _artist.Text = ""; _art.Image = null; return; }
            var props = await session.TryGetMediaPropertiesAsync();
            _title.Text = props?.Title ?? "Unknown";
            _artist.Text = props?.Artist ?? "";
            if (props?.Thumbnail != null)
            {
                try
                {
                    using var stream = await props.Thumbnail.OpenReadAsync();
                    var bytes = new byte[stream.Size];
                    using var reader = new DataReader(stream);
                    await reader.LoadAsync((uint)stream.Size);
                    reader.ReadBytes(bytes);
                    var img = Image.FromStream(new MemoryStream(bytes));
                    var old = _currentArt;
                    _currentArt = img;
                    _art.Image = img;
                    old?.Dispose();
                }
                catch { }
            }
            else { _art.Image = null; }
        }
        catch { }
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        // Fully transparent — TransparencyKey punches out the black background.
        // Only the album art PictureBox and text labels render visibly.
        e.Graphics.Clear(Color.Black);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (_eventHook != IntPtr.Zero) UnhookWinEvent(_eventHook);
        _tray.Visible = false;
        _currentArt?.Dispose();
        base.OnFormClosed(e);
    }
}
