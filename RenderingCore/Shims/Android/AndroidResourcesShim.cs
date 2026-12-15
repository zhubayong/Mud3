// Android-only stand-in for the WinForms designer-generated Client.Properties.Resources.
// Only TargetForm.cs (icon assignment) touches it. Compiled ONLY for net10.0-android.
#if NET10_0_OR_GREATER
using System.Drawing;

namespace Client.Properties
{
    public static class Resources
    {
        public static Icon Zircon => null;
        public static string AppName => "Zircon";
    }
}
#endif
