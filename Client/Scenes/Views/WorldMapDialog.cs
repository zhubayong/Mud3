using System;
using Client.Controls;
using Client.Envir;
using Client.UserModels;
using Library;
using System.Drawing;

namespace Client.Scenes.Views
{
    /// <summary>
    /// 全局世界地图（//世界地图）：显示 Data\WorldMap.Zl 的第 0 帧（由官方 WorldMap.wtl 转换而来）。
    /// 等比缩放，居中显示；支持 缩小 / 放大 / 1:1。
    /// </summary>
    public sealed class WorldMapDialog : DXWindow
    {
        public override WindowType Type => WindowType.WorldMapBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        public DXImageControl Image;
        public DXControl Panel;
        public DXButton ZoomInButton, ZoomOutButton, ZoomResetButton;

        public float Zoom = 1f;
        public const float MinZoom = 1f;
        public const float MaxZoom = 3f;
        public const float ZoomStep = 1f;

        const int PanelWidth = 800;
        const int PanelHeight = 470;

        public WorldMapDialog()
        {
            HasTitle = true;
            TitleLabel.Text = "世界地图";

            SetClientSize(new Size(PanelWidth + 16, PanelHeight + 48));

            Panel = new DXControl
            {
                Parent = this,
                Location = new Point(8, 26),
                Size = new Size(PanelWidth, PanelHeight),
                BackColour = Color.Black,
                Border = true,
                BorderColour = Constants.PrimaryColour,
            };

            Image = new DXImageControl
            {
                Parent = Panel,
                LibraryFile = LibraryFile.WorldMap,
                Index = 0,
                PixelPerfect = true,
            };

            ZoomOutButton = new DXButton
            {
                ButtonType = ButtonType.Default,
                Label = { Text = "缩小" },
                Parent = this,
                Size = new Size(56, DefaultHeight),
                LabelStyle = ButtonLabelStyle.Gold,
            };
            ZoomOutButton.MouseClick += (o, e) => ChangeZoom(-ZoomStep);

            ZoomInButton = new DXButton
            {
                ButtonType = ButtonType.Default,
                Label = { Text = "放大" },
                Parent = this,
                Size = new Size(56, DefaultHeight),
                LabelStyle = ButtonLabelStyle.Gold,
            };
            ZoomInButton.MouseClick += (o, e) => ChangeZoom(ZoomStep);

            ZoomResetButton = new DXButton
            {
                ButtonType = ButtonType.Default,
                Label = { Text = "1:1" },
                Parent = this,
                Size = new Size(44, DefaultHeight),
                LabelStyle = ButtonLabelStyle.Gold,
            };
            ZoomResetButton.MouseClick += (o, e) => { Zoom = 1f; ApplyZoom(); };


            LayoutButtons();
            ApplyZoom();
        }

        public override void OnIsVisibleChanged(bool oValue, bool nValue)
        {
            base.OnIsVisibleChanged(oValue, nValue);

            if (IsVisible)
            {
                Zoom = 1f;
                ApplyLayoutSize();
            }
        }

        public void ChangeZoom(float delta)
        {
            Zoom = Math.Max(MinZoom, Math.Min(MaxZoom, Zoom + delta));
            ApplyZoom();
        }

        /// <summary>窗口尺寸 = 游戏窗口的 4/5，随游戏窗口变化（//世界地图尺寸）。</summary>
        public void ApplyLayoutSize()
        {
            if (GameScene.Game == null) return;

            Size ui = GameScene.Game.UISize;

            int width = Math.Max(480, (int)(ui.Width * 4f / 5f));
            int height = Math.Max(360, (int)(ui.Height * 4f / 5f));

            Panel.Size = new Size(Math.Max(200, width - 16), Math.Max(200, height - 48));
            SetClientSize(new Size(Panel.Size.Width + 16, Panel.Size.Height + 48));

            Location = new Point(Math.Max(0, (ui.Width - Size.Width) / 2),
                                 Math.Max(0, (ui.Height - Size.Height) / 2));

            ApplyZoom();
        }

        /// <summary>缩放只作用于窗口内的地图，窗口尺寸不变（//世界地图缩放）。</summary>
        public void ApplyZoom()
        {
            if (Image?.Library == null) return;

            Size natural = Image.Library.GetSize(Image.Index);
            if (natural.Width <= 0 || natural.Height <= 0) return;

            // 原像素整数倍缩放
            float scale = Zoom;

            Size scaled = new Size(Math.Max(1, (int)Math.Round(natural.Width * scale)),
                                   Math.Max(1, (int)Math.Round(natural.Height * scale)));

            Image.FixedSize = true;
            Image.Size = scaled;
            Image.Movable = scaled.Width > Panel.Size.Width || scaled.Height > Panel.Size.Height;
            Image.IgnoreMoveBounds = true;

            Image.Location = new Point((Panel.Size.Width - scaled.Width) / 2,
                                       (Panel.Size.Height - scaled.Height) / 2);

            LayoutButtons();
        }
        void LayoutButtons()
        {
            int y = Size.Height - 40;
            int x = 16;

            if (ZoomOutButton != null) { ZoomOutButton.Location = new Point(x, y); x += ZoomOutButton.Size.Width + 6; }
            if (ZoomInButton != null) { ZoomInButton.Location = new Point(x, y); x += ZoomInButton.Size.Width + 6; }
            if (ZoomResetButton != null) { ZoomResetButton.Location = new Point(x, y); }

        }
    }
}
