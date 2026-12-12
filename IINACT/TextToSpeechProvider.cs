using System.Speech.Synthesis;
using System.Web;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace IINACT;

internal class TextToSpeechProvider
{
    private readonly object speechLock = new();
    private readonly HttpClient client = new();
    private readonly SpeechSynthesizer? speechSynthesizer;
    private readonly Configuration configuration;
    
    public TextToSpeechProvider(Configuration config)
    {
        this.configuration = config;
        if (!Dalamud.Utility.Util.IsWine())
        {
            try
            {
                speechSynthesizer = new SpeechSynthesizer();
                speechSynthesizer?.SetOutputToDefaultAudioDevice();
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "Failed to initialize SAPI TTS engine");
                speechSynthesizer = null;
            }
        }
        
        Advanced_Combat_Tracker.ActGlobals.oFormActMain.TextToSpeech += Speak;
    }
    
    public void Speak(string message)
    {
        Task.Run(() =>
        {
            try
            {
                if (speechSynthesizer == null || configuration.ForceGoogleTts)
                    SpeakGoogle(message);
                else
                    SpeakSapi(message);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, $"TTS failed to play back {message}");
            }
        });
    }

    private void SpeakGoogle(string message)
    {
        var query = HttpUtility.UrlEncode(message);
        var lang = configuration.GoogleTtsLanguage;
        if (string.IsNullOrWhiteSpace(lang)) lang = "en";
        var url = $"https://translate.google.com/translate_tts?ie=UTF-8&client=tw-ob&tl={lang}&q={query}";
        var mp3Data = client.GetByteArrayAsync(url).Result;

        using var stream = new MemoryStream(mp3Data);
        using var reader = new Mp3FileReader(stream);

        lock (speechLock)
            Play(reader, configuration.TtsPlaybackDevice);
    }
    
    private void SpeakSapi(string message)
    {
        lock (speechLock)
        {
            if (speechSynthesizer == null) return;

            // Render to memory and play back like Google TTS, as SAPI's own volume caps at 100%
            using var stream = new MemoryStream();
            speechSynthesizer.SetOutputToWaveStream(stream);
            speechSynthesizer.Speak(message);
            speechSynthesizer.SetOutputToNull();

            stream.Position = 0;
            using var reader = new WaveFileReader(stream);
            Play(reader, -1);
        }
    }

    private void Play(WaveStream reader, int deviceNumber)
    {
        using var waveOut = new WaveOutEvent();
        waveOut.DeviceNumber = deviceNumber;
        // WaveOutEvent.Volume would change the volume of the whole process, so scale the samples instead
        waveOut.Init(new VolumeSampleProvider(reader.ToSampleProvider()) { Volume = Volume / 100f });

        using var waitHandle = new ManualResetEventSlim(false);
        waveOut.PlaybackStopped += (_, _) => waitHandle.Set();
        waveOut.Play();
        waitHandle.Wait();
    }

    private int Volume => Math.Clamp(configuration.TtsVolume, 0, 200);
}
