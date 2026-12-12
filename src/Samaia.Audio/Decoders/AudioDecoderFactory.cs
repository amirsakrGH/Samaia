using System.Runtime.InteropServices;
using NAudio.Wave;
using Samaia.Core.Audio;
using Samaia.Core.Errors;

namespace Samaia.Audio.Decoders;

public sealed class AudioDecoderFactory : IAudioDecoderFactory
{
    // Media Foundation HRESULTs that mean "no codec/source for this content on this machine".
    const int MF_E_UNSUPPORTED_BYTESTREAM_TYPE = unchecked((int)0xC00D36C4);
    const int MF_E_TOPO_CODEC_NOT_FOUND = unchecked((int)0xC00D5212);
    const int MF_E_INVALIDMEDIATYPE = unchecked((int)0xC00D36B4);
    const int MF_E_NOT_FOUND = unchecked((int)0xC00D36D5);

    public IAudioDecoder Open(string path)
    {
        AudioContainer container;
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (s.Length == 0) throw new SamaiaException(SamaiaErrorKind.CorruptFile, "File is empty.");
            container = ContainerSniffer.Detect(s);
            if (container == AudioContainer.OggOpus)
            {
                s.Position = 0;
                int ch = ContainerSniffer.ReadOpusChannels(s)
                    ?? throw new SamaiaException(SamaiaErrorKind.UnsupportedFormat, "Opus stream layout is not supported.");
                return Wrap(() => new OpusDecoder(path, ch), container);
            }
        }
        catch (FileNotFoundException e) { throw new SamaiaException(SamaiaErrorKind.FileNotFound, "File not found.", e); }
        catch (DirectoryNotFoundException e) { throw new SamaiaException(SamaiaErrorKind.FileNotFound, "File not found.", e); }
        catch (UnauthorizedAccessException e) { throw new SamaiaException(SamaiaErrorKind.PermissionDenied, "Access denied.", e); }
        catch (IOException e) { throw new SamaiaException(SamaiaErrorKind.PermissionDenied, "File could not be read.", e); }

        return container switch
        {
            AudioContainer.Wav => Wrap(() => new NAudioDecoder(new WaveFileReader(path), "WAV"), container),
            AudioContainer.OggVorbis => Wrap(() => new VorbisDecoder(path), container),
            AudioContainer.Mp3 => OpenMp3(path),
            AudioContainer.Flac or AudioContainer.Mp4 or AudioContainer.Asf or AudioContainer.AdtsAac
                => Wrap(() => OpenMediaFoundation(path, container.ToString()), container),
            AudioContainer.OggOther => throw new SamaiaException(SamaiaErrorKind.UnsupportedFormat, "Unsupported Ogg codec."),
            _ => throw new SamaiaException(SamaiaErrorKind.UnsupportedFormat, "Unrecognized audio format."),
        };
    }

    static MediaFoundationDecoder OpenMediaFoundation(string path, string codec) => new(path, codec);

    static IAudioDecoder OpenMp3(string path)
    {
        Mp3Header header;
        using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            header = Mp3GaplessInfo.Read(s);
        try { return new Mp3Decoder(path, header); }
        catch (InvalidDataException e) { throw new SamaiaException(SamaiaErrorKind.CorruptFile, "The file is damaged or not a valid audio file.", e); }
        catch (UnauthorizedAccessException e) { throw new SamaiaException(SamaiaErrorKind.PermissionDenied, "Access denied.", e); }
        catch (Exception e) when (e is not IOException)
        {
            // ACM MP3 codec unavailable: Media Foundation fallback. MF already compensates the 529-sample
            // decoder delay; measured seeks are only frame-approximate (documented limitation).
            return Wrap(() => new MediaFoundationDecoder(path, "MP3", header.Delay, Math.Max(0, header.Padding - 529)), AudioContainer.Mp3);
        }
    }

    static IAudioDecoder Wrap(Func<IAudioDecoder> open, AudioContainer container)
    {
        try { return open(); }
        catch (SamaiaException) { throw; }
        catch (COMException e) when (e.HResult is MF_E_TOPO_CODEC_NOT_FOUND or MF_E_NOT_FOUND)
        { throw new SamaiaException(SamaiaErrorKind.MissingCodec, $"No {container} decoder is installed on this system.", e); }
        catch (COMException e) when (e.HResult is MF_E_UNSUPPORTED_BYTESTREAM_TYPE or MF_E_INVALIDMEDIATYPE)
        { throw new SamaiaException(SamaiaErrorKind.CorruptFile, "The file is damaged or not a valid audio file.", e); }
        catch (COMException e) when (e.HResult == unchecked((int)0x80070005))
        { throw new SamaiaException(SamaiaErrorKind.PermissionDenied, "Access denied.", e); }
        catch (Exception e) when (e is COMException or InvalidDataException or FormatException or EndOfStreamException
                                      or ArgumentException or InvalidOperationException or IndexOutOfRangeException)
        { throw new SamaiaException(SamaiaErrorKind.CorruptFile, "The file is damaged or not a valid audio file.", e); }
    }
}
