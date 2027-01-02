# Settings parity

The plugin exists so an administrator can decide, propose or impose what the app
does. It can only do that for a setting it declares: an undeclared key resolves
`locked` to `undefined` in the app, so the lock never fires, and no value is ever
pushed. That is the finding behind [#109](https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/109),
recorded in [pull-request-triage.md](pull-request-triage.md).

Measured on `develop` and on the app's `develop`, 2026-08-27:

| | |
|---|---|
| Settings the app reads | 95 |
| Settings the plugin declares | 43 |
| In common | 43 |
| **In the app, undeclared** | **52** |

These come from `AppSettingsManifest.json`, which is generated from the app's
`utils/atoms/settings.ts` rather than counted by hand. Two hand counts before it
were both wrong, in opposite directions.

So more than half of what the app offers is outside an administrator's reach:
every subtitle appearance control, the player gestures, the mpv tuning, the TV
options, the choice of video player. This document is the decision about those 52
and the mechanism that stops the gap reopening.

Two of the 52 are declared in `Settings.cs` but commented out, with a note saying
`CultureDto` has no parameterless constructor so the schema generator fails on it.
`defaultAudioLanguage` and `defaultSubtitleLanguage` therefore count as
undeclared, because a commented property is not one.

It is part P1 work finishing rather than a new part: P1.1 built `SettingsSchema`
to read `Settings.cs` by reflection, and P1.3 resolves every key that schema
reports. Neither holds a list of its own. Declaring a property is therefore the
whole of the work: targeting, locking, redaction and the generated forms of P3
all pick it up with no further change.

## What gets declared

**50 of the 52 are decided as declarable.** Two are not. One of the 50,
`downloadQuality`, needed a matching app change before it could land, for the reason
given under the type rules below, and left the app instead. These are the first study's numbers, on the 52
settings the app had then; the manifest records the app's keys of today, and the keys taken out since are
under "Six keys left again" and "The app 0.56" below.

`playbackSpeedPerMedia` and `playbackSpeedPerShow` stay out. They are not
settings. They are `Record<string, number>` maps the player writes by itself,
keyed by item and by series id, so there is nothing an administrator could
usefully put in them. Declaring them would also put a field nobody can fill into
the generated admin forms of P3.

Seven were weighed rather than waved through, and are declared with the caveat written
next to them in `examples/full.yml`:

- **The five mpv keys** (`mpvCacheEnabled`, `mpvCacheSeconds`, `mpvDemuxerMaxBytes`,
  `mpvDemuxerMaxBackBytes`, `mpvVoDriver`) describe what a device can do, not what a
  user prefers. An administrator running a homogeneous
  fleet has a real reason to fix them; one who locks a value chosen for a phone
  also applies it to a Shield. Declared, with the warning stated.
- **`sentryEnabled`** lets an administrator turn crash reporting off for everyone,
  which is legitimate. The same key lets them turn it on, which is a consent
  taken on someone's behalf. Declared, and the warning says so.
- **`openSubtitlesApiKey`** follows `jellyseerrApiKey`, which is already declared
  and already carries `[Secret]`. An administrator can supply one key for
  everybody. In exchange, a key the user paid for is a value the administrator
  can overwrite.

## The rules a declaration follows

**The name is the app's key, character for character.** This is the whole of the
mistake in #109: the plugin declared `autoSubtitlesOnMute` while the app read
`subtitlesOnMute`, so two keys nothing reads shipped, and the lock they existed
to enable still did nothing.

**The default matches the app's, or there is no default.** An unlocked plugin
value is applied exactly once as a default, through `pendingPluginDefaults` and
the `PLUGIN_APPLIED_DEFAULTS` registry. A default that disagrees with the app
therefore does not sit there harmlessly: it silently flips the setting for every
user who has not already chosen one. Across 50 keys at once, care is not a
mechanism, which is why the test below exists.

Writing the manifest found five keys where the plugin disagreed with the app, and
they were not theoretical: `PluginConfiguration()` fills its config from
`DefaultSettings()` on first start, `GET config` serves it, and the app applies an
unlocked value once. Installing the plugin and configuring nothing is enough.

| Key | Plugin | App | What it does to a user who never chose |
|---|---|---|---|
| `rememberAudioSelections` | `false` | `true` | turns off remembering the audio track |
| `rememberSubtitleSelections` | `false` | `true` | turns off remembering the subtitle track |
| `rewindSkipTime` | `15` | `10` | rewinds 15 seconds instead of 10 |
| `subtitleSize` | `80`, normalised to `0.8` | `1.0` | subtitles at 80 per cent of the intended size |

Those four predate the rewrite and are corrected to the app's values here.
Nothing changes for an existing device: `PLUGIN_APPLIED_DEFAULTS` has already
recorded the old value, so only a device that has never seen one gets the new.

The fifth was `subtitlesOnMute`. The plugin's `true` was never a mistake, it
matched the app branch of [#1900](https://github.com/streamyfin/streamyfin/pull/1900),
which #109 was deliberately aligned with, while the app's published default was
still `false`. That branch merged on 2026-08-27, so the app defaults to `true`
too and the written exception the test carried for it is gone.

**A setting whose app default varies by platform is declared without a default.**
Two of them do:

```ts
mpvDemuxerMaxBytes:     Platform.isTV && Platform.OS === "android" ? 75 : 150
mpvDemuxerMaxBackBytes: Platform.isTV && Platform.OS === "android" ? 30 : 50
```

There is no single value to declare. Putting either number in `DefaultConfig()`
would push it to every device and flatten the distinction the app makes on
purpose, so Android TV would inherit a phone's memory budget. The property is
declared, so an administrator can still set and lock it deliberately, and the
plugin proposes nothing. `preferedLanguage` and `openSubtitlesApiKey` take the same
treatment for the simpler reason that the app has no default for them either.

**The type is the app's type, and it has to survive the round trip.** Most of the
50 are booleans, numbers and strings, and land on `Lockable<bool>`,
`Lockable<int>` and `Lockable<string>` unchanged. Two shapes need care:

- **Enumerations.** `audioTranscodeMode`, `mpvCacheEnabled`, `mpvVoDriver`,
  `tvTypographyScale`, `subtitleAlignX` and `subtitleAlignY` each need a C# enum
  whose member names are the strings the app compares against. `inactivityTimeout`
  is an enum too, but the app compares it as a number, so it joins `OrientationLock`
  and `Bitrate` in the number converters `SerializationHelper` registers. `Bitrate.Max`
  is stored as the largest `int` and reaches the app by its key, `Max`, since the app's Max has
  no number of its own. A build rolled back to sends that number, which the app takes as a cap
  no stream reaches, where 0 would be a cap Jellyfin's transcoding raises to 64 kb/s; the empty value leaves the app its default, Auto. `SubtitlePlaybackMode` keeps
  one for storage only: the regenerated manifest showed the app compares the SDK's
  strings for it (below), so what the app receives carries the member name, while
  what the plugin stores keeps the number every earlier build reads.
  `Configuration/Settings/Enums.cs` holds both patterns. Anything new is written as
  its member name unless it is added to that list.
- **`downloadQuality` is the one that does not fit.** The app types it as
  `DownloadOption`, which is `{ label, value }`. The generic fallback in
  `normalizePluginValue` only rebuilds `{ key, value }` objects, so a value
  declared as-is arrives in a shape the app cannot read. Either the plugin
  declares the scalar `DownloadQuality` and the app gains a normalizer case, or
  the app's `DownloadOption` gains a `key`. That is an app-side change, so it is
  the one key in this part that cannot land alone. Neither happened: nothing in the
  app read it, and the app dropped it (streamyfin#2589).

- **The two language keys need a type of their own.** `defaultAudioLanguage` and
  `defaultSubtitleLanguage` are `CultureDto | null` in the app, and the existing
  commented-out declaration says why they were left alone: Jellyfin's `CultureDto`
  has no parameterless constructor, so the schema generator fails on it. The app
  reads exactly two of its fields, `ThreeLetterISOLanguageName` and `DisplayName`,
  so the plugin declares its own small type carrying those two rather than
  borrowing Jellyfin's.

Two keys are plain arrays, `hiddenHomeHeroSections` and `hiddenHomeHeroMediaTypes`,
and follow `Home.sections`, which is already an array property.

**Six keys left again.** `deviceProfile`, `mediaListCollectionIds`, `usePopularPlugin`
and `showHomeTitles` were declared from the app's `Settings` type, but the app reads none
of them: nothing has read `deviceProfile` since the app built its device profile from the
active player, the other three lost their last reader with the large carousel, or never
had one. `videoPlayer` picks the engine and the controls for every platform at once, so a
value an administrator set for Android TV, ExoPlayer for HDR, also moved every iPhone
off the native controls. `autoPlayEpisodeCount` is no setting: it is the counter the player
keeps against the maximum, and a locked value would stop auto play for good or never. The
six went into `NotDeclared` with the reasons, and the two native player switches, which each
name one platform, stay. None of the six was in 0.68.1, so only an unstable build ever
stored one; a stored configuration that holds one still loads, without it. Four of
them, `deviceProfile`, `mediaListCollectionIds`, `usePopularPlugin` and `showHomeTitles`,
later left the app with `downloadQuality` (streamyfin#2589), and their entries in
`NotDeclared` went with them.

**The app 0.56.** Four keys arrived: `musicNormalizationMode`, `showUpcomingOnHome` and
`stillWatchingPreset` with Jellyfin 12's support (streamyfin#2192), `syncPlayIgnoreWait` with
SyncPlay in the native players (streamyfin#2201). All four are declared without a default,
so the app keeps its own until an administrator sets one. `stillWatchingPreset` replaces
`maxAutoPlayEpisodeCount`, which the app now reads only to carry it over to the first preset
that allows at least as many episodes, so the plugin keeps declaring it for the 0.55 apps
in the field, among the app's retired settings, with their default of 3 for Reset. 0 or -1 sets no
limit there and reads as Disabled in 0.56, and a lock on the count wins over a preset left
unlocked, which both descriptions say. `autoPlayEpisodeCount` left the app at the same time,
and its entry in `NotDeclared` went with it, leaving five.

Two more changes reached the app's develop before 0.56 shipped, and the weekly App parity workflow
(`.github/workflows/app-parity.yml`) found them on 2026-10-26. `confirmBeforeStoppingPlayback`
(streamyfin#2317) decides whether Back asks "Stop playback?" before leaving the player on Apple TV
and Android TV; the apps before it always ask. It is declared without a default, like the four
above. `enableH265ForChromecast` left the app with its two Chromecast device profiles when casting
moved to Jellyfin's own receiver (streamyfin#2075), which runs the playback negotiation itself. The
0.55 apps in the field still pick their profile from it, so it joins `maxAutoPlayEpisodeCount` among
the retired settings. Unlike that one it has a declared default, their `false`, which the manifest
no longer checks, so a test holds it to the one the app gives for them.

**Auto's rows and the refresh rate, app 0.56.** `autoBitrateRatio`, `autoBitrateTtlMinutes`,
`autoBitrateInNetworkMin` and `autoBitrateAdapt` came with Auto (streamyfin#2388, #2482), the four
rows the app puts under the default quality, and `matchRefreshRate` with the refresh rate matching
of the Android TV native player (streamyfin#2418). All five are declared without a default, like
the other keys of the app 0.56, so the app keeps its own, 0.7, 60 minutes, 140 Mb/s, on and off,
until an administrator sets one. The app offers a few values of the three numbers and takes any
other, so the bounds are wider than its lists: a share from 0.1 to 1, 5 to 1440 minutes, and a
floor up to 2000 Mb/s, in steps of 1 Mb/s. The app greys only `autoBitrateAdapt` when it is
locked: its three lists stay open, and a value picked there changes nothing, as the app drops a
write to a locked key. The same manifest says the app reads an empty `defaultBitrate` as Auto,
which the plugin serves since #305.

**Audiobooks, streamyfin#2532.** The app's audiobook player came with five settings on an
Audiobooks page of its own, after Music: `audiobookSkipBackSeconds`, `audiobookSkipForwardSeconds`,
`audiobookPlaybackRate` and `audiobookAutoRewind` in its Playback group, `audiobookCacheNextPart` in
Downloads and cache. The plugin gives them the same section, after Music, with the same two groups.
All five are declared without a default, so the app keeps its own, 15 and 30 seconds, a speed of 1,
on and on, until an administrator sets one. The bounds are the ends of the app's lists: 5 to 60
seconds in steps of 5, which holds its 5, 10, 15, 30, 45 and 60, and a speed of 0.5 to 3 in steps of
0.05, which holds its 0.9 and 1.25. The app takes a value off its lists, and its page then ticks
none of its choices. Locked, the app greys the five rows of its page. The player's own speed menu
stays open: a speed picked there plays, and is not kept, as the app drops a write to a locked key.
The next part is cached ahead only online and only when it is at most 200 MB and half the audio
cache, `audioMaxCacheSizeMB`.

**Ahead of the app: next episodes.** `nextEpisodesDownloadCount`, `nextEpisodesNetwork` and
`nextEpisodesDeleteAnyDownload` are declared for streamyfin#2275, before the app reads them, so
the manifest leaves them out and `DeclaredAheadOfTheApp` names that pull request. They ship no
default, which a test holds: every app that refreshes would write an unlocked default into the
person's own settings, the apps that do not read the key included. The count is the one a series
turned on from now on starts with, and a series keeps its own after that, locked or not. Wi-Fi
only is the network's member 0, the app's default, so a lock written without a value is that
one. Once the app reads the keys, the parity tests ask for the entry to go.

**The player gestures master switch, app 0.56.** `enablePlayerGestures` came with streamyfin#2440,
which puts a switch above the six gesture switches. It was declared here first, and has no default,
like the other keys of the app 0.56. Locked off, it stops every gesture whatever their own switches
say, and the app keeps those switches' values for when it is turned back on. It completes the
gestures declared above rather than replacing them: an administrator who locks the six on still
needs this one locked too, or a user can turn every gesture off with it.

**The library in the tab bar, app 0.56.** `tabBarLibrary` came with streamyfin#2890, which gives one
library a tab of its own on phones. The app keeps that library's id, name and type; the plugin sends
the id alone, a string like each of `hiddenLibraries`, and the app finds the rest in the server's
list. It has no default, like the other keys of the app 0.56. The dashboard offers None first: locked,
it keeps the tab from everyone. Someone without access to the library gets no tab, so a group can be
given another one.

**Never transcode at Max, app 0.56.** `neverTranscodeAtMax` came with streamyfin#2744, which puts
the switch under the default quality. It was declared here first, and has no default, like the
other keys of the app 0.56. On, a stream asked for at
Max is the original file: the app sends the server a profile with no transcode in it, and nothing
falls back to one when the device cannot play the file. The other qualities, live TV, casting and
downloads do not read it. The app's default is off. Locking it does not lock the quality: a person
can still leave Max, unless `defaultBitrate` is locked too, and even then the player's own menu
picks another quality for one playback.

**Remote playback quality, streamyfin#2572.** `remotePlaybackQuality` is the quality a cast
plays at: one per kind of receiver in `byKind`, one per receiver in `byTarget`, keyed by the id
this device's discovery lists, and `known`, the receivers this device connected to, which its
settings page lists. The last two belong to one device, so the plugin declares `byKind` alone, and
of it `cast`, the one kind the app's page offers a quality for, as the keys the app stores: `Auto`,
`Max`, `8 Mb/s` down to `250 Kb/s`. Since streamyfin#2580 the app applies it only when locked: an
unlocked value would be written over the device's own receivers, so the app never seeds it, and
its default is never empty, so it is never a fallback either. Locked, it is applied on top when
the app reads its settings, `byTarget` and `known` read as empty, and the device's own come back
once it is unlocked. No default, so nothing changes until an administrator locks one. The form
offers no control for the object: it is written on the Yaml tab, as `byKind.cast`.

**The Cast receiver, streamyfin#2646.** `castReceiverChannel` is the Streamyfin receiver a cast
launches, `stable` or `beta`, which gets every change first. It is a string offered from a list, as
`hiddenHomeHeroSections` is, so an administrator's YAML still loads the day the app adds a channel,
and the generator reads the list from `CHANNEL_LABEL_KEYS` in the app's `CastReceiverSettings.tsx`.
It has no default: left empty, each device follows the receiver its app version names. Locked, the
app greys its own row and launches the administrator's channel.

**Marlin search, streamyfin#3060.** The app no longer searches through Marlin: `marlinServerUrl` left
it, and `searchEngine` is Jellyfin or Streamystats. The apps up to 0.56 still do, so the key joins the
retired settings, declared without a default as before, and the `Marlin` engine stays a value the
plugin stores and serves. The form no longer offers it, by `[Browsable(false)]` on the member, and
shows it as "Other (Marlin)" where it is set. A newer app reads a lock on it as a lock on Jellyfin,
and leaves out an unlocked one. `searchEngine` moved to the Streamystats card, as in the app.

## The manifest, and the test that reads it

`Jellyfin.Plugin.Streamyfin/AppSettingsManifest.json` lists what the app
reads: every key, its type, and its default, with an explicit marker for the keys
that have none. It is generated from a checkout of the app,
committed, and embedded in the test assembly rather than copied to the output
directory, so reading it does not depend on which directory `dotnet test` was
invoked from. It is the same device as `ApiSurfaceTests._legacyRoutes`, where a
checked-in list turns a promise into something a build can fail on, and editing
the list is the deliberate act.

`scripts/app-settings-manifest.js` writes it, from a checkout of the app:

```sh
bun scripts/app-settings-manifest.js ../streamyfin
```

**What it reads, and in what order.** The app commits a settings manifest of its own,
`utils/settings/settings-manifest.json`, schema 1 (streamyfin#2742), built from its
settings registry. Each of its settings starts with the fields this file holds, with the
same names and meaning, and goes on with what the app's screens need: titles, pages,
controls, bounds. Those first fields, in their order and written the same way, are this
file byte for byte, so a change to the other fields leaves it as it is.

1. **A checkout with that manifest**: the script writes its first fields, after checking
   them against the app's TypeScript, read as described below. Where the two disagree,
   the run stops with one line per setting and field, such as
   `rewindSkipTime.default: 10 in the manifest, 15 in the TypeScript`, and writes nothing.
   The lists the app picks a setting from are compared too, but not the screens that offer
   them: the app can replace a settings screen without stopping the run. A list written in
   the screen itself, as the Cast receiver's is, goes with it: the manifest's is taken, and
   the run says which list it could not compare.
2. **The manifest, and a `utils/atoms/settings.ts` that no longer holds the settings**
   (no `type Settings = { ... }`, or no `defaultValues` object), or none at all: the
   manifest alone. The app moves both into its registry before this script drops the
   TypeScript reading, and this is the way out of it. The run says so, and under GitHub
   Actions it is also a warning on the run, so a check that passes still shows it. Any
   other reason the TypeScript cannot be read stops the run, as it did before the
   manifest: a reading that breaks by mistake must show, not turn the check off.
3. **No manifest**, as on the app's `develop` until streamyfin#2742 lands: the TypeScript
   alone, as before. The weekly check reads that `develop`, so it keeps doing what it did.
4. **A manifest of a schema other than 1** stops the run rather than fall back on the
   TypeScript. A new schema comes to this script first.

The run prints which of these it took. Only the TypeScript reading needs the checkout's
`node_modules`.

The script that wrote the first manifest was not kept, and regenerating that
manifest from the app of the same day showed what it had guessed. It recorded
`downloadQuality` as having no default because it could not read
`DownloadOptions[0]`, and `subtitleMode` as `0` where the app holds the SDK's
string `"Default"`. The new one reads `settings.ts` with the TypeScript compiler.
It follows the file's own constants and enums, reads a value from another module of
the app in that module's source, loads one from a package out of the checkout, and
runs an expression built only from literals, such as the sorted `BITRATES`, in a
context holding nothing else. Anything else stops it rather than become a guess. The
one value it cannot work out, the default orientation, which the app's wrapper picks
by platform, is written down by hand and checked against both of its sources on every
run. The three keys `normalizePluginValue` reshapes keep their wire form, and each
run sends that form through the app's own `normalizePluginValue` and stops unless it
comes back as the app's default.

The second guess hid a bug. The plugin wrote `SubtitlePlaybackMode` as a number and
the app compares the SDK's strings. The unlocked default reached every user of the
server once, as `0`, which replaced the mode they had and left the settings screen
with none selected, and a locked mode did not take effect.

The plugin sends the member name to the app now, and the parity test compares the
default like any other. It keeps storing the number: an earlier build reads the stored
mode with a number converter only and throws on a name, so a rollback would have served
an empty configuration to everyone. A device that recorded `0` sees `"Default"` as a new default and takes it
once, which also replaces a mode its user picked since. An app migration rewriting the
stored `0` and its record would have spared that, and was weighed and left out: it is
one change of a setting most people never touched, against a release of both sides.

**A setting the app reads under more than one name.** The app renamed the three
Seerr settings to `seerrServerUrl`, `seerrApiKey` and `autoLoginSeerr`. It reads
the `seerr` block first and the jellyseerr keys after it, which every earlier copy
of the app reads. The plugin keeps storing them, and stops sending them to the app in
a breaking change that waits for the oldest copy in service to read the block. The manifest lists those other names
as `wireNames`, and the script finds them by running the app's own
`readIntegrationBlocks` rather than by copying it. A setting counts as declared
under any of its names, and its default is compared through the name the plugin
declares it under, flat or in a block. A block the plugin serves must carry every
field the app reads from it, filled in what the plugin writes out, and nothing the
app does not read. The excuse lists stay keyed by the app's own names, and one
written under another name is reported as stale.

The day the app stops reading the jellyseerr keys, they leave the manifest and a
plugin still declaring them fails the third rule below. That is not the day they can
go: copies of the app from before the block read nothing else. The answer then is an
entry in the app's `RETIRED_SETTINGS`, which dies once the plugin stops declaring the key
or the app reads it again.

**A setting only older apps read.** The app lists the ones it retired, each with the
default those apps use and why it was dropped, and the script writes them to
`AppRetiredSettings.json`, next to the manifest. The plugin takes Reset's value for them
from there, and has no list of its own. The tests refuse one the plugin no longer declares,
and one declared with another default. The pages say which apps still read it, from the
versions below.

**Which version of the app reads a setting.** `AppSettingsVersions.json`, the third file the
script writes, says it for each key, and nobody types a version. The tags are read from
v0.54.1 on: before that one, some versions have none. `since` is the first tag from which
`Settings` has the key without a break, under its name or one of its `wireNames`, so a key that
left and came back counts from its return. It is `null` when every tag has it. A key in no tag yet
takes the version in `app.json`, or `">0.55.2"`, newer than the last tag, while `develop`
still carries that tag's version. `until` is the first version that no longer reads a retired
setting. A tag that carries the app's manifest is read from it, the ones before it from their
TypeScript. The checkout needs the app's tags, and the script stops without them, since every
setting would otherwise come out as new. The form serves the three answers with each field:
`since`, `until`, and `unread` for a setting declared ahead of the app.

**A setting the app picks from a list of its own.** The app language is a string the
app's pickers choose from `APP_LANGUAGES` in `i18n.ts`, and the Application tab offers
the same list rather than free text, so the plugin keeps a copy of it, `AppLanguages`.
The manifest records the app's list as the setting's `options`, read from `i18n.ts` the
way a default is, and where the app has no manifest of its own, the run stops if either
picker no longer imports the list or no longer writes the setting. It is sorted by
value, because the app sorts by label in each device's own collation, which is no one
order. Two tests read it beside the rules below: the plugin offers the app's list value
for value and label for label, and offers no list the manifest does not record.

The hero carousel's two filters, `hiddenHomeHeroSections` and
`hiddenHomeHeroMediaTypes`, come the same way from another kind of list: a record in
`HomeHeroCarousel.tsx` (`SECTION_LABEL_KEYS`, `MEDIA_LABEL_KEYS`) from each value to the
translation key of its label, which the generator reads with `translated` and labels
with the app's English from `translations/en.json`. A run stops when that file has no
string for a key and, where the app has no manifest of its own, when the carousel no
longer writes the setting. The plugin's copies are `HomeHeroSections` and
`HomeHeroMediaTypes`, and the schema the Yaml tab reads names their values, which the
form shows as boxes under the labels.

**A setting the app types as an enum.** The manifest records its `values`, taken from the
app's own manifest without the ones its screen never offers, such as the orientations only
the system reports. The plugin's enum has the same ones, written the way the app compares
them, so a value the app adds or drops fails the test. The two qualities are left out: the
app stores each as an object, and its manifest does not list what it offers.

Three rules read it. The rest of the tests in the file refuse an excuse that has
outlived either the setting it names or the reason it was written for, from
whichever side moved: the app dropping a key, the app catching up, or the plugin
declaring the setting an entry said it would not.

1. **Every key in the manifest is either declared in `Settings.cs` or named in an
   explicit `NotDeclared` set with its reason.** Silence is not an option: a key
   nobody decided about fails the build.
2. **Every declared key's default equals the manifest's**, or the manifest marks
   it as having none. This is the rule that 47 keys at once cannot be trusted to
   follow by hand.
3. **Every key declared in `Settings.cs` appears in the manifest.** This is the
   one that catches #109. A property named for a key the app does not read fails
   the day it is written, instead of shipping and doing nothing.

### What it does not catch

The test compares the plugin against the manifest. It cannot see the app. A key
added to the app's `settingsAtom` is invisible here until the manifest is
regenerated, so this closes the gap and does not keep it closed by itself.

Closing it properly needs the manifest generated on the app's side and published.
The app's half is the manifest it commits (streamyfin#2742), which a test there keeps
current, and which the script reads first. Even so, this repository sees an app change
only once its own file is regenerated, so regenerating the manifest stays a step in
reviewing any app pull request that touches the app's settings, and the CodeRabbit
instruction below is what makes that visible rather than remembered.

### The review instruction

`.coderabbit.yaml` already configures the base branches this repository reviews.
It gains a path instruction on `Configuration/Settings/Settings.cs` restating the
three rules above, so a pull request that adds a property gets told about the
manifest and the default at review time, before the build runs. The test is what
decides; the instruction is what explains.

## Delivery

One pull request. The 47 declarations are mechanical once the manifest and the
test are in place, and splitting them by family would mean a half-populated
manifest in every intermediate commit, which is the state the test exists to
forbid.

`downloadQuality` is the exception called out above. Its app-side half has to
land first, so it stays in `NotDeclared` with that as its written reason, and
moves across in the pull request that carries the app change. The manifest says
what is true rather than pretending, which is the whole point of the second
assertion. It never moved across: the app dropped the setting instead
(streamyfin#2589), and its entry left `NotDeclared` with it.
