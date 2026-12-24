using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework;
using PristonTale.Effects.Vfx;
using PristonTale.Engine3D.Diagnostics;
using PristonTale.Engine3D.IO;
using PristonTale.Engine3D.Rendering;
using PristonTale.Gameplay.UI.Rendering;
using PristonTale.Simulation.Skills;

namespace PristonTale.Tests;

internal static class GeneratedJsonTests
{
    public static IEnumerable<(string, Func<Task>)> Cases()
    {
        yield return ("generated JSON: settings retain defaults, values and original contract", SettingsAsync);
        yield return ("generated JSON: every embedded class skill matches the reflection reader", SkillsAsync);
        yield return ("generated JSON: effects retain nested defaults and required names", EffectsAsync);
        yield return ("generated JSON: HUD manifest retains required and unknown member checks", HudAsync);
    }

    private static async Task SettingsAsync()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        var fixture = new ClientSettings { ServerAddress = "example.invalid:10037", Language = "pt-BR", UiScale = 1.5f,
            WindowX = 0, WindowY = -20, MusicEnabled = false, ShadowUpdateRate = 0 };
        foreach (var settings in new[] { new ClientSettings(), fixture })
        {
            Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(settings, options),
                JsonNode.Parse(ClientSettingsStore.Serialize(settings))), "Settings JSON contract differs");
        }

        var path = Path.Combine(Path.GetTempPath(), "priston-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            foreach (var (json, expected) in new[]
            {
                ("{}", new ClientSettings()),
                ("{\"version\":1,\"shadowUpdateRate\":0,\"musicEnabled\":false,\"windowX\":null}",
                    new ClientSettings { ShadowUpdateRate = 0, MusicEnabled = false, WindowX = null }),
                ("{\"version\":1,\"mobileResolution\":\"Low\",\"mobileRealisticSky\":false,\"depthPrepass\":false,"
                    + "\"cameraSceneryCollision\":true,\"maxFps\":30,\"shadowsEnabled\":false}",
                    new ClientSettings { SceneScalePercent = 50, RealisticSky = false, MaxFps = 30, ShadowsEnabled = false }),
                ("{\"mobileResolution\":1,\"mobileRealisticSky\":true,\"sceneScalePercent\":25,\"realisticSky\":false}",
                    new ClientSettings { SceneScalePercent = 25, RealisticSky = false })
            })
            {
                await File.WriteAllTextAsync(path, json);
                var store = new ClientSettingsStore(path, NullClientLog.Instance);
                var loaded = store.Load();
                await store.CompleteAsync();
                Assert.True(store.LastError.Length == 0 && loaded == expected.Validate(NullClientLog.Instance), "Missing or explicit value changed");
            }

            foreach (var invalid in new[] { "null", "[]", "{\"maxFPS\":3}", "{\"version\":999}",
                "{\"mobileResolution\":\"Unknown\"}", "{\"mobileRealisticSky\":1}", "{\"depthPrepass\":null}",
                "{\"cameraSceneryCollision\":\"true\"}", "{\"mobileResolution\":\"High\",\"unknown\":true}" })
            {
                await File.WriteAllTextAsync(path, invalid);
                var store = new ClientSettingsStore(path, NullClientLog.Instance);
                store.Load();
                var accepted = store.QueueSave(fixture);
                await store.CompleteAsync();
                Assert.True(!accepted && store.LastError.Length > 0 && await File.ReadAllTextAsync(path) == invalid,
                    "Invalid settings were not preserved");
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Task SkillsAsync()
    {
        var assembly = typeof(ClassSkillCatalog).Assembly;
        var options = SkillRuleCatalog.JsonOptions;
        var count = 0;
        foreach (var name in assembly.GetManifestResourceNames().Where(static n => n.StartsWith("PristonTale.Simulation.Skills.Data.Classes.", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var skills = ClassSkillCatalog.Parse(json, out var rules);
            var index = 0;
            var ruleIndex = 0;
            foreach (var element in document.RootElement.EnumerateArray())
            {
                var entry = element.Deserialize<ClassSkillEntry>(options)!;
                var actual = skills[index++];
                Assert.True(actual.Code == entry.Code && actual.Name == entry.Name && actual.Description == entry.Description && actual.IconKey == entry.Icon
                    && actual.Tier == entry.Tier && actual.Category == entry.Category && actual.RequiredLevel == entry.RequiredLevel && actual.MouseUse == entry.Mouse
                    && actual.ManaByRank.SequenceEqual(entry.Mana) && actual.StaminaBase == (entry.Stamina.Length > 0 ? entry.Stamina[0] : 0)
                    && actual.StaminaPerRank == (entry.Stamina.Length > 1 ? entry.Stamina[1] : 0), $"Generated skill entry differs: {entry.Code:X8}");
                if (entry.Kind is not null)
                {
                    var expected = JsonSerializer.SerializeToNode(element.Deserialize<SkillRule>(options), options);
                    var generated = JsonSerializer.SerializeToNode(rules[ruleIndex++], options);
                    RemoveComputedShares(expected);
                    RemoveComputedShares(generated);
                    Assert.True(JsonNode.DeepEquals(expected, generated), $"Generated skill rule differs: {entry.Code:X8}");
                }

                count++;
            }

            Assert.True(index == skills.Count && ruleIndex == rules.Count, "Generated class counts differ");
        }

        Assert.True(count > 0, "No embedded skills compared");
        Console.WriteLine($"Compared {count} embedded skill entries against the reflection reader.");
        return Task.CompletedTask;
    }

    private static void RemoveComputedShares(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            // Assigned by the catalog after deserialization, not authored in JSON.
            obj.Remove("orbShare");
            foreach (var property in obj)
            {
                RemoveComputedShares(property.Value);
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var item in array)
            {
                RemoveComputedShares(item);
            }
        }
    }

    private static Task EffectsAsync()
    {
        const string json = """
            [{ "name": "test.sparse", "emitters": [{"texture": "builtin:glow", "softness": 0}],
               "trails": [{"texture": "builtin:beam"}], "lights": [{}], "sounds": [{"path": "x.wav"}],
               "children": [{"effect": "test.other", "stopWithParent": false}],
               "components": [{"texture": "x.tga"}], "sequences": [{"texture": "x.tga", "events": [{}]}],
               "parts": [{"texture": "x.tga", "sized": false, "turn": false}] }]
            """;
        var expected = JsonSerializer.Deserialize<VfxDefinition[]>(json, VfxDefinition.Json);
        var generated = VfxDefinition.ParseFile(json);
        Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(expected, VfxDefinition.Json),
            JsonSerializer.SerializeToNode(generated, VfxDefinition.Json)), "Generated VFX differs from the reflection contract");
        Assert.True(generated[0].Emitters[0].FrameColumns == 1 && generated[0].Emitters[0].Softness == 0
            && !generated[0].Parts[0].Sized && !generated[0].Parts[0].Turn && !generated[0].Children[0].StopWithParent,
            "VFX defaults or explicit values changed");
        ExpectJsonError(() => VfxDefinition.ParseFile("[{}]"));
        return Task.CompletedTask;
    }

    private static Task HudAsync()
    {
        const string json = """
            {"Version":1,"Textures":["atlas.png"],"Regions":{"test":{"Texture":0,"X":1,"Y":2,"Width":3,"Height":4,"Border":0}},"MagentaKeyTextures":[],"Gauges":{}}
            """;
        var manifest = HudAtlas.ParseManifest(System.Text.Encoding.UTF8.GetBytes(json));
        Assert.True(manifest.Version == 1 && manifest.Regions["test"].Bounds == new Rectangle(1, 2, 3, 4), "HUD manifest changed");
        foreach (var invalid in new[] { json.Replace("\"Version\":1,", ""), json.Replace("\"Version\":1", "\"Version\":1,\"Unknown\":true"),
            json.Replace("\"Border\":0", "\"Extra\":0") })
        {
            ExpectJsonError(() => HudAtlas.ParseManifest(System.Text.Encoding.UTF8.GetBytes(invalid)));
        }

        return Task.CompletedTask;
    }

    private static void ExpectJsonError(Action read)
    {
        try
        {
            read();
        }
        catch (JsonException)
        {
            return;
        }

        throw new InvalidOperationException("Invalid JSON contract was accepted");
    }
}
