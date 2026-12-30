using System;
using System.Drawing;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using Shared.Rendering.SilkVulkan;
using System.Runtime.InteropServices;
using UIKit;

namespace ZirconIosApp
{
    /// <summary>
    /// UIView backed by a CAMetalLayer. MoltenVK converts the layer handle into a
    /// VkSurfaceKHR through VK_EXT_metal_surface.
    /// </summary>
    public sealed class MetalSurfaceView : UIView
    {
        public MetalSurfaceView()
            : base(CGRect.Empty)
        {
            Opaque = true;
            MultipleTouchEnabled = true;
            UserInteractionEnabled = true;
        }

        // UIView calls +layerClass to decide the backing layer type. This must stay
        // a static export; returning CAMetalLayer.Class makes the view's layer a
        // CAMetalLayer before the first draw.
        [Export("layerClass")]
        public static Class LayerClass()
        {
            return new Class(typeof(CAMetalLayer));
        }

        public override CALayer Layer => (CAMetalLayer)base.Layer;

        public CAMetalLayer MetalLayer => (CAMetalLayer)Layer;

        public IntPtr MetalLayerHandle => (IntPtr)MetalLayer.Handle;

        public CGSize DrawablePixelSize
        {
            get
            {
                CGSize size = MetalLayer.DrawableSize;
                return new CGSize(size.Width, size.Height);
            }
        }

        private UITouch _activeTouch;
        private int _touchTraceCount;

        public event Action<CGSize> DrawableSizeChanged;

        public override void TouchesBegan(NSSet touches, UIEvent evt)
        {
            base.TouchesBegan(touches, evt);
            if (touches == null)
                return;

            // Recover if a previous touch ended or was cancelled without clearing _activeTouch.
            if (_activeTouch != null &&
                (_activeTouch.Phase == UITouchPhase.Ended || _activeTouch.Phase == UITouchPhase.Cancelled))
            {
                _activeTouch = null;
            }

            if (_activeTouch == null)
            {
                foreach (NSObject obj in touches)
                {
                    if (obj is UITouch candidate)
                    {
                        _activeTouch = candidate;
                        break;
                    }
                }
            }

            if (_activeTouch != null && touches.Contains(_activeTouch))
                ForwardTouch(0, _activeTouch);
        }

        public override void TouchesMoved(NSSet touches, UIEvent evt)
        {
            base.TouchesMoved(touches, evt);
            if (_activeTouch != null && touches != null && touches.Contains(_activeTouch))
                ForwardTouch(2, _activeTouch);
        }

        public override void TouchesEnded(NSSet touches, UIEvent evt)
        {
            base.TouchesEnded(touches, evt);
            if (_activeTouch != null && touches != null && touches.Contains(_activeTouch))
            {
                ForwardTouch(1, _activeTouch);
                _activeTouch = null;
            }
        }

        public override void TouchesCancelled(NSSet touches, UIEvent evt)
        {
            base.TouchesCancelled(touches, evt);
            if (_activeTouch != null && touches != null && touches.Contains(_activeTouch))
            {
                ForwardTouch(3, _activeTouch);
                _activeTouch = null;
            }
        }

        private void ForwardTouch(int action, UITouch touch)
        {
            try
            {
                double nativeScale = (double)(Window?.Screen?.NativeScale ?? UIScreen.MainScreen.NativeScale);
                double scale = IosLayoutMath.ComputeRenderScale(nativeScale);

                CGPoint loc = touch.LocationInView(this);
                float pxX = (float)((double)loc.X * scale);
                float pxY = (float)((double)loc.Y * scale);

                int contentW = VulkanHost.ContentWidth > 0 ? VulkanHost.ContentWidth : IosLayoutMath.PointsToPixels((double)Bounds.Width, scale);
                int contentH = VulkanHost.ContentHeight > 0 ? VulkanHost.ContentHeight : IosLayoutMath.PointsToPixels((double)Bounds.Height, scale);
                Rectangle contentRect = new Rectangle(VulkanHost.ContentX, VulkanHost.ContentY, contentW, contentH);
                Size logicalSize = Client.Controls.DXControl.ActiveScene?.Size ?? Client.Envir.Config.GameSize;

                Point? mapped = IosLayoutMath.MapTouchToLogical(pxX, pxY, contentRect, logicalSize);
                IosHost.RecordRawTouch(action, pxX, pxY, contentRect, logicalSize, mapped, scale);
                if (!mapped.HasValue)
                    return;

                Point pt = mapped.Value;
                if (_touchTraceCount < 12)
                {
                    _touchTraceCount++;
                    IosLog.Write($"touch[{action}] px=({pxX:F0},{pxY:F0}) content=({contentRect.X},{contentRect.Y},{contentRect.Width}x{contentRect.Height}) logical=({pt.X},{pt.Y}) scene={logicalSize.Width}x{logicalSize.Height}");
                }

                IosHost.EnqueueTouch(action, pt.X, pt.Y);
            }
            catch (Exception e)
            {
                IosHost.RecordDiagEvent("touchFwdEx: " + e.GetType().Name + ": " + e.Message);
                IosLog.Write("touch forward failed: " + e.Message);
            }
        }

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();
            UpdateDrawableSize();
        }

        private void UpdateDrawableSize()
        {
            double nativeScale = (double)(Window?.Screen?.NativeScale ?? UIScreen.MainScreen.NativeScale);
            NFloat scale = (NFloat)IosLayoutMath.ComputeRenderScale(nativeScale);

            MetalLayer.ContentsScale = scale;
            MetalLayer.Opaque = true;
            MetalLayer.FramebufferOnly = true;

            CGSize size = new CGSize(Bounds.Width * scale, Bounds.Height * scale);
            if (size.Width > 0 && size.Height > 0)
            {
                MetalLayer.DrawableSize = size;
                DrawableSizeChanged?.Invoke(size);
            }
        }
    }
}
