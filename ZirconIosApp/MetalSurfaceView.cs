using System;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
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

        public event Action<CGSize> DrawableSizeChanged;

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();
            UpdateDrawableSize();
        }

        private void UpdateDrawableSize()
        {
            NFloat scale = Window?.Screen?.NativeScale ?? UIScreen.MainScreen.NativeScale;
            if (scale <= 0)
                scale = 1;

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
