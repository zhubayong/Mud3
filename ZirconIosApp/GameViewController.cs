using CoreGraphics;
using Foundation;
using Shared.Rendering.SilkVulkan;
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using UIKit;

namespace ZirconIosApp
{
    /// <summary>
    /// Main view controller. Owns the CAMetalLayer view, the hidden text field that
    /// bridges the system keyboard into DXTextBox, and the native HUD.
    /// </summary>
    public sealed class GameViewController : UIViewController
    {
        private MetalSurfaceView _surface;
        private IosMobileHud _hud;
        private UIView _overlay;
        private UILabel _statusLabel;
        private UITextField _keyboardField;
        private NSObject _keyboardObserver;
        private NSObject _textObserver;
        private NFloat _keyboardHeight;
        private bool _started;

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();

            View.BackgroundColor = UIColor.Black;
            View.MultipleTouchEnabled = true;

            _surface = new MetalSurfaceView
            {
                Frame = View.Bounds,
                AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
            };
            View.AddSubview(_surface);

            _hud = new IosMobileHud
            {
                Frame = View.Bounds,
                AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
            };
            View.AddSubview(_hud);

            _overlay = new UIView(View.Bounds)
            {
                BackgroundColor = UIColor.FromRGBA(0, 0, 0, 200),
                AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
                UserInteractionEnabled = true,
            };
            _statusLabel = new UILabel(View.Bounds)
            {
                Text = "Zircon 正在启动...",
                TextColor = UIColor.White,
                Font = UIFont.SystemFontOfSize(18F),
                TextAlignment = UITextAlignment.Center,
                Lines = 0,
                AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
            };
            _overlay.AddSubview(_statusLabel);
            View.AddSubview(_overlay);

            _keyboardField = new UITextField
            {
                // UIKit refuses to make a hidden or off-screen view first responder,
                // so keep the bridge view technically visible and effectively invisible.
                Hidden = false,
                Alpha = 0.01F,
                Font = UIFont.SystemFontOfSize(1F),
                TextColor = UIColor.Clear,
                BackgroundColor = UIColor.Clear,
                UserInteractionEnabled = true,
                Text = string.Empty,
            };
            _keyboardField.ShouldReturn = field =>
            {
                IosHost.OnSoftKeyboardReturn();
                return true;
            };
            View.AddSubview(_keyboardField);

            _keyboardObserver = NSNotificationCenter.DefaultCenter.AddObserver(
                UIKeyboard.WillChangeFrameNotification,
                OnKeyboardFrameChanged);
            _textObserver = NSNotificationCenter.DefaultCenter.AddObserver(
                UITextField.TextFieldTextDidChangeNotification,
                OnKeyboardTextChanged);

            IosHost.KeyboardRequested = (show, text) =>
                UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
                    ApplyKeyboardRequest(show, text));

            IosHost.StatusChanged += OnStatusChanged;
            IosHost.GameStarted += OnGameStarted;
            IosHost.HudVisibilityChanged += OnHudVisibilityChanged;
            IosHost.HudStatusChanged += OnHudStatusChanged;
            IosHost.ExitRequestedUi += OnExitRequested;

            IosLog.Write("GameViewController loaded");
        }

        public override void ViewDidLayoutSubviews()
        {
            base.ViewDidLayoutSubviews();

            if (_surface != null)
                _surface.Frame = View.Bounds;
            if (_hud != null)
                _hud.Frame = View.Bounds;
            if (_overlay != null)
                _overlay.Frame = View.Bounds;
            if (_statusLabel != null)
                _statusLabel.Frame = _overlay.Bounds;
            if (_keyboardField != null)
                _keyboardField.Frame = new CGRect(0, 0, 1, 1);

            UpdateSurfaceMetrics();

            if (!_started && _surface != null && _surface.MetalLayerHandle != IntPtr.Zero)
            {
                _started = true;
                IosHost.Start();
            }
        }

        public override void ViewSafeAreaInsetsDidChange()
        {
            base.ViewSafeAreaInsetsDidChange();
            UpdateSurfaceMetrics();
        }

        private void UpdateSurfaceMetrics()
        {
            if (_surface == null || View == null)
                return;

            double scale = (double)UIScreen.MainScreen.NativeScale;
            if (scale <= 0)
                scale = 1D;

            float width = (float)View.Bounds.Width;
            float height = (float)View.Bounds.Height;
            if (width <= 0F || height <= 0F)
                return;

            int pixelWidth = IosLayoutMath.PointsToPixels(width, scale);
            int pixelHeight = IosLayoutMath.PointsToPixels(height, scale);
            if (pixelWidth <= 0 || pixelHeight <= 0)
                return;

            UIEdgeInsets insets = View.SafeAreaInsets;
            int safeTop = IosLayoutMath.PointsToPixels((double)insets.Top, scale);
            int safeLeft = IosLayoutMath.PointsToPixels((double)insets.Left, scale);
            int safeRight = IosLayoutMath.PointsToPixels((double)insets.Right, scale);
            int safeBottom = IosLayoutMath.PointsToPixels((double)insets.Bottom, scale);
            int keyboardPx = IosLayoutMath.PointsToPixels((double)_keyboardHeight, scale);
            int bottomInset = IosLayoutMath.ComputeSafeBottomInset(safeBottom, keyboardPx);

            Size logicalSize = IosLayoutMath.ComputeGameSize(
                pixelWidth,
                pixelHeight,
                bottomInset,
                new Size(IosLayoutMath.MinWidth, IosLayoutMath.BaseHeight));

            IntPtr layer = _surface.MetalLayerHandle;
            VulkanHost.NativeLayer = layer;
            VulkanHost.NativeWindow = layer;
            VulkanHost.DisplayScale = (float)scale;

            IosHost.UpdateSurfaceMetrics(
                pixelWidth,
                pixelHeight,
                (float)scale,
                safeTop,
                safeLeft,
                safeRight,
                bottomInset,
                logicalSize);
        }

        private void OnKeyboardFrameChanged(NSNotification notification)
        {
            try
            {
                CGRect frame = UIKeyboard.FrameEndFromNotification(notification);
                _keyboardHeight = frame.Height > 0 ? frame.Height : 0;
                UpdateSurfaceMetrics();
            }
            catch (Exception e)
            {
                IosLog.Exception("keyboard frame handling failed", e);
            }
        }

        private void OnKeyboardTextChanged(NSNotification notification)
        {
            try
            {
                IosHost.OnSoftKeyboardText(_keyboardField?.Text ?? string.Empty);
            }
            catch (Exception e)
            {
                IosLog.Exception("keyboard text handling failed", e);
            }
        }

        private void ApplyKeyboardRequest(bool show, string text)
        {
            if (_keyboardField == null)
                return;

            if (show)
            {
                if ((_keyboardField.Text ?? string.Empty) != (text ?? string.Empty))
                    _keyboardField.Text = text ?? string.Empty;

                _keyboardField.Hidden = false;
                _keyboardField.Alpha = 0.01F;
                View.BringSubviewToFront(_keyboardField);
                if (!_keyboardField.BecomeFirstResponder())
                    IosLog.Write("keyboard: BecomeFirstResponder returned false");
            }
            else
            {
                _keyboardField.ResignFirstResponder();
                _keyboardField.Hidden = true;
                _keyboardHeight = 0;
                UpdateSurfaceMetrics();
            }
        }

        private void OnStatusChanged(string status)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (_statusLabel != null)
                    _statusLabel.Text = status;
            });
        }

        private void OnGameStarted()
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (_overlay != null)
                    _overlay.Hidden = true;
            });
        }

        private void OnHudVisibilityChanged(bool visible)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (_hud != null)
                    _hud.Hidden = !visible;
            });
        }

        private void OnHudStatusChanged(string name, int level, int hp, int hpMax, int mp, int mpMax)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                _hud?.UpdateStatus(name, level, hp, hpMax, mp, mpMax);
            });
        }

        private void OnExitRequested(string reason)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (_overlay == null)
                    return;

                _overlay.Hidden = false;
                if (_statusLabel != null)
                    _statusLabel.Text = "游戏已停止\n" + (reason ?? string.Empty);
            });
        }

        internal void SetRenderingPaused(bool paused)
        {
            IosHost.SetRenderingPaused(paused);
        }

        internal void PersistSession(string reason)
        {
            IosHost.PersistSession(reason);
        }

        internal void Shutdown(string reason)
        {
            IosHost.RequestExit(reason);
        }

        internal void TrimMemory()
        {
            IosHost.TrimMemory();
        }
    }
}
