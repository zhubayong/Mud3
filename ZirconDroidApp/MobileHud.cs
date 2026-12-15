using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Views;
using System;

namespace ZirconDroidApp
{
    /// <summary>
    /// 8 向虚拟摇杆。
    /// 由 Activity 统一做触摸命中（见 MainActivity.DispatchTouchEvent），这里只负责
    /// "记住是哪根手指在按"和"把手指位置换算成 MirDirection"。
    /// 角度换算：屏幕坐标 y 轴向下，角度沿顺时针增大；
    /// sector = round(angle / 45) 取模 8，再映射到 MirDirection(Up/UpRight/Right/...)。
    /// </summary>
    public sealed class JoystickView : View
    {
        // sector 0..7（0=正右，顺时针）→ MirDirection
        private static readonly int[] SectorToDirection = { 2, 3, 4, 5, 6, 7, 0, 1 };

        private readonly Paint _basePaint = new Paint(PaintFlags.AntiAlias);
        private readonly Paint _baseStroke = new Paint(PaintFlags.AntiAlias);
        private readonly Paint _knobPaint = new Paint(PaintFlags.AntiAlias);
        private readonly Paint _knobStroke = new Paint(PaintFlags.AntiAlias);
        private readonly Paint _arrowPaint = new Paint(PaintFlags.AntiAlias);

        private float _centerX, _centerY, _radius;
        private float _knobX, _knobY;
        private float _knobRadius;

        private int _pointerId = -1;
        private int _direction = -1;
        private bool _running;

        /// <summary>死区比例：手指偏移小于半径的这个比例时视为松开，避免原地抖动。</summary>
        private const float DeadZone = 0.18f;

        /// <summary>推到这个比例之外算"跑"，与 PC 端按住鼠标快跑的手感对应。</summary>
        private const float RunZone = 0.78f;

        public int Direction => _direction;
        public bool Running => _running;
        public bool HasPointer => _pointerId >= 0;
        public int PointerId => _pointerId;

        public Action<int> DirectionChanged;
        public Action<bool> RunChanged;

        public JoystickView(Context context) : base(context)
        {
            Initialize();
        }

        protected JoystickView(IntPtr javaReference, JniHandleOwnership transfer)
            : base(javaReference, transfer)
        {
            Initialize();
        }

        private void Initialize()
        {
            Focusable = false;
            Clickable = false;

            // 半透明盘面，避免完全遮住场景；描边偏暖色，贴近客户端 UI 的铜边
            _basePaint.SetStyle(Paint.Style.Fill);
            _basePaint.Color = Color.Argb(90, 0, 0, 0);

            _baseStroke.SetStyle(Paint.Style.Stroke);
            _baseStroke.StrokeWidth = Dp(2);
            _baseStroke.Color = Color.Argb(170, 200, 165, 90);

            _knobPaint.SetStyle(Paint.Style.Fill);
            _knobPaint.Color = Color.Argb(150, 235, 225, 200);

            _knobStroke.SetStyle(Paint.Style.Stroke);
            _knobStroke.StrokeWidth = Dp(2);
            _knobStroke.Color = Color.Argb(220, 120, 95, 55);

            _arrowPaint.SetStyle(Paint.Style.Stroke);
            _arrowPaint.StrokeWidth = Dp(2);
            _arrowPaint.Color = Color.Argb(120, 230, 210, 170);
        }

        private float Dp(float value) => value * Resources.DisplayMetrics.Density;

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);

            _centerX = w / 2f;
            _centerY = h / 2f;
            _radius = Math.Min(w, h) / 2f - Dp(3);
            _knobRadius = _radius * 0.38f;

            ResetKnob();
        }

        private void ResetKnob()
        {
            _knobX = _centerX;
            _knobY = _centerY;
        }

        /// <summary>命中判定：放宽到 1.12 倍半径，手指压在边缘也认。
        /// 注意入参是窗口坐标（DispatchTouchEvent 给的），而 _centerX/_centerY 是控件内部坐标，
        /// 必须先减掉 Left/Top 再比，否则摇杆不在屏幕原点时永远命中不了。</summary>
        public bool Contains(float x, float y)
        {
            float dx = (x - Left) - _centerX;
            float dy = (y - Top) - _centerY;
            float limit = _radius * 1.12f;
            return dx * dx + dy * dy <= limit * limit;
        }

        public bool Owns(int pointerId) => _pointerId == pointerId;

        public void CapturePointer(int pointerId, float x, float y)
        {
            _pointerId = pointerId;
            DragPointer(x, y);
        }

        public void DragPointer(float x, float y)
        {
            // 入参同样是窗口坐标，换算到控件内部坐标后再算偏移
            float dx = (x - Left) - _centerX;
            float dy = (y - Top) - _centerY;

            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            float max = _radius - _knobRadius * 0.4f;

            if (distance > max && distance > 0)
            {
                dx = dx / distance * max;
                dy = dy / distance * max;
                distance = max;
            }

            _knobX = _centerX + dx;
            _knobY = _centerY + dy;

            int next = -1;
            if (distance >= _radius * DeadZone)
            {
                double angle = Math.Atan2(dy, dx) * 180.0 / Math.PI;   // -180..180，顺时针为正
                int sector = (int)Math.Round(angle / 45.0);
                sector = ((sector % 8) + 8) % 8;
                next = SectorToDirection[sector];
            }

            if (next != _direction)
            {
                _direction = next;
                DirectionChanged?.Invoke(next);
            }

            // 摇杆推外圈 = 跑。必须放在方向判定之外：方向没变但手指又推远了一截时也要生效
            bool run = next >= 0 && distance >= max * RunZone;
            if (run != _running)
            {
                _running = run;
                RunChanged?.Invoke(run);
            }

            Invalidate();
        }

        public void ReleasePointer()
        {
            _pointerId = -1;
            ResetKnob();

            if (_direction != -1)
            {
                _direction = -1;
                DirectionChanged?.Invoke(-1);
            }

            if (_running)
            {
                _running = false;
                RunChanged?.Invoke(false);
            }

            Invalidate();
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);

            canvas.DrawCircle(_centerX, _centerY, _radius, _basePaint);
            canvas.DrawCircle(_centerX, _centerY, _radius, _baseStroke);

            // 八个方向的小刻度，给一点"能往哪走"的暗示
            for (int i = 0; i < 8; i++)
            {
                double a = i * Math.PI / 4.0;
                float x1 = _centerX + (float)Math.Cos(a) * (_radius * 0.72f);
                float y1 = _centerY + (float)Math.Sin(a) * (_radius * 0.72f);
                float x2 = _centerX + (float)Math.Cos(a) * (_radius * 0.9f);
                float y2 = _centerY + (float)Math.Sin(a) * (_radius * 0.9f);
                canvas.DrawLine(x1, y1, x2, y2, _arrowPaint);
            }

            canvas.DrawCircle(_knobX, _knobY, _knobRadius, _knobPaint);
            canvas.DrawCircle(_knobX, _knobY, _knobRadius, _knobStroke);
        }
    }

    /// <summary>
    /// 圆形 HUD 按钮：纯自绘，文字居中，按下时变亮缩小。
    /// 触摸由 Activity 统一按几何命中处理（见 MainActivity.TapHudAt），
    /// 所以这里 Clickable=false，只当画面上的一块图形。
    /// </summary>
    public sealed class HudButtonView : View
    {
        private readonly Paint _fill = new Paint(PaintFlags.AntiAlias);
        private readonly Paint _stroke = new Paint(PaintFlags.AntiAlias);
        private readonly Paint _text = new Paint(PaintFlags.AntiAlias);
        private readonly Paint _badge = new Paint(PaintFlags.AntiAlias);

        private float _pressedUntil;

        public string Text { get; set; } = "";
        public string Badge { get; set; } = "";
        public Color FillColor { get; set; } = Color.Argb(150, 30, 24, 18);
        public Color StrokeColor { get; set; } = Color.Argb(200, 200, 165, 90);
        public float TextSizeSp { get; set; } = 15f;

        public HudButtonView(Context context) : base(context)
        {
            Initialize();
        }

        protected HudButtonView(IntPtr javaReference, JniHandleOwnership transfer)
            : base(javaReference, transfer)
        {
            Initialize();
        }

        private void Initialize()
        {
            Focusable = false;
            Clickable = false;

            _stroke.SetStyle(Paint.Style.Stroke);
            _stroke.StrokeWidth = Dp(2);

            _text.SetStyle(Paint.Style.Fill);
            _text.Color = Color.Argb(240, 245, 238, 220);
            _text.TextAlign = Paint.Align.Center;

            _badge.SetStyle(Paint.Style.Fill);
            _badge.Color = Color.Argb(230, 0, 0, 0);
            _badge.TextAlign = Paint.Align.Center;
        }

        private float Dp(float value) => value * Resources.DisplayMetrics.Density;

        /// <summary>触发一次按下反馈（手指按下时调用）。</summary>
        public void Flash()
        {
            _pressedUntil = Java.Lang.JavaSystem.CurrentTimeMillis() + 140;
            Invalidate();
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);

            bool pressed = Java.Lang.JavaSystem.CurrentTimeMillis() < _pressedUntil;

            float cx = Width / 2f;
            float cy = Height / 2f;
            float r = Math.Min(Width, Height) / 2f - Dp(2);
            if (pressed) r *= 0.94f;

            _fill.Color = FillColor;
            canvas.DrawCircle(cx, cy, r, _fill);

            _stroke.Color = pressed ? Color.Argb(255, 255, 235, 170) : StrokeColor;
            _stroke.StrokeWidth = pressed ? Dp(3) : Dp(2);
            canvas.DrawCircle(cx, cy, r, _stroke);

            if (!string.IsNullOrEmpty(Text))
            {
                _text.TextSize = Sp(TextSizeSp);
                // 数值近似垂直居中：Android 的 DrawText 基线在字形底部
                float baseline = cy - (_text.Descent() + _text.Ascent()) / 2f;
                canvas.DrawText(Text, cx, baseline, _text);
            }

            if (!string.IsNullOrEmpty(Badge))
            {
                _badge.TextSize = Sp(9);
                canvas.DrawText(Badge, cx, cy + r * 0.58f, _badge);
            }
        }

        private float Sp(float value) => value * Resources.DisplayMetrics.ScaledDensity;
    }

    /// <summary>
    /// 左上角血/蓝条：一条底槽 + 一条按比例填充，右边跟数字。
    /// 数值由游戏线程推送（AndroidHost 每 ~0.5 秒采样一次），UI 线程只负责画。
    /// </summary>
    public sealed class HudStatBar : View
    {
        private readonly Paint _back = new Paint(PaintFlags.AntiAlias);
        private readonly Paint _fill = new Paint(PaintFlags.AntiAlias);
        private readonly Paint _text = new Paint(PaintFlags.AntiAlias);

        private int _current;
        private int _max = 1;

        public Color FillColor { get; set; } = Color.Argb(230, 190, 40, 40);
        public bool ShowText { get; set; }

        public HudStatBar(Context context) : base(context)
        {
            Initialize();
        }

        protected HudStatBar(IntPtr javaReference, JniHandleOwnership transfer)
            : base(javaReference, transfer)
        {
            Initialize();
        }

        private void Initialize()
        {
            _back.Color = Color.Argb(170, 0, 0, 0);
            _text.Color = Color.Argb(235, 255, 255, 255);
            _text.TextSize = Sp(10);
            _text.TextAlign = Paint.Align.Right;
        }

        private float Sp(float value) => value * Resources.DisplayMetrics.ScaledDensity;
        private float Dp(float value) => value * Resources.DisplayMetrics.Density;

        public void SetValue(int current, int max)
        {
            if (current == _current && max == _max) return;

            _current = current;
            _max = Math.Max(1, max);

            // 没有角色（都还是 0/1）时不显示数字，免得登录界面出现"0/1"
            ShowText = _max > 1;

            Invalidate();
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);

            float h = Height;
            float radius = h / 2f;

            canvas.DrawRoundRect(new RectF(0, 0, Width, h), radius, radius, _back);

            float ratio = Math.Max(0f, Math.Min(1f, _current / (float)_max));
            if (ratio > 0.001f)
            {
                _fill.Color = FillColor;
                canvas.DrawRoundRect(new RectF(0, 0, Math.Max(h, Width * ratio), h), radius, radius, _fill);
            }

            if (ShowText)
            {
                float baseline = h / 2f - (_text.Descent() + _text.Ascent()) / 2f;
                canvas.DrawText($"{_current}/{_max}", Width - Dp(4), baseline, _text);
            }
        }
    }
}
