using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using System;

namespace ZirconDroidApp
{
    /// <summary>
    /// PackageInstaller 安装会话的结果广播接收器。
    ///
    /// 只注册成应用内部接收器（Exported = false），避免外部应用伪造「安装成功」广播。
    /// 系统回调的 Intent 里带 EXTRA_STATUS；STATUS_PENDING_USER_ACTION 时还必须把
    /// EXTRA_INTENT（系统安装确认界面）用 NewTask 拉起来，否则用户看不到确认框。
    /// </summary>
    [BroadcastReceiver(Exported = false)]
    public sealed class InstallResultReceiver : BroadcastReceiver
    {
        internal const string ExtraApkPath = "com.strata.mud3.EXTRA_APK_PATH";

        public override void OnReceive(Context context, Intent intent)
        {
            if (intent == null)
                return;

            try
            {
                int status = intent.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure);
                string apkPath = intent.GetStringExtra(ExtraApkPath) ?? string.Empty;
                string message = intent.GetStringExtra(PackageInstaller.ExtraStatusMessage) ?? string.Empty;

                if (status == (int)PackageInstallStatus.PendingUserAction)
                {
                    Intent confirmIntent = GetParcelableIntent(intent);

                    if (confirmIntent != null)
                    {
                        // 接收器没有 Activity 栈，必须 NewTask；否则部分 ROM 直接吞掉确认界面
                        confirmIntent.AddFlags(ActivityFlags.NewTask);
                        context.StartActivity(confirmIntent);
                        AndroidHost.Log("install receiver: launching pending user action");
                    }
                    else
                    {
                        AndroidHost.Log("install receiver: pending user action without EXTRA_INTENT");
                    }

                    Updater.NotifyInstallResult(status, "等待用户确认安装", apkPath);
                    return;
                }

                AndroidHost.Log($"install receiver: status={status} message={message}");
                Updater.NotifyInstallResult(status, message, apkPath);
            }
            catch (Exception e)
            {
                AndroidHost.Log("install receiver failed: " + e);
            }
        }

        /// <summary>
        /// API 33+ 的 Intent.GetParcelableExtra(string) 已废弃（且 targetSdk 36 会提示），
        /// 按版本分支调用带 Class 参数的新重载；低版本仍走旧重载。
        /// </summary>
        private static Intent GetParcelableIntent(Intent source)
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.Tiramisu)
                return source.GetParcelableExtra(Intent.ExtraIntent, Java.Lang.Class.FromType(typeof(Intent))) as Intent;

#pragma warning disable CS0618
            return source.GetParcelableExtra(Intent.ExtraIntent) as Intent;
#pragma warning restore CS0618
        }
    }
}
