using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Foundation;
using UIKit;

namespace ZirconIosApp
{
    internal static class Program
    {
        private const string MoltenVKLibraryName = "MoltenVK";

        private static void Main(string[] args)
        {
            RegisterMoltenVKResolver();
            UIApplication.Main(args, null, typeof(AppDelegate));
        }

        private static void RegisterMoltenVKResolver()
        {
            try
            {
                NativeLibrary.SetDllImportResolver(typeof(Program).Assembly, ResolveNativeLibrary);
            }
            catch (InvalidOperationException)
            {
                // The runtime already has a resolver for this assembly.
            }
        }

        private static IntPtr ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (!string.Equals(libraryName, MoltenVKLibraryName, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(libraryName, "libMoltenVK.dylib", StringComparison.OrdinalIgnoreCase))
                return IntPtr.Zero;

            try
            {
                string framework = Path.Combine(
                    NSBundle.MainBundle.BundlePath,
                    "Frameworks",
                    "MoltenVK.framework",
                    "MoltenVK");

                if (File.Exists(framework))
                    return NativeLibrary.Load(framework);
            }
            catch
            {
                // Fall back to the default probing rules below.
            }

            return IntPtr.Zero;
        }
    }
}
