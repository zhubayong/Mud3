using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Client.Envir;
using Client.Scenes;
using Client.UserModels;
using Shared.Rendering;

namespace Client.Controls
{
    /// <summary>
    /// 登录区服选择窗口：内置/外部 Servers.ini 声明的区服全部以按钮列出。
    /// - 未选服时按 ESC 不会隐藏窗口（否则用户会困在空白登录背景）；
    /// - 已连接后从「换区」打开时，ESC / X 关闭窗口并恢复登录框；
    /// - AllowConnect=false 的区服（如预上线区服）点击只弹提示，绝不发起 TCP 连接。
    /// </summary>
    public sealed class DXWangluoWindow : DXWindow
    {
        private readonly List<DXButton> _regionButtons = new List<DXButton>();
#if IOS
        private float _panelScale = 2F;
#else
        private float _panelScale = 1F;
#endif

        public float PanelScale => _panelScale;
        public override float LocalUIScale => _panelScale;

        public int RegionButtonCount => _regionButtons.Count;

        public Rectangle GetRegionButtonDisplayArea(int index)
        {
            if (index < 0 || index >= _regionButtons.Count)
                return Rectangle.Empty;

            DXButton btn = _regionButtons[index];
            return btn != null && !btn.IsDisposed ? btn.DisplayArea : Rectangle.Empty;
        }

        public override WindowType Type => WindowType.WangluoBox;
        public override bool CustomSize => false;
        public override bool AutomaticVisibility => false;

        public DXWangluoWindow()
        {
            TitleLabel.Text = "服务器选择";
            HasFooter = false;
            Movable = false;

#if IOS
            // Scale the ornate frame, title, close button and region buttons cleanly
            // at 2x so thumb taps are comfortable on iPhone screens.
            CacheChildControls = false;
#endif

            Config.EnsureRegionsLoaded();
            BuildRegionButtons();

            // DXWindow 基类构造里已注册 CloseButton.MouseClick -> Visible = false；
            // 这里按是否已连接分流：已连接（从「换区」进入）则恢复登录框，未选服则退出客户端。
            CloseButton.MouseClick += (o, e) =>
            {
                LoginScene scene = ActiveScene as LoginScene;
                if (scene != null && scene.IsConnectedToServer)
                {
                    scene.CancelRegionSelector();
                }
                else
                {
                    CEnvir.Target?.Close();
                }
            };
        }

        private void BuildRegionButtons()
        {
            List<Config.RegionInfo> regions = Config.Regions;

            const int btnWidth = 220;
            const int padX = 24;
            const int padY = 16;
            const int gap = 12;
            int btnHeight = DefaultHeight > 0 ? DefaultHeight : 22;

            if (regions.Count == 0)
            {
                SetClientSize(new Size(btnWidth + padX * 2, padY * 2 + btnHeight));
                return;
            }

            int clientWidth = btnWidth + padX * 2;
            int clientHeight = padY * 2 + regions.Count * btnHeight + (regions.Count - 1) * gap;
            SetClientSize(new Size(clientWidth, clientHeight));

            int btnX = ClientArea.X + (ClientArea.Width - btnWidth) / 2;

            for (int i = 0; i < regions.Count; i++)
            {
                Config.RegionInfo region = regions[i];
                int y = ClientArea.Y + padY + i * (btnHeight + gap);
                int idx = i;

                DXButton btn = new DXButton
                {
                    Location = new Point(btnX, y),
                    Size = new Size(btnWidth, btnHeight),
                    Parent = this,
                    LabelStyle = region.AllowConnect ? ButtonLabelStyle.Gold : ButtonLabelStyle.None,
                    Label = { Text = region.DisplayName },
                    Hint = string.IsNullOrWhiteSpace(region.StatusTag)
                        ? $"点击进入 {region.Name}"
                        : $"{region.Name}（{region.StatusTag}）",
                };

                btn.MouseClick += (o, e) => OnRegionButtonClicked(idx);
                _regionButtons.Add(btn);
            }

            RefreshSelectionState();
        }

        public void RefreshSelectionState()
        {
            int selected = Config.SelectedRegionIndex;

            for (int i = 0; i < _regionButtons.Count; i++)
            {
                DXButton btn = _regionButtons[i];
                if (btn == null || btn.IsDisposed || btn.Label == null) continue;

                Config.RegionInfo region = i < Config.Regions.Count ? Config.Regions[i] : null;
                bool allowConnect = region?.AllowConnect ?? true;
                bool isSelected = i == selected;

                if (!allowConnect)
                {
                    btn.LabelStyle = ButtonLabelStyle.None;
                    btn.Label.ForeColour = Color.Gray;
                }
                else
                {
                    btn.LabelStyle = ButtonLabelStyle.Gold;
                    btn.Label.ForeColour = isSelected ? Color.Gold : Color.FromArgb(255, 227, 165);
                }
            }
        }

        private void OnRegionButtonClicked(int idx)
        {
#if IOS
            MobileHostBridge.Log($"region btn click idx={idx}");
#endif
            if (idx < 0 || idx >= Config.Regions.Count) return;

            Config.RegionInfo region = Config.Regions[idx];
            if (!region.AllowConnect)
            {
                string msg = string.IsNullOrWhiteSpace(region.DisabledMessage)
                    ? $"{region.Name} 正在预上线筹备中，敬请期待"
                    : region.DisabledMessage;
                DXMessageBox.Show(msg, "提示");
                return;
            }

            LoginScene scene = ActiveScene as LoginScene;
            if (scene != null)
            {
                scene.SelectRegion(idx);
            }
            else
            {
                Config.SelectedRegionIndex = idx;
                Visible = false;
            }
        }

        public void ApplyPanelScale(float scale)
        {
            float normalized = scale < 1F ? 1F : scale;
            if (normalized > 1F)
                CacheChildControls = false;

            if (Math.Abs(_panelScale - normalized) <= 0.0001F)
                return;

            _panelScale = normalized;
            InvalidateChildTextTextures(this);
        }

        public bool ContainsControl(DXControl control)
        {
            DXControl current = control;
            while (current != null)
            {
                if (current == this) return true;
                current = current.Parent;
            }
            return false;
        }

        public Point ToUnscaledPoint(Point scenePoint)
        {
            return LoginPanelLayoutHelper.ToUnscaledPoint(scenePoint, DisplayArea.Location, _panelScale);
        }

        public MouseEventArgs ToUnscaledMouseEventArgs(MouseEventArgs e)
        {
            if (e == null || _panelScale <= 1F)
                return e;

            Point local = ToUnscaledPoint(e.Location);
            return new MouseEventArgs(e.Button, e.Clicks, local.X, local.Y, e.Delta);
        }

        public override Point MapPointToControlSpace(Point point) => ToUnscaledPoint(point);

        public override bool IsMouseOver(Point p)
        {
            return base.IsMouseOver(ToUnscaledPoint(p));
        }

        public override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(ToUnscaledMouseEventArgs(e));
        }

        public override void Draw()
        {
            if (_panelScale <= 1F)
            {
                base.Draw();
                return;
            }

            if (!IsVisible || DisplayArea.Width <= 0 || DisplayArea.Height <= 0)
                return;

            RenderingPipelineManager.PushUIScale(_panelScale, new PointF(DisplayArea.X, DisplayArea.Y));
            try
            {
                base.Draw();
            }
            finally
            {
                RenderingPipelineManager.PopUIScale();
            }
        }

        private static void InvalidateChildTextTextures(DXControl root)
        {
            if (root == null) return;
            for (int i = 0; i < root.Controls.Count; i++)
            {
                DXControl child = root.Controls[i];
                if (child == null || child.IsDisposed) continue;
                child.DisposeTexture();
                InvalidateChildTextTextures(child);
            }
        }

        public override void OnVisibleChanged(bool oValue, bool nValue)
        {
            base.OnVisibleChanged(oValue, nValue);

            if (nValue)
                RefreshSelectionState();
        }

        public override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                LoginScene scene = ActiveScene as LoginScene;
                if (scene != null && scene.IsConnectedToServer)
                    scene.CancelRegionSelector();

                e.Handled = true;
                return;
            }

            base.OnKeyDown(e);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                for (int i = 0; i < _regionButtons.Count; i++)
                {
                    if (_regionButtons[i] != null && !_regionButtons[i].IsDisposed)
                        _regionButtons[i].Dispose();
                }
                _regionButtons.Clear();
            }
        }
    }
}
