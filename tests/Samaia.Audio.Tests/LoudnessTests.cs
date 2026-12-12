using Samaia.Audio.Decoders;
using Samaia.Audio.DSP;
using Samaia.Core.Audio;
using Samaia.Core.Persistence;

namespace Samaia.Audio.Tests;

public class LoudnessTests
{
    sealed class SineDecoder(int rate, int channels, double amplitude, double hz, double seconds) : IAudioDecoder
    {
        long _pos;
        readonly long _len = (long)(rate * seconds);
        public string CodecName => "sine";
        public int SampleRate => rate;
        public int Channels => channels;
        public long? LengthFrames => _len;
        public bool CanSeek => false;
        public long PositionFrames => _pos;
        public int Read(Span<float> buffer)
        {
            int frames = (int)Math.Min(buffer.Length / channels, _len - _pos);
            for (int f = 0; f < frames; f++, _pos++)
                for (int c = 0; c < channels; c++) buffer[f * channels + c] = (float)(amplitude * Math.Sin(2 * Math.PI * hz * _pos / rate));
            return frames * channels;
        }
        public void Seek(long frame) => throw new NotSupportedException();
        public void Dispose() { }
    }

    [Theory]
    [InlineData(48000, 2, 1.0, 0.0)]     // full-scale 1 kHz in both channels ≈ 0 LUFS (BS.1770 calibration)
    [InlineData(48000, 2, 0.1, -20.0)]
    [InlineData(44100, 2, 0.1, -20.0)]   // rate-aware filter design
    [InlineData(44100, 1, 0.1, -20.0)]   // mono counts on both speakers
    public void Measures_reference_sines(int rate, int ch, double amp, double expected)
    {
        var info = LoudnessMeter.Measure(new SineDecoder(rate, ch, amp, 1000, 5), CancellationToken.None);
        Assert.InRange(info.IntegratedLufs, expected - 0.15, expected + 0.15);
        Assert.InRange(info.SamplePeak, amp * 0.99, amp * 1.0001);
    }

    [Fact]
    public void Silence_is_gated_out()
    {
        var info = LoudnessMeter.Measure(new SineDecoder(48000, 2, 0, 1000, 2), CancellationToken.None);
        Assert.Equal(-70, info.IntegratedLufs);
    }

    [Fact]
    public void Gain_respects_target_and_peak_headroom()
    {
        Assert.Equal(-2, LoudnessNormalizer.GainFor(new LoudnessInfo(-16, 0.5)), 3);             // louder than target: turn down
        Assert.Equal(6.0206, LoudnessNormalizer.GainFor(new LoudnessInfo(-30, 0.5)), 3);         // quiet: limited by peak (0.5 → +6 dB)
        Assert.Equal(12, LoudnessNormalizer.GainFor(new LoudnessInfo(-60, 0.01)), 3);            // clamped
    }

    sealed class MemoryStore : ILoudnessRepository
    {
        public readonly Dictionary<string, LoudnessInfo> Items = [];
        public Task<LoudnessInfo?> GetAsync(string fileKey, CancellationToken ct = default) => Task.FromResult(Items.GetValueOrDefault(fileKey));
        public Task SaveAsync(string fileKey, LoudnessInfo info, CancellationToken ct = default) { Items[fileKey] = info; return Task.CompletedTask; }
    }

    [Fact]
    public async Task Normalizer_measures_once_caches_and_notifies()
    {
        var store = new MemoryStore();
        string path = Path.Combine(AppContext.BaseDirectory, "fixtures", "tone.flac");
        var n = new LoudnessNormalizer(new AudioDecoderFactory(), store, p => "key");
        var ready = new List<string>();
        Assert.Null(n.GetGainDb(path));
        await n.EnsureAsync(path, ready.Add, TestContext.Current.CancellationToken);
        Assert.Equal([path], ready);
        Assert.NotNull(n.GetGainDb(path));
        Assert.Single(store.Items);

        var second = new LoudnessNormalizer(new AudioDecoderFactory(), store, p => "key"); // new session: served from the store
        await second.EnsureAsync(path, _ => { }, TestContext.Current.CancellationToken);
        Assert.Equal(n.GetGainDb(path), second.GetGainDb(path));
    }
}
