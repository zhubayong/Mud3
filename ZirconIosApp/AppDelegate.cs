using Foundation;
using ObjCRuntime;
using UIKit;

namespace ZirconIosApp
{
    [Register(nameof(AppDelegate))]
    public sealed class AppDelegate : UIApplicationDelegate
    {
        private UIWindow _window;

        internal static AppDelegate Instance { get; private set; }

        internal GameViewController Controller => _window?.RootViewController as GameViewController;

        public override bool FinishedLaunching(UIApplication application, NSDictionary launchOptions)
        {
            Instance = this;
            application.IdleTimerDisabled = true;

            _window = new UIWindow(UIScreen.MainScreen.Bounds);
            _window.RootViewController = new GameViewController();
            _window.MakeKeyAndVisible();

            IosLog.Write("AppDelegate: window ready " + _window.Bounds);
            return true;
        }

        public override void OnActivated(UIApplication application)
        {
            IosLog.Write("lifecycle: active");
            Controller?.SetRenderingPaused(false);
        }

        public override void OnResignActivation(UIApplication application)
        {
            IosLog.Write("lifecycle: resign active");
            Controller?.SetRenderingPaused(true);
        }

        public override void DidEnterBackground(UIApplication application)
        {
            IosLog.Write("lifecycle: background");
            Controller?.SetRenderingPaused(true);
            Controller?.PersistSession("background");
        }

        public override void WillEnterForeground(UIApplication application)
        {
            IosLog.Write("lifecycle: foreground");
        }

        public override void WillTerminate(UIApplication application)
        {
            IosLog.Write("lifecycle: terminating");
            Controller?.Shutdown("application terminate");
        }

        public override void ReceiveMemoryWarning(UIApplication application)
        {
            IosLog.Write("lifecycle: memory warning");
            Controller?.TrimMemory();
        }

        public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations(UIApplication application, UIWindow forWindow)
        {
            return UIInterfaceOrientationMask.Landscape;
        }
    }
}
