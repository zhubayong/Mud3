using Foundation;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UIKit;

namespace ZirconIosApp
{
    internal sealed class IosUpdateInfo
    {
        public string LatestVersion { get; set; }
        public int LatestBuild { get; set; }
        public bool ForceUpdate { get; set; }
        public string ReleaseNotes { get; set; }
        public string StoreOrTestFlightUrl { get; set; }
    }

    /// <summary>
    /// App Store compliant update check. iOS must never download or install an
    /// application package itself: version.json only supplies a store/TestFlight
    /// link, which is opened after an explicit user prompt.
    /// </summary>
    internal static class IosUpdater
    {
        internal const string VersionFileName = "version.json";
        private const int RequestTimeoutSeconds = 15;
        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        internal static async Task<IosUpdateInfo> CheckAsync(
            IEnumerable<string> updateBaseUrls,
            CancellationToken cancellationToken = default)
        {
            List<string> candidates = IosUpdateUrlHelper.BuildCandidateBaseUrls(null, updateBaseUrls);
            foreach (string baseUrl in candidates)
            {
                try
                {
                    string normalized = IosUpdateUrlHelper.NormalizeBaseUrl(baseUrl);
                    if (normalized == null)
                        continue;

                    string url = new Uri(new Uri(normalized, UriKind.Absolute), VersionFileName).AbsoluteUri;
                    using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSeconds));

                    string json = await Http.GetStringAsync(url, timeout.Token).ConfigureAwait(false);
                    IosUpdateInfo info = Parse(json);
                    if (info == null || string.IsNullOrWhiteSpace(info.LatestVersion))
                    {
                        IosLog.Write("updater: invalid version.json from " + url);
                        continue;
                    }

                    IosLog.Write("updater: version.json from " + url + " latest=" + info.LatestVersion);
                    return info;
                }
                catch (Exception e)
                {
                    IosLog.Write("updater: check failed for " + baseUrl + ": " + e.Message);
                }
            }

            return null;
        }

        internal static bool IsUpdateAvailable(IosUpdateInfo info)
        {
            if (info == null || string.IsNullOrWhiteSpace(info.LatestVersion))
                return false;

            string currentVersion = CurrentVersion();
            if (CompareVersion(info.LatestVersion, currentVersion) > 0)
                return true;

            int currentBuild = CurrentBuild();
            return info.LatestBuild > currentBuild;
        }

        internal static string CurrentVersion()
        {
            try
            {
                NSObject value = NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleShortVersionString");
                string version = value?.ToString();
                return string.IsNullOrWhiteSpace(version) ? "0.0.0" : version;
            }
            catch
            {
                return "0.0.0";
            }
        }

        internal static int CurrentBuild()
        {
            try
            {
                NSObject value = NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleVersion");
                return int.TryParse(value?.ToString(), out int build) ? build : 0;
            }
            catch
            {
                return 0;
            }
        }

        private static int CompareVersion(string left, string right)
        {
            if (Version.TryParse(left, out Version remote) && Version.TryParse(right, out Version local))
                return remote.CompareTo(local);

            return string.CompareOrdinal(left, right);
        }

        internal static async Task CheckAndPromptAsync(
            IEnumerable<string> updateBaseUrls,
            CancellationToken cancellationToken = default)
        {
            try
            {
                IosUpdateInfo info = await CheckAsync(updateBaseUrls, cancellationToken).ConfigureAwait(false);
                if (!IsUpdateAvailable(info))
                    return;

                IosLog.Write("updater: update available " + info.LatestVersion +
                             " (current " + CurrentVersion() + "), store=" + info.StoreOrTestFlightUrl);
                PromptAndOpenStore(info);
            }
            catch (Exception e)
            {
                // The caller intentionally starts this check without awaiting it;
                // observe every failure here so it cannot become an unobserved task.
                IosLog.Exception("updater check failed", e);
            }
        }

        /// <summary>Presents a prompt; the user explicitly chooses whether to open the store.</summary>
        internal static void PromptAndOpenStore(IosUpdateInfo info)
        {
            if (info == null)
                return;

            try
            {
                UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
                {
                    try
                    {
                        string message = string.IsNullOrWhiteSpace(info.ReleaseNotes)
                            ? "新版本 " + info.LatestVersion + " 已发布。"
                            : info.ReleaseNotes;

                        UIAlertController alert = UIAlertController.Create(
                            "发现新版本",
                            message,
                            UIAlertControllerStyle.Alert);

                        if (!info.ForceUpdate)
                        {
                            alert.AddAction(UIAlertAction.Create(
                                "稍后", UIAlertActionStyle.Cancel, null));
                        }

                        alert.AddAction(UIAlertAction.Create(
                            "去更新", UIAlertActionStyle.Default, _ => OpenStore(info)));

                        UIViewController root = UIApplication.SharedApplication.KeyWindow?.RootViewController;
                        if (root != null)
                            root.PresentViewController(alert, true, null);
                        else
                            IosLog.Write("updater: no root view controller for update prompt");
                    }
                    catch (Exception e)
                    {
                        IosLog.Exception("updater prompt failed", e);
                    }
                });
            }
            catch (Exception e)
            {
                IosLog.Exception("updater dispatch failed", e);
            }
        }

        internal static bool OpenStore(IosUpdateInfo info)
        {
            if (info == null || string.IsNullOrWhiteSpace(info.StoreOrTestFlightUrl))
                return false;

            if (!Uri.TryCreate(info.StoreOrTestFlightUrl.Trim(), UriKind.Absolute, out Uri uri))
            {
                IosLog.Write("updater: refused invalid store url");
                return false;
            }

            string scheme = uri.Scheme.ToLowerInvariant();
            if (scheme != "http" && scheme != "https" && scheme != "itms-apps" && scheme != "itms")
            {
                IosLog.Write("updater: refused unsupported store url scheme=" + scheme);
                return false;
            }

            try
            {
                NSUrl url = NSUrl.FromString(uri.AbsoluteUri);
                bool opened = UIApplication.SharedApplication.OpenUrl(url);
                IosLog.Write("updater: store opened=" + opened + " url=" + uri.AbsoluteUri);
                return opened;
            }
            catch (Exception e)
            {
                IosLog.Exception("updater open store failed", e);
                return false;
            }
        }

        private static IosUpdateInfo Parse(string json)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            IosUpdateInfo info = new IosUpdateInfo
            {
                LatestVersion = ReadString(root, "latestVersion") ?? ReadString(root, "version"),
                LatestBuild = ReadInt(root, "latestBuild") ?? ReadInt(root, "build") ?? 0,
                ForceUpdate = ReadBool(root, "forceUpdate") ?? ReadBool(root, "mandatory") ?? false,
                ReleaseNotes = ReadString(root, "releaseNotes") ?? ReadString(root, "notes"),
                StoreOrTestFlightUrl = ReadString(root, "storeOrTestFlightUrl")
                    ?? ReadString(root, "storeUrl")
                    ?? ReadString(root, "updateUrl"),
            };

            return info;
        }

        private static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
        {
            value = default;
            if (obj.ValueKind != JsonValueKind.Object)
                return false;

            if (obj.TryGetProperty(name, out value))
                return true;

            foreach (JsonProperty property in obj.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }

            return false;
        }

        private static string ReadString(JsonElement obj, string name)
        {
            return TryGetProperty(obj, name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }

        private static int? ReadInt(JsonElement obj, string name)
        {
            if (TryGetProperty(obj, name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt32(out int result))
                return result;
            return null;
        }

        private static bool? ReadBool(JsonElement obj, string name)
        {
            if (!TryGetProperty(obj, name, out JsonElement value))
                return null;
            if (value.ValueKind == JsonValueKind.True)
                return true;
            if (value.ValueKind == JsonValueKind.False)
                return false;
            return null;
        }
    }
}
