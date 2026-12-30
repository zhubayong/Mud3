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
        private UIProgressView _progressBar;
        private UILabel _progressLabel;
        private UILabel _diagLabel;
        private UILabel _runtimeErrorBanner;
        private UITextView _errorView;
        private UIButton _copyErrorButton;
        private string _lastErrorText = string.Empty;
        private UITextField _keyboardField;
        private KeyboardAccessoryBar _keyboardBar;
        private bool _kbIsPassword;
        private NSObject _keyboardObserver;
        private NSObject _keyboardHideObserver;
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

            _diagLabel = new UILabel
            {
                Text = "[v-joy1] starting...",
                TextColor = UIColor.FromRGB(180, 255, 180),
                BackgroundColor = UIColor.FromRGBA(0, 0, 0, 175),
                Font = UIFont.FromName("Menlo", 10F) ?? UIFont.SystemFontOfSize(10F),
                Lines = 5,
                LineBreakMode = UILineBreakMode.TailTruncation,
                UserInteractionEnabled = false,
                Hidden = true,
            };
            _diagLabel.Layer.CornerRadius = 6;
            _diagLabel.Layer.MasksToBounds = true;
            View.AddSubview(_diagLabel);

            _runtimeErrorBanner = new UILabel
            {
                Text = string.Empty,
                TextColor = UIColor.FromRGB(255, 220, 220),
                BackgroundColor = UIColor.FromRGBA(110, 16, 16, 210),
                Font = UIFont.FromName("Menlo", 10F) ?? UIFont.SystemFontOfSize(10F),
                Lines = 2,
                LineBreakMode = UILineBreakMode.TailTruncation,
                UserInteractionEnabled = false,
                Hidden = true,
            };
            _runtimeErrorBanner.Layer.CornerRadius = 6;
            _runtimeErrorBanner.Layer.MasksToBounds = true;
            View.AddSubview(_runtimeErrorBanner);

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
            };
            _progressBar = new UIProgressView(UIProgressViewStyle.Default)
            {
                Progress = 0F,
                ProgressTintColor = UIColor.FromRGB(64, 169, 255),
                TrackTintColor = UIColor.FromRGBA(255, 255, 255, 70),
                Hidden = true,
            };
            _progressLabel = new UILabel
            {
                Text = string.Empty,
                TextColor = UIColor.FromRGBA(230, 235, 245, 255),
                Font = UIFont.MonospacedDigitSystemFontOfSize(14F, UIFontWeight.Regular),
                TextAlignment = UITextAlignment.Center,
                Lines = 2,
                Hidden = true,
            };
            _errorView = new UITextView
            {
                Editable = false,
                Selectable = true,
                BackgroundColor = UIColor.FromRGBA(20, 20, 24, 230),
                TextColor = UIColor.FromRGB(255, 220, 200),
                Font = UIFont.FromName("Menlo", 12F) ?? UIFont.SystemFontOfSize(12F),
                Text = string.Empty,
                Hidden = true,
            };
            _copyErrorButton = UIButton.FromType(UIButtonType.System);
            _copyErrorButton.SetTitle("复制错误信息", UIControlState.Normal);
            _copyErrorButton.SetTitleColor(UIColor.White, UIControlState.Normal);
            _copyErrorButton.BackgroundColor = UIColor.FromRGB(46, 125, 246);
            _copyErrorButton.Layer.CornerRadius = 8;
            _copyErrorButton.Hidden = true;
            _copyErrorButton.TouchUpInside += (s, e) =>
            {
                try
                {
                    UIPasteboard.General.String = _lastErrorText ?? string.Empty;
                    _copyErrorButton.SetTitle("已复制", UIControlState.Normal);
                }
                catch { }
            };
            _overlay.AddSubview(_statusLabel);
            _overlay.AddSubview(_progressBar);
            _overlay.AddSubview(_progressLabel);
            _overlay.AddSubview(_errorView);
            _overlay.AddSubview(_copyErrorButton);
            View.AddSubview(_overlay);

            _keyboardBar = new KeyboardAccessoryBar(
                onClear: () =>
                {
                    if (_keyboardField == null)
                        return;
                    _keyboardField.Text = string.Empty;
                    IosHost.OnSoftKeyboardText(string.Empty);
                    UpdateKeyboardPreview();
                },
                onDone: () =>
                {
                    IosHost.OnSoftKeyboardReturn();
                    ApplyKeyboardRequest(false, string.Empty, false, string.Empty);
                });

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
                AutocorrectionType = UITextAutocorrectionType.No,
                AutocapitalizationType = UITextAutocapitalizationType.None,
                SpellCheckingType = UITextSpellCheckingType.No,
                ReturnKeyType = UIReturnKeyType.Done,
                InputAccessoryView = _keyboardBar,
                Text = string.Empty,
            };
            _keyboardField.ShouldReturn = field =>
            {
                IosHost.OnSoftKeyboardReturn();
                ApplyKeyboardRequest(false, string.Empty, false, string.Empty);
                return true;
            };
            View.AddSubview(_keyboardField);

            _keyboardObserver = NSNotificationCenter.DefaultCenter.AddObserver(
                UIKeyboard.WillChangeFrameNotification,
                OnKeyboardFrameChanged);
            _keyboardHideObserver = NSNotificationCenter.DefaultCenter.AddObserver(
                UIKeyboard.WillHideNotification,
                OnKeyboardWillHide);
            _textObserver = NSNotificationCenter.DefaultCenter.AddObserver(
                UITextField.TextFieldTextDidChangeNotification,
                OnKeyboardTextChanged);

            IosHost.KeyboardRequested = (show, text, isPassword, hint) =>
                UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
                    ApplyKeyboardRequest(show, text, isPassword, hint));

            IosHost.StatusChanged += OnStatusChanged;
            IosHost.ProgressChanged += OnProgressChanged;
            IosHost.GameStarted += OnGameStarted;
            IosHost.HudVisibilityChanged += OnHudVisibilityChanged;
            IosHost.HudStatusChanged += OnHudStatusChanged;
            IosHost.HudSkillLabelsChanged += OnHudSkillLabelsChanged;
            IosHost.HudScaleLabelChanged += OnHudScaleLabelChanged;
            IosHost.HudAutoAttackChanged += OnHudAutoAttackChanged;
            IosHost.SkillPickerRequested += OnSkillPickerRequested;
            IosHost.DiagUpdated += OnDiagUpdated;
            IosHost.RuntimeErrorUpdated += OnRuntimeErrorUpdated;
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
            if (_diagLabel != null)
            {
                UIEdgeInsets safe = View.SafeAreaInsets;
                NFloat diagW = (NFloat)Math.Max(220D, Math.Min(680D, (double)View.Bounds.Width - (double)safe.Left - (double)safe.Right - 16D));
                _diagLabel.Frame = new CGRect(safe.Left + 8, safe.Top + 6, diagW, 66);
            }
            if (_runtimeErrorBanner != null)
            {
                UIEdgeInsets safe = View.SafeAreaInsets;
                NFloat errW = (NFloat)Math.Max(220D, Math.Min(680D, (double)View.Bounds.Width - (double)safe.Left - (double)safe.Right - 16D));
                _runtimeErrorBanner.Frame = new CGRect(safe.Left + 8, safe.Top + 6, errW, 34);
            }
            if (_overlay != null)
                _overlay.Frame = View.Bounds;
            if (_overlay != null && _statusLabel != null)
            {
                CGRect b = _overlay.Bounds;
                NFloat barW = (NFloat)Math.Min(440D, Math.Max(200D, (double)b.Width - 80D));
                NFloat centerX = (b.Width - barW) / 2F;
                NFloat centerY = b.Height / 2F;
                NFloat labelW = (NFloat)Math.Max(100D, (double)b.Width - 48D);
                _statusLabel.Frame = new CGRect(24, centerY - 64, labelW, 52);
                if (_progressBar != null)
                    _progressBar.Frame = new CGRect(centerX, centerY + 2, barW, 8);
                if (_progressLabel != null)
                    _progressLabel.Frame = new CGRect(24, centerY + 18, labelW, 44);
                if (_errorView != null)
                {
                    UIEdgeInsets safe = View.SafeAreaInsets;
                    NFloat left = safe.Left + 16;
                    NFloat right = safe.Right + 16;
                    NFloat top = safe.Top + 48;
                    NFloat boxW = (NFloat)Math.Max(180D, (double)(b.Width - left - right));
                    NFloat boxH = (NFloat)Math.Max(100D, (double)(b.Height - top - safe.Bottom - 68));
                    _errorView.Frame = new CGRect(left, top, boxW, boxH);
                    if (_copyErrorButton != null)
                        _copyErrorButton.Frame = new CGRect((b.Width - 140) / 2F, top + boxH + 10, 140, 38);
                }
            }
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

            double nativeScale = (double)UIScreen.MainScreen.NativeScale;
            double scale = IosLayoutMath.ComputeRenderScale(nativeScale);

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

            // Keep logical canvas size anchored to the screen (never shrink it for the
            // temporary soft keyboard — shrinking mutated Config.GameSize to 3104x768).
            Size logicalSize = IosLayoutMath.ComputeGameSize(
                pixelWidth,
                pixelHeight,
                safeBottom,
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
                safeBottom,
                logicalSize);
        }

        private void OnKeyboardWillHide(NSNotification notification)
        {
            _keyboardHeight = 0;
            UpdateSurfaceMetrics();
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
                string current = _keyboardField?.Text ?? string.Empty;
                IosHost.OnSoftKeyboardText(current);
                UpdateKeyboardPreview();
            }
            catch (Exception e)
            {
                IosLog.Exception("keyboard text handling failed", e);
            }
        }

        private void UpdateKeyboardPreview()
        {
            _keyboardBar?.SetText(_keyboardField?.Text ?? string.Empty, _kbIsPassword);
        }

        private void ApplyKeyboardRequest(bool show, string text, bool isPassword, string hint)
        {
            if (_keyboardField == null)
                return;

            if (show)
            {
                _kbIsPassword = isPassword;
                _keyboardField.SecureTextEntry = isPassword;
                _keyboardBar?.SetHint(string.IsNullOrEmpty(hint) ? "输入" : hint);

                if ((_keyboardField.Text ?? string.Empty) != (text ?? string.Empty))
                    _keyboardField.Text = text ?? string.Empty;

                UpdateKeyboardPreview();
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

        private void OnProgressChanged(long done, long total, int files, int totalFiles, double bytesPerSec)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (_progressBar == null || _progressLabel == null)
                    return;

                float ratio = total > 0 ? (float)Math.Max(0D, Math.Min(1D, done / (double)total)) : 0F;
                _progressBar.Hidden = false;
                _progressBar.Progress = ratio;

                string speed = bytesPerSec > 0 ? "   " + IosDataBootstrap.FormatSize((long)bytesPerSec) + "/s" : string.Empty;
                string detail = $"{files}/{totalFiles} 个文件   {IosDataBootstrap.FormatSize(done)} / {IosDataBootstrap.FormatSize(total)}{speed}   {ratio * 100F:0.0}%";
                _progressLabel.Hidden = false;
                _progressLabel.Text = detail;
            });
        }

        private void OnGameStarted()
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (_progressBar != null)
                    _progressBar.Hidden = true;
                if (_progressLabel != null)
                    _progressLabel.Hidden = true;
                if (_overlay != null)
                {
                    _overlay.Hidden = true;
                    _overlay.UserInteractionEnabled = false;
                }
                if (_diagLabel != null)
                    _diagLabel.Hidden = false;
            });
        }

        private void OnDiagUpdated(string text)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (_diagLabel == null)
                    return;
                _diagLabel.Text = text ?? string.Empty;
            });
        }

        private void OnRuntimeErrorUpdated(string text)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (_runtimeErrorBanner == null || string.IsNullOrEmpty(text))
                    return;
                _runtimeErrorBanner.Text = text;
                _runtimeErrorBanner.Hidden = false;
                View.BringSubviewToFront(_runtimeErrorBanner);
            });
        }

        private void OnHudVisibilityChanged(bool visible)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (_hud != null)
                {
                    if (!visible)
                        _hud.ResetInput();
                    _hud.Hidden = !visible;
                }
                if (_diagLabel != null)
                    _diagLabel.Hidden = visible;
            });
        }

        private void OnHudStatusChanged(string name, int level, int hp, int hpMax, int mp, int mpMax)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                _hud?.UpdateStatus(name, level, hp, hpMax, mp, mpMax);
            });
        }

        private void OnHudSkillLabelsChanged(string[] labels)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                _hud?.UpdateSkillLabels(labels);
            });
        }

        private void OnHudScaleLabelChanged(string label)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                _hud?.UpdateScaleLabel(label);
            });
        }

        private void OnHudAutoAttackChanged(bool active)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                _hud?.SetAutoAttackActive(active);
            });
        }

        private void OnSkillPickerRequested(int slot, (int Index, string Name)[] candidates)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (PresentedViewController != null)
                    return;

                string message = (candidates == null || candidates.Length == 0)
                    ? "当前未学到可绑定的主动技能"
                    : "选择要绑定到此槽位的技能（之后可长按修改）";

                UIAlertController sheet = UIAlertController.Create($"配置 技{slot}", message, UIAlertControllerStyle.ActionSheet);
                if (candidates != null)
                {
                    foreach ((int index, string name) in candidates)
                    {
                        int capturedIndex = index;
                        sheet.AddAction(UIAlertAction.Create(name, UIAlertActionStyle.Default, _ =>
                            IosHost.BindHudSkill(slot, capturedIndex)));
                    }
                }

                sheet.AddAction(UIAlertAction.Create("清除绑定", UIAlertActionStyle.Destructive, _ =>
                    IosHost.BindHudSkill(slot, 0)));
                sheet.AddAction(UIAlertAction.Create("取消", UIAlertActionStyle.Cancel, null));

                if (sheet.PopoverPresentationController != null)
                {
                    sheet.PopoverPresentationController.SourceView = View;
                    sheet.PopoverPresentationController.SourceRect = new CGRect(View.Bounds.GetMidX() - 1, View.Bounds.GetMidY() - 1, 2, 2);
                }

                PresentViewController(sheet, true, null);
            });
        }

        private void OnExitRequested(string reason)
        {
            UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                if (_overlay == null)
                    return;

                if (_progressBar != null)
                    _progressBar.Hidden = true;
                if (_progressLabel != null)
                    _progressLabel.Hidden = true;
                if (_errorView != null)
                    _errorView.Hidden = true;
                if (_copyErrorButton != null)
                    _copyErrorButton.Hidden = true;
                if (_diagLabel != null)
                    _diagLabel.Hidden = true;
                _overlay.Hidden = false;
                _overlay.UserInteractionEnabled = true;
                if (_statusLabel != null)
                {
                    string text = reason ?? string.Empty;
                    _lastErrorText = text;
                    bool isLong = text.Length > 80 || text.IndexOf('\n') >= 0;
                    if (isLong && _errorView != null)
                    {
                        UIEdgeInsets safe = View.SafeAreaInsets;
                        _statusLabel.Frame = new CGRect(16, safe.Top + 8, (NFloat)Math.Max(100D, (double)_overlay.Bounds.Width - 32D), 32);
                        _statusLabel.Text = "游戏已停止";
                        _errorView.Text = text;
                        _errorView.Hidden = false;
                        if (_copyErrorButton != null)
                        {
                            _copyErrorButton.SetTitle("复制错误信息", UIControlState.Normal);
                            _copyErrorButton.Hidden = false;
                        }
                    }
                    else
                    {
                        _statusLabel.Text = "游戏已停止\n" + text;
                    }
                }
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

        /// <summary>
        /// Live preview + Clear/Done toolbar docked directly above the iOS keyboard so
        /// users never type blind when the landscape keyboard covers bottom inputs.
        /// </summary>
        private sealed class KeyboardAccessoryBar : UIView
        {
            private readonly UILabel _hintLabel;
            private readonly UIView _box;
            private readonly UILabel _previewLabel;
            private readonly UIButton _clearButton;
            private readonly UIButton _doneButton;

            public KeyboardAccessoryBar(Action onClear, Action onDone)
                : base(new CGRect(0, 0, 480, 46))
            {
                AutoresizingMask = UIViewAutoresizing.FlexibleWidth;
                BackgroundColor = UIColor.FromRGBA(24, 24, 28, 245);

                _hintLabel = new UILabel
                {
                    Text = "输入",
                    TextColor = UIColor.FromRGB(235, 205, 130),
                    Font = UIFont.BoldSystemFontOfSize(13F),
                    TextAlignment = UITextAlignment.Center,
                };

                _box = new UIView
                {
                    BackgroundColor = UIColor.FromRGBA(10, 10, 14, 235),
                };
                _box.Layer.CornerRadius = 6F;
                _box.Layer.BorderWidth = 1F;
                _box.Layer.BorderColor = UIColor.FromRGBA(200, 170, 100, 160).CGColor;

                _previewLabel = new UILabel
                {
                    Text = "在此输入内容...",
                    TextColor = UIColor.FromRGBA(180, 180, 190, 170),
                    Font = UIFont.SystemFontOfSize(15F),
                    LineBreakMode = UILineBreakMode.HeadTruncation,
                };
                _box.AddSubview(_previewLabel);

                _clearButton = UIButton.FromType(UIButtonType.System);
                _clearButton.SetTitle("清空", UIControlState.Normal);
                _clearButton.SetTitleColor(UIColor.FromRGB(235, 235, 240), UIControlState.Normal);
                _clearButton.BackgroundColor = UIColor.FromRGBA(70, 70, 78, 230);
                _clearButton.Layer.CornerRadius = 6F;
                _clearButton.TitleLabel.Font = UIFont.SystemFontOfSize(14F);
                _clearButton.TouchUpInside += (s, e) => onClear?.Invoke();

                _doneButton = UIButton.FromType(UIButtonType.System);
                _doneButton.SetTitle("完成", UIControlState.Normal);
                _doneButton.SetTitleColor(UIColor.White, UIControlState.Normal);
                _doneButton.BackgroundColor = UIColor.FromRGB(46, 125, 246);
                _doneButton.Layer.CornerRadius = 6F;
                _doneButton.TitleLabel.Font = UIFont.BoldSystemFontOfSize(14F);
                _doneButton.TouchUpInside += (s, e) => onDone?.Invoke();

                AddSubview(_hintLabel);
                AddSubview(_box);
                AddSubview(_clearButton);
                AddSubview(_doneButton);
            }

            public void SetHint(string hint)
            {
                _hintLabel.Text = string.IsNullOrEmpty(hint) ? "输入" : hint;
            }

            public void SetText(string text, bool isPassword)
            {
                if (string.IsNullOrEmpty(text))
                {
                    _previewLabel.Text = isPassword ? "请输入密码..." : "在此输入内容...";
                    _previewLabel.TextColor = UIColor.FromRGBA(175, 175, 185, 160);
                    return;
                }

                _previewLabel.Text = isPassword ? new string('•', text.Length) : text;
                _previewLabel.TextColor = UIColor.White;
            }

            public override void LayoutSubviews()
            {
                base.LayoutSubviews();

                UIEdgeInsets safe = SafeAreaInsets;
                NFloat left = safe.Left + 8;
                NFloat right = safe.Right + 8;
                NFloat w = Bounds.Width;
                NFloat h = Bounds.Height;
                NFloat innerY = 6;
                NFloat innerH = (NFloat)Math.Max(28D, (double)(h - 12));

                NFloat hintW = 44;
                NFloat clearW = 54;
                NFloat doneW = 64;
                NFloat gap = 8;

                _hintLabel.Frame = new CGRect(left, innerY, hintW, innerH);
                _doneButton.Frame = new CGRect(w - right - doneW, innerY, doneW, innerH);
                _clearButton.Frame = new CGRect(w - right - doneW - gap - clearW, innerY, clearW, innerH);

                NFloat boxX = left + hintW + gap;
                NFloat boxW = (NFloat)Math.Max(60D, (double)(_clearButton.Frame.X - gap - boxX));
                _box.Frame = new CGRect(boxX, innerY, boxW, innerH);
                _previewLabel.Frame = new CGRect(10, 0, (NFloat)Math.Max(20D, (double)(boxW - 20)), innerH);
            }
        }
    }
}
