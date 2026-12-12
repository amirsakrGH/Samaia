using System.Runtime.InteropServices;
using NAudio.MediaFoundation;
using Samaia.Core.Audio;

namespace Samaia.Audio.Decoders;

/// <summary>
/// Media Foundation Source Reader decoder (MP3, AAC/M4A, FLAC, WMA) producing float PCM.
/// Uses sample timestamps for sample-accurate seeks and supports trimming encoder delay/padding (gapless MP3).
/// Must be created and used on an MTA thread (the decode thread), never the WPF UI thread.
/// </summary>
internal sealed class MediaFoundationDecoder : IAudioDecoder
{
    const long Hns = 10_000_000;
    readonly string _path;
    IMFSourceReader _reader;
    readonly long _leading;
    float[] _buf = new float[8192];
    int _bufCount, _bufOffset;
    long _bufStart;          // decoded-timeline frame of _buf[0]
    long _discardUntil;      // decoded-timeline frame; earlier audio is dropped (seek/encoder delay)
    long _position;          // decoded-timeline frame of the next sample returned
    long _endDecoded;
    bool _eof;

    static MediaFoundationDecoder() => MediaFoundationApi.Startup();

    public MediaFoundationDecoder(string path, string codecName, long leadingFrames = 0, long trailingFrames = 0)
    {
        CodecName = codecName;
        _path = path;
        _reader = CreateReader(path);
        try
        {

            _reader.GetCurrentMediaType(MF.FirstAudioStream, out var actual);
            actual.GetUINT32(MF.MT_AUDIO_NUM_CHANNELS, out int ch);
            actual.GetUINT32(MF.MT_AUDIO_SAMPLES_PER_SECOND, out int rate);
            Marshal.ReleaseComObject(actual);
            if (ch is < 1 or > 8 || rate is < 8000 or > 384000) throw new InvalidDataException($"Unsupported layout {ch} ch @ {rate} Hz.");
            Channels = ch;
            SampleRate = rate;

            _reader.GetPresentationAttribute(MF.MediaSource, MF.PD_DURATION, out var dur);
            long totalDecoded = dur.hVal > 0 ? (long)Math.Round(dur.hVal * (double)rate / Hns) : 0;
            _leading = leadingFrames;
            _endDecoded = totalDecoded > 0 ? Math.Max(_leading, totalDecoded - trailingFrames) : long.MaxValue;
            LengthFrames = totalDecoded > 0 ? _endDecoded - _leading : null;
            _position = _discardUntil = _leading;
        }
        catch
        {
            Marshal.ReleaseComObject(_reader);
            throw;
        }
    }

    public string CodecName { get; }
    public int SampleRate { get; }
    public int Channels { get; }
    public long? LengthFrames { get; }
    public bool CanSeek => true;
    public long PositionFrames => _position - _leading;

    public int Read(Span<float> interleaved)
    {
        int want = interleaved.Length - interleaved.Length % Channels, written = 0;
        while (written < want && _position < _endDecoded)
        {
            if (_bufOffset >= _bufCount && !ReadSample()) break;
            long frames = Math.Min(Math.Min((_bufCount - _bufOffset) / Channels, (want - written) / Channels), _endDecoded - _position);
            int n = (int)frames * Channels;
            _buf.AsSpan(_bufOffset, n).CopyTo(interleaved[written..]);
            _bufOffset += n;
            written += n;
            _position += frames;
        }
        return written;
    }

    public void Seek(long frame)
    {
        long target = Math.Clamp(frame + _leading, _leading, _endDecoded);
        SeekDecoded(target, target);
    }

    static IMFSourceReader CreateReader(string path)
    {
        MF.MFCreateSourceReaderFromURL(path, IntPtr.Zero, out var reader);
        try
        {
            reader.SetStreamSelection(MF.AllStreams, false);
            reader.SetStreamSelection(MF.FirstAudioStream, true);
            MF.MFCreateMediaType(out var wanted);
            try
            {
                wanted.SetGUID(MF.MT_MAJOR_TYPE, MF.MediaType_Audio);
                wanted.SetGUID(MF.MT_SUBTYPE, MF.AudioFormat_Float);
                reader.SetCurrentMediaType(MF.FirstAudioStream, IntPtr.Zero, wanted);
            }
            finally { Marshal.ReleaseComObject(wanted); }
            return reader;
        }
        catch
        {
            Marshal.ReleaseComObject(reader);
            throw;
        }
    }

    void SeekDecoded(long seekTo, long target)
    {
        // A fresh reader per seek: the MF FLAC source was measured to mis-timestamp the 2nd+ seek on the same reader.
        var fresh = CreateReader(_path);
        Marshal.ReleaseComObject(_reader);
        _reader = fresh;
        _reader.SetCurrentPosition(Guid.Empty, PropVariant.FromInt64((long)(seekTo * (double)Hns / SampleRate)));
        _bufCount = _bufOffset = 0;
        _eof = false;
        _discardUntil = target;
        _position = target;
    }

    /// <summary>Reads the next MF sample into _buf, dropping audio before _discardUntil. False at end of stream.</summary>
    bool ReadSample()
    {
        for (int attempt = 0; ; )
        {
            if (_eof) return false;
            _reader.ReadSample(MF.FirstAudioStream, 0, out _, out int flags, out long ts, out var sample);
            if ((flags & (MF.ReaderFlagEndOfStream | MF.ReaderFlagError)) != 0) _eof = true;
            if ((flags & MF.ReaderFlagCurrentMediaTypeChanged) != 0) _eof = true; // mid-stream format change: stop safely
            if (sample is null) { if (_eof) return false; continue; }
            try
            {
                sample.ConvertToContiguousBuffer(out var mb);
                try
                {
                    mb.Lock(out IntPtr ptr, out _, out int bytes);
                    try
                    {
                        int count = bytes / sizeof(float);
                        if (_buf.Length < count) _buf = new float[count];
                        Marshal.Copy(ptr, _buf, 0, count);
                        _bufCount = count - count % Channels;
                    }
                    finally { mb.Unlock(); }
                }
                finally { Marshal.ReleaseComObject(mb); }
            }
            finally { Marshal.ReleaseComObject(sample); }

            _bufStart = (long)Math.Round(ts * (double)SampleRate / Hns);
            if (_bufStart > _discardUntil && _discardUntil > _leading && attempt++ < 4)
            {
                // Seek landed after the target: back off and decode forward.
                SeekDecoded(Math.Max(0, _discardUntil - SampleRate * attempt), _discardUntil);
                continue;
            }
            long framesInBuf = _bufCount / Channels;
            long skip = Math.Clamp(_discardUntil - _bufStart, 0, framesInBuf);
            _bufOffset = (int)skip * Channels;
            if (_bufOffset < _bufCount)
            {
                _position = _bufStart + skip;
                _discardUntil = 0; // seek satisfied
                return true;
            }
        }
    }

    public void Dispose() => Marshal.ReleaseComObject(_reader);
}
