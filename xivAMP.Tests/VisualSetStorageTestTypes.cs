namespace Dalamud.Plugin.Services
{
    public interface IPluginLog
    {
        void Warning(Exception exception, string messageTemplate, params object[] values);
    }
}

namespace xivAMP
{
    public sealed class ModEmoteTrigger
    {
        public uint EmoteId { get; set; }

        public string Name { get; set; } = string.Empty;
    }

    public sealed class VisualSet
    {
        public string Name { get; set; } = string.Empty;

        public string ModDirectory { get; set; } = string.Empty;

        public Dictionary<string, string> OptionSelections { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public bool SuppressFallbackEmote { get; set; }

        public List<ModEmoteTrigger> Emotes { get; set; } = [];
    }
}
