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
        private static void Main(string[] args)
        {
            RegisterMoltenVKResolvers();
            UIApplication.Main(args, null, typeof(AppDelegate));
        }

        private static void RegisterMoltenVKResolvers()
        {
            Assembly[] targets =
            {
                typeof(Program).Assembly,
                typeof(Shared.Rendering.SilkVulkan.VulkanHost).Assembly,
                typeof(Silk.NET.Vulkan.Vk).Assembly,
                typeof(Silk.NET.Core.Contexts.INativeContext).Assembly,
                typeof(Silk.NET.Vulkan.Extensions.KHR.KhrSurface).Assembly,
                typeof(Silk.NET.Vulkan.Extensions.EXT.ExtMetalSurface).Assembly,
            };

            foreach (Assembly assembly in targets)
            {
                try
                {
                    NativeLibrary.SetDllImportResolver(assembly, ResolveNativeLibrary);
                }
                catch (InvalidOperationException)
                {
                    // The runtime already has a resolver for this assembly.
                }
            }
        }

        private static IntPtr ResolveNativeLibrary(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (string.IsNullOrEmpty(libraryName))
                return IntPtr.Zero;

            bool isVulkanOrMolten =
                libraryName.IndexOf("MoltenVK", StringComparison.OrdinalIgnoreCase) >= 0 ||
                libraryName.IndexOf("vulkan", StringComparison.OrdinalIgnoreCase) >= 0;

            if (!isVulkanOrMolten)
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
