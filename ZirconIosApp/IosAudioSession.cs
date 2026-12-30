using AVFoundation;
using Client.Envir;
using Foundation;
using System;

namespace ZirconIosApp
{
    /// <summary>
    /// Configures and maintains the iOS AVAudioSession for game playback.
    /// Uses Playback + MixWithOthers so audio plays even when the hardware silent
    /// switch is engaged while respecting volume buttons and in-game mute settings.
    /// </summary>
    internal static class IosAudioSession
    {
        private static readonly object Sync = new object();
        private static bool _configured;
        private static NSObject _interruptionObserver;

        internal static void EnsureActive()
        {
            lock (Sync)
            {
                try
                {
                    AVAudioSession session = AVAudioSession.SharedInstance();
                    NSError catErr = session.SetCategory(
                        AVAudioSessionCategory.Playback,
                        AVAudioSessionCategoryOptions.MixWithOthers);
                    bool activeOk = session.SetActive(true, out NSError actErr);

                    if (!_configured)
                    {
                        _configured = true;
                        IosLog.Write(
                            $"audio: session configured catErr={(catErr?.LocalizedDescription ?? "none")} " +
                            $"active={activeOk} actErr={(actErr?.LocalizedDescription ?? "none")}");
                    }

                    if (_interruptionObserver == null)
                    {
                        _interruptionObserver = NSNotificationCenter.DefaultCenter.AddObserver(
                            AVAudioSession.InterruptionNotification,
                            OnInterruption);
                    }
                }
                catch (Exception e)
                {
                    IosLog.Write("audio: session setup failed: " + e.Message);
                }
            }
        }

        private static void OnInterruption(NSNotification notification)
        {
            try
            {
                NSNumber typeNum = notification?.UserInfo?.ObjectForKey((NSString)"AVAudioSessionInterruptionTypeKey") as NSNumber;
                if (typeNum == null)
                    return;

                ulong rawType = typeNum.UInt64Value;
                if (rawType == (ulong)AVAudioSessionInterruptionType.Began)
                {
                    IosLog.Write("audio: interruption began");
                    DXSoundManager.PauseForIosLifecycle();
                }
                else if (rawType == (ulong)AVAudioSessionInterruptionType.Ended)
                {
                    IosLog.Write("audio: interruption ended");
                    EnsureActive();
                    DXSoundManager.ResumeForIosLifecycle();
                }
            }
            catch (Exception e)
            {
                IosLog.Write("audio: interruption handler failed: " + e.Message);
            }
        }

        internal static void SetPaused(bool paused)
        {
            if (paused)
            {
                DXSoundManager.PauseForIosLifecycle();
            }
            else
            {
                EnsureActive();
                DXSoundManager.ResumeForIosLifecycle();
            }
        }
    }
}
