using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Reflection;
using Jellyfin.Plugin.Streamyfin.Configuration.Settings;
using Xunit;

namespace Jellyfin.Plugin.Streamyfin.Tests;

/// <summary>
/// The description of the admin form, which is what the page renders from.
/// </summary>
/// <remarks>
/// P3.1 generated the form from the JSON schema, and the schema had to be reshaped
/// four separate ways before json-editor would draw it: a single branch
/// <c>oneOf</c> unwrapped, a nullable enum collapsed, secrets inlined as password
/// fields, shared descriptions blanked. Five of the seven tests on that schema
/// pinned those workarounds rather than anything an administrator cares about.
///
/// <para>
/// This says the same thing directly instead. Every setting names the control it
/// needs, and it names it in C#, where a test can hold it to account, rather than
/// leaving the page to work it out from <c>$ref</c> chains at runtime where nothing
/// can. The list is still nobody's to maintain: it is
/// <see cref="SettingsSchema.Descriptors"/>, read by reflection.
/// </para>
/// </remarks>
public class SettingsFormTests
{
    private static SettingsFormField Field(string key) =>
        Assert.Single(SettingsForm.Describe().Where(f => f.Key == key));

    /// <summary>
    /// Every declared setting reaches the form. A setting the form cannot draw is a
    /// setting an administrator cannot reach, which is the failure P3.1 existed to
    /// fix and would be reintroduced silently by a value type nothing maps.
    /// </summary>
    [Fact]
    public void EveryDeclaredSettingHasAControl()
    {
        var fields = SettingsForm.Describe();

        Assert.Equal(SettingsSchema.Descriptors.Count, fields.Count);
        Assert.Empty(fields.Where(f => f.Control == SettingsControl.Unknown));
    }

    /// <summary>
    /// The control follows from the value's type, decided once here rather than in
    /// each page that renders a setting.
    /// </summary>
    [Theory]
    [InlineData("showHomeBackdrop", SettingsControl.Toggle)]
    [InlineData("forwardSkipTime", SettingsControl.Number)]
    [InlineData("jellyseerrServerUrl", SettingsControl.Text)]
    [InlineData("jellyseerrApiKey", SettingsControl.Secret)]
    [InlineData("openSubtitlesApiKey", SettingsControl.Secret)]
    [InlineData("audioTranscodeMode", SettingsControl.Select)]
    [InlineData("defaultBitrate", SettingsControl.Select)]
    // A string, offered as the app's own list of languages rather than as free text.
    [InlineData("preferedLanguage", SettingsControl.Select)]
    [InlineData("hiddenLibraries", SettingsControl.List)]
    [InlineData("tabBarLibrary", SettingsControl.Select)]
    [InlineData("defaultAudioLanguage", SettingsControl.Language)]
    [InlineData("home", SettingsControl.Composite)]
    [InlineData("remotePlaybackQuality", SettingsControl.Fields)]
    public void TheControlFollowsTheValueType(string key, SettingsControl expected)
    {
        Assert.Equal(expected, Field(key).Control);
    }

    /// <summary>
    /// The switch that only Max reads, then Auto's four rows, follow the default quality, in
    /// the order the app puts them under it, as the form draws a group in declaration order.
    /// </summary>
    [Fact]
    public void TheRowsOfMaxAndAutoFollowTheDefaultQuality()
    {
        var quality = SettingsForm.Describe()
            .Where(f => f.Category == "Playback controls" && f.Group == "Quality")
            .Select(f => f.Key)
            .SkipWhile(key => key != "defaultBitrate")
            .Take(6);

        Assert.Equal(
            ["defaultBitrate", "neverTranscodeAtMax", "autoBitrateRatio", "autoBitrateTtlMinutes", "autoBitrateInNetworkMin", "autoBitrateAdapt"],
            quality);
    }

    /// <summary>
    /// The library's display options are drawn as the switches and choices of the app's
    /// own sheet, and the card style, which the app reads nowhere, is kept but not offered.
    /// </summary>
    [Fact]
    public void TheLibraryOptionsAreDrawnAsTheirParts()
    {
        var field = Field("libraryOptions");

        Assert.Equal(SettingsControl.Fields, field.Control);
        Assert.Equal(
            new[] { "display:Display", "imageStyle:Image style", "showTitles:Show titles", "showStats:Show stats" },
            field.Parts!.Select(p => $"{p.Key}:{p.Title}"));
        Assert.Equal(new[] { "Row", "List" }, field.Parts!.Single(p => p.Key == "display").Options.Select(o => o.Label));
        // The app greys Show titles out under the poster style, whose cards draw none.
        Assert.Equal("imageStyle=cover", field.Parts!.Single(p => p.Key == "showTitles").DependsOn);
    }

    /// <summary>
    /// The Chromecast quality is a choice inside a shape inside the setting. It is drawn as that
    /// choice, by its path, so a group can set its own (#327).
    /// </summary>
    [Fact]
    public void AChoiceInsideAShapeIsDrawnByItsPath()
    {
        var part = Assert.Single(Field("remotePlaybackQuality").Parts!);

        Assert.Equal("byKind.cast:Chromecast", $"{part.Key}:{part.Title}");
        Assert.Equal(["Auto", "Max", "120 Mb/s", "80 Mb/s", "40 Mb/s", "20 Mb/s", "8 Mb/s", "4 Mb/s", "2 Mb/s", "1 Mb/s", "500 Kb/s", "250 Kb/s"], part.Options.Select(o => o.Value));
        // The app's default names no quality, and holds members the server refuses: Reset would store it.
        Assert.Null(Field("remotePlaybackQuality").AppDefault);
        Assert.True(Field("remotePlaybackQuality").LockedOnly);
    }

    /// <summary>
    /// The libraries to hide are offered as this server's libraries, by name, and the id
    /// each one stands for is what is stored.
    /// </summary>
    /// <remarks>
    /// The field asked for ids, which nobody knows by heart: an administrator had to find
    /// each one in the address bar of a library. The notifications page has always been
    /// handed the server's libraries; the settings form is handed the same list.
    /// </remarks>
    [Fact]
    public void TheLibrariesToHideAreTheServersLibraries()
    {
        var libraries = new[] { new SettingsChoice("f137a2dd21bbc1b99aa5c0f6bf02a805", "Movies"), new SettingsChoice("a656b907eb3a73532e40e44b968d0225", "Shows") };

        var field = SettingsForm.Describe(libraries).Single(f => f.Key == "hiddenLibraries");

        Assert.Equal(SettingsControl.List, field.Control);
        Assert.Equal(libraries, field.Options);
    }

    /// <summary>
    /// Without the server's libraries, the field is still a list of ids to type.
    /// </summary>
    [Fact]
    public void WithoutTheServersLibrariesTheIdsAreTyped()
    {
        var field = SettingsForm.Describe().Single(f => f.Key == "hiddenLibraries");

        Assert.Equal(SettingsControl.List, field.Control);
        Assert.Empty(field.Options);
    }

    /// <summary>
    /// The library in the tab bar is one of the server's libraries, or none: a lock on none keeps
    /// the tab from everyone.
    /// </summary>
    [Fact]
    public void TheLibraryInTheTabBarIsOneOfTheServersOrNone()
    {
        var music = new SettingsChoice("f137a2dd21bbc1b99aa5c0f6bf02a805", "Music");

        var field = SettingsForm.Describe([music]).Single(f => f.Key == "tabBarLibrary");

        Assert.Equal(SettingsControl.Select, field.Control);
        Assert.Equal([new SettingsChoice(null, "None"), music], field.Options);
    }

    /// <summary>
    /// The home layout, which has fields of its own, keeps the control written for it.
    /// </summary>
    [Fact]
    public void TheHomeLayoutIsNotDrawnAsParts()
    {
        Assert.Equal(SettingsControl.Composite, Field("home").Control);
        Assert.Null(Field("home").Parts);
    }

    /// <summary>
    /// A list of values the app knows arrives with them, so the page draws boxes rather
    /// than asking for the keys.
    /// </summary>
    [Theory]
    [InlineData("hiddenHomeHeroSections", "continueWatching,nextUp,recentlyAdded")]
    [InlineData("hiddenHomeHeroMediaTypes", "movie,tv")]
    public void AListOfKnownValuesCarriesThem(string key, string expected)
    {
        var field = Field(key);

        Assert.Equal(SettingsControl.List, field.Control);
        Assert.Equal(expected, string.Join(",", field.Options.Select(o => o.Value)));
    }

    /// <summary>
    /// A dropdown arrives with its choices, so the page holds no list of its own.
    /// </summary>
    [Fact]
    public void ASelectCarriesItsChoices()
    {
        var options = Field("audioTranscodeMode").Options;

        Assert.NotEmpty(options);
        Assert.Empty(options.Where(o => string.IsNullOrWhiteSpace(o.Value)));
        Assert.Empty(options.Where(o => string.IsNullOrWhiteSpace(o.Label)));
    }

    /// <summary>
    /// A choice is labelled for a person, not for the compiler.
    /// </summary>
    /// <remarks>
    /// Nothing in <c>Enums.cs</c> carries a display name, so before this an
    /// administrator picking a playback quality read <c>_250KB</c>, and one choosing
    /// a subtitle mode read <c>OnlyForced</c>. The label is derived from the member
    /// name, and a <c>Display</c> attribute overrides it where deriving would be
    /// wrong.
    /// </remarks>
    [Theory]
    [InlineData("defaultBitrate", "_250KB", "250 Kb/s")]
    [InlineData("subtitleMode", "OnlyForced", "Only forced")]
    // The labels the app's own pickers show, so an administrator reads the same words in
    // both places: "Allow 51" and "Allow all" were derived from the member names.
    [InlineData("audioTranscodeMode", "5.1", "Allow 5.1")]
    [InlineData("audioTranscodeMode", "passthrough", "Passthrough")]
    [InlineData("skipIntro", "ask", "Ask to skip")]
    [InlineData("skipIntro", "auto", "Skip")]
    [InlineData("mpvCacheEnabled", "yes", "Enabled")]
    [InlineData("mpvVoDriver", "gpu-next", "gpu-next (Recommended)")]
    [InlineData("mpvHwdecMode", "auto", "Automatic")]
    [InlineData("defaultBitrate", "_120MB", "120 Mb/s")]
    [InlineData("inactivityTimeout", "OneMinute", "1 minute")]
    [InlineData("nextEpisodesNetwork", "any", "Any network")]
    [InlineData("nextEpisodesNetwork", "wifi", "Wi-Fi only")]
    [InlineData("nextEpisodesNetwork", "home", "Home network only")]
    [InlineData("defaultVideoOrientation", "Default", "Follow device orientation")]
    // #110. The app's own picker calls this "Landscape auto", and deriving from the
    // member name gives "Landscape", so the two screens named the same choice
    // differently and an administrator had no way to tell they matched.
    [InlineData("defaultVideoOrientation", "Landscape", "Landscape auto")]
    public void AChoiceIsLabelledForAPerson(string key, string value, string expected)
    {
        var option = Assert.Single(Field(key).Options.Where(o => o.Value == value));

        Assert.Equal(expected, option.Label);
    }

    /// <summary>
    /// A dropdown lists its choices in the order the app's own picker does.
    /// </summary>
    /// <remarks>
    /// The order was the enum's declaration order, so the subtitle modes came as Default,
    /// Always, Only forced, None, Smart, and the qualities slowest first.
    /// </remarks>
    [Theory]
    [InlineData("subtitleMode", "Default,Smart,OnlyForced,Always,None")]
    [InlineData("skipIntro", "auto,ask,none")]
    [InlineData("defaultBitrate", ",Max,_120MB,_80MB,_40MB,_20MB,_8MB,_4MB,_2MB,_1MB,_500KB,_250KB")]
    [InlineData("nextEpisodesNetwork", "any,wifi,home")]
    public void AChoiceListFollowsTheAppsOrder(string key, string expected)
    {
        Assert.Equal(expected, string.Join(",", Field(key).Options.Select(o => o.Value ?? "")));
    }

    /// <summary>
    /// The playback quality's empty value leaves the app its own default, Auto, which
    /// measures the connection; Max, no cap, is a choice of its own.
    /// </summary>
    [Fact]
    public void ThePlaybackQualityOffersTheAppsDefaultThenMax()
    {
        var options = Field("defaultBitrate").Options;

        Assert.Equal("Auto", options[0].Label);
        Assert.Null(options[0].Value);
        Assert.Equal("Max", options[1].Label);
        Assert.Equal("Max", options[1].Value);
    }

    /// <summary>
    /// The app language is offered the way the app's own picker offers it: the device's
    /// language first, storing nothing, then every language the app has.
    /// </summary>
    /// <remarks>
    /// It was free text, "such as fr or en", which took any code, a typo included, and
    /// named none of the languages. Which languages those are is held to the app's list by
    /// <c>SettingsParityTests</c>; this holds what the dropdown makes of it.
    /// </remarks>
    [Fact]
    public void TheAppLanguageOffersTheDevicesOwnFirst()
    {
        var options = Field("preferedLanguage").Options;

        Assert.Equal(new SettingsChoice(null, "Device language"), options[0]);
        Assert.Equal(AppLanguages.Languages, options.Skip(1));
    }

    /// <summary>
    /// A list of choices is for a setting stored as text, or as a list of texts.
    /// </summary>
    /// <remarks>
    /// The page reads a choice back as the string its option holds, and a ticked box as
    /// one string of the list. On a setting stored as anything else it would write a value
    /// the store refuses.
    /// </remarks>
    [Fact]
    public void AListOfChoicesIsForASettingStoredAsText()
    {
        var listed = SettingsSchema.Descriptors
            .Where(d => d.Property.GetCustomAttribute<ChoicesAttribute>() is not null)
            .ToArray();

        Assert.NotEmpty(listed);
        Assert.Empty(listed
            .Where(d => d.ValueType != typeof(string) && d.ValueType != typeof(string[]))
            .Select(d => d.Key));
    }

    /// <summary>
    /// A credential says so, so a page never has to carry a list of which keys are
    /// secret in order to mask them.
    /// </summary>
    [Fact]
    public void ACredentialSaysSo()
    {
        var secrets = SettingsForm.Describe().Where(f => f.Control == SettingsControl.Secret);

        Assert.Equal(
            SettingsSchema.Secrets.Select(d => d.Key).OrderBy(k => k),
            secrets.Select(f => f.Key).OrderBy(k => k));
    }

    /// <summary>
    /// A number carries the bounds its setting declares.
    /// </summary>
    /// <remarks>
    /// The hand written page had <c>min="0" max="60" step="5"</c> on the skip times
    /// and <c>max="120"</c> on the subtitle size. Generating the form from the schema
    /// dropped all three, since nothing in C# recorded them, and a skip time has been
    /// unbounded ever since. They live on the property now, where both the form and a
    /// future validator can read them.
    ///
    /// <para>
    /// Each follows the app's own control: the stepper's min, max and step where it has
    /// one, the ends of its option list where it offers a list. The subtitle size is a
    /// percentage here and a scale of 0.1 to 3 in the app, which divides anything from 10
    /// up by 100 and reads anything below as a scale.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("forwardSkipTime", 0, 60, 5.0)]
    [InlineData("rewindSkipTime", 0, 60, 5.0)]
    [InlineData("subtitleSize", 10, 300, 10.0)]
    [InlineData("subtitleMarginY", -100, 100, 5.0)]
    [InlineData("subtitleBackgroundOpacity", 0, 100, 5.0)]
    [InlineData("subtitleBackgroundPadding", 0, 30, null)]
    [InlineData("maxAutoPlayEpisodeCount", -1, 7, null)]
    [InlineData("defaultPlaybackSpeed", 0.25, 3, 0.25)]
    [InlineData("holdToSpeedRate", 0.25, 3, 0.25)]
    [InlineData("audioLookaheadCount", 1, 5, null)]
    [InlineData("audioMaxCacheSizeMB", 100, 2048, null)]
    // The app offers 5, 10, 15, 30, 45 and 60 seconds, and 0.5 to 3 for the speed, 0.9 among them.
    [InlineData("audiobookSkipBackSeconds", 5, 60, 5.0)]
    [InlineData("audiobookSkipForwardSeconds", 5, 60, 5.0)]
    [InlineData("audiobookPlaybackRate", 0.5, 3, 0.05)]
    [InlineData("nextEpisodesDownloadCount", 3, 10, null)]
    [InlineData("mpvCacheSeconds", 5, 120, 5.0)]
    [InlineData("mpvDemuxerMaxBytes", 50, 500, 25.0)]
    [InlineData("mpvDemuxerMaxBackBytes", 25, 200, 25.0)]
    public void ANumberCarriesItsBounds(string key, double min, double max, double? step)
    {
        var field = Field(key);

        Assert.Equal(min, field.Minimum);
        Assert.Equal(max, field.Maximum);
        Assert.Equal(step, field.Step);
    }

    /// <summary>
    /// A setting with no declared bounds says nothing rather than inventing some.
    /// </summary>
    [Fact]
    public void AnUnboundedNumberClaimsNoBounds()
    {
        var field = Field("showHomeBackdrop");

        Assert.Null(field.Minimum);
        Assert.Null(field.Maximum);
    }

    /// <summary>
    /// The audiobook settings have a section of their own right after Music, as in the
    /// app's settings, with the rows and the two groups of the app's Audiobooks page.
    /// </summary>
    [Fact]
    public void TheAudiobookSettingsFollowTheAppsPage()
    {
        var fields = SettingsForm.Describe();
        var categories = fields.Select(f => f.Category).Distinct().ToList();

        Assert.Equal(categories.IndexOf("Music") + 1, categories.IndexOf("Audiobooks"));
        Assert.Equal(
            [
                ("audiobookSkipBackSeconds", "Playback"),
                ("audiobookSkipForwardSeconds", "Playback"),
                ("audiobookPlaybackRate", "Playback"),
                ("audiobookAutoRewind", "Playback"),
                ("audiobookCacheNextPart", "Downloads and cache"),
            ],
            fields.Where(f => f.Category == "Audiobooks").Select(f => (f.Key, f.Group)));
    }

    /// <summary>
    /// The section, the label and the help text come from the setting itself, in the
    /// order the settings are declared.
    /// </summary>
    [Fact]
    public void TheFieldCarriesWhatTheSettingDeclares()
    {
        var fields = SettingsForm.Describe();
        var field = Field("showHomeBackdrop");

        Assert.Equal("Home and appearance", field.Category);
        Assert.Equal("Show the home backdrop", field.Title);
        Assert.Contains("backdrop", field.Description, System.StringComparison.OrdinalIgnoreCase);

        Assert.Equal(
            SettingsSchema.Descriptors.Select(d => d.Key),
            fields.Select(f => f.Key));
    }

    /// <summary>
    /// The master switch over the player's gestures leads its card, the way the app
    /// puts it above the switches it governs.
    /// </summary>
    /// <remarks>
    /// The form keeps declaration order within a group, and two settings declared
    /// earlier in the file share the Gestures group, so a declaration among the
    /// gesture switches drew it third.
    /// </remarks>
    [Fact]
    public void ThePlayerGesturesSwitchLeadsItsGroup()
    {
        var gestures = SettingsForm.Describe()
            .Where(f => f.Category == "Playback controls" && f.Group == "Gestures");

        Assert.Equal("enablePlayerGestures", gestures.First().Key);
    }

    /// <summary>
    /// Whether an administrator can pin a setting travels with it, since that is a
    /// second control beside the value and the page has to know to draw it.
    /// </summary>
    [Fact]
    public void TheLockTravelsWithTheSetting()
    {
        var fields = SettingsForm.Describe();

        Assert.Equal(
            SettingsSchema.Descriptors.Where(d => d.IsLockable).Select(d => d.Key),
            fields.Where(f => f.Lockable).Select(f => f.Key));
    }

    /// <summary>
    /// A choice is spelled the way the store writes it, so a stored value always matches
    /// one of the dropdown's options.
    /// </summary>
    /// <remarks>
    /// Several enums carry an <c>EnumMember</c> value that differs from the member name:
    /// <c>Allow51</c> is stored as <c>5.1</c>, <c>GpuNext</c> as <c>gpu-next</c>,
    /// <c>Default</c> as <c>default</c>. A dropdown offering the member name would send
    /// a spelling the YAML reader rejects, and would never show the stored value as
    /// selected. The round trip pins both: what a choice sends is accepted, and it comes
    /// back written the same way.
    /// </remarks>
    [Fact]
    public void AChoiceIsSpelledTheWayTheStoreWritesIt()
    {
        var serialization = new SerializationHelper();

        foreach (var field in SettingsForm.Describe().Where(f => f.Control == SettingsControl.Select))
        {
            foreach (var option in field.Options.Where(o => o.Value is not null))
            {
                var yaml = $"settings:\n  {field.Key}:\n    locked: false\n    value: {option.Value}\n";

                var config = serialization.Deserialize<Configuration.Config>(yaml);
                var written = serialization.SerializeToYaml(config);
                var stored = System.Text.RegularExpressions.Regex.Match(written, @"value: ['""]?([^'""\r\n]+)").Groups[1].Value;

                Assert.True(
                    option.Value == stored,
                    $"{field.Key}: the form offers '{option.Value}' and the store writes '{stored}'");
            }
        }
    }

    /// <summary>
    /// A setting that only matters while another one is on says which one.
    /// </summary>
    /// <remarks>
    /// Each pair was read in the app rather than guessed from the names: the restart
    /// flag is passed to the mute hook under <c>enabled: subtitlesOnMute</c>, the
    /// look-ahead count is read after an early return on <c>audioLookaheadEnabled</c>,
    /// the hold rate after one on <c>enableHoldToSpeed</c>, and the background opacity
    /// only feeds the alpha of a background that <c>subtitleBackground</c> draws. The still
    /// watching preset is greyed while <c>autoPlayNextEpisode</c> is off, and the native player
    /// only asks while auto play is on.
    /// </remarks>
    [Theory]
    [InlineData("subtitlesOnMuteAllowRestart", "subtitlesOnMute")]
    [InlineData("audioLookaheadCount", "audioLookaheadEnabled")]
    [InlineData("holdToSpeedRate", "enableHoldToSpeed")]
    [InlineData("subtitleBackgroundOpacity", "subtitleBackground")]
    [InlineData("stillWatchingPreset", "autoPlayNextEpisode")]
    public void ADependentSettingNamesWhatItDependsOn(string key, string parent)
    {
        Assert.Equal(parent, Field(key).DependsOn);
    }

    /// <summary>
    /// A setting nothing gates depends on nothing, so the form does not grey it.
    /// </summary>
    [Fact]
    public void AnIndependentSettingDependsOnNothing()
    {
        Assert.Null(Field("forwardSkipTime").DependsOn);
    }

    /// <summary>
    /// A dependency names a declared toggle. The form greys the dependent setting when
    /// that toggle is locked off, which it can only do for a setting that exists and
    /// is a toggle.
    /// </summary>
    [Fact]
    public void ADependencyPointsAtADeclaredToggle()
    {
        var fields = SettingsForm.Describe();

        foreach (var field in fields.Where(f => f.DependsOn is not null))
        {
            var parent = Assert.Single(fields.Where(f => f.Key == field.DependsOn));

            Assert.Equal(SettingsControl.Toggle, parent.Control);
            Assert.NotEqual(field.Key, parent.Key);
        }
    }

    /// <summary>
    /// A field travels with its control named, not numbered, whatever the host's JSON
    /// options. The page switches on the name.
    /// </summary>
    [Fact]
    public void TheControlTravelsByName()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Field("showHomeBackdrop"));

        Assert.Contains("\"control\":\"Toggle\"", json);
        Assert.Contains("\"dependsOn\":null", json);
    }

    /// <summary>
    /// A number says whether it takes whole numbers only. Most numeric settings are
    /// <c>Lockable&lt;int&gt;</c>, and a form that accepts 2.5 for one hands the server a
    /// value it refuses with a message that points at no field.
    /// </summary>
    [Theory]
    [InlineData("forwardSkipTime", true)]
    [InlineData("subtitleSize", true)]
    [InlineData("defaultPlaybackSpeed", false)]
    [InlineData("holdToSpeedRate", false)]
    public void ANumberSaysWhetherItIsWhole(string key, bool integer)
    {
        Assert.Equal(integer, Field(key).Integer);
    }

    /// <summary>
    /// Only a number claims to be whole; the flag means nothing on any other control.
    /// </summary>
    [Fact]
    public void OnlyANumberIsWhole()
    {
        Assert.Empty(SettingsForm.Describe().Where(f => f.Integer && f.Control != SettingsControl.Number));
    }

    /// <summary>
    /// No setting carries a DataAnnotations validation attribute.
    /// </summary>
    /// <remarks>
    /// ASP.NET validates every such attribute on a body it binds, and the targeting
    /// routes bind a partial <see cref="Settings"/>. The attribute is then asked about
    /// the <c>Lockable</c> rather than its value, cannot convert it, and refuses the
    /// request: a <c>[Range(0, 60)]</c> on the forward skip time turned every group or
    /// user override that carried one into a 400, whatever the value. Bounds live on
    /// <see cref="BoundsAttribute"/>, which nothing but the form reads.
    /// </remarks>
    [Fact]
    public void NoSettingCarriesAValidationAttribute()
    {
        var offenders = SettingsSchema.Descriptors
            .SelectMany(d => d.Property.GetCustomAttributes<ValidationAttribute>()
                .Select(a => $"{d.Key}: {a.GetType().Name}"))
            .ToArray();

        Assert.Empty(offenders);
    }

    /// <summary>
    /// A category large enough to fill a screen is subdivided, so the form draws it as
    /// several cards rather than one wall. Sixteen settings in one card read as a list
    /// with no shape.
    /// </summary>
    [Fact]
    public void ALargeCategoryIsSubdivided()
    {
        var ungrouped = SettingsForm.Describe()
            .GroupBy(f => f.Category)
            .Where(category => category.Count() > 8)
            .SelectMany(category => category.Where(f => string.IsNullOrEmpty(f.Group)))
            .Select(f => f.Key)
            .ToArray();

        Assert.Empty(ungrouped);
    }

    /// <summary>
    /// The form says which versions of the app read a setting, so a page can say it too.
    /// </summary>
    /// <param name="key">The setting.</param>
    /// <param name="since">The first version that reads it, when it is not all of them.</param>
    /// <param name="until">The first version that no longer does.</param>
    /// <param name="unread">Whether no app reads it.</param>
    [Theory]
    [InlineData("forwardSkipTime", null, null, false)]
    [InlineData("showHeroCarousel", "0.55.0", null, false)]
    [InlineData("neverTranscodeAtMax", "0.56.0", null, false)]
    [InlineData("maxAutoPlayEpisodeCount", null, "0.56.0", false)]
    [InlineData("nextEpisodesNetwork", null, null, true)]
    // Found by their old names, which the plugin still declares them under.
    [InlineData("jellyseerrServerUrl", null, null, false)]
    [InlineData("jellyseerrApiKey", "0.55.0", null, false)]
    public void AFieldSaysWhichAppsReadIt(string key, string? since, string? until, bool unread)
    {
        var field = Field(key);

        Assert.Equal((since, until, unread), (field.Since, field.Until, field.Unread));
    }

    /// <summary>
    /// A setting every app reads carries no version at all on the wire.
    /// </summary>
    [Fact]
    public void AVersionIsLeftOutWhenThereIsNone()
    {
        var json = System.Text.Json.JsonSerializer.SerializeToElement(Field("forwardSkipTime"));

        Assert.False(json.TryGetProperty("since", out _));
        Assert.False(json.TryGetProperty("until", out _));
        Assert.False(json.GetProperty("unread").GetBoolean());
    }
}
