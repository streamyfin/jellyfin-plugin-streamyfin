using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Plugin.Streamyfin.Configuration;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
using Xunit;
using Settings = Jellyfin.Plugin.Streamyfin.Configuration.Settings.Settings;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// <c>SettingsSchema</c> reads the settings class so that nothing else has to repeat a
/// property list. These tests are what keep the two in step: a setting added to the class
/// and forgotten here, or a credential added without <c>[Secret]</c>, fails the build
/// rather than shipping.
/// </summary>
public class SettingsSchemaTests
{
    /// <summary>
    /// Every public property of the class is described. A setting that escapes the schema
    /// is a setting the secret filter and the resolution engine cannot see.
    /// </summary>
    [Fact]
    public void EverySettingIsDescribed()
    {
        // Everything on Settings is a setting, except what is marked as a shape: an
        // integration block mirrors keys that are already drawn, resolved and validated,
        // and describing it would give one value two places to be resolved from.
        var declared = typeof(Settings)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<NotASettingAttribute>() is null)
            .Select(p => p.Name)
            .OrderBy(n => n, System.StringComparer.Ordinal)
            .ToArray();

        var described = SettingsSchema.Descriptors
            .Select(d => d.Property.Name)
            .OrderBy(n => n, System.StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(declared, described);

        var shapes = typeof(Settings)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<NotASettingAttribute>() is not null)
            .Select(p => p.Name)
            .ToArray();

        Assert.DoesNotContain(described, name => shapes.Contains(name));
    }

    /// <summary>
    /// The credentials in the settings, all of them. This pins the set: adding another one
    /// has to be a decision rather than an accident, because P1.4 filters exactly what is
    /// listed here out of the response served to a non administrator. A key that reaches
    /// this list late has been served to every account in the meantime.
    /// </summary>
    [Fact]
    public void TheCredentialsAreTheOnesListedHere()
    {
        Assert.Equal(
            new[] { "jellyseerrApiKey", "openSubtitlesApiKey" },
            SettingsSchema.Secrets.Select(s => s.Key).OrderBy(k => k, System.StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// The server URL sitting next to the key is not a credential. Marking it would hide a
    /// setting an admin has to be able to read back.
    /// </summary>
    [Fact]
    public void TheServerUrlIsNotSecret()
    {
        Assert.False(SettingsSchema.IsSecret("jellyseerrServerUrl"));
    }

    /// <summary>
    /// A key nothing declares is not a setting, rather than a setting with no marker.
    /// </summary>
    [Fact]
    public void AnUnknownKeyHasNoDescriptor()
    {
        Assert.Null(SettingsSchema.Find("thereIsNoSuchSetting"));
        Assert.False(SettingsSchema.IsSecret("thereIsNoSuchSetting"));
    }

    /// <summary>
    /// The value type is the one inside <c>Lockable</c>, not <c>Lockable</c> itself. Everything
    /// that has to reason about what a setting holds reads this.
    /// </summary>
    [Theory]
    [InlineData("subtitleSize", typeof(int))]
    [InlineData("jellyseerrApiKey", typeof(string))]
    [InlineData("hiddenLibraries", typeof(string[]))]
    [InlineData("defaultVideoOrientation", typeof(OrientationLock))]
    public void TheValueTypeIsUnwrapped(string key, System.Type expected)
    {
        var descriptor = SettingsSchema.Find(key);

        Assert.NotNull(descriptor);
        Assert.True(descriptor!.IsLockable);
        Assert.Equal(expected, descriptor.ValueType);
    }

    /// <summary>
    /// The label and the help text come from the property, so a form does not need a second
    /// copy of them that then drifts.
    /// </summary>
    [Fact]
    public void TheDescriptorCarriesTheLabel()
    {
        var descriptor = SettingsSchema.Find("jellyseerrApiKey");

        Assert.NotNull(descriptor);
        Assert.Equal("Seerr API key", descriptor!.DisplayName);
        Assert.False(string.IsNullOrWhiteSpace(descriptor.Description));
    }

    /// <summary>
    /// The generated schema says which fields are credentials, so a form can render a
    /// password input. Without it a client has no way to tell the key from the URL next to it.
    /// </summary>
    [Fact]
    public void TheGeneratedSchemaMarksTheSecret()
    {
        using var document = JsonDocument.Parse(SerializationHelper.GetJsonSchema<Config>());
        var settings = document.RootElement
            .GetProperty("definitions")
            .GetProperty("Settings")
            .GetProperty("properties");

        Assert.True(settings.GetProperty("jellyseerrApiKey").GetProperty("x-secret").GetBoolean());
        Assert.False(settings.GetProperty("jellyseerrServerUrl").TryGetProperty("x-secret", out _));
    }

    /// <summary>
    /// The marker goes on the property and not on the shared definition the property points
    /// at. <c>LockableOfString</c> is reached by the Seerr key and by three plain URLs, so
    /// marking it there would turn every URL in the plugin into a secret.
    /// </summary>
    [Fact]
    public void TheSharedLockableDefinitionIsNotMarked()
    {
        using var document = JsonDocument.Parse(SerializationHelper.GetJsonSchema<Config>());

        var lockableOfString = document.RootElement
            .GetProperty("definitions")
            .GetProperty("LockableOfString");

        Assert.False(lockableOfString.TryGetProperty("x-secret", out _));
    }

    /// <summary>
    /// Every setting names the section of the form it belongs to. The form draws one card
    /// per section rather than ninety two settings in a single column, so a setting
    /// without one would have nowhere to go. Failing here is the point: adding a setting
    /// is also deciding where an administrator will look for it.
    /// </summary>
    [Fact]
    public void EverySettingNamesItsSection()
    {
        var uncategorised = SettingsSchema.Descriptors
            .Where(descriptor => string.IsNullOrWhiteSpace(descriptor.Category))
            .Select(descriptor => descriptor.Key)
            .ToArray();

        Assert.True(
            uncategorised.Length == 0,
            $"no category, so the form has nowhere to put them: {string.Join(", ", uncategorised)}");
    }

    /// <summary>
    /// The section reaches the served schema too. The admin pages read it from
    /// <c>v1/settings/form</c>, but the schema is the public description of the
    /// configuration and anything else editing it deserves the same grouping.
    /// </summary>
    [Fact]
    public void TheSchemaCarriesTheSection()
    {
        using var document = JsonDocument.Parse(SerializationHelper.GetJsonSchema<Config>());
        var settings = document.RootElement
            .GetProperty("definitions")
            .GetProperty("Settings")
            .GetProperty("properties");

        foreach (var descriptor in SettingsSchema.Descriptors)
        {
            var property = settings.GetProperty(descriptor.Key);

            Assert.True(
                property.TryGetProperty("x-category", out var category),
                $"{descriptor.Key} reaches the schema without a category");
            Assert.Equal(descriptor.Category, category.GetString());
        }
    }

    /// <summary>
    /// No playback cap is stored as null, which is the app's "Max".
    /// </summary>
    /// <remarks>
    /// The form offers it as a choice whose value is null, and the store has to read that
    /// back as the app's own default, Auto, rather than as a missing setting or a zero.
    /// </remarks>
    [Fact]
    public void NoPlaybackCapIsStoredAsNull()
    {
        var config = new SerializationHelper().Deserialize<Config>(
            """
            settings:
              defaultBitrate:
                locked: false
                value: null
            """);

        Assert.NotNull(config.settings);
        Assert.Null(config.settings!.defaultBitrate!.value);
    }

    /// <summary>
    /// An event with settings of its own still takes the ones every event has.
    /// </summary>
    /// <remarks>
    /// The Yaml editor validates against this schema. A derived type described as
    /// allOf the base type and its own properties, with additionalProperties false on
    /// the latter, refuses the base type's properties, so the editor marked
    /// <c>itemAdded.enabled</c> as an error on every configuration.
    /// </remarks>
    [Fact]
    public async System.Threading.Tasks.Task AnEventWithSettingsOfItsOwnStillTakesTheCommonOnes()
    {
        var schema = await NJsonSchema.JsonSchema.FromJsonAsync(SerializationHelper.GetJsonSchema<Config>());

        var errors = schema.Validate(
            """
            {"notifications": {"itemAdded": {"enabled": true, "recentEventThreshold": 5, "enabledLibraries": []}}}
            """);

        Assert.Empty(errors);
    }

    /// <summary>
    /// A setting locked on no value passes the schema, written the way the plugin writes it.
    /// </summary>
    /// <remarks>
    /// The Yaml leaves a null out, so the playback quality's Auto is a lock with no value
    /// key. The value is required in C#, and a schema repeating that made the Yaml editor
    /// flag a line the plugin had written itself.
    /// </remarks>
    [Fact]
    public async System.Threading.Tasks.Task ALockWithNoValuePassesTheSchema()
    {
        var schema = await NJsonSchema.JsonSchema.FromJsonAsync(SerializationHelper.GetJsonSchema<Config>());
        var yaml = new SerializationHelper().SerializeToYaml(new Config
        {
            settings = new Settings { defaultBitrate = new Lockable<Bitrate?> { locked = true, value = null } },
        });

        Assert.DoesNotContain("value", yaml);
        Assert.Empty(schema.Validate("""{"settings": {"defaultBitrate": {"locked": true}}}"""));
    }

    /// <summary>
    /// A setting picked from a list of the app's names its values in the schema, where
    /// the Yaml tab shows them, and not in the form, which offers them under labels.
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task TheYamlTabIsToldTheValuesOfAList()
    {
        var schema = await NJsonSchema.JsonSchema.FromJsonAsync(SerializationHelper.GetJsonSchema<Config>());
        var settings = schema.Definitions["Settings"].Properties;

        Assert.Equal(
            "The groups to keep out of the hero carousel. Values: continueWatching, nextUp, recentlyAdded.",
            settings["hiddenHomeHeroSections"].Description);
        Assert.EndsWith(". Values: movie, tv.", settings["hiddenHomeHeroMediaTypes"].Description);
        Assert.DoesNotContain("Values:", SettingsForm.Describe().Single(f => f.Key == "hiddenHomeHeroSections").Description);
    }

    /// <summary>
    /// The libraries to hide are boxes named after the libraries in the form, and ids in
    /// YAML, so only the Yaml tab is told it takes ids.
    /// </summary>
    [Fact]
    public async System.Threading.Tasks.Task OnlyTheYamlTabIsToldTheLibrariesAreIds()
    {
        var schema = await NJsonSchema.JsonSchema.FromJsonAsync(SerializationHelper.GetJsonSchema<Config>());

        Assert.Equal(
            "The libraries to hide from users. Values: library ids.",
            schema.Definitions["Settings"].Properties["hiddenLibraries"].Description);
        Assert.Equal(
            "The libraries to hide from users",
            SettingsForm.Describe().Single(f => f.Key == "hiddenLibraries").Description);
    }

    /// <summary>
    /// Every example the repository ships passes the schema the Yaml editor checks against.
    /// </summary>
    /// <remarks>
    /// The editor marks whatever the schema refuses, so a flagged example tells an
    /// administrator that a valid file is wrong. Flattening every derived type once also
    /// closed the string maps a custom section's query and headers are, and only a real
    /// file showed it.
    /// </remarks>
    [Theory]
    [InlineData("episodeimages.yml")]
    [InlineData("full.yml")]
    [InlineData("watchlist")]
    public async System.Threading.Tasks.Task AShippedExamplePassesTheSchema(string name)
    {
        var schema = await NJsonSchema.JsonSchema.FromJsonAsync(SerializationHelper.GetJsonSchema<Config>());
        using var stream = typeof(SettingsSchemaTests).Assembly.GetManifestResourceStream($"examples/{name}")!;
        using var reader = new System.IO.StreamReader(stream);

        // Typed the way the editor reads YAML: an unquoted true or 2.5 is not a string,
        // whatever the culture the tests run under.
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var document = new YamlDotNet.Serialization.DeserializerBuilder()
            .WithAttemptingUnquotedStringTypeDeserialization()
            .Build()
            .Deserialize<object>(reader);
        var json = JsonSerializer.Serialize(Plain(document));

        var errors = schema.Validate(json);
        Assert.True(errors.Count == 0, string.Join("\n", errors.Select(error => $"{error.Path}: {error.Kind}")));
    }

    /// <summary>
    /// Every home screen the Home tab offers to start from passes the schema a save is
    /// checked against, and reads back as the sections it holds.
    /// </summary>
    /// <remarks>
    /// The examples are a file the page loads. Written next to the page's script, they
    /// were held to the enums by a list copied into its test and nothing else, so an
    /// example could load a section the save then refused.
    /// </remarks>
    [Fact]
    public async System.Threading.Tasks.Task EveryHomeExamplePassesTheSchema()
    {
        var schema = await NJsonSchema.JsonSchema.FromJsonAsync(SerializationHelper.GetJsonSchema<Config>());
        using var stream = typeof(SerializationHelper).Assembly
            .GetManifestResourceStream("Jellyfin.Plugin.Streamyfin.Pages.home-examples.json")!;
        var examples = JsonNode.Parse(stream)!.AsArray();

        Assert.NotEmpty(examples);
        foreach (var example in examples)
        {
            var sections = example!["sections"]!.DeepClone().AsArray();
            var document = new JsonObject
            {
                ["settings"] = new JsonObject
                {
                    ["home"] = new JsonObject { ["locked"] = false, ["value"] = new JsonObject { ["sections"] = sections } },
                },
            }.ToJsonString();

            var errors = schema.Validate(document);
            Assert.True(errors.Count == 0, $"{example["name"]}: {string.Join("\n", errors.Select(error => $"{error.Path}: {error.Kind}"))}");

            var read = new SerializationHelper().DeserializeJson<Config>(document);
            Assert.Equal(sections.Count, read?.settings?.home?.value?.sections?.Length);
        }
    }

    // YamlDotNet keys a mapping by object; System.Text.Json writes string keys only.
    private static object? Plain(object? node) => node switch
    {
        System.Collections.Generic.IDictionary<object, object?> map =>
            map.ToDictionary(entry => entry.Key.ToString()!, entry => Plain(entry.Value)),
        System.Collections.Generic.IList<object?> list => list.Select(Plain).ToList(),
        _ => node,
    };
}
