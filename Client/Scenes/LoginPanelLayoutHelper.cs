using System;
using System.Drawing;

namespace Client.Scenes
{
    /// <summary>
    /// Android 端登录底栏（LoginDialog）整体放大、居中定位、坐标正逆映射与版本标签避让的纯逻辑计算。
    /// 零 WinForms / Android SDK 依赖，供 LoginScene 与自动化单测共同引用。
    /// </summary>
    public static class LoginPanelLayoutHelper
    {
        public const float MinScale = 1.0F;
        public const float MaxScale = 2.0F;
        public const float MaxWidthFraction = 0.92F;
        public const float MaxHeightFraction = 0.30F;
        public const int DefaultBottomMargin = 16;
        public const int DesktopBottomMargin = 20;
        public const int InputHitPadX = 4;
        public const int InputHitPadY = 5;
        public const int VersionLabelGap = 6;
        public const int VersionLabelMargin = 5;

        /// <summary>
        /// 按场景画布尺寸与面板基准尺寸计算自适应放大倍率（向下量化到 0.01 步进）。
        /// PC 端（enableScaling=false）或非法输入一律返回 1.0F。
        /// </summary>
        public static float ComputeScale(Size sceneSize, Size basePanelSize, bool enableScaling)
        {
            if (!enableScaling ||
                sceneSize.Width <= 0 || sceneSize.Height <= 0 ||
                basePanelSize.Width <= 0 || basePanelSize.Height <= 0)
            {
                return MinScale;
            }

            float widthScale = (sceneSize.Width * MaxWidthFraction) / basePanelSize.Width;
            float heightScale = (sceneSize.Height * MaxHeightFraction) / basePanelSize.Height;
            float raw = Math.Min(widthScale, heightScale);

            if (!float.IsFinite(raw) || raw <= MinScale)
                return MinScale;

            float quantized = MathF.Floor(raw * 100F) / 100F;
            return Math.Clamp(quantized, MinScale, MaxScale);
        }

        /// <summary>
        /// 计算放大后面板在场景坐标系中的左上角锚点（水平居中、贴底保留 bottomMargin）。
        /// 同时作为 LoginBox.Location 与 PushUIScale 的 origin，确保 DisplayArea 恒在场景边界内。
        /// </summary>
        public static Point ComputePanelLocation(Size sceneSize, Size basePanelSize, float scale, int bottomMargin)
        {
            float effectiveScale = NormalizeScale(scale);
            int margin = Math.Max(0, bottomMargin);
            int scaledWidth = (int)Math.Round(Math.Max(0, basePanelSize.Width) * effectiveScale);
            int scaledHeight = (int)Math.Round(Math.Max(0, basePanelSize.Height) * effectiveScale);

            int x = Math.Max(0, (sceneSize.Width - scaledWidth) / 2);
            int y = Math.Max(0, sceneSize.Height - scaledHeight - margin);
            return new Point(x, y);
        }

        /// <summary>计算放大后面板在场景坐标系中的实际可视矩形。</summary>
        public static Rectangle ComputeScaledBounds(Point origin, Size basePanelSize, float scale)
        {
            float effectiveScale = NormalizeScale(scale);
            int scaledWidth = (int)Math.Round(Math.Max(0, basePanelSize.Width) * effectiveScale);
            int scaledHeight = (int)Math.Round(Math.Max(0, basePanelSize.Height) * effectiveScale);
            return new Rectangle(origin.X, origin.Y, scaledWidth, scaledHeight);
        }

        /// <summary>场景逻辑坐标 -> 面板未缩放局部空间坐标（与 PushUIScale(scale, origin) 严格互逆）。</summary>
        public static Point ToUnscaledPoint(Point scenePoint, Point origin, float scale)
        {
            float effectiveScale = NormalizeScale(scale);
            if (effectiveScale <= MinScale)
                return scenePoint;

            int x = origin.X + (int)Math.Floor((scenePoint.X - origin.X) / effectiveScale);
            int y = origin.Y + (int)Math.Floor((scenePoint.Y - origin.Y) / effectiveScale);
            return new Point(x, y);
        }

        /// <summary>面板未缩放局部空间坐标 -> 场景视觉逻辑坐标（用于诊断与测试往返验证）。</summary>
        public static Point ToScaledPoint(Point unscaledPoint, Point origin, float scale)
        {
            float effectiveScale = NormalizeScale(scale);
            if (effectiveScale <= MinScale)
                return unscaledPoint;

            int x = origin.X + (int)Math.Round((unscaledPoint.X - origin.X) * effectiveScale);
            int y = origin.Y + (int)Math.Round((unscaledPoint.Y - origin.Y) * effectiveScale);
            return new Point(x, y);
        }

        /// <summary>
        /// 判定未缩放坐标是否落在账号/密码输入槽的扩展触控热区内。
        /// 返回：0 = 未命中，1 = 账号框（EMailTextBox），2 = 密码框（PasswordTextBox）。
        /// </summary>
        public static int TryResolvePaddedInputHit(Point unscaledPoint, Rectangle emailBounds, Rectangle passwordBounds, int padX, int padY)
        {
            int px = Math.Max(0, padX);
            int py = Math.Max(0, padY);

            if (emailBounds.Width > 0 && emailBounds.Height > 0)
            {
                Rectangle expandedEmail = Rectangle.Inflate(emailBounds, px, py);
                if (expandedEmail.Contains(unscaledPoint))
                    return 1;
            }

            if (passwordBounds.Width > 0 && passwordBounds.Height > 0)
            {
                Rectangle expandedPassword = Rectangle.Inflate(passwordBounds, px, py);
                if (expandedPassword.Contains(unscaledPoint))
                    return 2;
            }

            return 0;
        }

        /// <summary>
        /// 计算数据库版本标签坐标：未放大或不重叠时保持原左下角 (5, H - h - 5)；
        /// 与放大后的登录框重叠时自动上移到登录框左上方并保留 VersionLabelGap 间距。
        /// </summary>
        public static Point ComputeVersionLabelLocation(Size sceneSize, Size labelSize, Rectangle scaledLoginBounds, float panelScale)
        {
            int labelW = Math.Max(0, labelSize.Width);
            int labelH = Math.Max(0, labelSize.Height);
            Point defaultLocation = new Point(VersionLabelMargin, Math.Max(0, sceneSize.Height - labelH - VersionLabelMargin));

            if (NormalizeScale(panelScale) <= MinScale || scaledLoginBounds.Width <= 0 || scaledLoginBounds.Height <= 0)
                return defaultLocation;

            Rectangle defaultRect = new Rectangle(defaultLocation, new Size(labelW, labelH));
            if (!defaultRect.IntersectsWith(scaledLoginBounds))
                return defaultLocation;

            int x = Math.Max(VersionLabelMargin, scaledLoginBounds.Left);
            int y = Math.Max(VersionLabelMargin, scaledLoginBounds.Top - labelH - VersionLabelGap);
            return new Point(x, y);
        }

        public static float NormalizeScale(float scale)
        {
            if (!float.IsFinite(scale) || scale <= MinScale)
                return MinScale;

            return Math.Min(scale, MaxScale);
        }
    }
}
