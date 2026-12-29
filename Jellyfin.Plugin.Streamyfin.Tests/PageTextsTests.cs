using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Resources;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.Streamyfin.Configuration;
using Jellyfin.Plugin.Streamyfin.Configuration.Notifications;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// The admin pages' texts reach Crowdin, and come back the way the pages look them up.
/// </summary>
public class PageTextsTests
{
    // Set to rewrite Settings.resx from what the server describes, then build again.
    private const string WriteVariable = "STREAMYFIN_WRITE_TEXTS";

    // A size, a rate or a layout of speakers, the same in every language.
    private static readonly Regex Measure = new(@"^[\d.]+( ?[KMG]?(B|bps|b/s)(/s)?| ?p| ?K| Hz| x)?$", RegexOptions.IgnoreCase);

    // Names of products and of the settings' own values, the same in every language.
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        "Chromecast", "Jellyfin", "KefinTweaks", "Marlin", "OpenSubtitles", "Seerr", "Streamystats", "SyncPlay", "gpu", "mpv",
    };

    private static string SettingsFile =>
        Path.Combine(SourceTree.Root(), "Jellyfin.Plugin.Streamyfin", "Resources", "Settings.resx");

    /// <summary>
    /// Settings.resx holds every text the server describes to the pages, and nothing else.
    /// </summary>
    /// <remarks>
    /// The titles and descriptions live in the attributes of the settings, so a text added or
    /// changed there would stay in English for everyone. Run the test once with
    /// STREAMYFIN_WRITE_TEXTS=1 to write the file again.
    /// </remarks>
    [Fact]
    public void SettingsResxSaysWhatTheServerDescribes()
    {
        var described = Described();

        if (Environment.GetEnvironmentVariable(WriteVariable) is not null)
        {
            File.WriteAllText(SettingsFile, Written(described));
            return;
        }

        var held = PageTexts.EnglishOf(PageTexts.Sources[1]).ToDictionary(pair => pair.Key, pair => pair.Value);
        var wanted = described.ToDictionary(text => text.Name, text => text.English);

        Assert.True(
            held.Count == wanted.Count && wanted.All(pair => held.TryGetValue(pair.Key, out var said) && said == pair.Value),
            $"Settings.resx differs from what the server describes. Run this test with {WriteVariable}=1. "
            + string.Join("; ", wanted.Except(held).Concat(held.Except(wanted)).Take(5)));
    }

    /// <summary>
    /// No text says which version of the app reads a setting, in any language.
    /// </summary>
    /// <remarks>
    /// The pages say it themselves, from <c>AppSettingsVersions.json</c> and the devices the
    /// server saw. One typed in a text was forgotten on half the settings, and a translation
    /// keeps it after the English lost it.
    /// </remarks>
    [Fact]
    public void NoTextNamesAVersionOfTheApp()
    {
        var known = AppVersions.Known
            .Select(version => version.EndsWith(".0", StringComparison.Ordinal) ? version[..^2] : version)
            .Select(version => version.Replace(".", "[.,]", StringComparison.Ordinal));
        var version = new Regex($@"(?<![\d.,])({string.Join('|', known)})(?!\d)");

        var named = Directory.GetFiles(Path.GetDirectoryName(SettingsFile)!, "*.resx")
            .Where(file => !Path.GetFileName(file).StartsWith("Strings", StringComparison.Ordinal))
            .SelectMany(file => System.Xml.Linq.XDocument.Load(file).Descendants("data")
                .Where(text => version.IsMatch(text.Element("value")!.Value))
                .Select(text => $"{Path.GetFileName(file)}: {text.Attribute("name")!.Value}"))
            .Concat(Described().Where(text => text.English.Contains("reads it yet", StringComparison.Ordinal)).Select(text => text.Name))
            .ToList();

        Assert.True(named.Count == 0, "Texts that name a version of the app:\n  " + string.Join("\n  ", named.Take(20)));
    }

    /// <summary>
    /// A language gets each text it has, by its English, and no text it does not have.
    /// </summary>
    /// <param name="language">The language as the dashboard names it.</param>
    [Theory]
    [InlineData("fr")]
    [InlineData("fr-ca")]
    public void ATranslationIsFoundByItsEnglish(string language)
    {
        var pages = new Translated("Pages", new() { ["SaveChanges"] = "Enregistrer", ["Discard"] = " ", ["Backup"] = "Backup" });
        var settings = new Translated("Settings", new() { ["home.title"] = "Accueil" });

        Assert.Equal(
            new Dictionary<string, string> { ["Save changes"] = "Enregistrer", ["Home view"] = "Accueil" },
            PageTexts.For(language, [pages, settings]));
    }

    /// <summary>
    /// A translation that lost or gained something the page needs gives way to the English.
    /// </summary>
    /// <param name="said">The translation of "{count} groups".</param>
    /// <param name="shown">Whether the page gets it.</param>
    [Theory]
    [InlineData("groupes : {count}", true)]
    [InlineData("groupes", false)]
    [InlineData("{nombre} groupes", false)]
    [InlineData("{count} groupes sur {total}", false)]
    [InlineData("<1>{count}</1> groupes", false)]
    [InlineData("**{count}** groupes", false)]
    public void ATranslationKeepsWhatThePageFillsIn(string said, bool shown) =>
        Assert.Equal(shown, PageTexts.For("fr", [new Translated("Pages", new() { ["CountGroups"] = said })]).ContainsKey("{count} groups"));

    /// <summary>
    /// A language nobody knows, or none, answers nothing rather than failing the page.
    /// </summary>
    /// <param name="language">What the page asked for.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("en-us")]
    [InlineData("../../etc")]
    public void AnUnknownLanguageHasNoTexts(string? language) => Assert.Empty(PageTexts.For(language));

    /// <summary>
    /// The pages' files are named as the notifications' are, which LocalizationTests holds.
    /// </summary>
    [Fact]
    public void TheFilesAreNamedAsTheNotificationsAre()
    {
        var folder = Path.GetDirectoryName(SettingsFile)!;
        string[] Languages(string name) =>
            [.. Directory.GetFiles(folder, $"{name}.*.resx").Select(file => Path.GetFileName(file)[(name.Length + 1)..^5])];

        Assert.NotEmpty(Languages("Strings"));
        Assert.Empty(Languages("Pages").Concat(Languages("Settings")).Except(Languages("Strings")));
    }

    // French, as some words of one resource.
    private sealed class Translated(string name, Dictionary<string, string> words)
        : ResourceManager($"Jellyfin.Plugin.Streamyfin.Resources.{name}", typeof(PageTexts).Assembly)
    {
        public override string? GetString(string name, CultureInfo? culture) =>
            culture?.TwoLetterISOLanguageName == "fr" && words.TryGetValue(name, out var said) ? said : base.GetString(name, CultureInfo.InvariantCulture);
    }

    private sealed record Text(string Name, string English, string Place);

    // Each text once, named after where it comes first.
    private static List<Text> Described()
    {
        var texts = new List<Text>();
        // A text the pages say too is translated once, with theirs.
        var known = PageTexts.EnglishOf(PageTexts.Sources[0]).Select(pair => pair.Value).Concat(Names).ToHashSet(StringComparer.Ordinal);

        void Add(string name, string? english, string place)
        {
            if (!string.IsNullOrWhiteSpace(english) && english.Any(char.IsLetter) && !Measure.IsMatch(english) && known.Add(english))
            {
                texts.Add(new Text(name, english, place));
            }
        }

        void AddFields(IEnumerable<SettingsFormField> fields, string tab)
        {
            foreach (var field in fields)
            {
                Add($"category.{field.Category}", field.Category, $"{tab}, heading of a part of the tab.");
                Add($"group.{field.Group}", field.Group, $"{tab}, heading of a card.");
                Add($"{field.Key}.title", field.Title, $"{tab}, name of a setting.");
                Add($"{field.Key}.description", field.Description, $"{tab}, help text under \"{field.Title}\".");

                // The app's languages are each named in their own.
                foreach (var option in field.Options.Where(option => field.Key != "preferedLanguage" || option.Value is null))
                {
                    Add($"{field.Key}.option.{option.Value ?? "none"}", option.Label, $"{tab}, choice of \"{field.Title}\".");
                }

                foreach (var part in field.Parts ?? [])
                {
                    Add($"{field.Key}.{part.Key}.title", part.Title, $"{tab}, a part of \"{field.Title}\".");
                    foreach (var option in part.Options)
                    {
                        Add($"{field.Key}.{part.Key}.option.{option.Value}", option.Label, $"{tab}, choice of \"{part.Title}\" in \"{field.Title}\".");
                    }
                }
            }
        }

        AddFields(SettingsForm.Describe(), "Application and Targeting tabs");
        AddFields(NotificationsForm.Describe(), "Notifications tab");

        foreach (var one in NotificationsForm.Events())
        {
            Add($"event.{one.Key}.title", one.Title, "Targeting tab, name of an event.");
            Add($"event.{one.Key}.description", one.Description, $"Targeting tab, help text under \"{one.Title}\".");
        }

        foreach (var sentence in Wording.Sentences())
        {
            Add($"sentence.{sentence.Key}", sentence.Describes, $"Notifications tab, Wording card, what {{0}} and the others stand for in \"{sentence.Text}\".");
        }

        foreach (var (type, name, english, place) in HomeFields())
        {
            Add($"home.{type}.{name}", english, place);
        }

        return texts;
    }

    // The Home tab reads its fields from the schema.
    private static IEnumerable<(string Type, string Name, string? English, string Place)> HomeFields()
    {
        var schema = Newtonsoft.Json.Linq.JObject.Parse(SerializationHelper.GetJsonSchema<Config>());

        foreach (var type in new[] { "Items", "NextUp", "Latest", "Upcoming", "CustomEndpoint" })
        {
            var properties = (Newtonsoft.Json.Linq.JObject)schema["definitions"]![type]!["properties"]!;
            foreach (var property in properties.Properties())
            {
                var title = (string?)property.Value["title"] ?? property.Name;
                yield return (type, $"{property.Name}.title", title, "Home tab, name of a field of a section.");
                yield return (type, $"{property.Name}.description", (string?)property.Value["description"], $"Home tab, help text under \"{title}\".");
            }
        }
    }

    private static string Written(IEnumerable<Text> texts)
    {
        var file = new StringBuilder("""
            <?xml version="1.0" encoding="utf-8"?>
            <!-- Written by PageTextsTests from what the server describes to the admin pages. -->
            <root>
                <resheader name="resmimetype">
                    <value>text/microsoft-resx</value>
                </resheader>
                <resheader name="version">
                    <value>2.0</value>
                </resheader>
                <resheader name="reader">
                    <value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral</value>
                </resheader>
                <resheader name="writer">
                    <value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral</value>
                </resheader>


            """);

        foreach (var text in texts)
        {
            file.Append(CultureInfo.InvariantCulture, $"    <data name=\"{SecurityElement.Escape(text.Name)}\" xml:space=\"preserve\">\n")
                .Append(CultureInfo.InvariantCulture, $"        <value>{Escaped(text.English)}</value>\n")
                .Append(CultureInfo.InvariantCulture, $"        <comment>{Escaped(text.Place + ToKeep(text.English))}</comment>\n")
                .Append("    </data>\n");
        }

        return file.Append("</root>\n").ToString();
    }

    // What PageTexts wants to find again in a translation.
    private static string ToKeep(string english)
    {
        var kept = PageTexts.ToKeep(english).Distinct().Select(one => one == "**" ? "the ** around the words in bold" : one).ToList();

        return kept.Count == 0 ? string.Empty : $" Keep {string.Join(' ', kept)} as written.";
    }

    private static string Escaped(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
}
