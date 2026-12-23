// iOS-only surface shim for the WinForms types that RenderingCore (and Client) reference.
// Compiled ONLY for net10.0-ios; the windows TFM uses real WinForms.
// Semantics mirror WinForms closely enough for layout/measurement; runtime text metrics
// are provided through TextMeasurement.Hook which the iOS host wires to CoreText.
#if NET10_0_OR_GREATER
using System.Drawing;
using Shared.Rendering.SilkVulkan;

namespace System.Windows.Forms
{
    [Flags]
    public enum TextFormatFlags
    {
        // 原实现里 VerticalCenter 与 SingleLine 同为 0x20、Left(3) 与 Bottom|Top(3) 相撞，
        // 光栅化时无法判定真实对齐方式。这里改成 WinForms 语义的互不重叠位：
        // 水平默认 Left(0)、垂直默认 Top(0)。
        Default = 0,
        Left = 0,
        Top = 0,
        HorizontalCenter = 0x0001,
        Right = 0x0002,
        VerticalCenter = 0x0004,
        Bottom = 0x0008,
        WordBreak = 0x0010,
        SingleLine = 0x0020,
        ExpandTabs = 0x0040,
        ShowPrefix = 0x0080,
        NoPrefix = 0x0800,
        InternalPadding = 0x1000,
        WordEllipsis = 0x2000,
        PathEllipsis = 0x4000,
        EndEllipsis = 0x8000,
        NoPadding = 0x2000000,
    }

    [Flags]
    public enum Keys
    {
        None = 0,
        LButton = 0x01,
        RButton = 0x02,
        MButton = 0x04,
        XButton1 = 0x05,
        XButton2 = 0x06,
        Cancel = 3,
        Back = 8,
        Tab = 9,
        LineFeed = 10,
        Clear = 12,
        Enter = 13,
        Return = 13,
        ShiftKey = 16,
        ControlKey = 17,
        Menu = 18,
        Pause = 19,
        Capital = 20,
        Escape = 27,
        Space = 32,
        Prior = 33,
        Next = 34,
        End = 35,
        Home = 36,
        Left = 37,
        Up = 38,
        Right = 39,
        Down = 40,
        Select = 41,
        Print = 42,
        Execute = 43,
        Snapshot = 44,
        Insert = 45,
        Delete = 46,
        Help = 47,
        D0 = 48,
        D1, D2, D3, D4, D5, D6, D7, D8, D9,
        A = 65,
        B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
        LWin = 91,
        RWin = 92,
        Apps = 93,
        Sleep = 95,
        NumPad0 = 96,
        NumPad1, NumPad2, NumPad3, NumPad4, NumPad5, NumPad6, NumPad7, NumPad8, NumPad9,
        Multiply = 106,
        Add = 107,
        Separator = 108,
        Subtract = 109,
        Decimal = 110,
        Divide = 111,
        F1 = 112,
        F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
        F13, F14, F15, F16, F17, F18, F19, F20, F21, F22, F23, F24,
        NumLock = 144,
        Scroll = 145,
        LShiftKey = 160,
        RShiftKey = 161,
        LControlKey = 162,
        RControlKey = 163,
        LMenu = 164,
        RMenu = 165,
        KanaMode = 0x15,
        HangulMode = 0x15,
        JunjaMode = 0x17,
        FinalMode = 0x18,
        HanjaMode = 0x19,
        KanjiMode = 0x19,
        IMEConvert = 0x1C,
        IMENonconvert = 0x1D,
        IMEAccept = 0x1E,
        IMEModeChange = 0x1F,
        PrintScreen = 0x6C,
        Help2 = 0x2F,
        ProcessKey = 0xE5,
        Packet = 0xE8,
        Attn = 0xF6,
        Crsel = 0xF7,
        Exsel = 0xF8,
        EraseEof = 0xF9,
        Play = 0xFA,
        Zoom = 0xFB,
        NoName = 0xFC,
        Pa1 = 0xFD,
        OemClear = 0xFE,
        DeadChar = 0xFF,
        BrowserBack = 0xA6,
        BrowserForward = 0xA7,
        BrowserRefresh = 0xA8,
        BrowserStop = 0xAB,
        BrowserSearch = 0xAA,
        BrowserFavorites = 0xA9,
        BrowserHome = 0xAC,
        VolumeMute = 0xAD,
        VolumeDown = 0xAE,
        VolumeUp = 0xAF,
        MediaNextTrack = 0xB0,
        MediaPreviousTrack = 0xB1,
        MediaStop = 0xB2,
        MediaPlayPause = 0xB3,
        LaunchMail = 0xB4,
        SelectMedia = 0xB5,
        LaunchApplication1 = 0xB6,
        LaunchApplication2 = 0xB7,
        OemSemicolon = 0xBA,
        Oemplus = 0xBB,
        Oemcomma = 0xBC,
        OemMinus = 0xBD,
        OemPeriod = 0xBE,
        OemQuestion = 0xBF,
        Oemtilde = 0xC0,
        OemOpenBrackets = 0xDB,
        OemPipe = 0xDC,
        OemCloseBrackets = 0xDD,
        OemQuotes = 0xDE,
        Oem8 = 0xDF,
        OemBackslash = 0xE2,
        Shift = 0x10000,
        Control = 0x20000,
        Alt = 0x40000,
        LButtonMask = 0x1,
        RButtonMask = 0x2,
        KeyCode = 0xFFFF,
        Modifiers = 0xF0000,
    }

    [Flags]
    public enum MouseButtons
    {
        Left = 0x100000,
        Right = 0x200000,
        Middle = 0x400000,
        XButton1 = 0x800000,
        XButton2 = 0x1000000,
        None = 0,
    }

    public class MouseEventArgs : EventArgs
    {
        public MouseEventArgs(MouseButtons button, int clicks, Point location, int delta)
        {
            Button = button;
            Clicks = clicks;
            Location = location;
            Delta = delta;
        }

        public MouseEventArgs(MouseButtons button, int clicks, int x, int y, int delta)
        {
            Button = button;
            Clicks = clicks;
            Location = new Point(x, y);
            Delta = delta;
        }

        public MouseButtons Button { get; }
        public int Clicks { get; }
        public Point Location { get; }
        public int Delta { get; }
        public int X => Location.X;
        public int Y => Location.Y;
    }

    public class KeyEventArgs : EventArgs
    {
        public KeyEventArgs(Keys keyData)
        {
            KeyData = keyData;
        }

        public Keys KeyData { get; set; }
        public Keys KeyCode => KeyData & Keys.KeyCode;
        public Keys KeyValues => (Keys)(((int)KeyData & (0xFFFF | (int)Keys.Modifiers)) | (int)Keys.KeyCode);
        public int KeyValue => (int)KeyData;
        public Keys KeyModifiers => KeyData & Keys.Modifiers;
        public bool Shift => (KeyData & Keys.Shift) == Keys.Shift;
        public bool Control => (KeyData & Keys.Control) == Keys.Control;
        public bool Alt => (KeyData & Keys.Alt) == Keys.Alt;
        public bool Handled { get; set; }
        public bool SuppressKeyPress { get; set; }
    }

    public class KeyPressEventArgs : EventArgs
    {
        public KeyPressEventArgs(char keyChar)
        {
            KeyChar = keyChar;
        }

        public char KeyChar { get; set; }
        public bool Handled { get; set; }
    }

    public class PreviewKeyDownEventArgs : EventArgs
    {
        public PreviewKeyDownEventArgs(Keys keyData)
        {
            KeyData = keyData;
        }

        public Keys KeyData { get; }
        public Keys KeyValues => KeyData;
        public Keys KeyCode => KeyData & Keys.KeyCode;
        public int KeyValue => (int)KeyData;
        public Keys KeyModifiers => KeyData & Keys.Modifiers;
        public bool Shift => (KeyData & Keys.Shift) == Keys.Shift;
        public bool Control => (KeyData & Keys.Control) == Keys.Control;
        public bool Alt => (KeyData & Keys.Alt) == Keys.Alt;
        public bool IsInputKey { get; set; }
    }

    public struct Message
    {
        public IntPtr HWnd { get; set; }
        public int Msg { get; set; }
        public IntPtr WParam { get; set; }
        public IntPtr LParam { get; set; }
        public override string ToString() => $"msg=0x{Msg:x} ({Msg}) hwnd=0x{(int)HWnd:x} wparam=0x{WParam.ToInt64():x} lparam=0x{LParam.ToInt64():x}";
    }

    public class Screen
    {
        // The iOS host seeds the single virtual screen from UIScreen.
        internal static Rectangle VirtualBounds = new Rectangle(0, 0, 1280, 720);

        public Screen()
        {
            DeviceName = "\\\\.\\DISPLAY1";
            Primary = true;
        }

        public string DeviceName { get; }
        public bool Primary { get; }

        // Bounds tracks the live surface extent published by the iOS host (VulkanHost),
        // falling back to the seeded DisplayMetrics default until the surface is known.
        public Rectangle Bounds => HostBounds();
        public Rectangle WorkingArea => HostBounds();

        private static Rectangle HostBounds()
        {
            int width = global::Shared.Rendering.SilkVulkan.VulkanHost.DisplayWidth;
            int height = global::Shared.Rendering.SilkVulkan.VulkanHost.DisplayHeight;
            return width > 0 && height > 0 ? new Rectangle(0, 0, width, height) : VirtualBounds;
        }
        public IntPtr HMonitor { get; } = IntPtr.Zero;

        public static Screen[] AllScreens => new[] { PrimaryScreen };
        public static Screen PrimaryScreen { get; } = new Screen();
        public static Screen FromPoint(Point point) => PrimaryScreen;
        public static Screen FromRectangle(Rectangle rectangle) => PrimaryScreen;
        public static Screen FromControl(Control control) => PrimaryScreen;
    }

    public class Control : IDisposable
    {
        public virtual IntPtr Handle => IntPtr.Zero;
        public bool IsHandleCreated => false;
        public int Width { get; set; } = 1024;
        public int Height { get; set; } = 768;
        public Point Location { get; set; }
        public Rectangle Bounds { get => new Rectangle(Location, new Size(Width, Height)); set { Location = value.Location; Width = value.Width; Height = value.Height; } }
        public Size ClientSize { get => new Size(Width, Height); set { Width = value.Width; Height = value.Height; } }
        // 原为自动属性，赋值不触发 TextChanged —— DXTextBox 的密码掩码、按钮可用性、
        // 纹理失效全靠这个事件，软键盘写入文本时也必须走到。
        public virtual string Text
        {
            get => _text;
            set
            {
                value ??= string.Empty;
                if (_text == value) return;

                _text = value;
                OnTextChanged(EventArgs.Empty);
            }
        }
        private string _text = string.Empty;
        public bool Visible { get; set; } = true;
        public object Tag { get; set; }
        public int DeviceDpi { get; set; } = 96;
        public Form FindForm() => this as Form;

        public int Left { get => Location.X; set => Location = new Point(value, Location.Y); }
        public int Top { get => Location.Y; set => Location = new Point(Location.X, value); }
        public Size Size { get => new Size(Width, Height); set { Width = value.Width; Height = value.Height; } }
        public Rectangle ClientRectangle => new Rectangle(0, 0, Width, Height);
        public bool Enabled { get; set; } = true;
        public bool IsDisposed { get; protected set; }
        public bool Focused { get; internal set; }
        public Control Parent { get; set; }
        public Font Font { get; set; } = new Font("Arial", 10f);
        public Color BackColor { get; set; } = Color.Black;
        public Color ForeColor { get; set; } = Color.White;
        // TargetForm.OnMouseMove writes Cursor.Clip on every move; a null default crashed touch input.
        public Cursor Cursor { get; set; } = Cursors.Default;
        public SizeF AutoScaleDimensions { get; set; } = new SizeF(6f, 13f);
        public AutoScaleMode AutoScaleMode { get; set; } = AutoScaleMode.None;
        public Rectangle DisplayRectangle => ClientRectangle;

        public event EventHandler Click;
        public event EventHandler DoubleClick;
        public event MouseEventHandler MouseDown;
        public event MouseEventHandler MouseMove;
        public event MouseEventHandler MouseUp;
        public event MouseEventHandler MouseWheel;
        public event MouseEventHandler MouseClick;
        public event KeyEventHandler KeyDown;
        public event KeyEventHandler KeyUp;
        public event KeyPressEventHandler KeyPress;
        public event PreviewKeyDownEventHandler PreviewKeyDown;
        public event EventHandler TextChanged;
        public event EventHandler SizeChanged;
        public event EventHandler GotFocus;
        public event EventHandler LostFocus;
        public event EventHandler Deactivate;
        public event EventHandler Disposed;

        public Graphics CreateGraphics() => Graphics.FromHwnd(Handle);
        public Point PointToClient(Point p) => p;
        public Point PointToScreen(Point p) => p;
        public Rectangle RectangleToScreen(Rectangle r) => r;
        public Rectangle RectangleToClient(Rectangle r) => r;
        public void Select() { }
        public void Focus() { }
        public new void Show() { Visible = true; }
        public void Hide() { Visible = false; }
        public void RecreateHandle() { }
        public void SuspendLayout() { }
        public void ResumeLayout() { }
        public void ResumeLayout(bool performLayout) { }
        public virtual void DrawToBitmap(Bitmap bitmap, Rectangle targetBounds) { }

        public void Invalidate() { }
        public void Invalidate(Rectangle region) { }

        protected virtual bool IsInputKey(Keys keyData) => false;
        protected virtual void OnMouseMove(MouseEventArgs e) { MouseMove?.Invoke(this, e); }
        protected virtual void OnMouseDown(MouseEventArgs e) { MouseDown?.Invoke(this, e); }
        protected virtual void OnMouseUp(MouseEventArgs e) { MouseUp?.Invoke(this, e); }
        protected virtual void OnMouseClick(MouseEventArgs e) { MouseClick?.Invoke(this, e); }
        protected virtual void OnMouseDoubleClick(MouseEventArgs e) { DoubleClick?.Invoke(this, e); }
        protected virtual void OnMouseWheel(MouseEventArgs e) { MouseWheel?.Invoke(this, e); }
        protected virtual void OnKeyDown(KeyEventArgs e) { KeyDown?.Invoke(this, e); }
        protected virtual void OnKeyUp(KeyEventArgs e) { KeyUp?.Invoke(this, e); }
        protected virtual void OnKeyPress(KeyPressEventArgs e) { KeyPress?.Invoke(this, e); }
        protected virtual void OnPreviewKeyDown(PreviewKeyDownEventArgs e) { PreviewKeyDown?.Invoke(this, e); }
        protected virtual void OnTextChanged(EventArgs e) { TextChanged?.Invoke(this, e); }
        protected virtual void OnSizeChanged(EventArgs e) { SizeChanged?.Invoke(this, e); }
        protected virtual void OnDeactivate(EventArgs e) { Deactivate?.Invoke(this, e); }
        protected virtual void OnDpiChanged(DpiChangedEventArgs e) { }
        protected virtual void WndProc(ref Message m) { }

        // Host-injected pointer input (touch). Routed through the same virtual handlers
        // WinForms raises, so TargetForm's coordinate mapping and the control tree run unchanged.
        public void SimulateMouseMove(int x, int y) => OnMouseMove(new MouseEventArgs(MouseButtons.None, 0, x, y, 0));
        public void SimulateMouseDown(int x, int y) => OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
        public void SimulateMouseUp(int x, int y) => OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
        // WinForms raises Click after a press/release pair; DXButton and the login scene bind MouseClick.
        public void SimulateMouseClick(int x, int y) => OnMouseClick(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));

        // 带按键的重载：手机上"长按 = 右键"要用（PC 端喝药、把装备放进修理框都是右键）。
        public void SimulateMouseDown(int x, int y, MouseButtons button) => OnMouseDown(new MouseEventArgs(button, 1, x, y, 0));
        public void SimulateMouseUp(int x, int y, MouseButtons button) => OnMouseUp(new MouseEventArgs(button, 1, x, y, 0));
        public void SimulateMouseClick(int x, int y, MouseButtons button) => OnMouseClick(new MouseEventArgs(button, 1, x, y, 0));

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            Dispose(true);
            Disposed?.Invoke(this, EventArgs.Empty);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing) { }
    }

    public delegate void MouseEventHandler(object sender, MouseEventArgs e);
    public delegate void KeyEventHandler(object sender, KeyEventArgs e);
    public delegate void KeyPressEventHandler(object sender, KeyPressEventArgs e);
    public delegate void PreviewKeyDownEventHandler(object sender, PreviewKeyDownEventArgs e);

    public enum ScrollBars
    {
        None = 0,
        Horizontal = 1,
        Vertical = 2,
        Both = 3,
    }

    public enum BorderStyle
    {
        None = 0,
        FixedSingle = 1,
        Fixed3D = 2,
    }

    public class TextBox : Control
    {
        public int MaxLength { get; set; } = 32767;
        public bool AutoSize { get; set; }
        public bool Multiline { get; set; }
        public bool ReadOnly { get; set; }
        public bool WordWrap { get; set; } = true;
        public bool AcceptsReturn { get; set; }
        public bool AcceptsTab { get; set; }
        public bool UseSystemPasswordChar { get; set; }
        public ScrollBars ScrollBars { get; set; } = ScrollBars.None;
        public BorderStyle BorderStyle { get; set; } = BorderStyle.FixedSingle;
        public int SelectionStart { get; set; }
        public int SelectionLength { get; set; }
        public int TextLength => Text?.Length ?? 0;
        // DXTextBox.Size 的 setter 会用 PreferredHeight 强制覆盖控件高度（见 DXTextBox.Size）。
        // 原来这里直接量当前文本，输入框为空时量到 0，于是每个输入框高度都被压成 1px：
        // 字画不出来、命中区域只有一条线，安卓端整条登录输入框因此点不中。
        // 改为用参考字符量"一行"的高度，空串也能得到正常行高。
        public int PreferredHeight
        {
            get
            {
                string probe = string.IsNullOrEmpty(Text) ? "Ag国" : Text;
                float height = TextMeasurement.Measure(probe, Font).Height;

                if (height <= 1F && Font != null)
                    height = Font.Size * 1.6F;

                return Math.Max(1, (int)Math.Ceiling(height));
            }
        }

        // DXTextBox 的内容完全靠这条路径绘制（DXTextBox.CreateTexture → TextBox.DrawToBitmap）。
        // 基类原本是空实现，所以输入框里永远看不到任何字符，连光标位置都无从判断。
        public override void DrawToBitmap(Bitmap bitmap, Rectangle targetBounds)
        {
            if (bitmap?.Pixels == null || targetBounds.Width <= 0 || targetBounds.Height <= 0)
                return;

            IosTextRaster.FillRect(bitmap, targetBounds, BackColor);

            string display = UseSystemPasswordChar && !string.IsNullOrEmpty(Text)
                ? new string('*', Text.Length)
                : Text;

            if (string.IsNullOrEmpty(display))
                return;

            IosTextRaster.DrawToBitmap(bitmap, display, Font, targetBounds, ForeColor,
                TextHorizontalAlign.Left, TextVerticalAlign.Middle, false);
        }

        public void SelectAll() { SelectionStart = 0; SelectionLength = TextLength; }
        public void Select(int start, int length) { SelectionStart = start; SelectionLength = length; }
        public int GetLineFromCharIndex(int index) => 0;
    }

    public class Timer : IDisposable
    {
        public int Interval { get; set; } = 100;
        public bool Enabled { get; set; }
        public event EventHandler Tick;
        public string Name { get; set; } = string.Empty;

        public void Start() => Enabled = true;
        public void Stop() => Enabled = false;
        public void Dispose() { Enabled = false; Tick = null; }
        internal void RaiseTick(EventArgs e) => Tick?.Invoke(this, e);
    }

    public sealed class DpiChangedEventArgs : EventArgs
    {
        public int DeviceDpi { get; internal set; }
    }

    public enum CloseReason
    {
        None = 0,
        UserClosing = 1,
        WindowsShutDown = 2,
        MdiFormClosing = 3,
        TaskManagerApplicationExit = 4,
        ApplicationQuit = 5,
        FailCriticalWindows = 6,
    }

    public class FormClosingEventArgs : EventArgs
    {
        public bool Cancel { get; set; }
        public CloseReason CloseReason { get; set; }
    }

    public delegate void CancelEventHandler(object sender, FormClosingEventArgs e);

    public enum FormBorderStyle
    {
        None = 0,
        FixedSingle = 1,
        Fixed3D = 2,
        FixedDialog = 3,
        Sizable = 4,
        FixedSingle3D = 5,
        FixedToolWindow = 6,
        SizableToolWindow = 7,
    }

    public enum FormStartPosition
    {
        Manual = 0,
        CenterScreen = 1,
        WindowsDefaultLocation = 2,
        WindowsDefaultBounds = 3,
        CenterParent = 4,
    }

    public class Form : Control
    {
        public event EventHandler Shown;
        public event CancelEventHandler FormClosing;
        public event EventHandler Resize;
        public event FormClosingEventHandler FormClosed;

        public bool TopMost { get; set; }
        public FormBorderStyle FormBorderStyle { get; set; } = FormBorderStyle.Sizable;
        public FormStartPosition StartPosition { get; set; } = FormStartPosition.WindowsDefaultLocation;
        public bool MaximizeBox { get; set; } = true;
        public bool MinimizeBox { get; set; } = true;
        public Control ActiveControl { get; set; }
        public Icon Icon { get; set; }
        public DialogResult DialogResult { get; set; } = DialogResult.None;
        public float Opacity { get; set; } = 1f;

        public new void Show() { Visible = true; OnShown(EventArgs.Empty); }
        public void CenterToScreen() { }
        public void Close()
        {
            FormClosingEventArgs e = new FormClosingEventArgs { CloseReason = CloseReason.UserClosing };
            OnFormClosing(e);
            if (!e.Cancel)
                FormClosing?.Invoke(this, e);
            FormClosed?.Invoke(this, e);
            // Closing the main form must also end the shim Application.Run pump.
            global::System.Windows.Forms.Application.Exit("form close");
        }
        protected virtual void OnShown(EventArgs e) { Shown?.Invoke(this, e); }
        protected virtual void OnResize(EventArgs e) { Resize?.Invoke(this, e); }
        protected virtual void OnFormClosing(FormClosingEventArgs e) { }
    }

    public delegate void FormClosingEventHandler(object sender, FormClosingEventArgs e);

    public static class Application
    {
        // On iOS the UIKit host drives the frame loop; the C# message loop must not be used.
        public static event EventHandler Idle;

        private static volatile bool _exitRequested;
        private static volatile string _exitReason = "unspecified";

        /// <summary>最后一次 Exit() 的来源（"form close" / "surface destroyed" / "activity destroy"），排查退出流程用。</summary>
        public static string ExitReason => _exitReason;

        public static void Run(Form form)
        {
            // The render thread pumps Idle handlers (the pipeline subscribes its frame tick here)
            // until Application.Exit is requested by the host.
            // Never clear a pending exit: an earlier RequestExit/WillTerminate must win,
            // otherwise the message pump would start after the host already asked to stop.
            if (_exitRequested)
                return;

            _exitReason = "running";
            form?.Show();

            while (!_exitRequested)
            {
                Idle?.Invoke(null, EventArgs.Empty);
                global::System.Threading.Thread.Sleep(1);
            }
        }

        public static void Exit() { Exit("unspecified"); }
        public static void Exit(string reason)
        {
            _exitReason = reason;
            VulkanHost.WriteLog("application exit requested: " + reason);
            _exitRequested = true;
        }
        public static bool HasExited => _exitRequested;
        public static void DoEvents() { }
        public static void EnableVisualStyles() { }
        public static void SetCompatibleTextRenderingDefault(bool defaultValue) { }
        public static bool SetHighDpiMode(HighDpiMode highDpiMode) => true;
        public static string ExecutablePath => global::System.Reflection.Assembly.GetEntryAssembly()?.Location ?? string.Empty;
        public static string StartupPath => AppContext.BaseDirectory;
        public static event ThreadExceptionEventHandler ThreadException;

        public static void RaiseIdleForTests(EventArgs e) => Idle?.Invoke(null, e);
        internal static void RaiseThreadException(ThreadExceptionEventArgs e) => ThreadException?.Invoke(null, e);
    }

    public delegate void ThreadExceptionEventHandler(object sender, ThreadExceptionEventArgs e);

    public class ThreadExceptionEventArgs : EventArgs
    {
        public ThreadExceptionEventArgs(Exception exception) { Exception = exception; }
        public Exception Exception { get; }
    }

    public enum HighDpiMode
    {
        SystemAware = 0,
        PerMonitor = 1,
        PerMonitorV2 = 2,
        PerMonitorSystemAware = 3,
        DpiUnaware = 4,
        DpiUnawareGdiScaled = 5,
    }

    public enum AutoScaleMode
    {
        None = 0,
        Font = 1,
        Inherit = 2,
        Dpi = 3,
    }

    public enum DialogResult
    {
        None = 0,
        OK = 1,
        Cancel = 2,
        Abort = 3,
        Retry = 4,
        Ignore = 5,
        Yes = 6,
        No = 7,
    }

    public sealed class Cursor
    {
        public Cursor(string name) { Name = name; }
        public Cursor(IntPtr handle) { Name = "handle"; }
        public static Cursor Current { get; set; } = new Cursor("Default");
        public string Name { get; }
        public Point HotSpot { get; } = Point.Empty;
        public Rectangle Clip { get; set; } = Rectangle.Empty;
        public Point Position { get; set; }
        public override string ToString() => Name;
    }

    public static class Cursors
    {
        public static Cursor Default { get; } = new Cursor("Default");
        public static Cursor IBeam { get; } = new Cursor("IBeam");
        public static Cursor SizeNS { get; } = new Cursor("SizeNS");
        public static Cursor SizeWE { get; } = new Cursor("SizeWE");
        public static Cursor SizeNWSE { get; } = new Cursor("SizeNWSE");
        public static Cursor SizeNESW { get; } = new Cursor("SizeNESW");
        public static Cursor SizeAll { get; } = new Cursor("SizeAll");
        public static Cursor No { get; } = new Cursor("No");
        public static Cursor Hand { get; } = new Cursor("Hand");
        public static Cursor Cross { get; } = new Cursor("Cross");
        public static Cursor Arrow { get; } = Default;
    }

    public static class SystemInformation
    {
        public static int DoubleClickTime => 500;
        public static int MouseWheelScrollDelta => 120;
        public static bool MouseButtonsSwapped => false;
        public static Size BorderSize => Size.Empty;
    }

    public static class TextRenderer
    {
        public static Size MeasureText(Graphics graphics, string text, Font font)
        {
            SizeF size = global::System.Drawing.TextMeasurement.Measure(text, font);
            return new Size((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height));
        }

        public static Size MeasureText(Graphics graphics, string text, Font font, Size proposedSize) =>
            MeasureText(graphics, text, font, proposedSize, TextFormatFlags.WordBreak);

        /// <summary>
        /// 原来是「忽略 proposedSize 与 flags，一律按单行量」，于是带换行约束的标签拿到的是
        /// 单行高度：正文按单行高度定尺寸、绘制时却折成多行，字就撑出框体；NPC 选项也按
        /// 「所有字都在第一行」算 X 偏移，挤成一团。这里按 flags 真正折行，并与绘制共用同一套折行逻辑。
        /// </summary>
        public static Size MeasureText(Graphics graphics, string text, Font font, Size proposedSize, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text))
                return Size.Empty;

            bool wordBreak = (flags & TextFormatFlags.SingleLine) == 0 &&
                             (flags & TextFormatFlags.WordBreak) != 0 &&
                             proposedSize.Width > 0;

            SizeF size = global::System.Drawing.TextMeasurement.Measure(text, font,
                wordBreak ? proposedSize.Width : 0F, wordBreak);

            return new Size((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height));
        }

        public static Size MeasureText(string text, Font font) =>
            MeasureText(null, text, font);

        public static Size MeasureText(string text, Font font, Size proposedSize) =>
            MeasureText(null, text, font, proposedSize);

        public static Size MeasureText(string text, Font font, Size proposedSize, TextFormatFlags flags) =>
            MeasureText(null, text, font, proposedSize, flags);

        public static void DrawText(Graphics graphics, string text, Font font, Point point, Color color) =>
            DrawText(graphics, text, font, point, color, TextFormatFlags.Default);

        public static void DrawText(Graphics graphics, string text, Font font, Point point, Color color, TextFormatFlags flags)
        {
            if (graphics == null || string.IsNullOrEmpty(text))
                return;

            SizeF size = global::System.Drawing.TextMeasurement.Measure(text, font);
            DrawText(graphics, text, font,
                new Rectangle(point.X, point.Y,
                    Math.Max(1, (int)Math.Ceiling(size.Width)),
                    Math.Max(1, (int)Math.Ceiling(size.Height))),
                color, flags);
        }

        public static void DrawText(Graphics graphics, string text, Font font, Rectangle rectangle, Color color, TextFormatFlags flags)
        {
            if (graphics == null || string.IsNullOrEmpty(text))
                return;

            TextHorizontalAlign horizontal = TextHorizontalAlign.Left;
            if ((flags & TextFormatFlags.HorizontalCenter) != 0)
                horizontal = TextHorizontalAlign.Center;
            else if ((flags & TextFormatFlags.Right) != 0)
                horizontal = TextHorizontalAlign.Right;

            TextVerticalAlign vertical = TextVerticalAlign.Top;
            if ((flags & TextFormatFlags.VerticalCenter) != 0)
                vertical = TextVerticalAlign.Middle;
            else if ((flags & TextFormatFlags.Bottom) != 0)
                vertical = TextVerticalAlign.Bottom;

            IosTextRaster.Draw(graphics, text, font, rectangle, color, horizontal, vertical,
                (flags & TextFormatFlags.WordBreak) != 0);
        }
    }
}
#endif
