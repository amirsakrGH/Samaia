using SoundTouch;
using Samaia.Core.Audio;

namespace Samaia.Audio.DSP;

/// <summary>WSOLA time-stretch via SoundTouch.Net (LGPL-2.1, shipped as a separate replaceable DLL).</summary>
public sealed class SoundTouchTimeStretch : ITimeStretchProcessor
{
    readonly SoundTouchProcessor _st = new();
    int _channels = 2;
    double _tempo = 1.0;

    public void Configure(int sampleRate, int channels)
    {
        _channels = channels;
        _st.SampleRate = sampleRate;
        _st.Channels = channels;
        _st.Tempo = _tempo;
        // Speech-oriented settings: shorter sequences keep consonants crisp for recitations and lectures.
        _st.SetSetting(SettingId.UseQuickSeek, 0);
        _st.SetSetting(SettingId.UseAntiAliasFilter, 1);
    }

    public double Tempo
    {
        get => _tempo;
        set => _st.Tempo = _tempo = Math.Clamp(value, ITimeStretchProcessor.MinTempo, ITimeStretchProcessor.MaxTempo);
    }

    public void Put(ReadOnlySpan<float> interleaved) => _st.PutSamples(interleaved, interleaved.Length / _channels);

    public int Receive(Span<float> interleaved) => _st.ReceiveSamples(interleaved, interleaved.Length / _channels) * _channels;

    public void Flush() => _st.Flush();

    public void Clear() => _st.Clear();
}
