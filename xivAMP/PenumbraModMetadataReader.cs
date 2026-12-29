using System.Text.Json;

namespace xivAMP;

public enum PenumbraMetadataFormat
{
    None,
    LegacyGroupFiles,
    MetaV4,
}

public sealed class PenumbraModMetadataIndex
{
    private readonly IReadOnlyDictionary<string, string> qualifiedOptionPaths;
    private readonly IReadOnlyDictionary<string, string> uniqueOptionPaths;
    private readonly IReadOnlySet<string> conditionalGroups;
    private readonly IReadOnlySet<string> conditionalOptions;

    internal PenumbraModMetadataIndex(
        PenumbraMetadataFormat format,
        IReadOnlyDictionary<string, string> qualifiedOptionPaths,
        IReadOnlyDictionary<string, string> uniqueOptionPaths,
        IReadOnlySet<string> conditionalGroups,
        IReadOnlySet<string> conditionalOptions,
        string error)
    {
        this.Format = format;
        this.qualifiedOptionPaths = qualifiedOptionPaths;
        this.uniqueOptionPaths = uniqueOptionPaths;
        this.conditionalGroups = conditionalGroups;
        this.conditionalOptions = conditionalOptions;
        this.Error = error;
    }

    public PenumbraMetadataFormat Format { get; }

    public int EntryCount => this.qualifiedOptionPaths.Count;

    public string Error { get; }

    public string SourceDescription => this.Format switch
    {
        PenumbraMetadataFormat.MetaV4 => "Penumbra meta.json",
        PenumbraMetadataFormat.LegacyGroupFiles => string.IsNullOrWhiteSpace(this.Error)
            ? "legacy Penumbra group JSON"
            : "legacy Penumbra group JSON (meta.json unreadable)",
        _ => string.IsNullOrWhiteSpace(this.Error) ? "no Penumbra option metadata" : "unreadable Penumbra option metadata",
    };

    public bool TryGetScdPath(string optionGroup, string optionName, out string fullPath)
    {
        if (!string.IsNullOrWhiteSpace(optionGroup)
            && this.qualifiedOptionPaths.TryGetValue(EntryKey(optionGroup, optionName), out fullPath!))
        {
            return true;
        }

        return this.uniqueOptionPaths.TryGetValue(optionName, out fullPath!);
    }

    public bool HasConditions(string optionGroup, string optionName = "")
        => string.IsNullOrWhiteSpace(optionName)
            ? this.conditionalGroups.Contains(optionGroup)
            : this.conditionalOptions.Contains(EntryKey(optionGroup, optionName));

    private static string EntryKey(string optionGroup, string optionName)
        => $"{optionGroup}\u001F{optionName}";
}

/// <summary>An option group as written in the mod's files; Type is Penumbra's name for it ("Single", "Multi", ...).</summary>
public readonly record struct ModFileOptionGroup(string Name, string[] Options, string Type);

public static class PenumbraModMetadataReader
{
    public static PenumbraModMetadataIndex Read(string modPath)
    {
        if (string.IsNullOrWhiteSpace(modPath) || !Directory.Exists(modPath))
            return Empty("The Penumbra mod directory is unavailable.");

        var metaPath = Path.Combine(modPath, "meta.json");
        var metaError = string.Empty;
        if (File.Exists(metaPath))
        {
            try
            {
                using var stream = File.OpenRead(metaPath);
                using var document = JsonDocument.Parse(stream);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object
                    && root.TryGetProperty("FileVersion", out var versionElement)
                    && versionElement.TryGetUInt32(out var version)
                    && version >= 4)
                {
                    return ReadMetaV4(modPath, root);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                metaError = ex.Message;
            }
        }

        return ReadLegacyGroups(modPath, metaError);
    }

    /// <summary>
    /// The mod's option groups read straight from its files, in Penumbra's order. Used when
    /// Penumbra's own listing fails, which it does for a mod holding two groups of one name
    /// (an interrupted save can leave such a pair behind).
    /// </summary>
    public static IReadOnlyList<ModFileOptionGroup> ReadOptionGroups(string modPath)
    {
        var groups = new List<ModFileOptionGroup>();
        if (string.IsNullOrWhiteSpace(modPath) || !Directory.Exists(modPath))
            return groups;

        var metaPath = Path.Combine(modPath, "meta.json");
        if (File.Exists(metaPath))
        {
            try
            {
                using var stream = File.OpenRead(metaPath);
                using var document = JsonDocument.Parse(stream);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object
                    && root.TryGetProperty("FileVersion", out var versionElement)
                    && versionElement.TryGetUInt32(out var version)
                    && version >= 4)
                {
                    if (root.TryGetProperty("Groups", out var metaGroups) && metaGroups.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var group in metaGroups.EnumerateArray())
                            AddOptionGroup(groups, group);
                    }

                    return groups;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                groups.Clear();
            }
        }

        try
        {
            foreach (var jsonFile in Directory.EnumerateFiles(modPath, "group_*.json").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    using var stream = File.OpenRead(jsonFile);
                    using var document = JsonDocument.Parse(stream);
                    AddOptionGroup(groups, document.RootElement);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    // A half-written group file is skipped; the others still load.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Return what was read.
        }

        return groups;
    }

    /// <summary>
    /// Index groups by name without failing on repeats. The first group of a name wins,
    /// because that is the one Penumbra changes when a setting is applied by group name.
    /// </summary>
    public static Dictionary<string, T> IndexOptionGroups<T>(
        IEnumerable<T> groups,
        Func<T, string> name,
        out IReadOnlyList<string> duplicateNames)
    {
        var index = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        var duplicates = new List<string>();
        foreach (var group in groups)
        {
            if (!index.TryAdd(name(group), group))
                duplicates.Add(name(group));
        }

        duplicateNames = duplicates;
        return index;
    }

    public static long GetSourceStamp(string modPath)
    {
        if (string.IsNullOrWhiteSpace(modPath) || !Directory.Exists(modPath))
            return 0;

        unchecked
        {
            var stamp = 17L;
            try
            {
                AddFileStamp(Path.Combine(modPath, "meta.json"), ref stamp);
                foreach (var path in Directory.EnumerateFiles(modPath, "group_*.json").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                    AddFileStamp(path, ref stamp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return 0;
            }

            return stamp;
        }
    }

    private static PenumbraModMetadataIndex ReadMetaV4(string modPath, JsonElement root)
    {
        var builder = new IndexBuilder(modPath);
        if (!root.TryGetProperty("Groups", out var groups) || groups.ValueKind is JsonValueKind.Null)
            return builder.Build(PenumbraMetadataFormat.MetaV4, string.Empty);

        if (groups.ValueKind != JsonValueKind.Array)
            throw new JsonException("Penumbra meta.json has an invalid Groups value.");

        foreach (var group in groups.EnumerateArray())
        {
            ReadGroup(builder, group);
        }

        return builder.Build(PenumbraMetadataFormat.MetaV4, string.Empty);
    }

    private static PenumbraModMetadataIndex ReadLegacyGroups(string modPath, string metaError)
    {
        var builder = new IndexBuilder(modPath);
        var foundGroupFile = false;
        try
        {
            foreach (var jsonFile in Directory.EnumerateFiles(modPath, "group_*.json").OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                foundGroupFile = true;
                try
                {
                    using var stream = File.OpenRead(jsonFile);
                    using var document = JsonDocument.Parse(stream);
                    ReadGroup(builder, document.RootElement);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    if (string.IsNullOrWhiteSpace(metaError))
                        metaError = ex.Message;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (string.IsNullOrWhiteSpace(metaError))
                metaError = ex.Message;
        }

        return foundGroupFile
            ? builder.Build(PenumbraMetadataFormat.LegacyGroupFiles, metaError)
            : Empty(metaError);
    }

    private static void ReadGroup(IndexBuilder builder, JsonElement group)
    {
        if (group.ValueKind != JsonValueKind.Object)
            throw new JsonException("Penumbra option group must be an object.");

        if (!TryGetString(group, "Name", out var groupName)
            || !group.TryGetProperty("Options", out var options)
            || options.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var groupHasCondition = HasObject(group, "Condition");
        foreach (var option in options.EnumerateArray())
        {
            if (option.ValueKind != JsonValueKind.Object)
                continue;

            if (!TryGetString(option, "Name", out var optionName))
                continue;

            builder.RecordOptionName(optionName);
            builder.RecordConditions(groupName, optionName, groupHasCondition, HasObject(option, "Condition"));
            if (!option.TryGetProperty("Files", out var files) || files.ValueKind != JsonValueKind.Object)
                continue;

            var scdPath = builder.LargestExistingScdPath(files);
            if (!string.IsNullOrWhiteSpace(scdPath))
                builder.Add(groupName, optionName, scdPath);
        }
    }

    private static void AddOptionGroup(List<ModFileOptionGroup> groups, JsonElement group)
    {
        if (group.ValueKind != JsonValueKind.Object || !TryGetString(group, "Name", out var groupName))
            return;

        var optionNames = new List<string>();
        if (group.TryGetProperty("Options", out var options) && options.ValueKind == JsonValueKind.Array)
        {
            foreach (var option in options.EnumerateArray())
            {
                if (option.ValueKind == JsonValueKind.Object && TryGetString(option, "Name", out var optionName))
                    optionNames.Add(optionName);
            }
        }

        TryGetString(group, "Type", out var typeName);
        groups.Add(new ModFileOptionGroup(groupName, optionNames.ToArray(), typeName));
    }

    private static bool TryGetString(JsonElement element, string propertyName, out string value)
    {
        value = string.Empty;
        if (!element.TryGetProperty(propertyName, out var property) || property.ValueKind != JsonValueKind.String)
            return false;

        value = property.GetString() ?? string.Empty;
        return !string.IsNullOrWhiteSpace(value);
    }

    private static bool HasObject(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.Object;

    private static PenumbraModMetadataIndex Empty(string error)
        => new(
            PenumbraMetadataFormat.None,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            error);

    private static void AddFileStamp(string path, ref long stamp)
    {
        if (!File.Exists(path))
        {
            stamp = (stamp * 31) + 1;
            return;
        }

        var info = new FileInfo(path);
        stamp = (stamp * 31) + StringComparer.OrdinalIgnoreCase.GetHashCode(info.Name);
        stamp = (stamp * 31) + info.Length;
        stamp = (stamp * 31) + info.LastWriteTimeUtc.Ticks;
    }

    private sealed class IndexBuilder
    {
        private readonly string modRoot;
        private readonly string modRootPrefix;
        private readonly Dictionary<string, string> qualifiedPaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> uniquePaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> seenNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> ambiguousNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> conditionalGroups = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> conditionalOptions = new(StringComparer.OrdinalIgnoreCase);

        public IndexBuilder(string modPath)
        {
            this.modRoot = Path.GetFullPath(modPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            this.modRootPrefix = this.modRoot + Path.DirectorySeparatorChar;
        }

        public void Add(string groupName, string optionName, string fullPath)
        {
            var key = EntryKey(groupName, optionName);
            if (!this.qualifiedPaths.TryAdd(key, fullPath))
                this.ambiguousNames.Add(optionName);

            if (!this.ambiguousNames.Contains(optionName))
                this.uniquePaths.TryAdd(optionName, fullPath);
        }

        public void RecordOptionName(string optionName)
        {
            if (this.seenNames.Add(optionName))
                return;

            this.ambiguousNames.Add(optionName);
            this.uniquePaths.Remove(optionName);
        }

        public void RecordConditions(string groupName, string optionName, bool groupHasCondition, bool optionHasCondition)
        {
            if (groupHasCondition || optionHasCondition)
            {
                this.conditionalGroups.Add(groupName);
                this.conditionalOptions.Add(EntryKey(groupName, optionName));
            }
        }

        public string? LargestExistingScdPath(JsonElement files)
        {
            string? firstScdPath = null;
            string? largestScdPath = null;
            long largestScdSize = -1;

            foreach (var file in files.EnumerateObject())
            {
                if (file.Value.ValueKind != JsonValueKind.String)
                    continue;

                var relativePath = file.Value.GetString();
                if (string.IsNullOrWhiteSpace(relativePath)
                    || !relativePath.EndsWith(".scd", StringComparison.OrdinalIgnoreCase)
                    || !this.TryResolvePath(relativePath, out var fullPath))
                {
                    continue;
                }

                firstScdPath ??= fullPath;
                if (!File.Exists(fullPath))
                    continue;

                try
                {
                    var size = new FileInfo(fullPath).Length;
                    if (size > largestScdSize)
                    {
                        largestScdSize = size;
                        largestScdPath = fullPath;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Keep looking for another usable SCD.
                }
            }

            return largestScdPath ?? firstScdPath;
        }

        public PenumbraModMetadataIndex Build(PenumbraMetadataFormat format, string error)
            => new(
                format,
                this.qualifiedPaths,
                this.uniquePaths,
                this.conditionalGroups,
                this.conditionalOptions,
                error);

        private bool TryResolvePath(string relativePath, out string fullPath)
        {
            fullPath = string.Empty;
            if (Path.IsPathRooted(relativePath))
                return false;

            try
            {
                var normalized = relativePath
                    .Replace('/', Path.DirectorySeparatorChar)
                    .Replace('\\', Path.DirectorySeparatorChar);
                var candidate = Path.GetFullPath(Path.Combine(this.modRoot, normalized));
                if (!candidate.StartsWith(this.modRootPrefix, StringComparison.OrdinalIgnoreCase))
                    return false;

                fullPath = candidate;
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
            {
                return false;
            }
        }

        private static string EntryKey(string optionGroup, string optionName)
            => $"{optionGroup}\u001F{optionName}";
    }
}
