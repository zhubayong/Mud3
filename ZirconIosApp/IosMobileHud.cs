using CoreGraphics;
using Foundation;
using System;
using UIKit;

namespace ZirconIosApp
{
    /// <summary>
    /// Native UIKit HUD. The root only hit-tests its own controls; empty screen
    /// areas fall through to the Metal surface so the single-finger mouse bridge
    /// keeps working.
    /// </summary>
    public sealed class IosMobileHud : UIView
    {
        private readonly IosVirtualJoystickView _joystick;
        private readonly IosActionButtonView _attackButton;
        private readonly IosActionButtonView _inventoryButton;
        private readonly IosActionButtonView _scaleButton;
        private readonly IosActionButtonView _characterButton;
        private readonly IosActionButtonView _companionButton;
        private readonly IosActionButtonView _menuButton;
        private readonly IosActionButtonView _assistButton;
        private readonly IosActionButtonView _magicButton;
        private readonly IosActionButtonView _dMenuButton;
        private readonly IosActionButtonView _mapButton;
        private readonly IosActionButtonView _chatButton;
        private readonly IosActionButtonView _storeButton;
        private readonly IosActionButtonView[] _skillButtons;
        private readonly IosStatusBarView _status;

        public IosMobileHud()
        {
            BackgroundColor = UIColor.Clear;
            UserInteractionEnabled = true;
            MultipleTouchEnabled = true;
            Hidden = true;

            _joystick = new IosVirtualJoystickView();
            _attackButton = new IosActionButtonView("攻", ToggleAutoAttack);
            _inventoryButton = new IosActionButtonView("包", () => IosHost.RequestOpen(1));
            _scaleButton = new IosActionButtonView(
                IosLayoutMath.FormatUiScaleLabel(IosLayoutMath.DefaultIosUiScalePercent),
                IosHost.RequestCycleUiScale);
            _characterButton = new IosActionButtonView("人", () => IosHost.RequestOpen(2));
            _companionButton = new IosActionButtonView("宠", () => IosHost.RequestOpen(9));
            _menuButton = new IosActionButtonView("≡", () => IosHost.RequestOpen(3));
            _assistButton = new IosActionButtonView("辅", () => IosHost.RequestOpen(4));
            _magicButton = new IosActionButtonView("技", () => IosHost.RequestOpen(11));
            _dMenuButton = new IosActionButtonView("D", () => IosHost.RequestOpen(10));
            _mapButton = new IosActionButtonView("图", () => IosHost.RequestOpen(5));
            _storeButton = new IosActionButtonView("商", () => IosHost.RequestOpen(6));
            _chatButton = new IosActionButtonView("聊", () => IosHost.RequestOpen(8));

            _skillButtons = new[]
            {
                CreateSkillButton("技1", 1),
                CreateSkillButton("技2", 2),
                CreateSkillButton("技3", 3),
                CreateSkillButton("技4", 4),
            };

            _status = new IosStatusBarView();

            AddSubview(_joystick);
            AddSubview(_status);
            AddSubview(_attackButton);
            AddSubview(_inventoryButton);
            AddSubview(_scaleButton);
            AddSubview(_characterButton);
            AddSubview(_companionButton);
            AddSubview(_menuButton);
            AddSubview(_assistButton);
            AddSubview(_magicButton);
            AddSubview(_dMenuButton);
            AddSubview(_mapButton);
            AddSubview(_chatButton);
            AddSubview(_storeButton);
            foreach (IosActionButtonView skill in _skillButtons)
                AddSubview(skill);
        }

        private static IosActionButtonView CreateSkillButton(string title, int slot)
        {
            IosActionButtonView button = new IosActionButtonView(title, () => IosHost.RequestSpell(slot));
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

        private void ToggleAutoAttack()
        {
            bool active = IosHost.ToggleAutoAttack();
            _attackButton.SetActive(active);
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

            float joystickSize = 156F;
            _joystick.Frame = new CGRect(
                safeLeft + 16F,
                height - safeBottom - 14F - joystickSize,
                joystickSize,
                joystickSize);

            float statusWidth = Math.Min(240F, Math.Max(160F, width - 2F * (joystickSize + 36F)));
            _status.Frame = new CGRect(
                (width - statusWidth) / 2F,
                height - safeBottom - 44F,
                statusWidth,
                38F);

            float actionSize = 54F;
            float gap = 8F;
            float right = width - safeRight - 12F;
            float bottom = height - safeBottom - 12F;

            _skillButtons[3].Frame = new CGRect(right - actionSize, bottom - actionSize, actionSize, actionSize);
            _skillButtons[2].Frame = new CGRect(right - 2F * actionSize - gap, bottom - actionSize, actionSize, actionSize);
            _skillButtons[1].Frame = new CGRect(right - actionSize, bottom - 2F * actionSize - gap, actionSize, actionSize);
            _skillButtons[0].Frame = new CGRect(right - 2F * actionSize - gap, bottom - 2F * actionSize - gap, actionSize, actionSize);

            _attackButton.Frame = new CGRect(right - actionSize, bottom - 3F * actionSize - 2F * gap, actionSize, actionSize);
            _inventoryButton.Frame = new CGRect(right - 2F * actionSize - gap, bottom - 3F * actionSize - 2F * gap, actionSize, actionSize);

            // Horizontal shortcut strip at the top edge, kept clear of the MiniMap corner.
            float miniSize = 36F;
            float miniGap = 5F;
            float topY = safeTop + 6F;
            float stripRight = Math.Max(safeLeft + 290F, right - 140F);
            IosActionButtonView[] topStrip = { _scaleButton, _characterButton, _companionButton, _storeButton, _dMenuButton, _mapButton, _menuButton };
            for (int i = 0; i < topStrip.Length; i++)
            {
                float x = stripRight - (topStrip.Length - i) * miniSize - (topStrip.Length - 1 - i) * miniGap;
                topStrip[i].Frame = new CGRect(x, topY, miniSize, miniSize);
            }

            // Left column above the joystick.
            float leftBtn = 42F;
            float leftX = safeLeft + 16F;
            float chatY = height - safeBottom - joystickSize - 14F - leftBtn - 8F;
            _chatButton.Frame = new CGRect(leftX, chatY, leftBtn, leftBtn);
            _assistButton.Frame = new CGRect(leftX, chatY - leftBtn - 8F, leftBtn, leftBtn);
            _magicButton.Frame = new CGRect(leftX, chatY - 2F * (leftBtn + 8F), leftBtn, leftBtn);
        }

        public override bool PointInside(CGPoint point, UIEvent uievent)
        {
            if (_joystick.Frame.Contains(point) ||
                _status.Frame.Contains(point) ||
                _attackButton.Frame.Contains(point) ||
                _inventoryButton.Frame.Contains(point) ||
                _scaleButton.Frame.Contains(point) ||
                _characterButton.Frame.Contains(point) ||
                _companionButton.Frame.Contains(point) ||
                _menuButton.Frame.Contains(point) ||
                _assistButton.Frame.Contains(point) ||
                _magicButton.Frame.Contains(point) ||
                _dMenuButton.Frame.Contains(point) ||
                _mapButton.Frame.Contains(point) ||
                _chatButton.Frame.Contains(point) ||
                _storeButton.Frame.Contains(point))
                return true;

            foreach (IosActionButtonView skill in _skillButtons)
            {
                if (skill.Frame.Contains(point))
                    return true;
            }

            return false;
        }
    }

    public sealed class IosVirtualJoystickView : UIView
    {
        private static readonly int[] SectorToDirection = { 2, 3, 4, 5, 6, 7, 0, 1 };
        private const float DeadZone = 0.18F;
        private const float RunZone = 0.78F;

        private readonly UIView _baseDisk;
        private readonly UIView _knob;
        private UITouch _activeTouch;
        private int _direction = -1;
        private bool _running;

        public Action<int> DirectionChanged { get; set; }
        public Action<bool> RunChanged { get; set; }

        public IosVirtualJoystickView()
            : base(CGRect.Empty)
        {
            BackgroundColor = UIColor.Clear;
            UserInteractionEnabled = true;
            MultipleTouchEnabled = false;

            _baseDisk = new UIView(CGRect.Empty)
            {
                BackgroundColor = UIColor.FromRGBA(0, 0, 0, 90),
                UserInteractionEnabled = false,
            };
            _baseDisk.Layer.CornerRadius = 82F;
            _baseDisk.Layer.BorderWidth = 2F;
            _baseDisk.Layer.BorderColor = UIColor.FromRGBA(200, 165, 90, 170).CGColor;

            _knob = new UIView(CGRect.Empty)
            {
                BackgroundColor = UIColor.FromRGBA(235, 225, 200, 150),
                UserInteractionEnabled = false,
            };
            _knob.Layer.CornerRadius = 28F;
            _knob.Layer.BorderWidth = 2F;
            _knob.Layer.BorderColor = UIColor.FromRGBA(120, 95, 55, 220).CGColor;

            AddSubview(_baseDisk);
            AddSubview(_knob);
        }

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();
            _baseDisk.Frame = Bounds;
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
            float dx = (float)point.X - centerX;
            float dy = (float)point.Y - centerY;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            float max = MathF.Max(1F, radius - 12F);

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

            if (next != _direction)
            {
                _direction = next;
                IosHost.SetMoveDirection(next);
                DirectionChanged?.Invoke(next);
            }

            bool run = next >= 0 && distance >= max * RunZone;
            if (run != _running)
            {
                _running = run;
                IosHost.SetMoveRunning(run);
                RunChanged?.Invoke(run);
            }
        }

        private void PositionKnob(float dx, float dy)
        {
            float knobSize = 56F;
            float centerX = (float)Bounds.Width / 2F + dx;
            float centerY = (float)Bounds.Height / 2F + dy;
            _knob.Frame = new CGRect(centerX - knobSize / 2F, centerY - knobSize / 2F, knobSize, knobSize);
        }

        private void ResetKnob()
        {
            PositionKnob(0F, 0F);
        }

        private void Release()
        {
            _activeTouch = null;
            ResetKnob();

            if (_direction != -1)
            {
                _direction = -1;
                IosHost.SetMoveDirection(-1);
                DirectionChanged?.Invoke(-1);
            }

            if (_running)
            {
                _running = false;
                IosHost.SetMoveRunning(false);
                RunChanged?.Invoke(false);
            }
        }
    }

    public sealed class IosActionButtonView : UIView
    {
        private readonly UILabel _label;
        private readonly Action _onActivated;
        private bool _suppressNextTap;

        public IosActionButtonView(string title, Action onActivated)
            : base(CGRect.Empty)
        {
            _onActivated = onActivated;
            BackgroundColor = UIColor.FromRGBA(46, 36, 26, 170);
            Layer.CornerRadius = 27F;
            Layer.BorderWidth = 1.5F;
            Layer.BorderColor = UIColor.FromRGBA(210, 175, 100, 215).CGColor;
            UserInteractionEnabled = true;

            _label = new UILabel
            {
                Text = title ?? string.Empty,
                TextColor = UIColor.FromRGBA(242, 228, 192, 255),
                Font = UIFont.BoldSystemFontOfSize(14F),
                TextAlignment = UITextAlignment.Center,
                AdjustsFontSizeToFitWidth = true,
                MinimumScaleFactor = 0.65F,
                UserInteractionEnabled = false,
            };
            AddSubview(_label);
        }

        public void SetTitle(string title)
        {
            _label.Text = title ?? string.Empty;
        }

        public void SuppressNextTap()
        {
            _suppressNextTap = true;
        }

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();
            Layer.CornerRadius = MathF.Min((float)Bounds.Width, (float)Bounds.Height) / 2F;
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

        public void SetActive(bool active)
        {
            BackgroundColor = active
                ? UIColor.FromRGBA(120, 34, 24, 200)
                : UIColor.FromRGBA(46, 36, 26, 170);
            Layer.BorderColor = active
                ? UIColor.FromRGBA(245, 90, 60, 245).CGColor
                : UIColor.FromRGBA(210, 175, 100, 215).CGColor;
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
            BackgroundColor = UIColor.FromRGBA(12, 12, 12, 150);
            Layer.CornerRadius = 8F;
            UserInteractionEnabled = false;

            _name = new UILabel
            {
                Text = "Zircon",
                TextColor = UIColor.FromRGBA(242, 228, 192, 255),
                Font = UIFont.BoldSystemFontOfSize(11F),
            };
            _hpText = new UILabel
            {
                Text = "HP 0/0",
                TextColor = UIColor.FromRGBA(255, 220, 220, 255),
                Font = UIFont.SystemFontOfSize(9F),
                TextAlignment = UITextAlignment.Right,
            };
            _mpText = new UILabel
            {
                Text = "MP 0/0",
                TextColor = UIColor.FromRGBA(220, 232, 255, 255),
                Font = UIFont.SystemFontOfSize(9F),
                TextAlignment = UITextAlignment.Right,
            };

            _hpBack = new UIView { BackgroundColor = UIColor.FromRGBA(60, 20, 20, 190) };
            _hpFill = new UIView { BackgroundColor = UIColor.FromRGBA(186, 42, 42, 235) };
            _mpBack = new UIView { BackgroundColor = UIColor.FromRGBA(20, 36, 70, 190) };
            _mpFill = new UIView { BackgroundColor = UIColor.FromRGBA(42, 96, 198, 235) };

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
            float height = (float)Bounds.Height;
            _name.Frame = new CGRect(6F, 1F, width - 12F, 16F);
            _hpText.Frame = new CGRect(width - 92F, 1F, 86F, 16F);
            _mpText.Frame = new CGRect(width - 92F, 18F, 86F, 16F);

            float barX = 6F;
            float barWidth = Math.Max(8F, width - 100F);
            _hpBack.Frame = new CGRect(barX, 20F, barWidth, 6F);
            _hpFill.Frame = new CGRect(barX, 20F, barWidth * _hpRatio, 6F);
            _mpBack.Frame = new CGRect(barX, 28F, barWidth, 6F);
            _mpFill.Frame = new CGRect(barX, 28F, barWidth * _mpRatio, 6F);
        }
    }
}
