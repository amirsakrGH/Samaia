using System.Runtime.InteropServices;

namespace Samaia.Audio.Decoders;

// Minimal Media Foundation Source Reader interop. NAudio 3 keeps its MF COM types internal and its
// MediaFoundationReader discards sample timestamps, which we need for sample-accurate seeking.
// Unused IMFAttributes slots are declared as placeholders purely to keep the vtable order.
#pragma warning disable IDE1006, CA1712
internal static class MF
{
    public const uint FirstAudioStream = 0xFFFFFFFD;
    public const uint AllStreams = 0xFFFFFFFE;
    public const uint MediaSource = 0xFFFFFFFF;
    public const int ReaderFlagError = 0x1, ReaderFlagEndOfStream = 0x2, ReaderFlagCurrentMediaTypeChanged = 0x20;

    public static readonly Guid MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    public static readonly Guid MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    public static readonly Guid MediaType_Audio = new("73647561-0000-0010-8000-00AA00389B71");
    public static readonly Guid AudioFormat_Float = new("00000003-0000-0010-8000-00AA00389B71");
    public static readonly Guid PD_DURATION = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");

    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode, PreserveSig = false)]
    public static extern void MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IMFSourceReader reader);

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    public static extern void MFCreateMediaType(out IMFMediaType mediaType);
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct PropVariant
{
    [FieldOffset(0)] public ushort vt;
    [FieldOffset(8)] public long hVal;
    public static PropVariant FromInt64(long v) => new() { vt = 20 /* VT_I8 */, hVal = v };
}

[ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSourceReader
{
    void GetStreamSelection(uint stream, [MarshalAs(UnmanagedType.Bool)] out bool selected);
    void SetStreamSelection(uint stream, [MarshalAs(UnmanagedType.Bool)] bool selected);
    void GetNativeMediaType(uint stream, uint index, out IMFMediaType mediaType);
    void GetCurrentMediaType(uint stream, out IMFMediaType mediaType);
    void SetCurrentMediaType(uint stream, IntPtr reserved, IMFMediaType mediaType);
    void SetCurrentPosition([In] in Guid timeFormat, [In] in PropVariant position);
    void ReadSample(uint stream, uint control, out uint actualStream, out int flags, out long timestamp, out IMFSample? sample);
    void Flush(uint stream);
    void GetServiceForStream();
    void GetPresentationAttribute(uint stream, [In] in Guid key, out PropVariant value);
}

[ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaType
{
    void GetItem(); void GetItemType(); void CompareItem(); void Compare();
    void GetUINT32([In] in Guid key, out int value);
    void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString();
    void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
    void SetItem(); void DeleteItem(); void DeleteAllItems();
    void SetUINT32([In] in Guid key, int value);
    void SetUINT64(); void SetDouble();
    void SetGUID([In] in Guid key, [In] in Guid value);
}

[ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSample
{
    void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64();
    void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString();
    void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem();
    void DeleteAllItems(); void SetUINT32(); void SetUINT64(); void SetDouble(); void SetGUID(); void SetString();
    void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex();
    void CopyAllItems();
    void GetSampleFlags(); void SetSampleFlags();
    void GetSampleTime(out long time);
    void SetSampleTime(); void GetSampleDuration(); void SetSampleDuration(); void GetBufferCount(); void GetBufferByIndex();
    void ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
}

[ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaBuffer
{
    void Lock(out IntPtr buffer, out int maxLength, out int currentLength);
    void Unlock();
}
#pragma warning restore IDE1006, CA1712
