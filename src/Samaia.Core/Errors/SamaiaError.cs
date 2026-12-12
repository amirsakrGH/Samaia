namespace Samaia.Core.Errors;

/// <summary>User-facing error categories (spec 11.3). UI maps each to a localized message.</summary>
public enum SamaiaErrorKind
{
    FileNotFound,
    PermissionDenied,
    CorruptFile,
    UnsupportedFormat,
    MissingCodec,
    DeviceUnavailable,
    DatabaseError,
    UnsupportedFeature,
}

public sealed class SamaiaException(SamaiaErrorKind kind, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public SamaiaErrorKind Kind { get; } = kind;
}
