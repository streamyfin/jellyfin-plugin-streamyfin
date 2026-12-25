#pragma warning disable CA1008

using System.ComponentModel.DataAnnotations;
using System.Runtime.Serialization;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json;

// Aliased rather than imported whole: System.Text.Json.Serialization also declares a
// JsonConverter attribute, and every enum below already carries Newtonsoft's.
using JsonStringEnumMemberName = System.Text.Json.Serialization.JsonStringEnumMemberNameAttribute;

namespace Jellyfin.Plugin.Streamyfin.Configuration;


[JsonConverter(typeof(StringEnumConverter))]
public enum SearchEngine
{
    Marlin,
    Jellyfin,
    Streamystats
};

[JsonConverter(typeof(StringEnumConverter))]
public enum OrientationLock {
    /**
     * The default orientation. On iOS, this will allow all orientations except `Orientation.PORTRAIT_DOWN`.
     * On Android, this lets the system decide the best orientation.
     */
    [Display(Name = "Follow device orientation")]
    Default = 0,
    /**
     * Right-side up portrait only.
     */
    PortraitUp = 3,
    /**
     * Both landscape directions, letting the device rotate between them.
     */
    // The app's own orientation picker calls this "Landscape auto", and Default "Follow
    // device orientation". Derived from the names, the two screens would name the same
    // choices differently; the other members derive as the app labels them.
    [Display(Name = "Landscape auto")]
    Landscape = 5,
    /**
     * Left landscape only.
     */
    LandscapeLeft = 6,
    /**
     * Right landscape only.
     */
    LandscapeRight = 7,
}

[JsonConverter(typeof(StringEnumConverter))]
public enum DisplayType
{
    [Display(Name = "Row")]
    row,
    [Display(Name = "List")]
    list
};

[JsonConverter(typeof(StringEnumConverter))]
public enum CardStyle
{
    compact,
    detailed
};

[JsonConverter(typeof(StringEnumConverter))]
public enum ImageStyle
{
    [Display(Name = "Poster")]
    poster,
    [Display(Name = "Cover")]
    cover
};

// Labelled and ordered as the app's quality picker, BITRATES in constants/Playback.ts: Max,
// then the fastest first. The values are what travels, except Max, which the app reads by its
// key. No value at all leaves the app its own default, Auto, which measures the connection.
// Max is stored as the largest number: a build rolled back to sends it as a number, which the
// app takes as a cap no stream reaches. 0 would be a cap of 0, which Jellyfin's transcoding
// raises to 64 kb/s.
public enum Bitrate
{
    [Display(Name = "Max")]
    Max = int.MaxValue,
    [Display(Name = "120 Mb/s")]
    _120MB = 120000000,
    [Display(Name = "80 Mb/s")]
    _80MB = 80000000,
    [Display(Name = "40 Mb/s")]
    _40MB = 40000000,
    [Display(Name = "20 Mb/s")]
    _20MB = 20000000,
    [Display(Name = "8 Mb/s")]
    _8MB = 8000000,
    [Display(Name = "4 Mb/s")]
    _4MB = 4000000,
    [Display(Name = "2 Mb/s")]
    _2MB = 2000000,
    [Display(Name = "1 Mb/s")]
    _1MB = 1000000,
    [Display(Name = "500 Kb/s")]
    _500KB = 500000,
    [Display(Name = "250 Kb/s")]
    _250KB = 250000,
};

// The quality a cast plays at, stored by the app as the key of its PLAYBACK_BITRATES: Auto,
// which measures the link to the server, then the caps, Max being none. Keys, not bitrates: the
// numbers are only there so that one typed in the Yaml is its bitrate, or refused, and never a
// place in this list, where 4 was 2 Mb/s.
[JsonConverter(typeof(StringEnumConverter))]
public enum RemoteQuality
{
    [EnumMember(Value = "Auto")]
    [JsonStringEnumMemberName("Auto")]
    [Display(Name = "Auto")]
    Auto = int.MinValue,

    [EnumMember(Value = "Max")]
    [JsonStringEnumMemberName("Max")]
    [Display(Name = "Max")]
    Max = int.MaxValue,

    [EnumMember(Value = "120 Mb/s")]
    [JsonStringEnumMemberName("120 Mb/s")]
    [Display(Name = "120 Mb/s")]
    _120MB = 120000000,

    [EnumMember(Value = "80 Mb/s")]
    [JsonStringEnumMemberName("80 Mb/s")]
    [Display(Name = "80 Mb/s")]
    _80MB = 80000000,

    [EnumMember(Value = "40 Mb/s")]
    [JsonStringEnumMemberName("40 Mb/s")]
    [Display(Name = "40 Mb/s")]
    _40MB = 40000000,

    [EnumMember(Value = "20 Mb/s")]
    [JsonStringEnumMemberName("20 Mb/s")]
    [Display(Name = "20 Mb/s")]
    _20MB = 20000000,

    [EnumMember(Value = "8 Mb/s")]
    [JsonStringEnumMemberName("8 Mb/s")]
    [Display(Name = "8 Mb/s")]
    _8MB = 8000000,

    [EnumMember(Value = "4 Mb/s")]
    [JsonStringEnumMemberName("4 Mb/s")]
    [Display(Name = "4 Mb/s")]
    _4MB = 4000000,

    [EnumMember(Value = "2 Mb/s")]
    [JsonStringEnumMemberName("2 Mb/s")]
    [Display(Name = "2 Mb/s")]
    _2MB = 2000000,

    [EnumMember(Value = "1 Mb/s")]
    [JsonStringEnumMemberName("1 Mb/s")]
    [Display(Name = "1 Mb/s")]
    _1MB = 1000000,

    [EnumMember(Value = "500 Kb/s")]
    [JsonStringEnumMemberName("500 Kb/s")]
    [Display(Name = "500 Kb/s")]
    _500KB = 500000,

    [EnumMember(Value = "250 Kb/s")]
    [JsonStringEnumMemberName("250 Kb/s")]
    [Display(Name = "250 Kb/s")]
    _250KB = 250000,
};

// These enums were removed from Jellyfin.Data.Enums in Jellyfin 10.11
// Kept here for backward compatibility
[JsonConverter(typeof(StringEnumConverter))]
// Declared in the order the app's subtitle mode picker lists them, SubtitleToggles.tsx,
// which is the dropdown's order. The numbers are what storage keeps.
public enum SubtitlePlaybackMode
{
    Default = 0,
    Smart = 4,
    OnlyForced = 2,
    Always = 1,
    None = 3
}

[JsonConverter(typeof(StringEnumConverter))]
public enum SortOrder
{
    Ascending = 0,
    Descending = 1
}

[JsonConverter(typeof(StringEnumConverter))]
// Labelled and ordered as the app's segment skip page, SEGMENT_SKIP_OPTIONS: Skip, Ask
// to skip, None. The numbers are what storage keeps.
public enum SegmentSkipMode
{
    [Display(Name = "Skip")]
    auto = 2,
    [Display(Name = "Ask to skip")]
    ask = 1,
    [Display(Name = "None")]
    none = 0
}

// Two attributes per member and not one. EnumMember is what Newtonsoft's
// StringEnumConverter reads, for the YAML and the generated JSON schema.
// JsonStringEnumMemberName is what System.Text.Json reads, for what the app
// receives. A member carrying only one of the two is written differently by the
// two paths, and the difference is invisible until a device gets the wrong string.

[JsonConverter(typeof(StringEnumConverter))]
public enum AudioTranscodeMode
{
    [EnumMember(Value = "auto")]
    [JsonStringEnumMemberName("auto")]
    Auto,

    [EnumMember(Value = "stereo")]
    [JsonStringEnumMemberName("stereo")]
    ForceStereo,

    // "5.1" is not a C# identifier, so the member name and the wire value differ.
    [EnumMember(Value = "5.1")]
    [JsonStringEnumMemberName("5.1")]
    [Display(Name = "Allow 5.1")]
    Allow51,

    [EnumMember(Value = "passthrough")]
    [JsonStringEnumMemberName("passthrough")]
    [Display(Name = "Passthrough")]
    AllowAll
};

[JsonConverter(typeof(StringEnumConverter))]
public enum MpvCacheMode
{
    [EnumMember(Value = "auto")]
    [JsonStringEnumMemberName("auto")]
    Auto,

    [EnumMember(Value = "yes")]
    [JsonStringEnumMemberName("yes")]
    [Display(Name = "Enabled")]
    Yes,

    [EnumMember(Value = "no")]
    [JsonStringEnumMemberName("no")]
    [Display(Name = "Disabled")]
    No
};

[JsonConverter(typeof(StringEnumConverter))]
public enum MpvVoDriver
{
    // "gpu-next" is not a C# identifier.
    [EnumMember(Value = "gpu-next")]
    [JsonStringEnumMemberName("gpu-next")]
    [Display(Name = "gpu-next (Recommended)")]
    GpuNext,

    [EnumMember(Value = "gpu")]
    [JsonStringEnumMemberName("gpu")]
    [Display(Name = "gpu")]
    Gpu
};

// How an Android phone hands decoded frames to the screen.
[JsonConverter(typeof(StringEnumConverter))]
public enum MpvHwdecMode
{
    [EnumMember(Value = "auto")]
    [JsonStringEnumMemberName("auto")]
    [Display(Name = "Automatic")]
    Auto,

    [EnumMember(Value = "copy")]
    [JsonStringEnumMemberName("copy")]
    [Display(Name = "Copy")]
    Copy,

    [EnumMember(Value = "direct")]
    [JsonStringEnumMemberName("direct")]
    [Display(Name = "Direct")]
    Direct
};

[JsonConverter(typeof(StringEnumConverter))]
public enum TVTypographyScale
{
    [EnumMember(Value = "small")]
    [JsonStringEnumMemberName("small")]
    Small,

    // "default" is a C# keyword, so the member is Default and the wire value is not.
    [EnumMember(Value = "default")]
    [JsonStringEnumMemberName("default")]
    Default,

    [EnumMember(Value = "large")]
    [JsonStringEnumMemberName("large")]
    Large,

    [EnumMember(Value = "extraLarge")]
    [JsonStringEnumMemberName("extraLarge")]
    ExtraLarge
};

/// <summary>
/// How the app evens out the loudness of music, as its <c>MUSIC_NORMALIZATION_MODES</c>
/// names the choices.
/// </summary>
[JsonConverter(typeof(StringEnumConverter))]
public enum MusicNormalizationMode
{
    [EnumMember(Value = "off")]
    [JsonStringEnumMemberName("off")]
    Off,

    [EnumMember(Value = "track")]
    [JsonStringEnumMemberName("track")]
    Track,

    [EnumMember(Value = "album")]
    [JsonStringEnumMemberName("album")]
    Album
};

/// <summary>
/// When the app asks whether someone is still watching, as its <c>StillWatchingPreset</c>
/// names the choices. The thresholds are jellyfin-web 12's.
/// </summary>
[JsonConverter(typeof(StringEnumConverter))]
public enum StillWatchingPreset
{
    [EnumMember(Value = "disabled")]
    [JsonStringEnumMemberName("disabled")]
    Disabled,

    [EnumMember(Value = "short")]
    [JsonStringEnumMemberName("short")]
    Short,

    [EnumMember(Value = "default")]
    [JsonStringEnumMemberName("default")]
    Default,

    [EnumMember(Value = "long")]
    [JsonStringEnumMemberName("long")]
    Long,

    [EnumMember(Value = "veryLong")]
    [JsonStringEnumMemberName("veryLong")]
    VeryLong
};

[JsonConverter(typeof(StringEnumConverter))]
public enum DownloadQuality
{
    [EnumMember(Value = "original")]
    [JsonStringEnumMemberName("original")]
    Original,

    [EnumMember(Value = "high")]
    [JsonStringEnumMemberName("high")]
    High,

    [EnumMember(Value = "low")]
    [JsonStringEnumMemberName("low")]
    Low
};

[JsonConverter(typeof(StringEnumConverter))]
public enum SubtitleAlignX
{
    [EnumMember(Value = "left")]
    [JsonStringEnumMemberName("left")]
    Left,

    [EnumMember(Value = "center")]
    [JsonStringEnumMemberName("center")]
    Center,

    [EnumMember(Value = "right")]
    [JsonStringEnumMemberName("right")]
    Right
};

[JsonConverter(typeof(StringEnumConverter))]
public enum SubtitleAlignY
{
    [EnumMember(Value = "top")]
    [JsonStringEnumMemberName("top")]
    Top,

    [EnumMember(Value = "center")]
    [JsonStringEnumMemberName("center")]
    Center,

    [EnumMember(Value = "bottom")]
    [JsonStringEnumMemberName("bottom")]
    Bottom
};

/// <summary>
/// How long the TV app waits before signing out, in milliseconds.
/// </summary>
public enum InactivityTimeout
{
    Disabled = 0,
    [Display(Name = "1 minute")]
    OneMinute = 60000,
    [Display(Name = "5 minutes")]
    FiveMinutes = 300000,
    [Display(Name = "15 minutes")]
    FifteenMinutes = 900000,
    [Display(Name = "30 minutes")]
    ThirtyMinutes = 1800000,
    [Display(Name = "1 hour")]
    OneHour = 3600000,
    [Display(Name = "4 hours")]
    FourHours = 14400000,
    [Display(Name = "24 hours")]
    TwentyFourHours = 86400000
};

// Labelled and ordered as the app's Settings → Downloads, NextEpisodesNetwork in
// utils/atoms/settings.ts. On the home network the app talks to the server's local
// address, so next episodes download over the LAN and never through the remote one.
// Wi-Fi only is numbered 0, the app's default: a lock written without a value takes
// the member numbered 0, and Any network there would open every device to mobile data.
[JsonConverter(typeof(StringEnumConverter))]
public enum NextEpisodesNetwork
{
    [EnumMember(Value = "any")]
    [JsonStringEnumMemberName("any")]
    [Display(Name = "Any network")]
    Any = 1,

    [EnumMember(Value = "wifi")]
    [JsonStringEnumMemberName("wifi")]
    [Display(Name = "Wi-Fi only")]
    Wifi = 0,

    [EnumMember(Value = "home")]
    [JsonStringEnumMemberName("home")]
    [Display(Name = "Home network only")]
    Home = 2
};
