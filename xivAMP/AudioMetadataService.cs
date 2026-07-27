namespace xivAMP;

public sealed class AudioMetadataService
{
    private const int DefaultSampleRate = 44100;
    private const int DefaultBitrateKbps = 192;

    private string cachedModPath = string.Empty;
    private long cachedSourceStamp;
    private DateTime cachedStampCheckedAtUtc;
    private PenumbraModMetadataIndex? cachedIndex;

    public string MetadataSourceDescription => this.cachedIndex?.SourceDescription ?? "metadata not scanned";

    /// <summary>
    /// Populate metadata for a playlist entry. Resolves SCD paths from Penumbra's schema-v4
    /// meta.json or legacy group JSON files
    /// and extracts duration/sample rate/bitrate from the SCD file.
    /// </summary>
    public void Populate(PlaylistEntry entry, string modDirectory, PenumbraService? penumbra)
    {
        if (!string.IsNullOrWhiteSpace(entry.ScdPath) && !File.Exists(entry.ScdPath))
        {
            entry.ScdPath = string.Empty;
            entry.Duration = string.Empty;
            entry.DurationSeconds = 0;
            entry.SampleRate = 0;
            entry.BitrateKbps = 0;
        }

        // Load the current option index even when a saved SCD path is still valid. Besides
        // path lookup, the index carries Penumbra 1.7 condition hints used by playback UX.
        if (penumbra is not null)
        {
            var modPath = penumbra.ResolveModPath(modDirectory);
            if (!string.IsNullOrWhiteSpace(modPath) && Directory.Exists(modPath))
            {
                var index = this.GetMetadataIndex(modPath);
                if (string.IsNullOrWhiteSpace(entry.ScdPath)
                    && index.TryGetScdPath(entry.OptionGroup, entry.OptionName, out var fullScd)
                    && File.Exists(fullScd))
                {
                    entry.ScdPath = fullScd;
                }
            }
        }

        // Try to extract metadata from SCD file when fields are missing.
        if (!string.IsNullOrWhiteSpace(entry.ScdPath)
            && (entry.DurationSeconds <= 0 || entry.SampleRate <= 0 || entry.BitrateKbps <= 0)
            && File.Exists(entry.ScdPath)
            && ScdMetadataReader.TryReadMetadata(entry.ScdPath, out var scdInfo))
        {
            if (scdInfo.DurationSeconds > 0)
                entry.DurationSeconds = scdInfo.DurationSeconds;

            if (entry.SampleRate <= 0 && scdInfo.SampleRate > 0)
                entry.SampleRate = scdInfo.SampleRate;

            if (entry.BitrateKbps <= 0 && scdInfo.EstimatedBitrateKbps > 0)
                entry.BitrateKbps = scdInfo.EstimatedBitrateKbps;
        }

        if (entry.DurationSeconds <= 0 && TryParseDuration(entry.Duration, out var seconds))
            entry.DurationSeconds = seconds;

        if (entry.DurationSeconds <= 0
            && PlaylistFormat.TryParseEmbeddedDuration(entry.OptionName, out seconds))
        {
            entry.DurationSeconds = seconds;
        }

        if (entry.DurationSeconds <= 0
            && PlaylistFormat.TryParseEmbeddedDuration(entry.Label, out seconds))
        {
            entry.DurationSeconds = seconds;
        }

        if (entry.DurationSeconds > 0 && entry.SampleRate <= 0)
            entry.SampleRate = DefaultSampleRate;

        if (entry.DurationSeconds > 0 && entry.BitrateKbps <= 0)
            entry.BitrateKbps = DefaultBitrateKbps;
    }

    public void InvalidateCache()
    {
        this.cachedModPath = string.Empty;
        this.cachedSourceStamp = 0;
        this.cachedStampCheckedAtUtc = default;
        this.cachedIndex = null;
    }

    public bool HasConditions(string optionGroup, string optionName = "")
        => this.cachedIndex?.HasConditions(optionGroup, optionName) == true;

    private PenumbraModMetadataIndex GetMetadataIndex(string modPath)
    {
        var now = DateTime.UtcNow;
        if (string.Equals(modPath, this.cachedModPath, StringComparison.OrdinalIgnoreCase)
            && this.cachedIndex is not null
            && now - this.cachedStampCheckedAtUtc < TimeSpan.FromSeconds(1))
        {
            return this.cachedIndex;
        }

        var sourceStamp = PenumbraModMetadataReader.GetSourceStamp(modPath);
        this.cachedStampCheckedAtUtc = now;
        if (string.Equals(modPath, this.cachedModPath, StringComparison.OrdinalIgnoreCase)
            && sourceStamp == this.cachedSourceStamp
            && this.cachedIndex is not null)
        {
            return this.cachedIndex;
        }

        this.cachedModPath = modPath;
        this.cachedSourceStamp = sourceStamp;
        this.cachedIndex = PenumbraModMetadataReader.Read(modPath);
        return this.cachedIndex;
    }

    private static bool TryParseDuration(string value, out double seconds)
        => PlaylistFormat.TryParseDuration(value, out seconds);
}
