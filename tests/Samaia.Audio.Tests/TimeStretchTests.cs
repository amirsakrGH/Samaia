using System.Diagnostics;
using Samaia.Audio.Decoders;
using Samaia.Audio.DSP;

namespace Samaia.Audio.Tests;

public class TimeStretchTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0.5)] [InlineData(0.75)] [InlineData(1.0)] [InlineData(1.5)] [InlineData(2.0)] [InlineData(2.5)]
    public void Changes_duration_but_preserves_pitch(double tempo)
    {
        const int rate = 44100;
        using var d = new AudioDecoderFactory().Open(Path.Combine(AppContext.BaseDirectory, "fixtures", "tone_pcm16.wav"));
        var input = DecoderMatrixTests.ReadAll(d);
        var ts = new SoundTouchTimeStretch();
        ts.Configure(rate, 2);
        ts.Tempo = tempo;

        var outList = new List<float>();
        var buf = new float[8192];
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < input.Length; i += 4096)
        {
            ts.Put(input.AsSpan(i, Math.Min(4096, input.Length - i)));
            int n; while ((n = ts.Receive(buf)) > 0) outList.AddRange(buf.AsSpan(0, n));
        }
        ts.Flush();
        { int n; while ((n = ts.Receive(buf)) > 0) outList.AddRange(buf.AsSpan(0, n)); }
        sw.Stop();
        var result = outList.ToArray();

        double seconds = result.Length / 2.0 / rate, expected = 6.0 / tempo;
        double realtime = 6.0 / sw.Elapsed.TotalSeconds;
        // Pitch: dominant frequency of the 220 Hz bed in a burst-free window (zero-crossing count).
        double f = ZeroCrossingHz(result, 2, rate, from: (int)(1.5 / tempo * rate), seconds: 0.25 / tempo);
        output.WriteLine($"tempo {tempo}: {seconds:F3}s (expected {expected:F3}), bed {f:F1} Hz, {realtime:F0}x realtime");
        Assert.InRange(seconds, expected * 0.98, expected * 1.02 + 0.1);
        Assert.InRange(f, 215, 225);
    }

    static double ZeroCrossingHz(float[] pcm, int ch, int rate, int from, double seconds)
    {
        int n = (int)(seconds * rate), crossings = 0;
        for (int i = from + 1; i < from + n; i++)
            if (pcm[(i - 1) * ch] < 0 != pcm[i * ch] < 0) crossings++;
        return crossings / 2.0 / seconds;
    }
}
