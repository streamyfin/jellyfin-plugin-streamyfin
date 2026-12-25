using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Resources;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.Streamyfin.PushNotifications;

namespace Jellyfin.Plugin.Streamyfin;

/// <summary>
/// The admin pages' texts, in the languages Crowdin has them in.
/// </summary>
/// <remarks>
/// The pages are written in English, in their own files and in the attributes of the settings,
/// and look a text up by its English. The resources only carry it to Crowdin and back:
/// <c>Pages.resx</c> holds what the pages say, <c>Settings.resx</c> what the server describes to
/// them. <c>scripts/page-texts.js</c> and <c>PageTextsTests</c> keep each in step with its source.
/// </remarks>
public static partial class PageTexts
{
    /// <summary>The resources, the pages' own words first.</summary>
    internal static readonly IReadOnlyList<ResourceManager> Sources = [ResourcesOf("Pages"), ResourcesOf("Settings")];

    /// <summary>
    /// What the pages say in a language.
    /// </summary>
    /// <param name="language">A language tag, such as <c>fr</c> or <c>pt-br</c>.</param>
    /// <returns>The translations by their English text, without the texts that have none.</returns>
    public static IReadOnlyDictionary<string, string> For(string? language) => For(language, Sources);

    /// <summary>
    /// What some resources say in a language.
    /// </summary>
    /// <param name="language">A language tag.</param>
    /// <param name="sources">The resources. A text two of them have is the first one's.</param>
    /// <returns>The translations by their English text.</returns>
    internal static IReadOnlyDictionary<string, string> For(string? language, IEnumerable<ResourceManager> sources)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);

        if (DeviceLanguage.CultureOf(language) is not { } culture)
        {
            return texts;
        }

        foreach (var source in sources)
        {
            foreach (var (key, english) in EnglishOf(source))
            {
                var said = source.GetString(key, culture);

                if (!string.IsNullOrWhiteSpace(said) && !string.Equals(said, english, StringComparison.Ordinal) && ToKeep(said).SequenceEqual(ToKeep(english)))
                {
                    texts.TryAdd(english, said);
                }
            }
        }

        return texts;
    }

    /// <summary>
    /// The English texts of one resource, by their name in it.
    /// </summary>
    /// <param name="source">The resource.</param>
    /// <returns>The names and the texts.</returns>
    internal static IEnumerable<KeyValuePair<string, string>> EnglishOf(ResourceManager source) =>
        source.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .Select(entry => KeyValuePair.Create((string)entry.Key, (string)entry.Value!));

    /// <summary>
    /// What a translation has to carry over: the page's <c>{values}</c>, the <c>&lt;1&gt;</c> around
    /// its links, and the <c>**</c> around words in bold.
    /// </summary>
    /// <remarks>
    /// One that does not is left out, and the page shows the English: a translator's slip, or an
    /// English text that changed since Crowdin last wrote the file.
    /// </remarks>
    /// <param name="text">The text.</param>
    /// <returns>Each of them, in an order that does not depend on the sentence's.</returns>
    internal static IEnumerable<string> ToKeep(string text) =>
        Kept().Matches(text).Select(match => match.Value).Order(StringComparer.Ordinal);

    [GeneratedRegex(@"\{\w+\}|</?\d+>|\*\*")]
    private static partial Regex Kept();

    private static ResourceManager ResourcesOf(string name) =>
        new($"Jellyfin.Plugin.Streamyfin.Resources.{name}", typeof(PageTexts).Assembly);
}
