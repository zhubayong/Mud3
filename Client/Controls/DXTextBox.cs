using Client.Envir;
using Shared.Rendering;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Font = System.Drawing.Font;

//Cleaned
namespace Client.Controls
{
    public class DXTextBox : DXControl
    {
        #region Static

        public static DXTextBox ActiveTextBox
        {
            get => _ActiveTextBox;
            set
            {
                if (_ActiveTextBox == value) return;

                /*
                if (value == null)
                    if (_ActiveTextBox != null && _ActiveTextBox.KeepFocus) return;
                */

                var oldValue = _ActiveTextBox;
                _ActiveTextBox = value;

                oldValue?.OnDeactivated();
                _ActiveTextBox?.OnActivated();
            }
        }
        private static DXTextBox _ActiveTextBox;

        #endregion

        #region Properties

        public override Size Size
        {
            get => base.Size;
            set
            {
                if (TextBox != null && !TextBox.Multiline)
                {
                    // 先按最终字体同步一次，PreferredHeight 才是"真正会画出来的那行字"的高度
                    UpdateNativeFont();

                    int textHeight = TextBox.PreferredHeight;

#if ANDROID || IOS
                    // 安卓：输入框纹理尺寸 = 控件逻辑尺寸（SynchronizeNativeBounds 里
                    // ClientSize/SceneLayoutSize 是 1:1），而字体已按 1x 光栅化，
                    // 所以高度直接用度量值 + 2px 余量即可。
                    // 原来除以 TextRasterScale(2) 把 26px 的字压进 13px 的框，
                    // 中文底部被框线切掉，就是"框比输入字体小"的来源。
                    value.Height = Math.Max(1, textHeight + 2);
#else
                    value.Height = Math.Max(1, (int)Math.Ceiling(textHeight / (CEnvir.Target?.TextRasterScale ?? 1F)));
#endif
                }

                base.Size = value;
            }
        }

        #region Editable

        public bool Editable
        {
            get => _Editable;
            set
            {
                if (_Editable == value) return;

                bool oldValue = _Editable;
                _Editable = value;

                OnEditableChanged(oldValue, value);
            }
        }
        private bool _Editable;
        public event EventHandler<EventArgs> EditableChanged;
        public virtual void OnEditableChanged(bool oValue, bool nValue)
        {
            EditableChanged?.Invoke(this, EventArgs.Empty);

            CheckFocus();
        }

        #endregion

        #region Font

        public Font Font
        {
            get => _Font;
            set
            {
                if (_Font == value) return;

                Font oldValue = _Font;
                _Font = value;

                OnFontChanged(oldValue, value);
            }
        }
        private Font _Font;
        public event EventHandler<EventArgs> FontChanged;
        public virtual void OnFontChanged(Font oValue, Font nValue)
        {
            FontChanged?.Invoke(this, EventArgs.Empty);

            UpdateNativeFont();
            Size = Size;
        }

        #endregion

        #region KeepFocus

        public bool KeepFocus
        {
            get => _KeepFocus;
            set
            {
                if (_KeepFocus == value) return;

                bool oldValue = _KeepFocus;
                _KeepFocus = value;

                OnKeepFocusChanged(oldValue, value);
            }
        }
        private bool _KeepFocus;
        public event EventHandler<EventArgs> KeepFocusChanged;
        public virtual void OnKeepFocusChanged(bool oValue, bool nValue)
        {
            KeepFocusChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        #region MaxLength

        public int MaxLength
        {
            get => _MaxLength;
            set
            {
                if (_MaxLength == value) return;

                int oldValue = _MaxLength;
                _MaxLength = value;

                OnMaxLengthChanged(oldValue, value);
            }
        }
        private int _MaxLength;
        public event EventHandler<EventArgs> MaxLengthChanged;
        public virtual void OnMaxLengthChanged(int oValue, int nValue)
        {
            MaxLengthChanged?.Invoke(this, EventArgs.Empty);

            TextBox.MaxLength = MaxLength;
        }

        #endregion

        #region Password

        public bool Password
        {
            get => _Password;
            set
            {
                if (_Password == value) return;

                bool oldValue = _Password;
                _Password = value;

                OnPasswordChanged(oldValue, value);
            }
        }
        private bool _Password;
        public event EventHandler<EventArgs> PasswordChanged;
        public virtual void OnPasswordChanged(bool oValue, bool nValue)
        {
            PasswordChanged?.Invoke(this, EventArgs.Empty);

            TextBox.UseSystemPasswordChar = Password;
        }

        #endregion

        #region ReadOnly

        public bool ReadOnly
        {
            get => _ReadOnly;
            set
            {
                if (_ReadOnly == value) return;

                bool oldValue = _ReadOnly;
                _ReadOnly = value;

                OnReadOnlyChanged(oldValue, value);
            }
        }
        private bool _ReadOnly;
        public event EventHandler<EventArgs> ReadOnlyChanged;
        public virtual void OnReadOnlyChanged(bool oValue, bool nValue)
        {
            ReadOnlyChanged?.Invoke(this, EventArgs.Empty);
            TextBox.ReadOnly = ReadOnly;
        }

        #endregion

        #region TextBox

        public MirTextBox TextBox
        {
            get => _TextBox;
            private set
            {
                if (_TextBox == value) return;

                MirTextBox oldValue = _TextBox;
                _TextBox = value;

                OnTextBoxChanged(oldValue, value);
            }
        }
        private MirTextBox _TextBox;
        public event EventHandler<EventArgs> TextBoxChanged;
        public virtual void OnTextBoxChanged(MirTextBox oValue, MirTextBox nValue)
        {
            TextBoxChanged?.Invoke(this, EventArgs.Empty);
        }

        #endregion

        public override void OnBackColourChanged(Color oValue, Color nValue)
        {
            base.OnBackColourChanged(oValue, nValue);

            TextBox.BackColor = BackColour;
        }
        public override void OnForeColourChanged(Color oValue, Color nValue)
        {
            base.OnForeColourChanged(oValue, nValue);

            if (TextBox == null) return;

            TextBox.ForeColor = ForeColour;
        }
        public override void OnDisplayAreaChanged(Rectangle oValue, Rectangle nValue)
        {
            base.OnDisplayAreaChanged(oValue, nValue);

            if (TextBox == null || !TextBox.Visible) return;

            SynchronizeNativeBounds();
        }
        public override void OnSizeChanged(Size oValue, Size nValue)
        {
            base.OnSizeChanged(oValue, nValue);

            if (TextBox == null) return;

            SynchronizeNativeBounds();
        }
        public override void OnIsVisibleChanged(bool oValue, bool nValue)
        {
            base.OnIsVisibleChanged(oValue, nValue);

            CheckFocus();
        }
        public override void OnIsEnabledChanged(bool oValue, bool nValue)
        {
            base.OnIsEnabledChanged(oValue, nValue);

            CheckFocus();
        }

        public MouseButtons Button;
        public DateTime ClickTime;

        public bool NeedFocus;
        #endregion

        public DXTextBox()
        {
            DrawTexture = true;

            TextBox = new MirTextBox(this)
            {
                Visible = false,
                BorderStyle = BorderStyle.None,
                AutoSize = false,
                Parent = CEnvir.Target,
                BackColor = Color.Black,
                ForeColor = Color.White,
            };


            Border = true;
            BorderColour = Constants.PrimaryColour;


            Font = new Font(Config.FontName, CEnvir.FontSize(10F));
            Editable = true;
        }

        #region Methods

        private RenderTexture _textBoxTextureHandle;
        private Font _nativeFont;
        private Font _nativeSourceFont;
        private float _nativeFontScale;
#if ANDROID || IOS
        private float _androidRasterScale = 1F;
        private float AndroidRasterScale => Math.Max(1F, (CEnvir.Target?.TextRasterScale ?? 1F) * LocalUIScale);
#endif

        private void UpdateNativeFont()
        {
            if (TextBox == null || Font == null) return;

#if ANDROID || IOS
            // 输入框的纹理尺寸与控件逻辑尺寸 1:1，字也按 1x 出，行高才和框高一致。
            // 2x 光栅化会让 21px 的字塞进 14px 的框，底部被切。
            float scale = 1F;
#else
            float scale = CEnvir.Target?.TextRasterScale ?? 1F;
#endif
            if (_nativeSourceFont == Font && _nativeFontScale == scale) return;
            Font previous = _nativeFont;
            _nativeFont = RenderingPipelineManager.CreatePixelFont(Font, scale);
            _nativeSourceFont = Font;
            _nativeFontScale = scale;
            TextBox.Font = _nativeFont;
            previous?.Dispose();
        }

        private void SynchronizeNativeBounds()
        {
            if (TextBox == null || CEnvir.Target == null) return;

            UpdateNativeFont();

            Size logicalSize = SceneLayoutSize;
            Size clientSize = CEnvir.Target.ClientSize;

            float scaleX = logicalSize.Width > 0 ? clientSize.Width / (float)logicalSize.Width : 1F;
            float scaleY = logicalSize.Height > 0 ? clientSize.Height / (float)logicalSize.Height : 1F;

            bool insetBorder = Border && TextBox.Visible;
            int borderInset = insetBorder ? Math.Max(1, (int)Math.Ceiling(BorderSize)) : 0;
            int left = insetBorder
                ? (int)Math.Floor(DisplayArea.Left * scaleX) + borderInset
                : (int)Math.Round(DisplayArea.Left * scaleX);
            int top = insetBorder
                ? (int)Math.Floor(DisplayArea.Top * scaleY) + borderInset
                : (int)Math.Round(DisplayArea.Top * scaleY);
            int right = Border
                ? (int)Math.Floor(DisplayArea.Right * scaleX) - borderInset
                : (int)Math.Round(DisplayArea.Right * scaleX);
            int bottom = Border
                ? (int)Math.Floor(DisplayArea.Bottom * scaleY) - borderInset
                : (int)Math.Round(DisplayArea.Bottom * scaleY);

            Rectangle bounds = Rectangle.FromLTRB(
                left,
                top,
                Math.Max(left + 1, right),
                Math.Max(top + 1, bottom));

            if (TextBox.Bounds != bounds)
                TextBox.Bounds = bounds;
        }

        private int NativeMouseLocation(MouseEventArgs e)
        {
            Size logicalSize = SceneLayoutSize;
            Size clientSize = CEnvir.Target?.ClientSize ?? logicalSize;

            float scaleX = logicalSize.Width > 0 ? clientSize.Width / (float)logicalSize.Width : 1F;
            float scaleY = logicalSize.Height > 0 ? clientSize.Height / (float)logicalSize.Height : 1F;

            int x = (int)Math.Round(e.X * scaleX) - TextBox.Left;
            int y = (int)Math.Round(e.Y * scaleY) - TextBox.Top;

            return (x & 0xffff) | (y & 0xffff) << 16;
        }

        protected override void CreateTexture()
        {
            SynchronizeNativeBounds();
#if ANDROID || IOS
            float rasterScale = AndroidRasterScale;
            int texW = Math.Max(1, (int)Math.Ceiling(Math.Max(1, DisplayArea.Width) * rasterScale));
            int texH = Math.Max(1, (int)Math.Ceiling(Math.Max(1, DisplayArea.Height) * rasterScale));
            Size targetSize = new Size(texW, texH);

            if (!ControlTexture.IsValid || targetSize != TextureSize)
            {
                DisposeTexture();
                TextureSize = targetSize;
                _textBoxTextureHandle = RenderingPipelineManager.CreateTexture(TextureSize, RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);

                ControlTexture = _textBoxTextureHandle;
                RenderingPipelineManager.RegisterControlCache(this);
            }

            Font previousFont = TextBox.Font;
            using Font rasterFont = Font != null ? RenderingPipelineManager.CreatePixelFont(Font, rasterScale) : null;
            try
            {
                if (rasterFont != null)
                    TextBox.Font = rasterFont;

                using (TextureLock textureLock = RenderingPipelineManager.LockTexture(_textBoxTextureHandle, TextureLockMode.Discard))
                using (Bitmap image = new Bitmap(TextureSize.Width, TextureSize.Height, textureLock.Pitch, PixelFormat.Format32bppArgb, textureLock.DataPointer))
                {
                    TextBox.DrawToBitmap(image, new Rectangle(Point.Empty, TextureSize));
                }
            }
            finally
            {
                TextBox.Font = previousFont;
            }

            _androidRasterScale = rasterScale;
#else
            if (!ControlTexture.IsValid || TextBox.Size != TextureSize)
            {
                DisposeTexture();
                TextureSize = TextBox.Size;
                _textBoxTextureHandle = RenderingPipelineManager.CreateTexture(TextureSize, RenderTextureFormat.A8R8G8B8, RenderTextureUsage.None, RenderTexturePool.Managed);

                ControlTexture = _textBoxTextureHandle;
                RenderingPipelineManager.RegisterControlCache(this);
            }

            using (TextureLock textureLock = RenderingPipelineManager.LockTexture(_textBoxTextureHandle, TextureLockMode.Discard))
            using (Bitmap image = new Bitmap(TextureSize.Width, TextureSize.Height, textureLock.Pitch, PixelFormat.Format32bppArgb, textureLock.DataPointer))
            {
                TextBox.DrawToBitmap(image, new Rectangle(Point.Empty, TextureSize));
            }
#endif

            if (!string.IsNullOrEmpty(TextBox.Text) && (CEnvir.Now - _lastTextureLog).TotalSeconds >= 1)
            {
                _lastTextureLog = CEnvir.Now;
                Shared.Rendering.SilkVulkan.VulkanHost.WriteLog(
                    $"textbox texture: par={Parent?.GetType().Name} len={TextBox.Text.Length} size={TextureSize.Width}x{TextureSize.Height} font={TextBox.Font?.Size} prefH={TextBox.PreferredHeight} scale={CEnvir.Target?.TextRasterScale}");
            }

            TextureValid = true;
            ExpireTime = CEnvir.Now + Config.CacheDuration;
        }
        public override void DisposeTexture()
        {
            if (_textBoxTextureHandle.IsValid)
            {
                RenderingPipelineManager.ReleaseTexture(_textBoxTextureHandle);
                _textBoxTextureHandle = default;
            }

            base.DisposeTexture();
        }
        public virtual void OnActivated()
        {
            if (TextBox.Visible != Editable)
                TextBox.Visible = Editable;

            SynchronizeNativeBounds();

            if (TextBox.Visible && CEnvir.Target.ActiveControl != TextBox)
                CEnvir.Target.ActiveControl = TextBox;
        }
        public virtual void OnDeactivated()
        {
            if (TextBox == null)
            {
                if (CEnvir.Target != null) CEnvir.Target.ActiveControl = null;
                return;
            }

            if (TextBox.Visible)
            {
                TextureValid = false;
                InvalidateParentChildCache();
            }

            TextBox.Visible = false;
            SynchronizeNativeBounds();

            if (CEnvir.Target != null)
                CEnvir.Target.ActiveControl = null;
        }

        public override void OnMouseEnter()
        {
            base.OnMouseEnter();

            if (IsEnabled && Editable)
                CEnvir.Target.Cursor = Cursors.IBeam;
        }
        public override void OnMouseLeave()
        {
            base.OnMouseLeave();

            CEnvir.Target.Cursor = Cursors.Default;
        }

        protected internal override void UpdateDisplayArea()
        {
            Rectangle area = new Rectangle(Location, Size);

            if (Parent != null)
                area.Offset(Parent.DisplayArea.Location);

            DisplayArea = area;
        }


#if ANDROID || IOS
        // 安卓没有 user32.dll。这里提供同样签名的托管桩，避免 P/Invoke 在运行时抛
        // DllNotFoundException（GuildDialog/CommunicationDialog 启动阶段就会走到）。
        static IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam) { return IntPtr.Zero; }
#else
        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);
#endif

        public override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

#if ANDROID || IOS
            // 安卓没有 WinForms 原生 TextBox 可以投递 WM_LBUTTONDOWN，SendMessage(user32) 必然失败，
            // 表现就是"点输入框没反应、键盘弹不出来"。这里直接走客户端自己的焦点机制：
            // SetFocus 会把 ActiveTextBox 指向本控件，AndroidHost.InputTick 再据此呼出软键盘并回写 Text。
            if (e.Button != MouseButtons.Left) return;

            SetFocus();
            return;
#else
            if (!TextBox.Visible) return;

            int location = NativeMouseLocation(e);

            switch (e.Button)
            {
                case MouseButtons.Left:
                    SendMessage(TextBox.Handle, 0x201, e.Clicks, location);
                    break;
                case MouseButtons.Right:
                    SendMessage(TextBox.Handle, 0xA4, e.Clicks, location);
                    break;
            }
#endif
        }
        public override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

#if ANDROID || IOS
            // 安卓端由 AndroidHost 统一处理输入，不做原生鼠标移动转发
            return;
#else
            if (CEnvir.Target.ActiveControl == TextBox) return;

            int location = NativeMouseLocation(e);


            SendMessage(TextBox.Handle, 0x200, e.Clicks, location);
#endif
        }
        public override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);

#if !(ANDROID || IOS)
            if (!TextBox.Visible) return;


            int location = NativeMouseLocation(e);

            switch (e.Button)
            {
                case MouseButtons.Left:
                    SendMessage(TextBox.Handle, 0x202, e.Clicks, location);
                    break;
                case MouseButtons.Right:
                    SendMessage(TextBox.Handle, 0xA5, e.Clicks, location);
                    break;
            }
#endif
        }

        public bool CanFocus()
        {
            return IsVisible && Editable && IsEnabled;
        }

        /// <summary>
        /// 最近一次真正被绘制的时间。隐藏对话框里的输入框整棵子树都不会进入绘制，
        /// 所以"画过"才是判断"这个输入框此刻真的在屏幕上"的唯一可靠依据：
        /// 只看 Visible 会把 ChangePasswordDialog / NewAccountDialog 这些未打开的
        /// 对话框里的输入框也算成可点，点击被吞掉，弹窗按钮反而点不动。
        /// </summary>
        private DateTime _lastDrawAt;

        private DateTime _lastTextureLog;

#if ANDROID || IOS
        /// <summary>
        /// 安卓专用：直接在控件树里找落在该逻辑点上的输入框。
        /// 桌面端 TextBox 是真实 HWND，系统会把点击自己送给它，所以从不需要这段；
        /// 安卓端没有 HWND，而登录条上方压着若干装饰动画控件（birds/flags/water），
        /// 它们会先吃掉命中，表现为"点输入框毫无反应、键盘不弹"。这里绕开命中路由直接判几何。
        /// 逆序（后加的在上层）遍历，保证多框重叠时选中最上面那个。
        /// </summary>
        public static DXTextBox HitTestAt(Point point)
        {
            DXScene scene = DXControl.ActiveScene;
            if (scene == null) return null;

            // 不检查场景自身的 Visible：场景是否在场由 ActiveScene 决定，
            // DXScene.Visible 常常是 false，但内容照常在画。从子控件开始遍历才对。
            for (int i = scene.Controls.Count - 1; i >= 0; i--)
            {
                DXTextBox found = HitTestControl(scene.Controls[i], point);
                if (found != null) return found;
            }

            return null;
        }

        /// <summary>
        /// 安卓专用：按"父链上每一层 Visible 都为真"判断是否真正可见。
        /// 不能直接用 IsVisible —— 它是缓存值，只在父级可见性变化时级联刷新，
        /// 安卓端构建顺序不同，会出现控件画得好好的但 IsVisible 一直是 false 的情况，
        /// 一旦用它做命中判定，输入框就永远点不中。
        /// </summary>
        private static bool ChainVisible(DXControl control)
        {
            while (control != null && !(control is DXScene))
            {
                if (!control.Visible) return false;
                control = control.Parent;
            }

            return true;
        }

        /// <summary>
        /// 最近一次真正被绘制的时间。隐藏对话框里的输入框整棵子树都不会进入绘制，
        /// 所以"画过"才是判断"这个输入框此刻真的在屏幕上"的唯一可靠依据：
        /// 只看 Visible 会把 ChangePasswordDialog / NewAccountDialog 这些未打开的
        /// 对话框里的输入框也算成可点，点击被吞掉，弹窗按钮反而点不动。
        /// </summary>
        public int DrawAgeMs => _lastDrawAt == default(DateTime)
            ? int.MaxValue
            : (int)(CEnvir.Now - _lastDrawAt).TotalMilliseconds;

        /// <summary>诊断用：父链各层类型与 Visible。</summary>
        public string Ancestors()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            DXControl parent = Parent;
            while (parent != null)
            {
                sb.Append(parent.GetType().Name).Append(':').Append(parent.Visible ? '1' : '0').Append("<-");
                parent = parent.Parent;
            }

            return sb.ToString();
        }

        /// <summary>安卓专用：跳过 IsVisible 缓存直接抢焦点，供触摸命中后调用。</summary>
        public void ForceFocus()
        {
            ActiveTextBox = this;
            TextBox?.SelectAll();
        }

        /// <summary>诊断用：列出当前场景里所有输入框的位置与判定结果。</summary>
        public static string DumpAll(Point point)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            DXScene scene = DXControl.ActiveScene;
            if (scene == null) return "no scene";

            DumpControl(scene, sb, point);
            return sb.Length == 0 ? "no textbox" : sb.ToString();
        }

        private static void DumpControl(DXControl control, System.Text.StringBuilder sb, Point point)
        {
            if (control == null) return;

            DXTextBox box = control as DXTextBox;
            if (box != null)
            {
                sb.Append($"[{box.DisplayArea} in={box.DisplayArea.Contains(point)} v={box.Visible} chain={ChainVisible(box)} edit={box.Editable} en={box.IsEnabled} draw={box.DrawAgeMs} par={box.Parent?.GetType().Name ?? "-"} anc={box.Ancestors()}] ");
            }

            for (int i = 0; i < control.Controls.Count; i++)
                DumpControl(control.Controls[i], sb, point);
        }

        private static DXTextBox HitTestControl(DXControl control, Point point)
        {
            if (control == null) return null;

            Point localPoint = control.MapPointToControlSpace(point);

            DXTextBox box = control as DXTextBox;
            if (box != null)
            {
                // 只认输入框自身的状态：承载它的对话框常常是 Visible=false 的纯布局容器
                // （LoginDialog 就是典型：桌面端有原生 HWND 独立显示，所以 PC 上从没暴露）。
                // 因此这里不能看父链可见性，调用方只在命中被装饰控件吃掉时才走这条兜底路径。
                if (box.Visible && box.Editable && box.IsEnabled && box.DisplayArea.Contains(localPoint))
                    return box;

                return null;
            }

            // 模态框（DXMessageBox 等）盖住的位置不允许穿透到下面的输入框
            if (control.Modal && control.DisplayArea.Contains(localPoint))
                return null;

            for (int i = control.Controls.Count - 1; i >= 0; i--)
            {
                DXTextBox found = HitTestControl(control.Controls[i], localPoint);
                if (found != null) return found;
            }

            return null;
        }
#endif

        public void SetFocus()
        {
            if (!CanFocus())
                NeedFocus = true;
            else
            {
                ActiveTextBox = this;
                TextBox.SelectAll();
            }
        }
        public void CheckFocus()
        {
            if (TextBox == null) return;

            if (CanFocus())
            {
                if (!NeedFocus) return;

                NeedFocus = false;
                SetFocus();

            }
            else if (ActiveTextBox == this)
                ActiveTextBox = null;
        }

        protected override void DrawControl()
        {
            // 记下"这一帧真的来到绘制"，供触摸命中判定使用（隐藏对话框里的输入框不会走到这里）
            _lastDrawAt = CEnvir.Now;

            SynchronizeNativeBounds();
#if !(ANDROID || IOS)
            // 桌面端：原生 TextBox 一旦可见就由它自己绘制，DXControl 不再画纹理。
            if (TextBox.Visible) return;
#endif
            if (!DrawTexture)
            {
                return;
            }

#if ANDROID || IOS
            if (!TextureValid || Math.Abs(_androidRasterScale - AndroidRasterScale) > 0.001F)
#else
            if (!TextureValid)
#endif
            {
                CreateTexture();
            }

            float oldOpacity = RenderingPipelineManager.GetOpacity();

            RenderingPipelineManager.SetOpacity(Opacity);

            Rectangle clipped = Rectangle.Intersect(DisplayArea, ClipArea);
            if (clipped.Width > 0 && clipped.Height > 0)
            {
                float sx = TextureSize.Width / (float)DisplayArea.Width;
                float sy = TextureSize.Height / (float)DisplayArea.Height;
                Rectangle source = Rectangle.FromLTRB(
                    (int)Math.Round((clipped.Left - DisplayArea.Left) * sx),
                    (int)Math.Round((clipped.Top - DisplayArea.Top) * sy),
                    (int)Math.Round((clipped.Right - DisplayArea.Left) * sx),
                    (int)Math.Round((clipped.Bottom - DisplayArea.Top) * sy));
#if ANDROID || IOS
                RenderingPipelineManager.DrawTexture(ControlTexture, source, clipped, IsEnabled ? Color.White : Color.FromArgb(75, 75, 75));
#else
                RenderingPipelineManager.DrawDpiText(ControlTexture, source, clipped, DisplayArea.Location, false,
                    IsEnabled ? Color.White : Color.FromArgb(75, 75, 75));
#endif
            }

            RenderingPipelineManager.SetOpacity(oldOpacity);

            ExpireTime = CEnvir.Now + Config.CacheDuration;
        }
        #endregion

        #region IDisposable
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                _Editable = false;
                _Font?.Dispose();
                _Font = null;
                _KeepFocus = false;
                _MaxLength = 0;
                _Password = false;
                _ReadOnly = false;

                if (_TextBox != null)
                {
                    if (!_TextBox.IsDisposed)
                        _TextBox.Dispose();
                    _TextBox = null;
                }
                _nativeFont?.Dispose();
                _nativeFont = null;
                _nativeSourceFont = null;

                Button = MouseButtons.None;
                ClickTime = DateTime.MinValue;
                NeedFocus = false;

                EditableChanged = null;
                FontChanged = null;
                KeepFocusChanged = null;
                MaxLengthChanged = null;
                PasswordChanged = null;
                ReadOnlyChanged = null;
                TextBoxChanged = null;
            }

            if (_ActiveTextBox == this) _ActiveTextBox = null;
        }
        #endregion

        public class MirTextBox : TextBox
        {
            #region Properties
            public DXTextBox Owner;
            private string _SuggestionText = string.Empty;
            #endregion

            public MirTextBox(DXTextBox owner)
            {
                Owner = owner;
            }

            #region Methods

            public void SetSuggestion(string value)
            {
                value ??= string.Empty;
                if (_SuggestionText == value) return;

                _SuggestionText = value;
                Invalidate();
            }

            public void NextTextBox()
            {
                DXTextBox next = null;
                bool found = false;

                foreach (DXControl control in Owner.Parent.Controls)
                {
                    if (!(control is DXTextBox)) continue;

                    if (!found)
                    {
                        if (control == Owner)
                            found = true;
                        else if (next == null)
                        {
                            next = (DXTextBox)control;

                            if (!next.CanFocus())
                                next = null;
                        }

                        continue;
                    }

                    next = (DXTextBox)control;
                    break;
                }

                next?.SetFocus();
            }
            public void PreviousTextBox()
            {
                DXTextBox previous = null;
                bool found = false;

                for (int i = Owner.Parent.Controls.Count - 1; i >= 0; i--)
                {
                    DXControl control = Owner.Parent.Controls[i];
                    if (!(control is DXTextBox)) continue;

                    if (!found)
                    {
                        if (control == Owner)
                            found = true;
                        else if (previous == null)
                        {
                            previous = (DXTextBox)control;
                            if (!previous.CanFocus())
                                previous = null;
                        }

                        continue;
                    }

                    previous = (DXTextBox)control;
                    break;
                }

                previous?.SetFocus();
            }

            protected override void OnMouseClick(MouseEventArgs e)
            {
                base.OnMouseClick(e);

                if (Owner == null) return;

                if (e.Button == Owner.Button && Owner.ClickTime.AddMilliseconds(SystemInformation.DoubleClickTime) >= CEnvir.Now)
                    SelectAll();
                else
                {
                    Owner.Button = e.Button;
                    Owner.ClickTime = CEnvir.Now;
                }
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);

                if (Owner == null) return;
                if (e.Handled) return;

                CEnvir.Shift = e.Shift;
                CEnvir.Alt = e.Alt;
                CEnvir.Ctrl = e.Control;

                if (e.Alt && e.KeyCode == Keys.Enter)
                {
                    RenderingPipelineManager.ToggleFullScreen();
                    return;
                }

                switch (e.KeyCode)
                {
                    case Keys.F1:
                    case Keys.F2:
                    case Keys.F3:
                    case Keys.F4:
                    case Keys.F5:
                    case Keys.F6:
                    case Keys.F7:
                    case Keys.F8:
                    case Keys.F9:
                    case Keys.F10:
                    case Keys.F11:
                    case Keys.F12:
                    case Keys.Tab:
                    case Keys.Escape:

                        ActiveScene?.OnKeyDown(e);

                        //Program.Target.CMain_KeyUp(Program.This, e); <-- Was KeyUp
                        break;
                }
            }
            protected override void OnKeyUp(KeyEventArgs e)
            {
                base.OnKeyUp(e);

                if (Owner == null) return;

                if (!string.IsNullOrEmpty(_SuggestionText))
                    Invalidate();

                CEnvir.Shift = e.Shift;
                CEnvir.Alt = e.Alt;
                CEnvir.Ctrl = e.Control;

                switch (e.KeyCode)
                {
                    case Keys.F1:
                    case Keys.F2:
                    case Keys.F3:
                    case Keys.F4:
                    case Keys.F5:
                    case Keys.F6:
                    case Keys.F7:
                    case Keys.F8:
                    case Keys.F9:
                    case Keys.F10:
                    case Keys.F11:
                    case Keys.F12:
                    case Keys.Tab:
                    case Keys.Escape:

                        ActiveScene?.OnKeyUp(e);

                        //Program.Target.CMain_KeyUp(Program.This, e);
                        break;
                }
            }
            protected override void OnPreviewKeyDown(PreviewKeyDownEventArgs e)
            {
                base.OnPreviewKeyDown(e);

                if (Owner?.Parent == null) return;

                if (e.KeyCode != Keys.Tab || AcceptsTab) return;
                if (e.IsInputKey) return;

                e.IsInputKey = false;

                if (e.Shift)
                    PreviousTextBox();
                else
                    NextTextBox();
            }
            protected override void OnTextChanged(EventArgs e)
            {
                base.OnTextChanged(e);

                if (Owner == null) return;

                Owner.TextureValid = false;
                Owner.InvalidateParentChildCache();
            }

            protected override void OnMouseUp(MouseEventArgs mevent)
            {
                base.OnMouseUp(mevent);

                if (!string.IsNullOrEmpty(_SuggestionText))
                    Invalidate();
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);

#if ANDROID || IOS
                // EM_POSFROMCHAR 是 Win32 EDIT 消息，安卓取不到光标屏幕坐标，
                // 自动补全提示文字没有正确落点，这里直接跳过（功能降级，不崩溃）。
                return;
#else
                const int WM_PAINT = 0x000F;
                if (m.Msg != WM_PAINT || string.IsNullOrEmpty(_SuggestionText) ||
                    SelectionLength != 0 || SelectionStart != TextLength) return;

                const int EM_POSFROMCHAR = 0x00D6;
                long position = SendMessage(Handle, EM_POSFROMCHAR, TextLength, 0).ToInt64();
                int x = (short)(position & 0xFFFF);
                int y = (short)((position >> 16) & 0xFFFF);

                if ((x < 0 || y < 0) && TextLength > 0)
                {
                    position = SendMessage(Handle, EM_POSFROMCHAR, TextLength - 1, 0).ToInt64();
                    x = (short)(position & 0xFFFF);
                    y = (short)((position >> 16) & 0xFFFF);

                    if (x >= 0 && y >= 0)
                        x += TextRenderer.MeasureText(Text.Substring(TextLength - 1), Font, Size.Empty,
                            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
                }

                if (x < 0 || y < 0) return;

                using (Graphics graphics = CreateGraphics())
                {
                    TextRenderer.DrawText(graphics, _SuggestionText, Font, new Point(x + 1, y),
                        Color.Gray, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                }
#endif
            }
            protected override void OnSizeChanged(EventArgs e)
            {
                base.OnSizeChanged(e);

                if (Owner == null) return;
                Owner.TextureValid = false;
            }

            #endregion

            #region IDisposable

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);

                if (disposing)
                {
                    _SuggestionText = null;
                    Owner = null;
                }
            }

            #endregion
        }
    }
}
