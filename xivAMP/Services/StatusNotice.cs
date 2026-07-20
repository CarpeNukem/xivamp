namespace xivAMP.Services;

public enum StatusNoticeSeverity
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>
/// A status update suitable for transient UI feedback. <see cref="Version"/> changes for
/// every publication, including when the same message is published more than once.
/// </summary>
public readonly record struct StatusNotice(
    string Message,
    StatusNoticeSeverity Severity,
    DateTimeOffset ChangedAtUtc,
    ulong Version);
