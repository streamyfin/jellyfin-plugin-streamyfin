using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Streamyfin.Integrations;
using MediaBrowser.Model.Querying;
using NJsonSchema.Annotations;
using System.Xml.Serialization;
using System.Collections.ObjectModel;

namespace Jellyfin.Plugin.Streamyfin.Configuration.Settings;

// Labelled as the app's library options sheet, LibraryOptionsSheet.tsx, labels them.
public class LibraryOptions
{
    [Display(Name = "Display")]
    public DisplayType display { get; set; } = DisplayType.list;

    // In the app's type and default, but read by nothing it draws, so the form keeps the
    // value and does not offer it.
    [System.ComponentModel.Browsable(false)]
    public CardStyle cardStyle { get; set; } = CardStyle.detailed;

    [Display(Name = "Image style")]
    public ImageStyle imageStyle { get; set; } = ImageStyle.cover;

    // The app's sheet greys it out under the poster style, whose cards draw no title.
    [Display(Name = "Show titles")]
    [DependsOn(nameof(imageStyle), Value = "cover")]
    public bool showTitles { get; set; } = true;

    [Display(Name = "Show stats")]
    public bool showStats { get; set; } = true;
};

// The app's remotePlaybackQuality, as much of it as an administrator can mean: the quality per
// kind of receiver. Its byTarget and known are keyed by the receivers one device found, so they
// are left out, and the app reads them as empty while the lock holds.
public class RemotePlaybackQuality
{
    [Display(Name = "Per kind of receiver")]
    public RemoteQualityByKind byKind { get; set; } = new();
}

// Only Chromecast: the one kind the app's settings page offers a quality for.
public class RemoteQualityByKind
{
    [Display(Name = "Chromecast")]
    public RemoteQuality? cast { get; set; }
}

/// <summary>
/// A language the app can be pointed at.
/// </summary>
/// <remarks>
/// Deliberately not Jellyfin's <c>CultureDto</c>. That type has no parameterless
/// constructor, so the schema generator cannot describe it, which is why these two
/// settings sat commented out with a TODO. The app reads exactly two of its fields,
/// <c>ThreeLetterISOLanguageName</c> to match on and <c>DisplayName</c> to show, so
/// those two are what this carries.
/// </remarks>
public class LanguagePreference
{
    /// <summary>The ISO 639-2 code, which is what the app matches on.</summary>
    public string ThreeLetterISOLanguageName { get; set; } = string.Empty;

    /// <summary>What the language picker shows.</summary>
    public string DisplayName { get; set; } = string.Empty;
}

/// <summary>
/// Assign a lock to given type value 
/// </summary>
/// <typeparam name="T"></typeparam>
public class Lockable<T>
{
  public bool locked { get; set; } = false;
  public required T value { get; set; }
}

public class Home
{
  [NotNull]
  [Display(Name = "Sections")]
  // public SerializableDictionary<string, Section>? sections { get; set; }
  public Section[]? sections { get; set; }

  /// <summary>
  /// A copy of this layout holding other sections, for an answer that must not change
  /// the stored one.
  /// </summary>
  /// <param name="kept">The sections the copy holds, or <c>null</c> for none.</param>
  /// <returns>The copy.</returns>
  internal Home With(Section[]? kept)
  {
    var copy = (Home)MemberwiseClone();
    copy.sections = kept;
    return copy;
  }
}

public class Section
{  
  [NotNull]
  public string title { get; set; } = string.Empty;

  [NotNull]
  [Display(Name = "Media poster orientation")]
  public SectionOrientation? orientation { get; set; }

  /// <summary>
  /// Which query fills this section.
  /// </summary>
  /// <remarks>
  /// The discriminant. Absent in every configuration written before it existed, and
  /// those are read by the payload they carry rather than refused. The server fills
  /// it in on the way out, so the app is always told what a section is instead of
  /// testing four fields in an order nothing declared.
  /// </remarks>
  [Display(Name = "Kind", Description = "Which query fills this section: items, nextUp, latest, upcoming or custom")]
  public SectionKind? kind { get; set; }

  /// <summary>
  /// Where this section sits on the home screen.
  /// </summary>
  /// <remarks>
  /// The position was the order the sections happened to be written in, which is fine
  /// until something else writes them: a section moved by hand in the YAML moved
  /// everything under it, and a targeting level that adds one could only append. A
  /// section that declares an order is placed by it; one that does not keeps the place
  /// it was written in, so a configuration that never mentions this reads exactly as it
  /// did before.
  /// </remarks>
  [Display(Name = "Order", Description = "Where this section sits, lowest first. Leave it out to keep the order the sections are written in")]
  public int? order { get; set; }

  [NotNull]
  [Display(Name = "Items", Description = "Customize the Items API query")]
  public Items? items { get; set; }
  
  [NotNull]
  [Display(Name = "Next up", Description = "Customize the TV shows Next Up API query")]
  public NextUp? nextUp { get; set; }

  [NotNull]
  [Display(Name = "Latest", Description = "Customize the Latest API query")]
  public Latest? latest { get; set; }

  [NotNull]
  [Display(Name = "Upcoming", Description = "Customize the TV shows Upcoming API query. Read by the app 0.56 and later")]
  public Upcoming? upcoming { get; set; }

  [Display(Name = "Custom endpoint", Description = "Customize the Custom API query")]
  public CustomEndpoint? custom { get; set; }
}

public enum SectionOrientation
{
  vertical,
  horizontal
}

public enum SectionType
{
  row,
  carousel,
}

/// <summary>
/// What fills a home section.
/// </summary>
/// <remarks>
/// One value per payload a section can carry, spelled the way the payload is spelled,
/// so a section reads as "a nextUp section" and the field holding its query is the
/// one named after it. Adding a kind is a value here and a property on
/// <see cref="Section"/>; nothing acquires a fifth branch it can forget to test.
/// </remarks>
public enum SectionKind
{
  /// <summary>The items query.</summary>
  items,

  /// <summary>What the user is part way through, by series.</summary>
  nextUp,

  /// <summary>What arrived most recently.</summary>
  latest,

  /// <summary>The episodes about to air, by the day they air.</summary>
  upcoming,

  /// <summary>An endpoint the administrator names.</summary>
  custom,
}

public class Items
{
  [Display(Name = "Sort by")]
  public ItemSortBy[]? sortBy { get; set; }
  
  [Display(Name = "Sort order")]
  public SortOrder[]? sortOrder { get; set; }
  
  [Display(Name = "Genres")]
  public Collection<string>? genres { get; set; }
  
  [Display(Name = "Parent id")]
  public string? parentId { get; set; }
  
  [Display(Name = "Filters")]
  public ItemFilter[]? filters { get; set; }
  
  [Display(Name = "Include item types")]
  public BaseItemKind[]? includeItemTypes { get; set; }
  
  [Display(Name = "Page limit")]
  public int? limit { get; set; }
}

public class NextUp
{
  [Display(Name = "Parent id")]
  public string? parentId { get; set; }
  
  [Display(Name = "Page limit")]
  public int? limit { get; set; }
  
  [Display(Name = "Enable resumable")]
  public bool? enableResumable { get; set; }
  
  [Display(Name = "Enable rewatching")]
  public bool? enableRewatching { get; set; }
}

public class Latest
{
  [Display(Name = "Parent id")]
  public string? parentId { get; set; }
  
  [Display(Name = "Page limit")]
  public int? limit { get; set; }
  
  [Display(Name = "Group items")]
  public bool? groupItems { get; set; }
    
  [Display(Name = "Is played")]
  public bool? isPlayed { get; set; }

  [Display(Name = "Include item types")]
  public BaseItemKind[]? includeItemTypes { get; set; }
  
}

public class Upcoming
{
  [Display(Name = "Parent id")]
  public string? parentId { get; set; }

  [Display(Name = "Page limit")]
  public int? limit { get; set; }
}

public class CustomEndpoint
{
  [Display(Name = "Endpoint")]
  public string endpoint { get; set; } = string.Empty;
  
  [Display(Name = "Request headers")]
  public SerializableDictionary<string, string>? headers { get; set; }
  
  [Display(Name = "Query parameters")]
  public SerializableDictionary<string, string>? query { get; set; }
}

public class SectionSuggestions
{
  public SuggestionsArgs? args { get; set; }
}

public class SuggestionsArgs
{
  public BaseItemKind[]? type { get; set; }
}

/// <summary>
/// Streamyfin application settings
/// </summary>
public class Settings
{
    /// <summary>
    /// A copy of these settings sharing their values, for an answer that adds to them
    /// without changing the stored ones.
    /// </summary>
    /// <returns>The copy.</returns>
    internal Settings Copy() => (Settings)MemberwiseClone();

    [NotNull]
    [Display(Name = "Home view", Description = "Customize the appearance of the app's home page")]
    [SettingScope("Home and appearance", Group = "Home screen")]
    public Lockable<Home>? home { get; set; }

    [NotNull]
    [Display(Name = "Show the home backdrop", Description = "Apple TV and Android TV only. Show a backdrop image behind the home screen")]
    [SettingScope("Home and appearance", Group = "Home screen")]
    public Lockable<bool>? showHomeBackdrop { get; set; } // = true;

    [NotNull]
    [Display(Name = "Upcoming episodes on home", Description = "Add a home row with the episodes about to air in the TV libraries")]
    [SettingScope("Home and appearance", Group = "Home screen")]
    public Lockable<bool>? showUpcomingOnHome { get; set; } // = false

    [NotNull]
    [Display(Name = "Show the hero carousel", Description = "Show the large rotating carousel at the top of the home screen")]
    [SettingScope("Home and appearance", Group = "Hero carousel")]
    public Lockable<bool>? showHeroCarousel { get; set; } // = true;

    // string[] rather than an array of a declared enum, following hiddenLibraries. An
    // enum would validate the members, and would also make an administrator's YAML
    // fail to load the day the app adds a section name the plugin does not know yet.
    [NotNull]
    [Display(Name = "Hidden hero sections", Description = "The groups to keep out of the hero carousel")]
    [SettingScope("Home and appearance", Group = "Hero carousel")]
    [Choices(typeof(HomeHeroSections))]
    public Lockable<string[]>? hiddenHomeHeroSections { get; set; } // = [];

    [NotNull]
    [Display(Name = "Hidden hero media types", Description = "The kinds of media to keep out of the hero carousel")]
    [SettingScope("Home and appearance", Group = "Hero carousel")]
    [Choices(typeof(HomeHeroMediaTypes))]
    public Lockable<string[]>? hiddenHomeHeroMediaTypes { get; set; } // = [];

    [NotNull]
    [Display(Name = "Merge Next Up and Continue Watching", Description = "Show both in a single row instead of two")]
    [SettingScope("Home and appearance", Group = "Next up")]
    public Lockable<bool>? mergeNextUpAndContinueWatching { get; set; } // = false;

    [NotNull]
    [Display(Name = "Use episode images in Next Up", Description = "Show the episode's own image rather than the series poster")]
    [SettingScope("Home and appearance", Group = "Next up")]
    public Lockable<bool>? useEpisodeImagesForNextUp { get; set; } // = false;

    [NotNull]
    [Display(Name = "Show the series poster on an episode", Description = "Apple TV and Android TV only. Use the series poster rather than the episode image on an episode page")]
    [SettingScope("Home and appearance", Group = "TV")]
    public Lockable<bool>? showSeriesPosterOnEpisode { get; set; } // = false;

    // Media Controls
    [NotNull]
    [Display(Name = "Forward skip time", Description = "The amount of time in seconds you want to be able to skip forward during playback")]
    [SettingScope("Playback controls", Group = "Skip and seek")]
    [Bounds(0, 60)]
    [Step(5)]
    public Lockable<int>? forwardSkipTime { get; set; } // = 30;
    
    [NotNull]
    [Display(Name = "Rewind skip time", Description = "The amount of time in seconds you want to be able to rewind during playback")]
    [SettingScope("Playback controls", Group = "Skip and seek")]
    [Bounds(0, 60)]
    [Step(5)]
    public Lockable<int>? rewindSkipTime { get; set; } // = 10;

    // Media segment skip preferences
    [NotNull]
    [Display(Name = "Skip intro", Description = "Automatically skip intros during playback: none, ask, or auto")]
    [SettingScope("Media segment skip")]
    public Lockable<SegmentSkipMode>? skipIntro { get; set; } // = ask

    [NotNull]
    [Display(Name = "Skip outro", Description = "Automatically skip outros/credits during playback: none, ask, or auto")]
    [SettingScope("Media segment skip")]
    public Lockable<SegmentSkipMode>? skipOutro { get; set; } // = ask

    [NotNull]
    [Display(Name = "Skip recap", Description = "Automatically skip recaps during playback: none, ask, or auto")]
    [SettingScope("Media segment skip")]
    public Lockable<SegmentSkipMode>? skipRecap { get; set; } // = ask

    [NotNull]
    [Display(Name = "Skip commercial", Description = "Automatically skip commercials during playback: none, ask, or auto")]
    [SettingScope("Media segment skip")]
    public Lockable<SegmentSkipMode>? skipCommercial { get; set; } // = ask

    [NotNull]
    [Display(Name = "Skip preview", Description = "Automatically skip previews during playback: none, ask, or auto")]
    [SettingScope("Media segment skip")]
    public Lockable<SegmentSkipMode>? skipPreview { get; set; } // = ask
    
    // Audio
    [NotNull]
    [Display(Name = "Remember audio selection", Description = "Reuse the audio language of the previously played item")]
    [SettingScope("Audio and subtitles", Group = "Audio")]
    public Lockable<bool>? rememberAudioSelections { get; set; } // = true;

    [NotNull]
    [Display(Name = "Prefer local audio", Description = "Prefer downloaded audio over streaming when it is available")]
    [SettingScope("Music")]
    public Lockable<bool>? preferLocalAudio { get; set; } // = true;

    [NotNull]
    [Display(Name = "Volume normalization", Description = "Plays songs at a matched loudness: off, track or album")]
    [SettingScope("Music")]
    public Lockable<MusicNormalizationMode>? musicNormalizationMode { get; set; } // = off

    [NotNull]
    [Display(Name = "Audio look-ahead caching", Description = "Pre-cache upcoming tracks for gapless music playback")]
    [SettingScope("Music")]
    public Lockable<bool>? audioLookaheadEnabled { get; set; } // = true;

    [NotNull]
    [Display(Name = "Audio look-ahead count", Description = "How many upcoming tracks to pre-cache")]
    [SettingScope("Music")]
    [DependsOn("audioLookaheadEnabled")]
    [Bounds(1, 5)]
    public Lockable<int>? audioLookaheadCount { get; set; } // = 1;

    [NotNull]
    [Display(Name = "Audio max cache size (MB)", Description = "Maximum disk space used for audio look-ahead caching")]
    [SettingScope("Music")]
    [Bounds(100, 2048)]
    public Lockable<int>? audioMaxCacheSizeMB { get; set; } // = 500;

    // Audiobooks, streamyfin/streamyfin#2532: the app's Audiobooks page, after Music, with
    // its two groups. No default: the app keeps its own until an administrator sets one.
    [NotNull]
    [Display(Name = "Skip back", Description = "Seconds the skip back button goes back in a book, from the lock screen and headphones too. The app offers 5, 10, 15, 30, 45 and 60, and takes any other")]
    [SettingScope("Audiobooks", Group = "Playback")]
    [Bounds(5, 60)]
    [Step(5)]
    public Lockable<int>? audiobookSkipBackSeconds { get; set; } // = 15;

    [NotNull]
    [Display(Name = "Skip forward", Description = "Seconds the skip forward button goes ahead in a book, from the lock screen and headphones too. The app offers 5, 10, 15, 30, 45 and 60, and takes any other")]
    [SettingScope("Audiobooks", Group = "Playback")]
    [Bounds(5, 60)]
    [Step(5)]
    public Lockable<int>? audiobookSkipForwardSeconds { get; set; } // = 30;

    [NotNull]
    [Display(Name = "Playback speed", Description = "The speed books play at. The app offers 14 speeds from 0.5 to 3, and takes any other. Locked, the player's speed menu still changes the speed, without keeping it in the settings")]
    [SettingScope("Audiobooks", Group = "Playback")]
    [Bounds(0.5, 3)]
    [Step(0.05)]
    public Lockable<double>? audiobookPlaybackRate { get; set; } // = 1;

    [NotNull]
    [Display(Name = "Rewind on resume", Description = "Go back a few seconds when a book resumes, more the longer the pause was")]
    [SettingScope("Audiobooks", Group = "Playback")]
    public Lockable<bool>? audiobookAutoRewind { get; set; } // = true;

    [NotNull]
    [Display(Name = "Cache the next part", Description = "Fetch the next part of a book in several files ahead, into the audio cache shared with music. Only a part of at most 200 MB and half of the audio cache, and only online")]
    [SettingScope("Audiobooks", Group = "Downloads and cache")]
    public Lockable<bool>? audiobookCacheNextPart { get; set; } // = true;

    // "Keep next episodes downloaded": a user turns it on per series in the app's
    // download sheet. Each such series keeps its own count once on, and the sheet lets a
    // person pick another whatever the lock: the count here is the one it starts with.
    [NotNull]
    [Display(Name = "Episodes to keep", Description = "How many of the next unwatched episodes a series turned on from now on starts with. A series already on keeps its own count, and a person can pick another for a series in its download sheet, locked or not. No released app reads it yet")]
    [SettingScope("Downloads", Group = "Next episodes")]
    [Bounds(3, 10)]
    public Lockable<int>? nextEpisodesDownloadCount { get; set; } // = 3;

    [NotNull]
    [Display(Name = "Download over", Description = "Which connection next episodes may download over. Home network only uses the server's local address set up in the app under Network, never the remote one, and a device with none set up there downloads no next episode. No released app reads it yet")]
    [SettingScope("Downloads", Group = "Next episodes")]
    public Lockable<NextEpisodesNetwork>? nextEpisodesNetwork { get; set; } // = wifi;

    [NotNull]
    [Display(Name = "Delete any watched download", Description = "When a series deletes its watched episodes, also delete the ones downloaded by hand, not only those it downloaded itself. No released app reads it yet")]
    [SettingScope("Downloads", Group = "Next episodes")]
    public Lockable<bool>? nextEpisodesDeleteAnyDownload { get; set; } // = false;
    // No default for either. The app leaves both null and follows what the server or the
    // media offers until the user picks one, so a value here would choose for everyone.
    [NotNull]
    [Display(Name = "Default audio language", Description = "Language to pick automatically when a title offers it")]
    [SettingScope("Audio and subtitles", Group = "Audio")]
    public Lockable<LanguagePreference>? defaultAudioLanguage { get; set; }

    // Subtitles
    [NotNull]
    [Display(Name = "Default subtitle language", Description = "Subtitle language to pick automatically when a title offers it")]
    [SettingScope("Audio and subtitles", Group = "Subtitles")]
    public Lockable<LanguagePreference>? defaultSubtitleLanguage { get; set; }
    [NotNull]
    [Display(Name = "Subtitle playback mode", Description = "When subtitles turn on by themselves during video playback")]
    [SettingScope("Audio and subtitles", Group = "Subtitles")]
    public Lockable<SubtitlePlaybackMode>? subtitleMode { get; set; }

    [NotNull]
    [Display(Name = "Remember subtitle selection", Description = "Reuse the subtitle language of the previously played item")]
    [SettingScope("Audio and subtitles", Group = "Subtitles")]
    public Lockable<bool>? rememberSubtitleSelections { get; set; } // = true;

    [NotNull]
    [Display(Name = "Subtitles when muted", Description = "Turn subtitles on automatically while the sound is off, and turn them back off when it returns")]
    [SettingScope("Audio and subtitles", Group = "Subtitles")]
    public Lockable<bool>? subtitlesOnMute { get; set; } // = true;

    [NotNull]
    [Display(Name = "Allow restarting playback for subtitles when muted", Description = "Some subtitle formats cannot be turned on without the server re-processing the stream, which briefly interrupts playback")]
    [SettingScope("Audio and subtitles", Group = "Subtitles")]
    [DependsOn("subtitlesOnMute")]
    public Lockable<bool>? subtitlesOnMuteAllowRestart { get; set; } // = false;

    [NotNull]
    [Display(Name = "Subtitle scale size", Description = "The subtitle size during video playback, as a percentage: 100 is the app's own size")]
    [SettingScope("Audio and subtitles", Group = "Subtitle appearance")]
    [Bounds(10, 300)]
    [Step(10)]
    public Lockable<int>? subtitleSize { get; set; } // = 80;

    [NotNull]
    [Display(Name = "Subtitle font", Description = "Font family used to render subtitles")]
    [SettingScope("Audio and subtitles", Group = "Subtitle appearance")]
    public Lockable<string>? subtitleFont { get; set; } // = "System";

    [NotNull]
    [Display(Name = "Subtitle colour", Description = "Subtitle text colour, as a hex value such as #FFFFFF")]
    [SettingScope("Audio and subtitles", Group = "Subtitle appearance")]
    public Lockable<string>? subtitleColor { get; set; } // = "#FFFFFF";

    [NotNull]
    [Display(Name = "Subtitle background", Description = "Draw a box behind the subtitles")]
    [SettingScope("Audio and subtitles", Group = "Subtitle appearance")]
    public Lockable<bool>? subtitleBackground { get; set; } // = false;

    [NotNull]
    [Display(Name = "Subtitle background opacity", Description = "How opaque the subtitle background is, from 0 to 100")]
    [SettingScope("Audio and subtitles", Group = "Subtitle appearance")]
    [DependsOn("subtitleBackground")]
    [Bounds(0, 100)]
    [Step(5)]
    public Lockable<int>? subtitleBackgroundOpacity { get; set; } // = 60;

    [NotNull]
    [Display(Name = "Subtitle background padding", Description = "Space between the subtitle text and the edge of its background")]
    [SettingScope("Audio and subtitles", Group = "Subtitle appearance")]
    [Bounds(0, 30)]
    public Lockable<int>? subtitleBackgroundPadding { get; set; } // = 8;

    [NotNull]
    [Display(Name = "Subtitle vertical margin", Description = "Distance between the subtitles and the edge of the video")]
    [SettingScope("Audio and subtitles", Group = "Subtitle appearance")]
    [Bounds(-100, 100)]
    [Step(5)]
    public Lockable<int>? subtitleMarginY { get; set; } // = 25;

    [NotNull]
    [Display(Name = "Subtitle horizontal alignment", Description = "left, center or right")]
    [SettingScope("Audio and subtitles", Group = "Subtitle appearance")]
    public Lockable<SubtitleAlignX>? subtitleAlignX { get; set; } // = center;

    [NotNull]
    [Display(Name = "Subtitle vertical alignment", Description = "top, center or bottom")]
    [SettingScope("Audio and subtitles", Group = "Subtitle appearance")]
    public Lockable<SubtitleAlignY>? subtitleAlignY { get; set; } // = bottom;

    // Other
    [NotNull]
    [Display(Name = "Default video orientation", Description = "Lock orientation during video playback")]
    [SettingScope("Playback controls", Group = "Quality")]
    public Lockable<OrientationLock>? defaultVideoOrientation { get; set; }
    
    // The app's master switch over every player gesture, streamyfin/streamyfin#2440.
    // First in the Gestures group: the form draws a group in declaration order.
    // Off, it stops every gesture whatever its own switch says, and the
    // app keeps their values for when it is turned back on. No default, as for the other
    // keys of the app 0.56: an unlocked one would be written into every refreshing app's settings.
    [NotNull]
    [Display(Name = "Player gestures", Description = "Turn off to stop every swipe, hold, pinch and double tap in the player. Tapping still shows the controls. Read by the app 0.56 and later")]
    [SettingScope("Playback controls", Group = "Gestures")]
    public Lockable<bool>? enablePlayerGestures { get; set; } // = true;

    [NotNull]
    [Display(Name = "Safe area in video controls", Description = "Enable or disable the safe area for video controls")]
    [SettingScope("Playback controls", Group = "Gestures")]
    public Lockable<bool>? safeAreaInControlsEnabled { get; set; } // = true;
    
    [NotNull]
    [Display(Name = "Show custom menu links", Description = "Show custom menu links in Jellyfin's web configuration")]
    [SettingScope("Home and appearance", Group = "App")]
    public Lockable<bool>? showCustomMenuLinks { get; set; } // = false;
    
    [NotNull]
    [Display(Name = "Hidden libraries", Description = "The libraries to hide from users")]
    [SettingScope("Home and appearance", Group = "App")]
    [Libraries]
    public Lockable<string[]>? hiddenLibraries { get; set; } // = [];

    // One library, streamyfin/streamyfin#2890: the phone's tab bar has room for no more. The app
    // keeps the library's name and type as well and finds them by this id, so the id is all that
    // is sent. No default, as for the other keys of the app 0.56.
    [NotNull]
    [Display(Name = "Library in the tab bar", Description = "Gives one library, such as music or audiobooks, a tab of its own on phones. Someone without access to the library gets no tab. Read by the app 0.56 and later")]
    [SettingScope("Home and appearance", Group = "App")]
    [Libraries]
    public Lockable<string>? tabBarLibrary { get; set; } // = null;

    [NotNull]
    [Display(Name = "Disable haptic feedback")]
    [SettingScope("Playback controls", Group = "Gestures")]
    public Lockable<bool>? disableHapticFeedback { get; set; } // = false;

    [NotNull]
    [Display(Name = "Default playback quality")]
    [SettingScope("Playback controls", Group = "Quality")]
    public Lockable<Bitrate?>? defaultBitrate { get; set; } // = null: the app's default, Auto;

    // Only Max reads it, streamyfin/streamyfin#2744. No default, as for the other keys of the
    // app 0.56.
    [NotNull]
    [Display(Name = "Never transcode at Max", Description = "Max only. Plays the original file, whatever the device supports: nothing falls back to a transcode, so some files may not play. Auto, the other qualities, live TV, casting and downloads do not change. Read by the app 0.56 and later")]
    [SettingScope("Playback controls", Group = "Quality")]
    public Lockable<bool>? neverTranscodeAtMax { get; set; } // = false;

    // The four rows the app puts under the default quality, which only Auto reads. The app
    // offers a few values of each and takes any other one, so the bounds are wider than its
    // list and stop where a value stops making sense. No default, as for the other keys of the
    // app 0.56: the app keeps its own until an administrator sets one.
    [NotNull]
    [Display(Name = "Share of the measured speed", Description = "Auto only. How much of the speed Auto measures to the server a stream may take, from 0.1 to 1. The app offers 0.5 to 0.9. Read by the app 0.56 and later")]
    [SettingScope("Playback controls", Group = "Quality")]
    [Bounds(0.1, 1)]
    [Step(0.05)]
    public Lockable<double>? autoBitrateRatio { get; set; } // = 0.7;

    [NotNull]
    [Display(Name = "Measure again after", Description = "Auto only. How long a measure is used before Auto measures again, in minutes. The app offers 15, 30, 60, 240 and 1440. Read by the app 0.56 and later")]
    [SettingScope("Playback controls", Group = "Quality")]
    [Bounds(5, 1440)]
    [Step(5)]
    public Lockable<int>? autoBitrateTtlMinutes { get; set; } // = 60;

    [NotNull]
    [Display(Name = "Minimum in the server's network", Description = "Auto only. The least a stream gets when the device is on the server's network, in bits per second: 140000000 is 140 Mb/s, 0 is none. A short measure ends before a local network is up to speed. Read by the app 0.56 and later")]
    [SettingScope("Playback controls", Group = "Quality")]
    [Bounds(0, 2_000_000_000)]
    [Step(1_000_000)]
    public Lockable<int>? autoBitrateInNetworkMin { get; set; } // = 140000000;

    [NotNull]
    [Display(Name = "Adapt during playback", Description = "Auto only. Steps the quality down when a stream stalls, and back up once the connection allows. Read by the app 0.56 and later")]
    [SettingScope("Playback controls", Group = "Quality")]
    public Lockable<bool>? autoBitrateAdapt { get; set; } // = true;

    // The app applies it only when locked (streamyfin#2580): unlocked, it would be written over
    // the receivers this device met and their own qualities, so the app ignores it. No default.
    [NotNull]
    [Display(Name = "Chromecast quality", Description = "The quality every device casts to a Chromecast at, by its key: Auto, Max, or a cap such as 8 Mb/s. Applies only when locked: locked, it sets aside each device's own choices, per receiver included, until it is unlocked; unlocked, the app ignores it. Read by the app 0.56 and later")]
    [SettingScope("Playback controls", Group = "Quality")]
    [LockedOnly]
    public Lockable<RemotePlaybackQuality>? remotePlaybackQuality { get; set; }

    [NotNull]
    [Display(Name = "Max auto play episode count", Description = "For the app before 0.56: how many episodes play one after another on their own, up to 7, and 0 or -1 for no limit. Auto play next episode is what turns auto play off. The app 0.56 reads this as the first still watching preset that allows at least as many episodes, 0 or -1 as Disabled, and a lock on this wins over a still watching preset left unlocked")]
    [SettingScope("Playback controls", Group = "Autoplay and resume")]
    [Bounds(-1, 7)]
    public Lockable<int>? maxAutoPlayEpisodeCount { get; set; } // = 3

    [NotNull]
    [Display(Name = "Ask \"Are you still watching?\"", Description = "Before the next episode plays on its own, ask whether someone is still watching. Once a session has lasted the preset's minutes, the app asks after its number of episodes in a row, or after as many minutes without a touch: short 60 minutes and 2 episodes, default 90 and 3, long 150 and 5, very long 240 and 8. Read by the app 0.56 and later, where it replaces the max auto play episode count; a lock on that count wins over this one left unlocked")]
    [SettingScope("Playback controls", Group = "Autoplay and resume")]
    [DependsOn("autoPlayNextEpisode")]
    public Lockable<StillWatchingPreset>? stillWatchingPreset { get; set; } // = default

    [NotNull]
    [Display(Name = "Don't wait for this device in SyncPlay", Description = "On, a device turns on Don't wait for this device each time it joins a SyncPlay group, so the group starts and resumes without waiting for it. People can still change it in the player, so a lock only decides how each join starts. On for everyone, no device is waited for")]
    [SettingScope("Home and appearance", Group = "SyncPlay")]
    public Lockable<bool>? syncPlayIgnoreWait { get; set; } // = false

    [NotNull]
    [Display(Name = "Auto play next episode", Description = "Automatically start the next episode when one finishes")]
    [SettingScope("Playback controls", Group = "Autoplay and resume")]
    public Lockable<bool>? autoPlayNextEpisode { get; set; } // = true

    [NotNull]
    [Display(Name = "Default playback speed", Description = "The default video playback speed multiplier")]
    [SettingScope("Playback controls", Group = "Quality")]
    [Bounds(0.25, 3)]
    [Step(0.25)]
    public Lockable<double>? defaultPlaybackSpeed { get; set; } // = 1.0

    // Swipe controls

    [NotNull]
    [Display(Name = "Horizontal swipe to skip")]
    [SettingScope("Playback controls", Group = "Skip and seek")]
    public Lockable<bool>? enableHorizontalSwipeSkip { get; set; } // = true 
    
     [NotNull]
    [Display(Name = "Left side brightness control")]
    [SettingScope("Playback controls", Group = "Gestures")]
    public Lockable<bool>? enableLeftSideBrightnessSwipe { get; set; } // = true

    [NotNull]
    [Display(Name = "Right side volume control")]
    [SettingScope("Playback controls", Group = "Gestures")]
    public Lockable<bool>? enableRightSideVolumeSwipe { get; set; } // = true

    [NotNull]
    [Display(Name = "Hide volume slider", Description = "Hide the volume slider in the video controls")]
    [SettingScope("Playback controls", Group = "Gestures")]
    public Lockable<bool>? hideVolumeSlider { get; set; } // = false

    [NotNull]
    [Display(Name = "Hide brightness slider", Description = "Hide the brightness slider in the video controls")]
    [SettingScope("Playback controls", Group = "Gestures")]
    public Lockable<bool>? hideBrightnessSlider { get; set; } // = false

    [NotNull]
    [Display(Name = "Double tap to seek")]
    [SettingScope("Playback controls", Group = "Skip and seek")]
    public Lockable<bool>? enableDoubleTapToSeek { get; set; } // = false;

    [NotNull]
    [Display(Name = "Hold to speed up")]
    [SettingScope("Playback controls", Group = "Gestures")]
    public Lockable<bool>? enableHoldToSpeed { get; set; } // = true;

    [NotNull]
    [Display(Name = "Hold to speed rate", Description = "Playback speed multiplier while the screen is held")]
    [SettingScope("Playback controls", Group = "Gestures")]
    [DependsOn("enableHoldToSpeed")]
    [Bounds(0.25, 3)]
    [Step(0.25)]
    public Lockable<double>? holdToSpeedRate { get; set; } // = 2.0;

    [NotNull]
    [Display(Name = "Pinch to zoom")]
    [SettingScope("Playback controls", Group = "Gestures")]
    public Lockable<bool>? enablePinchToZoom { get; set; } // = true;

    [NotNull]
    [Display(Name = "Ask before resuming", Description = "Ask whether to resume or start over instead of resuming straight away")]
    [SettingScope("Playback controls", Group = "Autoplay and resume")]
    public Lockable<bool>? showResumeDialog { get; set; } // = false;

    [NotNull]
    [Display(Name = "Play the default audio track", Description = "Play the track the server marks as default rather than the last one chosen")]
    [SettingScope("Audio and subtitles", Group = "Audio")]
    public Lockable<bool>? playDefaultAudioTrack { get; set; } // = true;

    [NotNull]
    [Display(Name = "Audio transcoding mode", Description = "How surround audio is handled: auto, stereo, 5.1 or passthrough")]
    [SettingScope("Audio and subtitles", Group = "Audio")]
    public Lockable<AudioTranscodeMode>? audioTranscodeMode { get; set; } // = auto;

    // region Plugins
    /// <summary>
    /// Gets or sets Seerr as one block, which is the shape the app is moving to. Read on
    /// the way in and written on the way out; the three keys below stay where the value
    /// lives. See <see cref="IntegrationBlocks"/>.
    /// </summary>
    [NotASetting]
    public SeerrSettings? seerr { get; set; }

    // Seerr, which the keys still spell jellyseerr: every copy of the app in the field
    // reads that name, so it stays the one the plugin writes. [AlsoKnownAs] is what lets
    // an administrator type the current name, which is issue #95.
    [NotNull]
    [Display(Name = "Seerr server URL", Description = "Enter the URL for your Seerr server, the project formerly called Jellyseerr. **Jellyfin authentication is required**")]
    [SettingScope("Plugins", Group = "Seerr")]
    [AlsoKnownAs("seerrServerUrl")]
    [Probe(IntegrationKind.Seerr)]
    public Lockable<string>? jellyseerrServerUrl { get; set; }

    [NotNull]
    [Display(Name = "Seerr API key", Description = "Seerr admin API key (Seerr Settings > General). Lets Streamyfin sign each user in to Seerr without a password. **Warning: every authenticated Jellyfin user on this server can read this key and it grants full admin access to the Seerr API. Only set it if you trust all of your users.** Requires a Seerr version with the /user/jellyfin/{id} route.")]
    [Secret]
    [SettingScope("Plugins", Group = "Seerr")]
    [AlsoKnownAs("seerrApiKey")]
    public Lockable<string>? jellyseerrApiKey { get; set; }

    // Marlin Search
    [NotNull]
    [Display(Name = "Default search engine", Description = "Which search the app uses. Streamystats and Marlin each need their server URL below; without it the app is given Jellyfin search rather than one that cannot answer")]
    [SettingScope("Plugins", Group = "Marlin search")]
    public Lockable<SearchEngine>? searchEngine { get; set; } // = SearchEngine.Jellyfin;
    
    [NotNull]
    [Display(Name = "Marlin server URL", Description = "Enter the URL for your Marlin server. Setting it does not change the search engine on its own: the setting above decides")]
    [SettingScope("Plugins", Group = "Marlin search")]
    [Probe(IntegrationKind.Marlin)]
    public Lockable<string>? marlinServerUrl { get; set; }

    // Streamystats
    [NotNull]
    [Display(Name = "Streamystats server URL", Description = "Enter the URL for your Streamystats server. Setting it does not change the search engine on its own: the setting above decides")]
    [SettingScope("Plugins", Group = "Streamystats")]
    [Probe(IntegrationKind.Streamystats)]
    public Lockable<string>? streamyStatsServerUrl { get; set; }
    
    [NotNull]
    [Display(Name = "Streamystats movie recommendations", Description = "Allow Streamystats to provide movie recommendations using your watch history")]
    [SettingScope("Plugins", Group = "Streamystats")]
    public Lockable<bool>? streamyStatsMovieRecommendations { get; set; }
    
    [NotNull]
    [Display(Name = "Streamystats series recommendations", Description = "Allow Streamystats to provide series recommendations using your watch history")]
    [SettingScope("Plugins", Group = "Streamystats")]
    public Lockable<bool>? streamyStatsSeriesRecommendations { get; set; }
    
    [NotNull]
    [Display(Name = "Streamystats promoted watchlists", Description = "Allow Streamystats to promote watchlists using your watch history")]
    [SettingScope("Plugins", Group = "Streamystats")]
    public Lockable<bool>? streamyStatsPromotedWatchlists { get; set; }

    [NotNull]
    [Display(Name = "Hide watchlists tab", Description = "Hide the Streamystats watchlists tab in the app")]
    [SettingScope("Plugins", Group = "Streamystats")]
    public Lockable<bool>? hideWatchlistsTab { get; set; }

    // KefinTweaks
    [NotNull]
    [Display(Name = "KefinTweaks watchlist integration", Description = "Enable the KefinTweaks watchlist integration")]
    [SettingScope("Plugins", Group = "KefinTweaks")]
    public Lockable<bool>? useKefinTweaks { get; set; }

    [NotNull]
    [Display(Name = "Awards from Wikidata", Description = "Show awards fetched from Wikidata on a title's page")]
    [SettingScope("Plugins", Group = "KefinTweaks")]
    public Lockable<bool>? wikidataAwardsEnabled { get; set; } // = true;

    [NotNull]
    [Display(Name = "OpenSubtitles", Description = "Allow searching OpenSubtitles for subtitles during playback")]
    [SettingScope("Plugins", Group = "OpenSubtitles")]
    public Lockable<bool>? openSubtitlesEnabled { get; set; } // = true;

    [NotNull]
    [Display(Name = "Sign in to Seerr automatically", Description = "Sign the user in to Seerr without asking, when the server allows it")]
    [SettingScope("Plugins", Group = "Seerr")]
    [AlsoKnownAs("autoLoginSeerr")]
    public Lockable<bool>? autoLoginJellyseerr { get; set; } // = true;

    // No default. The app leaves this undefined and follows the device language until
    // the user picks one, so shipping a value would impose a language on everyone who
    // never chose.
    [NotNull]
    [Display(Name = "App language", Description = "The language the app's text is shown in. Device language follows the language each device is set to")]
    [SettingScope("Home and appearance", Group = "App")]
    [Choices(typeof(AppLanguages))]
    public Lockable<string>? preferedLanguage { get; set; }

    [NotNull]
    [Display(Name = "Download live activity", Description = "Show download progress on the lock screen")]
    [SettingScope("Home and appearance", Group = "App")]
    public Lockable<bool>? showDownloadLiveActivity { get; set; } // = true;

    [NotNull]
    [Display(Name = "HEVC for Chromecast", Description = "For the app before 0.56: offer HEVC to a Chromecast, which only some models decode. The app 0.56 casts through Jellyfin's own receiver, which works out what each Chromecast can play, and no longer reads this")]
    [SettingScope("Playback controls", Group = "Quality")]
    public Lockable<bool>? enableH265ForChromecast { get; set; } // = false;

    // A string rather than a declared enum, as hiddenHomeHeroSections is: an enum would make
    // an administrator's YAML fail to load the day the app adds a channel the plugin does
    // not know yet. No default: the app follows the receiver its build names until the
    // user, or a lock here, picks one.
    [NotNull]
    [Display(Name = "Cast receiver", Description = "The Streamyfin receiver a cast launches. Beta gets every change first and can break. Left empty, each device follows the receiver its app version names")]
    [SettingScope("Playback controls", Group = "Cast")]
    [Choices(typeof(CastReceiverChannels))]
    public Lockable<string>? castReceiverChannel { get; set; }

    // The five mpv settings describe what a device can do rather than
    // what a user prefers. An administrator running a homogeneous fleet has a real
    // reason to fix them; one who locks a value chosen for a phone also applies it to a
    // TV box with less memory to spare.
    [NotNull]
    [Display(Name = "mpv cache", Description = "Whether mpv caches ahead: auto, yes or no")]
    [SettingScope("Playback controls", Group = "mpv")]
    public Lockable<MpvCacheMode>? mpvCacheEnabled { get; set; } // = auto;

    [NotNull]
    [Display(Name = "mpv cache seconds", Description = "How many seconds mpv caches ahead")]
    [SettingScope("Playback controls", Group = "mpv")]
    [Bounds(5, 120)]
    [Step(5)]
    public Lockable<int>? mpvCacheSeconds { get; set; } // = 10;

    // No default on purpose: the app's own default is not one number. It is 150 MB on a
    // phone and 75 MB on Android TV, which has less memory to spare. Shipping either
    // number would push it to both and flatten a distinction the app makes deliberately.
    [NotNull]
    [Display(Name = "mpv demuxer buffer (MB)", Description = "Read-ahead buffer size. The app defaults to 150 MB on a phone and 75 MB on Android TV, so one number here applies to both")]
    [SettingScope("Playback controls", Group = "mpv")]
    [Bounds(50, 500)]
    [Step(25)]
    public Lockable<int>? mpvDemuxerMaxBytes { get; set; }

    // No default, same reason: 50 MB on a phone, 30 MB on Android TV.
    [NotNull]
    [Display(Name = "mpv back buffer (MB)", Description = "How much already-played data mpv keeps. The app defaults to 50 MB on a phone and 30 MB on Android TV")]
    [SettingScope("Playback controls", Group = "mpv")]
    [Bounds(25, 200)]
    [Step(25)]
    public Lockable<int>? mpvDemuxerMaxBackBytes { get; set; }

    [NotNull]
    [Display(Name = "mpv video output driver", Description = "gpu-next or gpu. gpu is the fallback for devices where gpu-next misbehaves")]
    [SettingScope("Playback controls", Group = "mpv")]
    public Lockable<MpvVoDriver>? mpvVoDriver { get; set; } // = gpu-next;

    [NotNull]
    [Display(Name = "Crash reporting", Description = "Whether the app sends crash reports. Turning it off for everyone is a reasonable policy; turning it on takes a consent decision away from the user")]
    [SettingScope("Plugins", Group = "Diagnostics")]
    public Lockable<bool>? sentryEnabled { get; set; } // = true;

    [NotNull]
    [Display(Name = "OpenSubtitles API key", Description = "An OpenSubtitles key for every user on this server. Setting it overwrites the key a user entered themselves, which may be one they pay for")]
    [Secret]
    [SettingScope("Plugins", Group = "OpenSubtitles")]
    public Lockable<string>? openSubtitlesApiKey { get; set; }
    // endregion Plugins
    
    // Misc.
    [NotNull]
    [Display(Name = "Library options", Description = "How the app's library tab shows its items")]
    [SettingScope("Advanced")]
    public Lockable<LibraryOptions>? libraryOptions { get; set; }

    // TV
    [NotNull]
    [Display(Name = "TV typography scale", Description = "Text size on the TV app: small, default, large or extraLarge")]
    [SettingScope("Home and appearance", Group = "TV")]
    public Lockable<TVTypographyScale>? tvTypographyScale { get; set; } // = default;

    [NotNull]
    [Display(Name = "TV theme music", Description = "Apple TV and Android TV only. Play a series theme music while browsing it")]
    [SettingScope("Home and appearance", Group = "TV")]
    public Lockable<bool>? tvThemeMusicEnabled { get; set; } // = true;

    [NotNull]
    [Display(Name = "Hide the remote session button")]
    [SettingScope("Home and appearance", Group = "App")]
    public Lockable<bool>? hideRemoteSessionButton { get; set; } // = false;

    [NotNull]
    [Display(Name = "Inactivity timeout", Description = "Sign out of the TV app after this long with no activity")]
    [SettingScope("Security")]
    public Lockable<InactivityTimeout>? inactivityTimeout { get; set; } // = Disabled;

    // The app has two axes now: the engine, MPV everywhere and ExoPlayer on Android TV, and
    // the controls, native or the previous ones. Its videoPlayer key picks among both for
    // every platform at once, so a value set for one platform moved the others: ExoPlayer,
    // which Android TV needs for HDR, sent every iPhone back to the previous controls. The
    // plugin no longer declares it, and keeps the two switches that each name one platform.
    [NotNull]
    [Display(
        Name = "Native player on Apple TV",
        Description = "Apple TV on tvOS 26 or newer. On by default: Apple TV plays with the native controls. "
                      + "Turn it off for the previous player.")]
    [SettingScope("Playback controls", Group = "Video player")]
    public Lockable<bool>? nativeVideoPlayerTV { get; set; } // = true;

    [NotNull]
    [Display(
        Name = "Native player on Android TV",
        Description = "Android TV only. Off by default: turn it on for the native controls. Playback keeps "
                      + "the engine each device is set to, MPV or ExoPlayer.")]
    [SettingScope("Playback controls", Group = "Video player")]
    public Lockable<bool>? nativeVideoPlayerAndroidTV { get; set; } // = false;

    // The app reads it only on Android TV with the native player, which three settings and
    // the platform decide together, so no single toggle can be named for [DependsOn]. No
    // default, like the four Auto rows.
    [NotNull]
    [Display(
        Name = "Match display refresh rate",
        Description = "Android TV only, with the native player. Switches the display to the video's frame rate. Off by default: "
                      + "most screens go black for a moment when the rate changes. Read by the app 0.56 and later")]
    [SettingScope("Playback controls", Group = "Video player")]
    public Lockable<bool>? matchRefreshRate { get; set; } // = false;

    [NotNull]
    [Display(Name = "Confirm before stopping playback", Description = "Apple TV and Android TV only. Ask \"Stop playback?\" before Back leaves the player, rather than stopping straight away. Read by the app 0.56 and later; the apps before it always ask")]
    [SettingScope("Playback controls", Group = "Video player")]
    public Lockable<bool>? confirmBeforeStoppingPlayback { get; set; } // = false

}

// Kept out of the schema's inheritance flattening. Flattened, a Dictionary subclass
// becomes a closed object with no properties instead of a map of values, and the Yaml
// editor refused every key of a custom section's query and headers.
[JsonSchemaFlatten(false)]
[XmlRoot("dictionary")]
public class SerializableDictionary<TKey, TValue>
       : Dictionary<TKey, TValue>, IXmlSerializable
  where TKey : notnull
{
  #region IXmlSerializable Members
  public System.Xml.Schema.XmlSchema? GetSchema()
  {
    return null;
  }

  public void ReadXml(System.Xml.XmlReader reader)
  {
    XmlSerializer keySerializer = new XmlSerializer(typeof(TKey));
    XmlSerializer valueSerializer = new XmlSerializer(typeof(TValue));

    bool wasEmpty = reader.IsEmptyElement;
    reader.Read();

    if (wasEmpty)
      return;

    while (reader.NodeType != System.Xml.XmlNodeType.EndElement)
    {
      reader.ReadStartElement("item");

      reader.ReadStartElement("key");
      var key = (TKey?)keySerializer.Deserialize(reader);
      reader.ReadEndElement();

      reader.ReadStartElement("value");
      var value = (TValue?)valueSerializer.Deserialize(reader);
      reader.ReadEndElement();

      // A pair the serializer could not read is skipped rather than added as a
      // null key, which Dictionary rejects at runtime anyway.
      if (key is not null && value is not null)
      {
        Add(key, value);
      }

      reader.ReadEndElement();
      reader.MoveToContent();
    }
    reader.ReadEndElement();
  }

  public void WriteXml(System.Xml.XmlWriter writer)
  {
    XmlSerializer keySerializer = new XmlSerializer(typeof(TKey));
    XmlSerializer valueSerializer = new XmlSerializer(typeof(TValue));

    foreach (TKey key in this.Keys)
    {
      writer.WriteStartElement("item");

      writer.WriteStartElement("key");
      keySerializer.Serialize(writer, key);
      writer.WriteEndElement();

      writer.WriteStartElement("value");
      TValue value = this[key];
      valueSerializer.Serialize(writer, value);
      writer.WriteEndElement();

      writer.WriteEndElement();
    }
  }
  #endregion
}
