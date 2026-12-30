using Client.Envir;
using Library;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using ZirconIosApp;

namespace Zircon.IosCore.Tests
{
    internal static class Program
    {
        private static int _total;
        private static int _pass;
        private static int _fail;

        private static int Main()
        {
            Console.WriteLine("ZIRCON_IOS_CORE_TESTS");

            LayoutTests();
            PointsToPixelsTests();
            SafeBottomInsetTests();
            TouchMappingTests();
            UrlHelperTests();
            HostBridgeTests();
            LibrarySmokeTests();
            TestAudioMath();
            JoystickTests();

            Console.WriteLine("TOTAL=" + _total + " PASS=" + _pass + " FAIL=" + _fail);
            return _fail == 0 ? 0 : 1;
        }

        private static void Check(string name, bool condition)
        {
            _total++;
            if (condition)
            {
                _pass++;
                Console.WriteLine("PASS " + name);
            }
            else
            {
                _fail++;
                Console.WriteLine("FAIL " + name);
            }
        }

        private static void CheckEqual(string name, object expected, object actual)
        {
            bool equal = EqualityComparer<object>.Default.Equals(expected, actual);
            if (!equal)
                Console.WriteLine("  expected=" + (expected ?? "<null>") + " actual=" + (actual ?? "<null>"));
            Check(name, equal);
        }

        private static void LayoutTests()
        {
            CheckEqual("layout_2556x1179", new Size(1664, 768),
                IosLayoutMath.ComputeGameSize(2556, 1179, 0, new Size(1024, 768)));
            CheckEqual("layout_2048x1536", new Size(1024, 768),
                IosLayoutMath.ComputeGameSize(2048, 1536, 0, new Size(1024, 768)));
            CheckEqual("layout_keyboard_400", new Size(2516, 768),
                IosLayoutMath.ComputeGameSize(2556, 1179, 400, new Size(1024, 768)));
            CheckEqual("layout_1334x750", new Size(1364, 768),
                IosLayoutMath.ComputeGameSize(1334, 750, 0, new Size(1024, 768)));

            Size fallback = new Size(1111, 777);
            CheckEqual("layout_invalid_surface_width", fallback,
                IosLayoutMath.ComputeGameSize(0, 1179, 0, fallback));
            CheckEqual("layout_invalid_surface_height", fallback,
                IosLayoutMath.ComputeGameSize(2556, -1, 0, fallback));

            CheckEqual("layout_negative_inset_is_zero", new Size(1664, 768),
                IosLayoutMath.ComputeGameSize(2556, 1179, -200, new Size(1024, 768)));

            Size hugeInset = IosLayoutMath.ComputeGameSize(2556, 1179, 5000, new Size(1024, 768));
            Check("layout_huge_inset_height_floor", hugeInset.Height == 768 && hugeInset.Width >= 1024);

            Size exactWidth = IosLayoutMath.ComputeGameSize(1024, 768, 0, new Size(1024, 768));
            CheckEqual("layout_1024_boundary", new Size(1024, 768), exactWidth);

            CheckEqual("render_scale_3x_capped", 1.5D, IosLayoutMath.ComputeRenderScale(3D));
            CheckEqual("render_scale_2x_capped", 1.5D, IosLayoutMath.ComputeRenderScale(2D));
            CheckEqual("render_scale_1x_kept", 1D, IosLayoutMath.ComputeRenderScale(1D));
            CheckEqual("render_scale_invalid_nan", 1D, IosLayoutMath.ComputeRenderScale(double.NaN));
            CheckEqual("render_scale_invalid_neg", 1D, IosLayoutMath.ComputeRenderScale(-2D));

            CheckEqual("ui_scale_norm_100", 175, IosLayoutMath.NormalizeIosUiScalePercent(100));
            CheckEqual("ui_scale_norm_0", 175, IosLayoutMath.NormalizeIosUiScalePercent(0));
            CheckEqual("ui_scale_norm_200", 200, IosLayoutMath.NormalizeIosUiScalePercent(200));
            CheckEqual("ui_scale_norm_400", 300, IosLayoutMath.NormalizeIosUiScalePercent(400));
            CheckEqual("ui_scale_next_100", 150, IosLayoutMath.NextIosUiScalePercent(100));
            CheckEqual("ui_scale_next_150", 175, IosLayoutMath.NextIosUiScalePercent(150));
            CheckEqual("ui_scale_next_175", 200, IosLayoutMath.NextIosUiScalePercent(175));
            CheckEqual("ui_scale_next_200", 100, IosLayoutMath.NextIosUiScalePercent(200));
            CheckEqual("ui_scale_next_250", 100, IosLayoutMath.NextIosUiScalePercent(250));
            CheckEqual("ui_scale_label_100", "1x", IosLayoutMath.FormatUiScaleLabel(100));
            CheckEqual("ui_scale_label_175", "1.75x", IosLayoutMath.FormatUiScaleLabel(175));
            CheckEqual("ui_scale_label_200", "2x", IosLayoutMath.FormatUiScaleLabel(200));
            CheckEqual("ui_scale_label_150", "1.5x", IosLayoutMath.FormatUiScaleLabel(150));
        }

        private static void PointsToPixelsTests()
        {
            CheckEqual("pixels_normal", 780, IosLayoutMath.PointsToPixels(260D, 3D));
            CheckEqual("pixels_round_away_from_zero", 3, IosLayoutMath.PointsToPixels(1.5D, 2D));
            CheckEqual("pixels_negative", 0, IosLayoutMath.PointsToPixels(-10D, 3D));
            CheckEqual("pixels_nan", 0, IosLayoutMath.PointsToPixels(double.NaN, 3D));
            CheckEqual("pixels_infinity", 0, IosLayoutMath.PointsToPixels(double.PositiveInfinity, 3D));
            CheckEqual("pixels_bad_scale", 10, IosLayoutMath.PointsToPixels(10D, 0D));
            CheckEqual("pixels_zero", 0, IosLayoutMath.PointsToPixels(0D, 3D));
        }

        private static void SafeBottomInsetTests()
        {
            CheckEqual("bottom_negative", 0, IosLayoutMath.ComputeSafeBottomInset(-3, -9));
            CheckEqual("bottom_max", 400, IosLayoutMath.ComputeSafeBottomInset(34, 400));
            CheckEqual("bottom_home_indicator", 34, IosLayoutMath.ComputeSafeBottomInset(34, 0));
            CheckEqual("bottom_zero", 0, IosLayoutMath.ComputeSafeBottomInset(0, 0));
        }

        private static void TouchMappingTests()
        {
            Rectangle content = new Rectangle(100, 50, 1000, 500);
            Size logical = new Size(1024, 768);

            CheckEqual("touch_center", new Point(512, 384),
                IosLayoutMath.MapTouchToLogical(600F, 300F, content, logical));

            CheckEqual("touch_letterbox_left_clamped", 0,
                IosLayoutMath.MapTouchToLogical(0F, 300F, content, logical).Value.X);
            CheckEqual("touch_letterbox_top_clamped", 0,
                IosLayoutMath.MapTouchToLogical(600F, 0F, content, logical).Value.Y);
            CheckEqual("touch_outside_right_clamped", 1023,
                IosLayoutMath.MapTouchToLogical(5000F, 300F, content, logical).Value.X);
            CheckEqual("touch_outside_bottom_clamped", 767,
                IosLayoutMath.MapTouchToLogical(600F, 5000F, content, logical).Value.Y);

            Check("touch_empty_rect_null",
                IosLayoutMath.MapTouchToLogical(10F, 10F, new Rectangle(0, 0, 0, 100), logical) == null);
            Check("touch_empty_logical_null",
                IosLayoutMath.MapTouchToLogical(10F, 10F, content, new Size(0, 768)) == null);
            Check("touch_nan_null",
                IosLayoutMath.MapTouchToLogical(float.NaN, 10F, content, logical) == null);
            CheckEqual("touch_corner", new Point(0, 0),
                IosLayoutMath.MapTouchToLogical(100F, 50F, content, logical));
        }

        private static void UrlHelperTests()
        {
            CheckEqual("url_normalize_https",
                "https://download.mud3.asia/mir3-roote-cn/mud3ios/patch/data/",
                IosUpdateUrlHelper.NormalizeBaseUrl(" https://download.mud3.asia/mir3-roote-cn/mud3ios/patch/data "));

            CheckEqual("url_normalize_adds_slash", "http://mir3.roote.cn:8009/patch/",
                IosUpdateUrlHelper.NormalizeBaseUrl("http://mir3.roote.cn:8009/patch"));
            CheckEqual("url_normalize_ftp_invalid", null,
                IosUpdateUrlHelper.NormalizeBaseUrl("ftp://mir3.roote.cn/patch/"));
            CheckEqual("url_normalize_relative_invalid", null,
                IosUpdateUrlHelper.NormalizeBaseUrl("/mir3ios/patch/"));
            CheckEqual("url_normalize_empty", null,
                IosUpdateUrlHelper.NormalizeBaseUrl("   "));
            CheckEqual("url_normalize_null", null,
                IosUpdateUrlHelper.NormalizeBaseUrl(null));
            CheckEqual("url_normalize_missing_host", null,
                IosUpdateUrlHelper.NormalizeBaseUrl("https:///patch/"));

            List<string> defaults = IosUpdateUrlHelper.ResolveBackupUrls(null, null,
                new[] { "http://mir3.roote.cn:8009/mud3ios/patch/data/" });
            Check("url_backup_defaults", defaults.Count == 1 &&
                defaults[0] == "http://mir3.roote.cn:8009/mud3ios/patch/data/");

            Check("url_backup_explicit_empty_list",
                IosUpdateUrlHelper.ResolveBackupUrls(null, new string[0],
                    new[] { "http://mir3.roote.cn:8009/mud3ios/patch/data/" }).Count == 0);

            Check("url_backup_explicit_empty_string",
                IosUpdateUrlHelper.ResolveBackupUrls(string.Empty, null,
                    new[] { "http://mir3.roote.cn:8009/mud3ios/patch/data/" }).Count == 0);

            List<string> split = IosUpdateUrlHelper.ResolveBackupUrls(
                "http://a.example/patch/;http://b.example/patch/",
                new[] { "http://A.EXAMPLE/patch/", "http://c.example/patch" },
                null);
            CheckEqual("url_backup_split_dedup_count", 3, split.Count);
            CheckEqual("url_backup_split_order_1", "http://a.example/patch/", split[0]);
            CheckEqual("url_backup_split_order_2", "http://b.example/patch/", split[1]);
            CheckEqual("url_backup_split_order_3", "http://c.example/patch/", split[2]);

            List<string> candidates = IosUpdateUrlHelper.BuildCandidateBaseUrls(
                "https://a.example/patch/",
                new[] { "https://A.EXAMPLE/patch/", "http://b.example/patch/", "https://b.example/patch/" });
            CheckEqual("url_candidates_count", 3, candidates.Count);
            CheckEqual("url_candidates_primary", "https://a.example/patch/", candidates[0]);
            CheckEqual("url_candidates_backup", "http://b.example/patch/", candidates[1]);
            CheckEqual("url_candidates_https_backup", "https://b.example/patch/", candidates[2]);

            List<string> nullPrimary = IosUpdateUrlHelper.BuildCandidateBaseUrls(
                null, new[] { "https://b.example/patch/" });
            Check("url_candidates_null_primary", nullPrimary.Count == 1 && nullPrimary[0] == "https://b.example/patch/");

            Check("url_candidates_invalid_backup_ignored",
                IosUpdateUrlHelper.BuildCandidateBaseUrls("https://a.example/patch/",
                    new[] { "file:///tmp/patch", "https://b.example/patch" }).Count == 2);

            Check("url_candidates_all_invalid_empty",
                IosUpdateUrlHelper.BuildCandidateBaseUrls(null, new[] { "not a url", "ftp://x/" }).Count == 0);
        }

        private static void HostBridgeTests()
        {
            string logged = null;
            string exitReason = null;
            string toast = null;

            MobileHostBridge.LogSink = message => logged = message;
            MobileHostBridge.TranslateHook = null;
            MobileHostBridge.ExitHook = reason => exitReason = reason;
            MobileHostBridge.ToastHook = message => toast = message;

            MobileHostBridge.Log("hello");
            CheckEqual("bridge_log_invoked", "hello", logged);
            CheckEqual("bridge_translate_no_hook", "原始", MobileHostBridge.Translate("原始"));
            CheckEqual("bridge_translate_null", null, (object)MobileHostBridge.Translate(null));

            MobileHostBridge.TranslateHook = text => "T:" + text;
            CheckEqual("bridge_translate_hook", "T:abc", MobileHostBridge.Translate("abc"));

            MobileHostBridge.RequestExit("menu");
            CheckEqual("bridge_exit_hook", "menu", exitReason);

            MobileHostBridge.Toast("saved");
            CheckEqual("bridge_toast_hook", "saved", toast);

            MobileHostBridge.LogSink = _ => throw new InvalidOperationException("log boom");
            MobileHostBridge.TranslateHook = _ => throw new InvalidOperationException("translate boom");
            MobileHostBridge.ExitHook = _ => throw new InvalidOperationException("exit boom");
            MobileHostBridge.ToastHook = _ => throw new InvalidOperationException("toast boom");

            bool threw = false;
            try
            {
                MobileHostBridge.Log("safe");
                MobileHostBridge.RequestExit("safe");
                MobileHostBridge.Toast("safe");
                string translated = MobileHostBridge.Translate("fallback");
                CheckEqual("bridge_translate_exception_fallback", "fallback", translated);
            }
            catch
            {
                threw = true;
            }

            Check("bridge_hook_exceptions_swallowed", !threw);

            MobileHostBridge.LogSink = null;
            MobileHostBridge.TranslateHook = null;
            MobileHostBridge.ExitHook = null;
            MobileHostBridge.ToastHook = null;

            try
            {
                MobileHostBridge.Log("no sink");
                MobileHostBridge.RequestExit("no sink");
                MobileHostBridge.Toast("no sink");
                MobileHostBridge.Translate("no hook");
                Check("bridge_null_hooks_safe", true);
            }
            catch
            {
                Check("bridge_null_hooks_safe", false);
            }
        }

        private static void LibrarySmokeTests()
        {
            Check("library_paths_assembly", typeof(Paths).Assembly.GetName().Name == "LibraryCore");
            CheckEqual("library_paths_null", null, Paths.ToLocal(null));
            CheckEqual("library_paths_empty", string.Empty, Paths.ToLocal(string.Empty));

            string windowsPath = @".\Data\Interface.Zl";
            string local = Paths.ToLocal(windowsPath);
            if (Paths.IsUnixStyle)
                CheckEqual("library_paths_unix", "./Data/Interface.Zl", local);
            else
                CheckEqual("library_paths_windows", windowsPath, local);

            Check("library_paths_unix_flag_consistent",
                Paths.IsUnixStyle == (Path.DirectorySeparatorChar == '/'));

            string traditional = Library.Localization.ChineseTextConverter.ToTraditional("服务器");
            Check("library_chinese_converter_smoke", !string.IsNullOrEmpty(traditional));
            Check("library_config_reader_smoke", ConfigReader.ConfigObjects != null);
        }

        private static void TestAudioMath()
        {
            CheckEqual("audio_gain_muted", 0F, IosAudioMath.CentibelsToIosGain(-10000));
            CheckEqual("audio_gain_below_muted", 0F, IosAudioMath.CentibelsToIosGain(-15000));
            CheckEqual("audio_gain_full", 1F, IosAudioMath.CentibelsToIosGain(0));
            CheckEqual("audio_gain_above_full", 1F, IosAudioMath.CentibelsToIosGain(100));
            float gain25 = IosAudioMath.CentibelsToIosGain(-1204);
            Check("audio_gain_25_range", gain25 > 0.35F && gain25 < 0.42F);

            CheckEqual("audio_norm_windows", "Sound/M140-1.wav", IosAudioMath.NormalizeRelativeSoundPath(@".\Sound\M140-1.wav"));
            CheckEqual("audio_norm_null", null, IosAudioMath.NormalizeRelativeSoundPath(null));
            CheckEqual("audio_norm_empty", null, IosAudioMath.NormalizeRelativeSoundPath("   "));
            CheckEqual("audio_extract_name", "M140-1.wav", IosAudioMath.ExtractSoundFileName(@".\Sound\M140-1.wav"));

            Dictionary<string, string> index = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["m140-1.wav"] = "/app/Sound/m140-1.wav",
                ["opening.m4a"] = "/app/Sound/Opening.m4a",
                ["103.wav"] = "/app/Sound/103.wav",
            };
            string exactDirect = Path.Combine("/app", "Sound", "103.wav");
            CheckEqual("audio_resolve_exact", exactDirect,
                IosAudioMath.ResolveSoundFile(@".\Sound\103.wav", "/app", index, p => p == exactDirect));
            CheckEqual("audio_resolve_case_insensitive", "/app/Sound/m140-1.wav",
                IosAudioMath.ResolveSoundFile(@".\Sound\M140-1.wav", "/app", index, _ => false));
            CheckEqual("audio_resolve_ext_fallback", "/app/Sound/Opening.m4a",
                IosAudioMath.ResolveSoundFile(@".\Sound\Opening.wav", "/app", index, _ => false));
            CheckEqual("audio_resolve_missing", null,
                IosAudioMath.ResolveSoundFile(@".\Sound\Missing.wav", "/app", index, _ => false));

            CheckEqual("audio_overlap_0", 1, IosAudioMath.ComputeMaxOverlap(0));
            CheckEqual("audio_overlap_2", 2, IosAudioMath.ComputeMaxOverlap(2));
            CheckEqual("audio_overlap_5", 3, IosAudioMath.ComputeMaxOverlap(5));
            CheckEqual("audio_overlap_99", 3, IosAudioMath.ComputeMaxOverlap(99));

            CheckEqual("audio_throttle_first", false, IosAudioMath.ShouldThrottleSfx(0, 100));
            CheckEqual("audio_throttle_20ms", true, IosAudioMath.ShouldThrottleSfx(100, 120));
            CheckEqual("audio_throttle_40ms", false, IosAudioMath.ShouldThrottleSfx(100, 140));
            CheckEqual("audio_throttle_100ms", false, IosAudioMath.ShouldThrottleSfx(100, 200));
        }

        private static void JoystickTests()
        {
            const float r = 70F;
            float max = r - (r * 0.38F) * 0.4F;

            var dead = IosLayoutMath.ComputeJoystickOutput(5F, 0F, r);
            Check("joy_dead_zone", dead.Direction == -1 && !dead.Running);

            var walkR = IosLayoutMath.ComputeJoystickOutput(30F, 0F, r);
            Check("joy_walk_right", walkR.Direction == 2 && !walkR.Running);

            var runR = IosLayoutMath.ComputeJoystickOutput(65F, 0F, r);
            Check("joy_run_right", runR.Direction == 2 && runR.Running);

            var runU = IosLayoutMath.ComputeJoystickOutput(0F, -65F, r);
            Check("joy_run_up", runU.Direction == 0 && runU.Running);

            var runD = IosLayoutMath.ComputeJoystickOutput(0F, 65F, r);
            Check("joy_run_down", runD.Direction == 4 && runD.Running);

            var runL = IosLayoutMath.ComputeJoystickOutput(-65F, 0F, r);
            Check("joy_run_left", runL.Direction == 6 && runL.Running);

            var clamped = IosLayoutMath.ComputeJoystickOutput(500F, 0F, r);
            Check("joy_clamp_max", clamped.Direction == 2 && clamped.Running && clamped.ClampedDx <= max + 0.01F);
        }
    }
}
