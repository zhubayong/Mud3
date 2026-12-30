using CoreAnimation;
using CoreGraphics;
using Foundation;
using System;
using UIKit;

namespace ZirconIosApp
{
    internal enum ActionButtonStyle
    {
        Default = 0,
        Skill = 1,
        PrimaryAttack = 2,
        AccentAuto = 3,
        AccentMount = 4,
        MiniHelper = 5,
        RailTab = 6,
        RailToggle = 7,
        TopStrip = 8,
    }

    /// <summary>
    /// Native UIKit HUD styled after the Mir3 mobile layout:
    /// - Left collapsible vertical rail (任务 / 邮件 / 队伍 / 行会)
    /// - Dual frosted pearl joysticks (跑步 / 行走)
    /// - Bottom-right radial 8-skill arc, primary attack, target/pickup helpers,
    ///   auto-hunt / mount pair, and 2x3 function cluster
    /// - Compact top shortcut strip with live UI scale toggle (1x / 1.5x / 1.75x / 2x)
    /// </summary>
    public sealed class IosMobileHud : UIView
    {
        private readonly IosActionButtonView _railToggleButton;
        private readonly IosActionButtonView[] _railTabs;
        private bool _railCollapsed;

        private readonly IosVirtualJoystickView _runJoystick;
        private readonly IosVirtualJoystickView _walkJoystick;

        private readonly IosActionButtonView _attackButton;
        private readonly IosActionButtonView _cycleTargetButton;
        private readonly IosActionButtonView _pickUpButton;
        private readonly IosActionButtonView _autoButton;
        private readonly IosActionButtonView _mountButton;
        private readonly IosActionButtonView[] _skillButtons;

        private readonly IosActionButtonView _characterButton;
        private readonly IosActionButtonView _inventoryButton;
        private readonly IosActionButtonView _magicButton;
        private readonly IosActionButtonView _chatButton;
        private readonly IosActionButtonView _rankingButton;
        private readonly IosActionButtonView _settingsButton;

        private readonly IosActionButtonView _scaleButton;
        private readonly IosActionButtonView _assistButton;
        private readonly IosActionButtonView _companionButton;
        private readonly IosActionButtonView _storeButton;
        private readonly IosActionButtonView _dMenuButton;
        private readonly IosActionButtonView _mapButton;
        private readonly IosActionButtonView _menuButton;

        private readonly IosStatusBarView _status;

        public IosMobileHud()
        {
            BackgroundColor = UIColor.Clear;
            UserInteractionEnabled = true;
            MultipleTouchEnabled = true;
            Hidden = true;

            // Left collapsible rail
            _railToggleButton = new IosActionButtonView("⇄", ToggleRail, ActionButtonStyle.RailToggle);
            _railTabs = new[]
            {
                new IosActionButtonView("任\n务", () => IosHost.RequestOpen(12), ActionButtonStyle.RailTab),
                new IosActionButtonView("邮\n件", () => IosHost.RequestOpen(13), ActionButtonStyle.RailTab),
                new IosActionButtonView("队\n伍", () => IosHost.RequestOpen(14), ActionButtonStyle.RailTab),
                new IosActionButtonView("行\n会", () => IosHost.RequestOpen(15), ActionButtonStyle.RailTab),
            };

            // Dual frosted pearl joysticks
            _runJoystick = new IosVirtualJoystickView(1, "跑步", forceRun: true);
            _walkJoystick = new IosVirtualJoystickView(2, "行走", forceRun: false);

            // Right combat controls
            _attackButton = new IosActionButtonView("攻", IosHost.RequestBasicAttack, ActionButtonStyle.PrimaryAttack);
            _cycleTargetButton = new IosActionButtonView("切怪", IosHost.RequestCycleTarget, ActionButtonStyle.MiniHelper);
            _pickUpButton = new IosActionButtonView("拾取", IosHost.RequestPickUp, ActionButtonStyle.MiniHelper);
            _autoButton = new IosActionButtonView("自动", ToggleAutoAttack, ActionButtonStyle.AccentAuto);
            _mountButton = new IosActionButtonView("骑马", IosHost.RequestMountToggle, ActionButtonStyle.AccentMount);

            _skillButtons = new IosActionButtonView[8];
            for (int i = 0; i < 8; i++)
                _skillButtons[i] = CreateSkillButton($"技{i + 1}", i + 1);

            // Bottom-right 2x3 function cluster
            _characterButton = new IosActionButtonView("角色", () => IosHost.RequestOpen(2), ActionButtonStyle.Default);
            _inventoryButton = new IosActionButtonView("包裹", () => IosHost.RequestOpen(1), ActionButtonStyle.Default);
            _magicButton = new IosActionButtonView("技能", () => IosHost.RequestOpen(11), ActionButtonStyle.Default);
            _chatButton = new IosActionButtonView("聊天", () => IosHost.RequestOpen(8), ActionButtonStyle.Default);
            _rankingButton = new IosActionButtonView("排行", () => IosHost.RequestOpen(16), ActionButtonStyle.Default);
            _settingsButton = new IosActionButtonView("设置", () => IosHost.RequestOpen(17), ActionButtonStyle.Default);

            // Compact top shortcut strip
            _scaleButton = new IosActionButtonView(
                IosLayoutMath.FormatUiScaleLabel(IosLayoutMath.DefaultIosUiScalePercent),
                IosHost.RequestCycleUiScale,
                ActionButtonStyle.TopStrip);
            _assistButton = new IosActionButtonView("辅", () => IosHost.RequestOpen(4), ActionButtonStyle.TopStrip);
            _companionButton = new IosActionButtonView("宠", () => IosHost.RequestOpen(9), ActionButtonStyle.TopStrip);
            _storeButton = new IosActionButtonView("商", () => IosHost.RequestOpen(6), ActionButtonStyle.TopStrip);
            _dMenuButton = new IosActionButtonView("D", () => IosHost.RequestOpen(10), ActionButtonStyle.TopStrip);
            _mapButton = new IosActionButtonView("图", () => IosHost.RequestOpen(5), ActionButtonStyle.TopStrip);
            _menuButton = new IosActionButtonView("≡", () => IosHost.RequestOpen(3), ActionButtonStyle.TopStrip);

            _status = new IosStatusBarView();

            AddSubview(_railToggleButton);
            foreach (IosActionButtonView tab in _railTabs)
                AddSubview(tab);

            AddSubview(_runJoystick);
            AddSubview(_walkJoystick);
            AddSubview(_status);

            AddSubview(_attackButton);
            AddSubview(_cycleTargetButton);
            AddSubview(_pickUpButton);
            AddSubview(_autoButton);
            AddSubview(_mountButton);
            foreach (IosActionButtonView skill in _skillButtons)
                AddSubview(skill);

            AddSubview(_characterButton);
            AddSubview(_inventoryButton);
            AddSubview(_magicButton);
            AddSubview(_chatButton);
            AddSubview(_rankingButton);
            AddSubview(_settingsButton);

            AddSubview(_scaleButton);
            AddSubview(_assistButton);
            AddSubview(_companionButton);
            AddSubview(_storeButton);
            AddSubview(_dMenuButton);
            AddSubview(_mapButton);
            AddSubview(_menuButton);
        }

        private static IosActionButtonView CreateSkillButton(string title, int slot)
        {
            IosActionButtonView button = new IosActionButtonView(title, () => IosHost.RequestSpell(slot), ActionButtonStyle.Skill);
            UILongPressGestureRecognizer longPress = new UILongPressGestureRecognizer(gr =>
            {
                if (gr.State != UIGestureRecognizerState.Began)
                    return;

                button.SuppressNextTap();
                IosHost.RequestSkillPicker(slot);
            })
            {
                MinimumPressDuration = 0.45D,
                CancelsTouchesInView = false,
            };
            button.AddGestureRecognizer(longPress);
            return button;
        }

        private void ToggleRail()
        {
            _railCollapsed = !_railCollapsed;
            foreach (IosActionButtonView tab in _railTabs)
                tab.Hidden = _railCollapsed;
            _railToggleButton.SetActive(_railCollapsed);
        }

        private void ToggleAutoAttack()
        {
            bool active = IosHost.ToggleAutoAttack();
            _autoButton.SetActive(active);
        }

        public void SetAutoAttackActive(bool active)
        {
            _autoButton?.SetActive(active);
        }

        public void UpdateSkillLabels(string[] labels)
        {
            if (labels == null)
                return;

            for (int i = 0; i < _skillButtons.Length && i < labels.Length; i++)
                _skillButtons[i].SetTitle(labels[i]);
        }

        public void UpdateScaleLabel(string label)
        {
            _scaleButton?.SetTitle(string.IsNullOrEmpty(label) ? "1.75x" : label);
        }

        public void UpdateStatus(string name, int level, int hp, int hpMax, int mp, int mpMax)
        {
            _status.SetStatus(name, level, hp, hpMax, mp, mpMax);
        }

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();

            float width = (float)Bounds.Width;
            float height = (float)Bounds.Height;
            float safeTop = (float)SafeAreaInsets.Top;
            float safeLeft = (float)SafeAreaInsets.Left;
            float safeRight = (float)SafeAreaInsets.Right;
            float safeBottom = (float)SafeAreaInsets.Bottom;

            float right = width - safeRight - 8F;
            float bottom = height - safeBottom - 8F;

            // Left collapsible rail
            float railX = safeLeft + 8F;
            float railToggleSize = 34F;
            float railTop = safeTop + 56F;
            _railToggleButton.Frame = new CGRect(railX, railTop, railToggleSize, railToggleSize);

            float tabW = 32F;
            float tabH = 40F;
            float tabGap = 5F;
            float tabY = railTop + railToggleSize + 6F;
            for (int i = 0; i < _railTabs.Length; i++)
                _railTabs[i].Frame = new CGRect(railX + 1F, tabY + i * (tabH + tabGap), tabW, tabH);

            // Dual frosted pearl joysticks
            float walkSize = 74F;
            float runSize = 116F;
            float joyX = safeLeft + 52F;
            float walkY = bottom - walkSize;
            float runY = walkY - 8F - runSize;
            _walkJoystick.Frame = new CGRect(joyX, walkY, walkSize, walkSize);
            _runJoystick.Frame = new CGRect(joyX, runY, runSize, runSize);

            // Bottom-right cluster anchors: hug the corner more tightly while staying clear
            // of the landscape notch (~30pt) and curved corner bevel.
            float brRight = width - MathF.Max(8F, safeRight - 10F);
            float brBottom = height - MathF.Max(8F, safeBottom * 0.45F);

            // Bottom-right primary attack + right-edge helpers
            float atkSize = 50F;
            float atkCx = brRight - 46F;
            float atkCy = brBottom - 36F;
            _attackButton.Frame = CenteredRect(atkCx, atkCy, atkSize);
            _cycleTargetButton.Frame = CenteredRect(brRight - 13F, atkCy - 32F, 26F);
            _pickUpButton.Frame = CenteredRect(brRight - 13F, brBottom - 13F, 26F);

            // Inner skill arc (技1..技4)
            float[] innerAngles = { 174F, 206F, 238F, 272F };
            float innerR = 66F;
            float innerSize = 34F;
            for (int i = 0; i < 4; i++)
            {
                double rad = innerAngles[i] * Math.PI / 180D;
                float cx = atkCx + innerR * (float)Math.Cos(rad);
                float cy = atkCy + innerR * (float)Math.Sin(rad);
                _skillButtons[i].Frame = CenteredRect(cx, cy, innerSize);
            }

            // Outer skill arc (技5..技8)
            float[] outerAngles = { 174F, 206F, 238F, 272F };
            float outerR = 104F;
            float outerSize = 32F;
            for (int i = 0; i < 4; i++)
            {
                double rad = outerAngles[i] * Math.PI / 180D;
                float cx = atkCx + outerR * (float)Math.Cos(rad);
                float cy = atkCy + outerR * (float)Math.Sin(rad);
                _skillButtons[i + 4].Frame = CenteredRect(cx, cy, outerSize);
            }

            // 2x3 circular function cluster tucked immediately left of 技5
            float fnSize = 30F;
            float fnGap = 5F;
            float skill5Left = (float)_skillButtons[4].Frame.X;
            float fnCol2 = skill5Left - 6F - fnSize;
            float fnCol1 = fnCol2 - fnGap - fnSize;
            float fnCol0 = fnCol1 - fnGap - fnSize;
            float fnRowBot = brBottom - fnSize;
            float fnRowTop = fnRowBot - fnGap - fnSize;

            _characterButton.Frame = new CGRect(fnCol0, fnRowTop, fnSize, fnSize);
            _inventoryButton.Frame = new CGRect(fnCol1, fnRowTop, fnSize, fnSize);
            _magicButton.Frame = new CGRect(fnCol2, fnRowTop, fnSize, fnSize);
            _chatButton.Frame = new CGRect(fnCol0, fnRowBot, fnSize, fnSize);
            _rankingButton.Frame = new CGRect(fnCol1, fnRowBot, fnSize, fnSize);
            _settingsButton.Frame = new CGRect(fnCol2, fnRowBot, fnSize, fnSize);

            // 自动 / 骑马 vertical pair stacked cleanly above the rightmost column of the 2x3 cluster
            float pairSize = 30F;
            float pairGap = 5F;
            float mountY = fnRowTop - pairGap - pairSize;
            float autoY = mountY - pairGap - pairSize;
            _mountButton.Frame = new CGRect(fnCol2, mountY, pairSize, pairSize);
            _autoButton.Frame = new CGRect(fnCol2, autoY, pairSize, pairSize);

            // Compact bottom-center status bar between walk joystick and 2x3 cluster
            float statusLeft = joyX + walkSize + 14F;
            float maxStatusW = Math.Max(130F, fnCol0 - 10F - statusLeft);
            float statusWidth = Math.Min(190F, maxStatusW);
            float statusX = statusLeft + Math.Max(0F, (maxStatusW - statusWidth) / 2F);
            _status.Frame = new CGRect(statusX, bottom - 36F, statusWidth, 36F);

            // Compact top shortcut strip kept clear of the MiniMap corner
            float miniSize = 36F;
            float miniGap = 5F;
            float topY = safeTop + 6F;
            float stripRight = Math.Max(safeLeft + 260F, right - 140F);
            IosActionButtonView[] topStrip = { _scaleButton, _assistButton, _companionButton, _storeButton, _dMenuButton, _mapButton, _menuButton };
            for (int i = 0; i < topStrip.Length; i++)
            {
                float x = stripRight - (topStrip.Length - i) * miniSize - (topStrip.Length - 1 - i) * miniGap;
                topStrip[i].Frame = new CGRect(x, topY, miniSize, miniSize);
            }
        }

        private static CGRect CenteredRect(float cx, float cy, float size)
            => new CGRect(cx - size / 2F, cy - size / 2F, size, size);

        public override bool PointInside(CGPoint point, UIEvent uievent)
        {
            if (Hit(_railToggleButton, point) ||
                Hit(_runJoystick, point) ||
                Hit(_walkJoystick, point) ||
                Hit(_status, point) ||
                Hit(_attackButton, point) ||
                Hit(_cycleTargetButton, point) ||
                Hit(_pickUpButton, point) ||
                Hit(_autoButton, point) ||
                Hit(_mountButton, point) ||
                Hit(_characterButton, point) ||
                Hit(_inventoryButton, point) ||
                Hit(_magicButton, point) ||
                Hit(_chatButton, point) ||
                Hit(_rankingButton, point) ||
                Hit(_settingsButton, point) ||
                Hit(_scaleButton, point) ||
                Hit(_assistButton, point) ||
                Hit(_companionButton, point) ||
                Hit(_storeButton, point) ||
                Hit(_dMenuButton, point) ||
                Hit(_mapButton, point) ||
                Hit(_menuButton, point))
                return true;

            foreach (IosActionButtonView tab in _railTabs)
            {
                if (Hit(tab, point))
                    return true;
            }

            foreach (IosActionButtonView skill in _skillButtons)
            {
                if (Hit(skill, point))
                    return true;
            }

            return false;
        }

        private static bool Hit(UIView view, CGPoint point)
            => view != null && !view.Hidden && view.Frame.Contains(point);
    }

    public sealed class IosVirtualJoystickView : UIView
    {
        private static readonly int[] SectorToDirection = { 2, 3, 4, 5, 6, 7, 0, 1 };
        private const float DeadZone = 0.18F;

        private readonly int _sourceId;
        private readonly bool _forceRun;
        private readonly UIView _baseDisk;
        private readonly UIView _knob;
        private readonly UILabel _knobLabel;
        private UITouch _activeTouch;
        private int _direction = -1;
        private bool _running;

        public Action<int> DirectionChanged { get; set; }
        public Action<bool> RunChanged { get; set; }

        public IosVirtualJoystickView(int sourceId, string label, bool forceRun)
            : base(CGRect.Empty)
        {
            _sourceId = sourceId;
            _forceRun = forceRun;

            BackgroundColor = UIColor.Clear;
            UserInteractionEnabled = true;
            MultipleTouchEnabled = false;

            // Frosted pearl translucent pad
            _baseDisk = new UIView(CGRect.Empty)
            {
                BackgroundColor = UIColor.FromRGBA(248, 244, 232, 78),
                UserInteractionEnabled = false,
            };
            _baseDisk.Layer.BorderWidth = 1.5F;
            _baseDisk.Layer.BorderColor = UIColor.FromRGBA(255, 252, 240, 145).CGColor;

            // Dark bronze-gold knob with Chinese caption
            _knob = new UIView(CGRect.Empty)
            {
                BackgroundColor = UIColor.FromRGBA(42, 32, 20, 225),
                UserInteractionEnabled = false,
            };
            _knob.Layer.BorderWidth = 1.5F;
            _knob.Layer.BorderColor = UIColor.FromRGBA(218, 178, 92, 230).CGColor;
            _knob.Layer.ShadowColor = UIColor.Black.CGColor;
            _knob.Layer.ShadowOpacity = 0.45F;
            _knob.Layer.ShadowRadius = 3F;
            _knob.Layer.ShadowOffset = new CGSize(0, 1);

            _knobLabel = new UILabel
            {
                Text = label ?? string.Empty,
                TextColor = UIColor.FromRGBA(248, 236, 202, 255),
                Font = UIFont.BoldSystemFontOfSize(forceRun ? 11F : 9.5F),
                TextAlignment = UITextAlignment.Center,
                AdjustsFontSizeToFitWidth = true,
                MinimumScaleFactor = 0.7F,
                UserInteractionEnabled = false,
            };
            _knob.AddSubview(_knobLabel);

            AddSubview(_baseDisk);
            AddSubview(_knob);
        }

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();
            _baseDisk.Frame = Bounds;
            _baseDisk.Layer.CornerRadius = MathF.Min((float)Bounds.Width, (float)Bounds.Height) / 2F;
            ResetKnob();
        }

        public override void TouchesBegan(NSSet touches, UIEvent evt)
        {
            base.TouchesBegan(touches, evt);
            if (_activeTouch != null)
                return;

            UITouch touch = touches.AnyObject as UITouch;
            if (touch == null)
                return;

            _activeTouch = touch;
            UpdateFromTouch(touch);
        }

        public override void TouchesMoved(NSSet touches, UIEvent evt)
        {
            base.TouchesMoved(touches, evt);
            if (_activeTouch == null)
                return;

            UITouch touch = touches.AnyObject as UITouch;
            if (touch == null || !ReferenceEquals(touch, _activeTouch))
                return;

            UpdateFromTouch(touch);
        }

        public override void TouchesEnded(NSSet touches, UIEvent evt)
        {
            base.TouchesEnded(touches, evt);
            if (_activeTouch != null && ReferenceEquals(touches.AnyObject, _activeTouch))
                Release();
        }

        public override void TouchesCancelled(NSSet touches, UIEvent evt)
        {
            base.TouchesCancelled(touches, evt);
            Release();
        }

        private void UpdateFromTouch(UITouch touch)
        {
            CGPoint point = touch.LocationInView(this);
            float centerX = (float)Bounds.Width / 2F;
            float centerY = (float)Bounds.Height / 2F;
            float radius = Math.Min(centerX, centerY);
            float knobSize = _forceRun ? 46F : 36F;
            float dx = (float)point.X - centerX;
            float dy = (float)point.Y - centerY;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            float max = MathF.Max(1F, radius - knobSize / 2F - 2F);

            if (distance > max && distance > 0F)
            {
                dx = dx / distance * max;
                dy = dy / distance * max;
                distance = max;
            }

            PositionKnob(dx, dy);

            int next = -1;
            if (distance >= radius * DeadZone)
            {
                double angle = Math.Atan2(dy, dx) * 180D / Math.PI;
                int sector = (int)Math.Round(angle / 45D);
                sector = ((sector % 8) + 8) % 8;
                next = SectorToDirection[sector];
            }

            bool run = next >= 0 && _forceRun;
            if (next != _direction || run != _running)
            {
                _direction = next;
                _running = run;
                IosHost.SetMoveInput(_sourceId, next, run);
                DirectionChanged?.Invoke(next);
                RunChanged?.Invoke(run);
            }
        }

        private void PositionKnob(float dx, float dy)
        {
            float knobSize = _forceRun ? 46F : 36F;
            float centerX = (float)Bounds.Width / 2F + dx;
            float centerY = (float)Bounds.Height / 2F + dy;
            _knob.Frame = new CGRect(centerX - knobSize / 2F, centerY - knobSize / 2F, knobSize, knobSize);
            _knob.Layer.CornerRadius = knobSize / 2F;
            _knobLabel.Frame = _knob.Bounds.Inset(2, 2);
        }

        private void ResetKnob()
        {
            PositionKnob(0F, 0F);
        }

        private void Release()
        {
            _activeTouch = null;
            ResetKnob();

            if (_direction != -1 || _running)
            {
                _direction = -1;
                _running = false;
                IosHost.SetMoveInput(_sourceId, -1, false);
                DirectionChanged?.Invoke(-1);
                RunChanged?.Invoke(false);
            }
        }
    }

    internal sealed class IosActionButtonView : UIView
    {
        private readonly ActionButtonStyle _style;
        private readonly CAGradientLayer _gradient;
        private readonly UILabel _label;
        private readonly Action _onActivated;
        private bool _suppressNextTap;
        private bool _active;

        public IosActionButtonView(string title, Action onActivated, ActionButtonStyle style = ActionButtonStyle.Default)
            : base(CGRect.Empty)
        {
            _style = style;
            _onActivated = onActivated;
            UserInteractionEnabled = true;

            _gradient = new CAGradientLayer
            {
                StartPoint = new CGPoint(0.5, 0.0),
                EndPoint = new CGPoint(0.5, 1.0),
            };
            Layer.InsertSublayer(_gradient, 0);

            Layer.ShadowColor = UIColor.Black.CGColor;
            Layer.ShadowOpacity = 0.45F;
            Layer.ShadowRadius = style == ActionButtonStyle.PrimaryAttack ? 4F : 2.5F;
            Layer.ShadowOffset = new CGSize(0, 1.5F);

            float fontSize = style switch
            {
                ActionButtonStyle.PrimaryAttack => 19F,
                ActionButtonStyle.Skill => 10F,
                ActionButtonStyle.MiniHelper => 8.5F,
                ActionButtonStyle.RailTab => 11F,
                ActionButtonStyle.RailToggle => 15F,
                ActionButtonStyle.TopStrip => 11F,
                _ => 9.5F,
            };

            _label = new UILabel
            {
                Text = title ?? string.Empty,
                TextColor = style == ActionButtonStyle.PrimaryAttack
                    ? UIColor.FromRGBA(255, 236, 178, 255)
                    : UIColor.FromRGBA(246, 232, 198, 255),
                Font = UIFont.BoldSystemFontOfSize(fontSize),
                TextAlignment = UITextAlignment.Center,
                Lines = style == ActionButtonStyle.RailTab ? 2 : 1,
                AdjustsFontSizeToFitWidth = true,
                MinimumScaleFactor = 0.65F,
                UserInteractionEnabled = false,
            };
            AddSubview(_label);

            ApplyStylePalette();
        }

        private void ApplyStylePalette()
        {
            UIColor top;
            UIColor bottom;
            UIColor border;
            float borderWidth;

            if (_active)
            {
                top = UIColor.FromRGBA(146, 46, 30, 230);
                bottom = UIColor.FromRGBA(82, 20, 14, 235);
                border = UIColor.FromRGBA(255, 128, 80, 250);
                borderWidth = 2F;
            }
            else
            {
                switch (_style)
                {
                    case ActionButtonStyle.PrimaryAttack:
                        top = UIColor.FromRGBA(78, 56, 32, 235);
                        bottom = UIColor.FromRGBA(30, 22, 14, 240);
                        border = UIColor.FromRGBA(232, 184, 84, 248);
                        borderWidth = 2F;
                        break;
                    case ActionButtonStyle.Skill:
                        top = UIColor.FromRGBA(56, 42, 26, 225);
                        bottom = UIColor.FromRGBA(24, 18, 12, 232);
                        border = UIColor.FromRGBA(224, 172, 72, 242);
                        borderWidth = 1.5F;
                        break;
                    case ActionButtonStyle.AccentAuto:
                        top = UIColor.FromRGBA(34, 68, 76, 228);
                        bottom = UIColor.FromRGBA(16, 36, 42, 235);
                        border = UIColor.FromRGBA(120, 208, 212, 225);
                        borderWidth = 1.5F;
                        break;
                    case ActionButtonStyle.AccentMount:
                        top = UIColor.FromRGBA(82, 52, 28, 228);
                        bottom = UIColor.FromRGBA(42, 26, 14, 235);
                        border = UIColor.FromRGBA(218, 168, 86, 225);
                        borderWidth = 1.5F;
                        break;
                    case ActionButtonStyle.RailToggle:
                        top = UIColor.FromRGBA(48, 88, 58, 228);
                        bottom = UIColor.FromRGBA(22, 46, 28, 235);
                        border = UIColor.FromRGBA(198, 174, 108, 225);
                        borderWidth = 1.5F;
                        break;
                    case ActionButtonStyle.RailTab:
                        top = UIColor.FromRGBA(52, 46, 34, 222);
                        bottom = UIColor.FromRGBA(26, 22, 16, 230);
                        border = UIColor.FromRGBA(194, 166, 98, 215);
                        borderWidth = 1.25F;
                        break;
                    case ActionButtonStyle.MiniHelper:
                        top = UIColor.FromRGBA(54, 42, 28, 220);
                        bottom = UIColor.FromRGBA(24, 18, 12, 228);
                        border = UIColor.FromRGBA(208, 168, 92, 215);
                        borderWidth = 1.25F;
                        break;
                    case ActionButtonStyle.TopStrip:
                        top = UIColor.FromRGBA(44, 36, 24, 212);
                        bottom = UIColor.FromRGBA(22, 18, 12, 220);
                        border = UIColor.FromRGBA(204, 168, 96, 210);
                        borderWidth = 1.25F;
                        break;
                    default:
                        top = UIColor.FromRGBA(58, 46, 30, 222);
                        bottom = UIColor.FromRGBA(26, 20, 14, 230);
                        border = UIColor.FromRGBA(210, 175, 100, 225);
                        borderWidth = 1.5F;
                        break;
                }
            }

            _gradient.Colors = new[] { top.CGColor, bottom.CGColor };
            Layer.BorderColor = border.CGColor;
            Layer.BorderWidth = borderWidth;
        }

        public void SetTitle(string title)
        {
            _label.Text = title ?? string.Empty;
        }

        public void SuppressNextTap()
        {
            _suppressNextTap = true;
        }

        public void SetActive(bool active)
        {
            if (_active == active)
                return;

            _active = active;
            ApplyStylePalette();
        }

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();
            float radius = _style == ActionButtonStyle.RailTab
                ? 6F
                : MathF.Min((float)Bounds.Width, (float)Bounds.Height) / 2F;
            Layer.CornerRadius = radius;
            _gradient.Frame = Bounds;
            _gradient.CornerRadius = radius;
            _label.Frame = Bounds.Inset(2, 2);
        }

        public override void TouchesEnded(NSSet touches, UIEvent evt)
        {
            base.TouchesEnded(touches, evt);
            if (_suppressNextTap)
            {
                _suppressNextTap = false;
                return;
            }
            try
            {
                _onActivated?.Invoke();
            }
            catch (Exception e)
            {
                IosLog.Exception("HUD action failed", e);
            }
        }

        public override void TouchesCancelled(NSSet touches, UIEvent evt)
        {
            base.TouchesCancelled(touches, evt);
            _suppressNextTap = false;
        }
    }

    public sealed class IosStatusBarView : UIView
    {
        private readonly UILabel _name;
        private readonly UILabel _hpText;
        private readonly UILabel _mpText;
        private readonly UIView _hpBack;
        private readonly UIView _hpFill;
        private readonly UIView _mpBack;
        private readonly UIView _mpFill;
        private float _hpRatio;
        private float _mpRatio;

        public IosStatusBarView()
            : base(CGRect.Empty)
        {
            BackgroundColor = UIColor.FromRGBA(18, 15, 12, 200);
            Layer.CornerRadius = 8F;
            Layer.BorderWidth = 1F;
            Layer.BorderColor = UIColor.FromRGBA(198, 166, 98, 190).CGColor;
            UserInteractionEnabled = false;

            _name = new UILabel
            {
                Text = "Zircon",
                TextColor = UIColor.FromRGBA(246, 232, 196, 255),
                Font = UIFont.BoldSystemFontOfSize(10.5F),
            };
            _hpText = new UILabel
            {
                Text = "HP 0/0",
                TextColor = UIColor.FromRGBA(255, 224, 220, 255),
                Font = UIFont.SystemFontOfSize(8.5F),
                TextAlignment = UITextAlignment.Right,
            };
            _mpText = new UILabel
            {
                Text = "MP 0/0",
                TextColor = UIColor.FromRGBA(220, 234, 255, 255),
                Font = UIFont.SystemFontOfSize(8.5F),
                TextAlignment = UITextAlignment.Right,
            };

            _hpBack = new UIView { BackgroundColor = UIColor.FromRGBA(56, 18, 18, 210) };
            _hpBack.Layer.CornerRadius = 2.5F;
            _hpFill = new UIView { BackgroundColor = UIColor.FromRGBA(196, 46, 42, 245) };
            _hpFill.Layer.CornerRadius = 2.5F;
            _mpBack = new UIView { BackgroundColor = UIColor.FromRGBA(18, 34, 68, 210) };
            _mpBack.Layer.CornerRadius = 2.5F;
            _mpFill = new UIView { BackgroundColor = UIColor.FromRGBA(46, 108, 212, 245) };
            _mpFill.Layer.CornerRadius = 2.5F;

            AddSubview(_hpBack);
            AddSubview(_hpFill);
            AddSubview(_mpBack);
            AddSubview(_mpFill);
            AddSubview(_name);
            AddSubview(_hpText);
            AddSubview(_mpText);
        }

        public void SetStatus(string name, int level, int hp, int hpMax, int mp, int mpMax)
        {
            _name.Text = (name ?? string.Empty) + "  Lv." + level;
            _hpText.Text = "HP " + Math.Max(0, hp) + "/" + Math.Max(0, hpMax);
            _mpText.Text = "MP " + Math.Max(0, mp) + "/" + Math.Max(0, mpMax);
            _hpRatio = hpMax > 0 ? Math.Max(0F, Math.Min(1F, hp / (float)hpMax)) : 0F;
            _mpRatio = mpMax > 0 ? Math.Max(0F, Math.Min(1F, mp / (float)mpMax)) : 0F;
            SetNeedsLayout();
        }

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();

            float width = (float)Bounds.Width;
            _name.Frame = new CGRect(6F, 2F, Math.Max(10F, width - 86F), 14F);
            _hpText.Frame = new CGRect(width - 80F, 2F, 74F, 14F);
            _mpText.Frame = new CGRect(width - 80F, 18F, 74F, 14F);

            float barX = 6F;
            float barWidth = Math.Max(8F, width - 88F);
            _hpBack.Frame = new CGRect(barX, 19F, barWidth, 5.5F);
            _hpFill.Frame = new CGRect(barX, 19F, barWidth * _hpRatio, 5.5F);
            _mpBack.Frame = new CGRect(barX, 27F, barWidth, 5.5F);
            _mpFill.Frame = new CGRect(barX, 27F, barWidth * _mpRatio, 5.5F);
        }
    }
}
