using System.IO;
using System.Media;
using System.Windows.Media;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Formats;

namespace StoryMapStudio.App;

/// <summary>
/// Прослушивание звуков игры. WAV декодируется в чистый PCM и играется через SoundPlayer (winmm) —
/// это надёжнее MediaPlayer, который молча не играет часть файлов. MP3/OGG — через MediaPlayer с выводом ошибок.
/// </summary>
public static class AudioPreview
{
    private static SoundPlayer? _sound;
    private static MediaPlayer? _media;

    public static void Stop()
    {
        _sound?.Stop();
        _sound?.Dispose();
        _sound = null;
        _media?.Stop();
        _media?.Close();
        _media = null;
    }

    public static void Play(string gamePath, byte[] data)
    {
        Stop();
        var ext = Path.GetExtension(gamePath).ToLowerInvariant();
        if (ext == ".wav")
        {
            try
            {
                var info = WavDecoder.ReadInfo(data);
                var pcm = WavDecoder.ToPcm16Wav(data);
                _sound = new SoundPlayer(new MemoryStream(pcm));
                _sound.Play();
                AppLog.Info("audio", L.T($"▶ {gamePath}", $"▶ {gamePath}") +
                                     (info is null ? "" : $"  ({info.FormatName}, {info.SampleRate} Hz, {info.Channels} ch, {info.Duration:F2} s)"));
                return;
            }
            catch (NotSupportedException e)
            {
                AppLog.Warn("audio", L.T($"{e.Message} — пробую системный декодер", $"{e.Message} — trying the system decoder"));
            }
            catch (Exception e)
            {
                AppLog.Error("audio", L.T("Не удалось воспроизвести: ", "Playback failed: ") + e.Message, e);
                return;
            }
        }

        // MP3 / OGG / необычные WAV — через Media Foundation.
        var tmp = Path.Combine(Path.GetTempPath(), "sms_audio_" + Guid.NewGuid().ToString("N")[..8] + ext);
        File.WriteAllBytes(tmp, data);
        _media = new MediaPlayer();
        _media.MediaFailed += (_, e) =>
            AppLog.Error("audio", L.T($"Windows не смог воспроизвести {gamePath}: ", $"Windows could not play {gamePath}: ") +
                                  e.ErrorException?.Message +
                                  (ext == ".ogg" ? L.T(" (для OGG нужен кодек «Расширения для веб-медиа» из Microsoft Store)",
                                      " (OGG needs the “Web Media Extensions” codec from Microsoft Store)") : ""),
                e.ErrorException);
        _media.MediaOpened += (_, _) => AppLog.Info("audio", $"▶ {gamePath}  ({_media?.NaturalDuration})");
        _media.Open(new Uri(tmp));
        _media.Play();
    }
}
