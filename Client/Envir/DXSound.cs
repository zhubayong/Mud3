#if !IOS
using Shared.Rendering;
using SharpDX.DirectSound;
using System;
using System.Collections.Generic;
using System.IO;
using NAudioWave = NAudio.Wave;
using NAudioVorbis = NAudio.Vorbis;
using SharpDXMultimedia = SharpDX.Multimedia;

namespace Client.Envir
{
    public sealed class DXSound : ISoundCacheItem
    {
        public string FileName { get; set; }

        public List<SecondarySoundBuffer> BufferList = new List<SecondarySoundBuffer>();

        private SharpDXMultimedia.WaveFormat Format;
        private byte[] RawData;


        public DateTime ExpireTime { get; set; }
        public bool Loop { get; set; }

        public SoundType SoundType { get; set; }

        public int Volume { get; set; }

        public DXSound(string fileName, SoundType type)
        {
            FileName = fileName;
            SoundType = type;

            Volume = DXSoundManager.GetVolume(SoundType);
        }
        public void Play()
        {
            if (RawData == null)
            {
                string soundFileName = GetResolvedFileName();

                if (soundFileName == null)
                {
                    return;
                }

                if (string.Equals(Path.GetExtension(soundFileName), ".mp3", StringComparison.OrdinalIgnoreCase))
                {
                    using (var mp3 = new NAudioWave.Mp3FileReader(soundFileName))
                    {
                        Format = ConvertWaveFormat(mp3.WaveFormat);

                        RawData = ReadAllBytes(mp3);
                    }
                }
                else if (string.Equals(Path.GetExtension(soundFileName), ".ogg", StringComparison.OrdinalIgnoreCase))
                {
                    using (var ogg = new NAudioVorbis.VorbisWaveReader(soundFileName))
                    {
                        Format = ConvertWaveFormat(ogg.WaveFormat);
                        RawData = ReadAllBytes(ogg);
                    }
                }
                else
                {
                    using (var waveReader = new NAudioWave.WaveFileReader(soundFileName))
                    {
                        Format = ConvertWaveFormat(waveReader.WaveFormat);
                        RawData = ReadAllBytes(waveReader);
                    }
                }
                RenderingPipelineManager.RegisterSoundCache(this);
            }


            if (BufferList.Count == 0)
            {
                CreateBuffer();
            }

            if (Loop)
            {
                if (!IsBufferPlaying(BufferList[0]))
                {
                    BufferList[0].Play(0, PlayFlags.Looping);
                }

                ExpireTime = DateTime.MaxValue;
                return;
            }
            ExpireTime = CEnvir.Now + Config.CacheDuration;

            for (int i = BufferList.Count - 1; i >= 0; i--)
            {
                if (BufferList[i].IsDisposed)
                {
                    BufferList.RemoveAt(i);
                    continue;
                }

                if (IsBufferPlaying(BufferList[i]))
                {
                    continue;
                }

                BufferList[i].Play(0, PlayFlags.None);
                return;
            }

            if (BufferList.Count >= Config.SoundOverLap)
            {
                return;
            }

            SecondarySoundBuffer buff = CreateBuffer();
            buff.Play(0, PlayFlags.None);
        }
        public void Stop()
        {
            if (BufferList == null)
            {
                return;
            }

            if (Loop)
            {
                ExpireTime = CEnvir.Now + Config.CacheDuration;
            }

            for (int i = BufferList.Count - 1; i >= 0; i--)
            {
                if (BufferList[i].IsDisposed)
                {
                    BufferList.RemoveAt(i);
                    continue;
                }
                BufferList[i].CurrentPosition = 0;
                BufferList[i].Stop();
            }
        }

        private SecondarySoundBuffer CreateBuffer()
        {
            SecondarySoundBuffer buff;
            BufferFlags flags = BufferFlags.ControlVolume;

            if (Config.SoundInBackground)
            {
                flags |= BufferFlags.GlobalFocus;
            }

            var description = new SoundBufferDescription
            {
                Format = Format,
                BufferBytes = RawData.Length,
                Flags = flags
            };

            BufferList.Add(buff = new SecondarySoundBuffer(DXSoundManager.Device, description)
            {
                Volume = Volume
            });

            buff.Write(RawData, 0, LockFlags.EntireBuffer);

            return buff;
        }
        public void DisposeSoundBuffer()
        {
            RawData = null;

            for (int i = BufferList.Count - 1; i >= 0; i--)
            {
                if (!BufferList[i].IsDisposed)
                {
                    BufferList[i].Dispose();
                }

                BufferList.RemoveAt(i);
            }

            RenderingPipelineManager.UnregisterSoundCache(this);
            ExpireTime = DateTime.MinValue;
        }

        public void SetVolume()
        {
            Volume = DXSoundManager.GetVolume(SoundType);

            for (int i = BufferList.Count - 1; i >= 0; i--)
            {
                if (BufferList[i].IsDisposed)
                {
                    BufferList.RemoveAt(i);
                    continue;
                }

                BufferList[i].Volume = Volume;
            }
        }

        public void UpdateFlags()
        {
            for (int i = BufferList.Count - 1; i >= 0; i--)
            {
                SecondarySoundBuffer buffer = CreateBuffer();

                buffer.CurrentPosition = GetCurrentPlayPosition(BufferList[0]);

                if (IsBufferPlaying(BufferList[0]))
                {
                    buffer.Play(0, Loop ? PlayFlags.Looping : PlayFlags.None);
                }

                if (!BufferList[0].IsDisposed)
                {
                    BufferList[0].Dispose();
                }

                BufferList.RemoveAt(0);
            }

        }

        private static bool IsBufferPlaying(SecondarySoundBuffer buffer)
        {
            return ((BufferStatus)buffer.Status).HasFlag(BufferStatus.Playing);
        }

        private static int GetCurrentPlayPosition(SecondarySoundBuffer buffer)
        {
            buffer.GetCurrentPosition(out int playCursor, out _);
            return playCursor;
        }

        private static SharpDXMultimedia.WaveFormat ConvertWaveFormat(global::NAudio.Wave.WaveFormat sourceFormat)
        {
            if (!Enum.TryParse(sourceFormat.Encoding.ToString(), out SharpDXMultimedia.WaveFormatEncoding encoding))
                encoding = SharpDXMultimedia.WaveFormatEncoding.Pcm;

            return SharpDXMultimedia.WaveFormat.CreateCustomFormat(
                encoding,
                sourceFormat.SampleRate,
                sourceFormat.Channels,
                sourceFormat.AverageBytesPerSecond,
                sourceFormat.BlockAlign,
                sourceFormat.BitsPerSample);
        }

        private static byte[] ReadAllBytes(NAudioWave.WaveStream stream)
        {
            stream.Position = 0;

            using (var memory = new MemoryStream())
            {
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }

        private string GetResolvedFileName()
        {
            if (File.Exists(FileName))
            {
                return FileName;
            }

            string oggFileName = Path.ChangeExtension(FileName, ".ogg");

            if (File.Exists(oggFileName))
            {
                return oggFileName;
            }

            return null;
        }
    }
}
#endif

#if IOS
using AVFoundation;
using Foundation;
using Shared.Rendering;
using System;
using System.Collections.Generic;
using System.IO;
using ZirconIosApp;

namespace Client.Envir
{
    /// <summary>
    /// iOS AVFoundation audio implementation. Streams WAV/compressed audio directly
    /// from disk via AVAudioPlayer.FromUrl so large 25-39 MB BGM tracks never bloat
    /// managed heap memory, normalizes Windows backslash paths, and builds a
    /// lowercase index for case-sensitive APFS lookups.
    /// </summary>
    public sealed class DXSound : ISoundCacheItem
    {
        private const int MaxCachedSounds = 24;
        private const int SfxMinIntervalMs = 40;
        private const int MaxErrorLogs = 8;

        private static readonly object _soundIndexLock = new object();
        private static Dictionary<string, string> _soundIndex;
        private static bool _soundIndexBuilt;
        private static bool _soundIndexHasFiles;

        private static readonly object _globalLock = new object();
        private static readonly List<DXSound> _loadedSounds = new List<DXSound>();

        private static int _errorLogCount;

        private readonly object _lock = new object();
        private readonly List<AVAudioPlayer> _players = new List<AVAudioPlayer>();
        private string _resolvedPath;
        private bool _resolvedMiss;
        private long _lastPlayTick;
        private long _lastUsedTick;
        private bool _resumeLoopOnForeground;

        public string FileName { get; set; }
        public DateTime ExpireTime { get; set; }
        public bool Loop { get; set; }
        public SoundType SoundType { get; set; }
        public int Volume { get; set; }

        public DXSound(string fileName, SoundType type)
        {
            FileName = fileName;
            SoundType = type;
            Volume = DXSoundManager.GetVolume(type);
        }

        internal static void ResetSoundDirectoryIndex()
        {
            lock (_soundIndexLock)
            {
                _soundIndexBuilt = false;
                _soundIndexHasFiles = false;
                _soundIndex = null;
            }
        }

        private static Dictionary<string, string> GetOrBuildSoundIndex()
        {
            lock (_soundIndexLock)
            {
                if (_soundIndexBuilt && _soundIndexHasFiles)
                    return _soundIndex;

                Dictionary<string, string> index = new Dictionary<string, string>(StringComparer.Ordinal);
                int count = 0;
                List<string> roots = new List<string>();

                try
                {
                    string currentDir = Environment.CurrentDirectory;
                    if (!string.IsNullOrEmpty(currentDir))
                        roots.Add(Path.Combine(currentDir, "Sound"));
                }
                catch { }

                try
                {
                    string bundlePath = NSBundle.MainBundle?.BundlePath;
                    if (!string.IsNullOrEmpty(bundlePath))
                        roots.Add(Path.Combine(bundlePath, "Sound"));
                }
                catch { }

                for (int r = 0; r < roots.Count; r++)
                {
                    string dir = roots[r];
                    try
                    {
                        if (!Directory.Exists(dir))
                            continue;

                        foreach (string fullPath in Directory.EnumerateFiles(dir))
                        {
                            string name = Path.GetFileName(fullPath);
                            if (string.IsNullOrEmpty(name))
                                continue;

                            string key = name.ToLowerInvariant();
                            if (!index.ContainsKey(key))
                            {
                                index[key] = fullPath;
                                count++;
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        LogAudioError("audio: failed indexing " + dir + ": " + e.Message);
                    }
                }

                if (!_soundIndexBuilt || count > 0)
                {
                    _soundIndex = index;
                    _soundIndexHasFiles = count > 0;
                    _soundIndexBuilt = true;
                    MobileHostBridge.Log($"audio: indexed {count} sound files from [{string.Join(", ", roots)}]");
                }

                return _soundIndex;
            }
        }

        private static void LogAudioError(string message)
        {
            if (System.Threading.Interlocked.Increment(ref _errorLogCount) <= MaxErrorLogs)
                MobileHostBridge.Log(message);
        }

        private string ResolvePathLocked()
        {
            if (_resolvedPath != null)
                return _resolvedPath;
            if (_resolvedMiss)
                return null;

            string baseDir = null;
            try { baseDir = Environment.CurrentDirectory; } catch { }

            Dictionary<string, string> index = GetOrBuildSoundIndex();
            string resolved = IosAudioMath.ResolveSoundFile(FileName, baseDir, index, File.Exists);
            if (resolved == null)
            {
                // Avoid permanently caching a miss before the Sound directory has files.
                bool hasFiles;
                lock (_soundIndexLock)
                    hasFiles = _soundIndexHasFiles;
                if (hasFiles)
                    _resolvedMiss = true;
                return null;
            }

            _resolvedPath = resolved;
            return _resolvedPath;
        }

        private static AVAudioPlayer CreatePlayer(string path, float gain, bool loop)
        {
            try
            {
                using NSUrl url = NSUrl.FromFilename(path);
                AVAudioPlayer player = AVAudioPlayer.FromUrl(url, out NSError error);
                if (player == null || error != null)
                {
                    player?.Dispose();
                    LogAudioError($"audio: AVAudioPlayer failed for {Path.GetFileName(path)}: {error?.LocalizedDescription ?? "null player"}");
                    return null;
                }

                player.NumberOfLoops = loop ? (nint)(-1) : (nint)0;
                player.Volume = gain;
                player.PrepareToPlay();
                return player;
            }
            catch (Exception e)
            {
                LogAudioError($"audio: exception creating player for {Path.GetFileName(path)}: {e.Message}");
                return null;
            }
        }

        private static void RegisterLoaded(DXSound sound)
        {
            lock (_globalLock)
            {
                if (!_loadedSounds.Contains(sound))
                    _loadedSounds.Add(sound);
            }
        }

        private static void UnregisterLoaded(DXSound sound)
        {
            lock (_globalLock)
            {
                _loadedSounds.Remove(sound);
            }
        }

        private static void TrimGlobalCacheIfNeeded(DXSound keepSound)
        {
            List<DXSound> toEvict = null;

            lock (_globalLock)
            {
                if (_loadedSounds.Count <= MaxCachedSounds)
                    return;

                int excess = _loadedSounds.Count - MaxCachedSounds;
                List<DXSound> idleCandidates = new List<DXSound>();
                List<DXSound> fallbackCandidates = new List<DXSound>();

                for (int i = 0; i < _loadedSounds.Count; i++)
                {
                    DXSound s = _loadedSounds[i];
                    if (ReferenceEquals(s, keepSound) || s.Loop)
                        continue;

                    if (s.IsAnyPlayingSnapshot())
                        fallbackCandidates.Add(s);
                    else
                        idleCandidates.Add(s);
                }

                idleCandidates.Sort((a, b) => a._lastUsedTick.CompareTo(b._lastUsedTick));
                fallbackCandidates.Sort((a, b) => a._lastUsedTick.CompareTo(b._lastUsedTick));

                toEvict = new List<DXSound>(excess);
                for (int i = 0; i < idleCandidates.Count && toEvict.Count < excess; i++)
                    toEvict.Add(idleCandidates[i]);
                for (int i = 0; i < fallbackCandidates.Count && toEvict.Count < excess; i++)
                    toEvict.Add(fallbackCandidates[i]);
            }

            if (toEvict != null)
            {
                for (int i = 0; i < toEvict.Count; i++)
                    toEvict[i].DisposeSoundBuffer();
            }
        }

        private bool IsAnyPlayingSnapshot()
        {
            lock (_lock)
            {
                for (int i = 0; i < _players.Count; i++)
                {
                    try
                    {
                        if (_players[i].Playing)
                            return true;
                    }
                    catch { }
                }
                return false;
            }
        }

        public void Play()
        {
            Volume = DXSoundManager.GetVolume(SoundType);
            float gain = IosAudioMath.CentibelsToIosGain(Volume);

            if (!Loop && gain <= 0F)
                return;

            long nowTick = Environment.TickCount64;
            if (!Loop && IosAudioMath.ShouldThrottleSfx(_lastPlayTick, nowTick, SfxMinIntervalMs))
                return;

            bool needGlobalTrim = false;

            lock (_lock)
            {
                string path = ResolvePathLocked();
                if (path == null)
                    return;

                if (Loop)
                {
                    if (_players.Count > 0)
                    {
                        AVAudioPlayer existing = _players[0];
                        existing.Volume = gain;
                        if (!existing.Playing)
                        {
                            existing.CurrentTime = 0;
                            existing.Play();
                        }
                        ExpireTime = DateTime.MaxValue;
                        _lastUsedTick = nowTick;
                        return;
                    }

                    AVAudioPlayer loopPlayer = CreatePlayer(path, gain, loop: true);
                    if (loopPlayer == null)
                        return;

                    loopPlayer.Play();
                    _players.Add(loopPlayer);
                    ExpireTime = DateTime.MaxValue;
                    _lastUsedTick = nowTick;
                    RenderingPipelineManager.RegisterSoundCache(this);
                    RegisterLoaded(this);
                    return;
                }

                for (int i = 0; i < _players.Count; i++)
                {
                    AVAudioPlayer existing = _players[i];
                    if (existing.Playing)
                        continue;

                    existing.Volume = gain;
                    existing.CurrentTime = 0;
                    existing.Play();
                    _lastPlayTick = nowTick;
                    _lastUsedTick = nowTick;
                    ExpireTime = CEnvir.Now + Config.CacheDuration;
                    return;
                }

                int maxOverlap = IosAudioMath.ComputeMaxOverlap(Config.SoundOverLap);
                if (_players.Count >= maxOverlap)
                    return;

                AVAudioPlayer sfxPlayer = CreatePlayer(path, gain, loop: false);
                if (sfxPlayer == null)
                    return;

                sfxPlayer.Play();
                _players.Add(sfxPlayer);
                _lastPlayTick = nowTick;
                _lastUsedTick = nowTick;
                ExpireTime = CEnvir.Now + Config.CacheDuration;
                RenderingPipelineManager.RegisterSoundCache(this);
                RegisterLoaded(this);
                needGlobalTrim = true;
            }

            if (needGlobalTrim)
                TrimGlobalCacheIfNeeded(this);
        }

        public void Stop()
        {
            if (Loop)
            {
                DisposeSoundBuffer();
                return;
            }

            lock (_lock)
            {
                _resumeLoopOnForeground = false;
                for (int i = _players.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        _players[i].Stop();
                        _players[i].CurrentTime = 0;
                    }
                    catch { }
                }
            }
        }

        public void DisposeSoundBuffer()
        {
            lock (_lock)
            {
                _resumeLoopOnForeground = false;
                for (int i = _players.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        _players[i].Stop();
                        _players[i].Dispose();
                    }
                    catch { }
                }
                _players.Clear();
            }

            UnregisterLoaded(this);
            try { RenderingPipelineManager.UnregisterSoundCache(this); } catch { }
            ExpireTime = DateTime.MinValue;
        }

        public void SetVolume()
        {
            Volume = DXSoundManager.GetVolume(SoundType);
            float gain = IosAudioMath.CentibelsToIosGain(Volume);

            lock (_lock)
            {
                for (int i = 0; i < _players.Count; i++)
                {
                    try
                    {
                        _players[i].Volume = gain;
                    }
                    catch { }
                }
            }
        }

        public void UpdateFlags()
        {
            // Background pause/resume is handled via iOS app lifecycle notifications.
        }

        internal static void PauseAllForLifecycle()
        {
            DXSound[] snapshot;
            lock (_globalLock)
                snapshot = _loadedSounds.ToArray();

            for (int i = 0; i < snapshot.Length; i++)
            {
                DXSound sound = snapshot[i];
                lock (sound._lock)
                {
                    bool anyPlaying = false;
                    for (int j = 0; j < sound._players.Count; j++)
                    {
                        try
                        {
                            AVAudioPlayer player = sound._players[j];
                            if (player.Playing)
                            {
                                anyPlaying = true;
                                if (sound.Loop)
                                    player.Pause();
                                else
                                {
                                    player.Stop();
                                    player.CurrentTime = 0;
                                }
                            }
                        }
                        catch { }
                    }

                    sound._resumeLoopOnForeground = sound.Loop && anyPlaying;
                }
            }
        }

        internal static void ResumeAllForLifecycle()
        {
            DXSound[] snapshot;
            lock (_globalLock)
                snapshot = _loadedSounds.ToArray();

            for (int i = 0; i < snapshot.Length; i++)
            {
                DXSound sound = snapshot[i];
                bool shouldResume;
                lock (sound._lock)
                {
                    shouldResume = sound._resumeLoopOnForeground;
                    sound._resumeLoopOnForeground = false;
                }

                if (shouldResume)
                    sound.Play();
            }
        }

        internal static void TrimIdleSounds()
        {
            DXSound[] snapshot;
            lock (_globalLock)
                snapshot = _loadedSounds.ToArray();

            for (int i = 0; i < snapshot.Length; i++)
            {
                DXSound sound = snapshot[i];
                if (!sound.Loop && !sound.IsAnyPlayingSnapshot())
                    sound.DisposeSoundBuffer();
            }
        }
    }
}
#endif
