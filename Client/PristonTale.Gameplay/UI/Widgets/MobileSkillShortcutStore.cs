using System.Text.Json;
using System.Threading.Channels;
using PristonTale.Engine3D.Diagnostics;
using PristonTale.Simulation.Skills;

namespace PristonTale.Gameplay.UI.Widgets;

// The host loads profiles before gameplay. Only the single writer touches the file after startup.
public sealed class MobileSkillShortcutStore
{
    private readonly string _path;
    private readonly IClientLog _log;
    private readonly Dictionary<string, HudSkillShortcut[]> _profiles = new(StringComparer.Ordinal);
    private readonly Channel<Dictionary<string, HudSkillShortcut[]>> _pending = Channel.CreateBounded<Dictionary<string, HudSkillShortcut[]>>(
        new BoundedChannelOptions(1) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.DropOldest });
    private readonly Task _writer;
    private bool _readOnly;

    public MobileSkillShortcutStore(string path, IClientLog log)
    {
        _path = Path.GetFullPath(path);
        _log = log;
        Load();
        _writer = Task.Run(WriteAsync);
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }
            using var document = JsonDocument.Parse(File.ReadAllBytes(_path));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("Expected a skill profile object.");
            }
            foreach (var profile in document.RootElement.EnumerateObject())
            {
                if (profile.Value.ValueKind != JsonValueKind.Array)
                {
                    throw new JsonException("Expected a skill slot array.");
                }
                var slots = new HudSkillShortcut[HudSkillBindings.ShortcutCount];
                foreach (var entry in profile.Value.EnumerateArray())
                {
                    if (entry.ValueKind != JsonValueKind.Object
                        || !entry.TryGetProperty("index", out var index) || index.ValueKind != JsonValueKind.Number
                        || !index.TryGetInt32(out var slot) || (uint)slot >= slots.Length
                        || !entry.TryGetProperty("skillId", out var id) || id.ValueKind != JsonValueKind.Number
                        || !id.TryGetUInt32(out var code) || code == 0
                        || !entry.TryGetProperty("side", out var side) || side.ValueKind != JsonValueKind.String
                        || !Enum.TryParse<SkillMouseUse>(side.GetString(), out var mouseSide)
                        || mouseSide is not (SkillMouseUse.Left or SkillMouseUse.Right))
                    {
                        throw new JsonException("Invalid skill shortcut entry.");
                    }
                    slots[slot] = new HudSkillShortcut(code, mouseSide);
                }
                _profiles[profile.Name] = slots;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            _profiles.Clear();
            _readOnly = true;
            _log.Warn("[Mobile skills] Cannot load profiles; preserving the existing file.");
        }
    }

    internal void Restore(string character, HudSkillBindings bindings)
    {
        if (!_profiles.TryGetValue(character, out var slots))
        {
            return;
        }
        for (var index = 0; index < slots.Length; index++)
        {
            var slot = slots[index];
            if (slot.SkillId != 0)
            {
                bindings.Assign(index, slot.SkillId, slot.Side);
            }
        }
    }

    internal bool QueueSave(string character, HudSkillBindings bindings)
    {
        if (_readOnly)
        {
            return false;
        }
        var slots = new HudSkillShortcut[HudSkillBindings.ShortcutCount];
        for (var index = 0; index < slots.Length; index++)
        {
            slots[index] = bindings.Shortcut(index);
        }
        _profiles[character] = slots;
        // Arrays are replaced, not mutated. The pending snapshot owns its dictionary and immutable slot arrays.
        return _pending.Writer.TryWrite(new Dictionary<string, HudSkillShortcut[]>(_profiles, StringComparer.Ordinal));
    }

    public Task CompleteAsync()
    {
        _pending.Writer.TryComplete();
        return _writer;
    }

    private async Task WriteAsync()
    {
        var temporary = _path + ".tmp";
        await foreach (var profiles in _pending.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                using (var stream = File.Create(temporary))
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    foreach (var profile in profiles)
                    {
                        writer.WriteStartArray(profile.Key);
                        for (var index = 0; index < profile.Value.Length; index++)
                        {
                            var slot = profile.Value[index];
                            if (slot.SkillId == 0)
                            {
                                continue;
                            }
                            writer.WriteStartObject();
                            writer.WriteNumber("index", index);
                            writer.WriteNumber("skillId", slot.SkillId);
                            writer.WriteString("side", slot.Side.ToString());
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();
                    }
                    writer.WriteEndObject();
                }
                File.Move(temporary, _path, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _log.Warn("[Mobile skills] Cannot save profiles; keeping the previous file.");
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
                {
                    _log.Warn("[Mobile skills] Cannot remove temporary file.");
                }
            }
        }
    }
}
