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
        internal static string InitialNoFileSummary = "nofile=unchecked";

        [StructLayout(LayoutKind.Sequential)]
        private struct RLimit
        {
            public ulong Cur;
            public ulong Max;
        }

        private const int RLimitNoFile = 8; // Darwin / iOS RLIMIT_NOFILE
        private const ulong TargetNoFile = 4096UL;

        [DllImport("/usr/lib/libSystem.dylib", EntryPoint = "getrlimit", SetLastError = true)]
        private static extern int GetRLimit(int resource, out RLimit rlim);

        [DllImport("/usr/lib/libSystem.dylib", EntryPoint = "setrlimit", SetLastError = true)]
        private static extern int SetRLimit(int resource, ref RLimit rlim);

        private static void Main(string[] args)
        {
            RaiseNoFileLimit();
            RegisterMoltenVKResolvers();
            UIApplication.Main(args, null, typeof(AppDelegate));
        }

        /// <summary>
        /// iOS defaults RLIMIT_NOFILE to 256, while MirLibrary keeps ~320 .Zl
        /// FileStreams open simultaneously. Raise the soft limit early so map
        /// loading, sockets, and Magic/MIcon archives never hit EMFILE.
        /// </summary>
        private static void RaiseNoFileLimit()
        {
            try
            {
                if (GetRLimit(RLimitNoFile, out RLimit current) != 0)
                {
                    InitialNoFileSummary = "nofile=get_failed errno=" + Marshal.GetLastWin32Error();
                    return;
                }

                ulong target = current.Max == ulong.MaxValue ? TargetNoFile : Math.Min(TargetNoFile, current.Max);
                if (current.Cur < target)
                {
                    RLimit updated = new RLimit { Cur = target, Max = current.Max };
                    if (SetRLimit(RLimitNoFile, ref updated) == 0)
                    {
                        InitialNoFileSummary = $"nofile={current.Cur}->{target}/{current.Max}";
                    }
                    else
                    {
                        InitialNoFileSummary = $"nofile={current.Cur}/{current.Max} set_failed errno={Marshal.GetLastWin32Error()}";
                    }
                }
                else
                {
                    InitialNoFileSummary = $"nofile={current.Cur}/{current.Max} (ok)";
                }
            }
            catch (Exception ex)
            {
                InitialNoFileSummary = "nofile=ex:" + ex.GetType().Name + ":" + ex.Message;
            }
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
