# Log

What actually happened, newest first. The plan says where we are going,
[issue #114](https://github.com/streamyfin/jellyfin-plugin-streamyfin/issues/114)
says what is left, and this says what was done and why, so someone arriving in
three months can catch up without reading a pull request thread.

Append an entry whenever something lands or a decision is taken. A decision that
lives only in a comment thread is a decision nobody will find.

## 2027-01-02, the Library page as a grid

#438, with streamyfin/streamyfin#3068. The display choice gains `grid`. In the grid the app lets Show titles be switched
under either image style, so `DependsOn` can be given more than once on a part of a shape: it matters while any one
holds. An app that does not know `grid` draws the list.

## 2027-01-01, a new TV starts on Medium again

#435, with streamyfin/streamyfin#3059. The app made its small text larger at every size: Medium's is now a little
larger than Large's was when #432 followed it, so a new TV starts on Medium again. The manifest and the comments follow.
The plugin still sends no size, for the reason in the entry below.

## 2027-01-01, a TV keeps the text size it starts on

#432. The app starts on a larger text on TV since streamyfin/streamyfin#3044, and a new server undid that: the plugin's
default configuration sent the smaller size, unlocked, without anyone having chosen it. It now sends none. Sending the
new size instead would have passed the parity test and been wrong: the app writes a default it has not applied yet over
the person's own setting, so a TV set to another size would have changed once. The choice `default` reads "Medium" on
the page, as in the app, and its help text says that it only applies when it is locked: unlocked, the app cannot tell
it from what the plugin used to send. A configuration already stored keeps it, and the app ignores it there.

## 2026-12-31, actions/checkout 7, and the app 0.56.1

#420, the last of the batch below, and #430 before it: the check that compares the settings with the app was red since
0.56.1 came out. It runs once a week, and on a pull request only when one of its files is touched: #420 was the first
to touch one. No setting changed.
CodeQL gives its three alerts on the checkouts of `prerelease.yml` a new number whenever that line changes: they were
dismissed again, for the same reason as before. #431 the next day, a workflow shared by the organisation.

## 2026-12-31, the build tools are up to date

#413, #414, #417, #421 to #429. Renovate runs again (#412 is its dashboard), and its first batch is in: the actions
`download-artifact`, `upload-artifact`, `setup-node`, `setup-dotnet`, `github-script` and CodeQL on their last major
version, xunit, its runner, the test SDK, and happy-dom 21, which closes GHSA-834v-8h66-3h79 in a tool that only the
tests use. A pull request does not play a publication, so a release and an unstable build were rehearsed first on a
throwaway repository.

Kept back: TypeScript 7, which no longer has the API two scripts read the app's source with, and the .NET SDK 11, since
the SDK follows the version of .NET each Jellyfin runs on.

## 2026-12-31, NJsonSchema 11.6, and a lock without a value

#419, with #416 for Namotion.Reflection, which it needs. Both ship in the zip. NJsonSchema 11.6 repeats in the schema
that a setting's value is `required` in C#, and 11.0 did not. The Yaml leaves a null out, so a playback quality locked on
Auto is a lock with no value: the Yaml editor would have flagged a line the plugin wrote itself. The schema now leaves
that out, and was compared once with the one of 11.0.2: the same, byte for byte. A test checks that a lock without a
value passes it.

## 2026-12-31, the README links the documentation

#418. The plugin's own page of the documentation comes first in the README's links.

## 2026-12-30, the catalog image loses its glow

#411. `logo.png` is the same drawing on a plain background, as in the brand guide (streamyfin/.github#16). It replaces
the one of #373, which never reached `main`, so the catalog changes once, when develop gets there.

## 2026-12-30, a publication waits for real servers

#410, the second half of #249. A release and an unstable build now start real Jellyfin servers with the zips they are
about to publish, call every route and play the updates, and publish nothing when that fails: no tag, no release, no
manifest entry. What breaks on the Jellyfin preview is only shown. The form has a box, `publish_anyway`, for the day the
failure is not ours; the run then carries a warning.

Played six times on a throwaway repository, with the settings groups opened to everybody on purpose and without: nothing
published with the fault, published with a warning with the box ticked, published as before without the fault. It takes
six to nine minutes. The seven days of trials before it: 102 runs, three red ones, each with a known cause.

## 2026-12-29, the server's own events follow the Targeting tab

#408, found while the documentation of 0.71 was written. A failed sign-in, a failed task and a changed plugin only
looked at the server's own switch: off for everybody, they reached nobody, also when a group or a user was set to get
them on the Targeting tab. They now ask the groups and the users, as the other events do. A refused sign-in looks at its
wait first, so a machine trying passwords does not make the server read the targeting at every one.

Played on the shared 10.11 and 12 servers with a stand-in for Expo, `develop` then the branch, one account set from the
page itself: nobody told of the five events with the first, the account and the group's member told of all five with the
second.

## 2026-12-29, a wording can be typed again

#407, found while the documentation of 0.71 was tried. On the Notifications tab, every letter typed in the Wording card
drew the card again, field included, so only the first one went in. Typing now updates the count and what is wrong with
each row, and leaves the rows alone. A second row for a sentence stops being called a duplicate once another language is
typed.

## 2026-12-29, a held message survives a failed read, and a new show stays new after a restart

#402, for #395. A new item message waits for its title's metadata. One failed read of the library lost it: it is now
tried again four times over about four minutes, then given up with an error in the log. And after a restart, a show
nobody had described yet passed for an old one, so accounts with parental control were told of it before its rating was
known. For two hours after a start, such a show counts as new. The date Jellyfin added a title does not tell: by default
it is the creation date of the show's folder.

Played on the shared 10.11 and 12 servers with a stand-in for Expo, `develop` then the branch: an account limited to TV-PG
was told of a show that turned out TV-MA with the first, and never with the second.

## 2026-12-29, four texts, in 32 languages

#406, from Crowdin: the button of #403 and the three texts #405 reworded.

## 2026-12-29, who receives the keys, and what Jellyfin's backup carries

#405, texts only, found while the documentation of 0.71 was written. The help of the Seerr key still warned that every
signed-in user can read it, and the one of the OpenSubtitles key still said it was for every user: since 0.70 both reach
administrators alone. The Backup card said Jellyfin's own backup leaves out the groups and the settings aimed at one
user. It copies a fixed list of folders, and nothing of the plugin is on it, the configuration included.

## 2026-12-29, the button that clears one user's settings says so

#403. On the Targeting tab, with one user selected, the button read "Delete this group". It cleared that user's settings,
as its confirmation said, and touched no group.

## 2026-12-29, the light theme on Jellyfin 10.11

#401, for #398. On 10.11 the pages stayed dark under the dashboard's light theme, with titles nobody could read. They
now follow it, as they already did on Jellyfin 12.

## 2026-12-29, the descriptions without a version, in 32 languages

#399, from Crowdin: the texts #396 added to the pages and the descriptions it reworded, 29 in each language. The app
0.56.0 came out the same morning, so the notes of 0.70.0.0 and 0.71.0.0 no longer tell anyone to wait for it, on GitHub
and here.

## 2026-12-29, the pages say which app reads a setting, and on how many devices

#394 and #396, for #271. An administrator could lock a setting that no device of theirs reads, and nothing said so. The
version typed by hand in a description was there for about half of the settings that needed one. It now comes from the
app's tags, in `AppSettingsVersions.json`, which App parity keeps up to date and which will go red after an app release
until it is written again. How many devices run such a version comes from Jellyfin's own device list, through
`GET v1/devices/versions`: counts by account, and no device named. The rules and the limits are in
[app-versions.md](app-versions.md). "For the app before 0.56" and "No released app reads it yet" are gone from the
descriptions, and a test refuses a version of the app in any text, in any language.

## 2026-12-29, the library in the tab bar, in 32 languages

#392, from Crowdin: the title and the help of the setting #391 added.

## 2026-12-28, a library of its own in the phone's tab bar

#391, by Fredrik. streamyfin/streamyfin#2890 gives one library a tab on phones, and streamyfin/streamyfin#2920 lets the
plugin choose it: `tabBarLibrary` can be suggested or locked, for everyone, a group or one person. Both are in the app's
develop, for 0.56. The plugin sends the library's id alone and the app finds its name and type. "None" stores nothing;
locked, it keeps the tab from everyone it applies to, and a group or a person can still be given a library. An id
Jellyfin 12 changed is followed, as for the hidden libraries. Neither pull request was tried on a phone.

## 2026-12-26, six translations corrected

#389, from Crowdin. "Follow the device" said "default" in Czech, Polish, Greek and Hebrew, the pause until a time was
wrong in Italian, and a heading was a verb in Spanish. An export asked for less than half an hour after the last one can
be the same file again: Crowdin serves the build it has.

## 2026-12-26, Renovate follows the organisation's base

#388. `renovate.json` extends the base shared by the Streamyfin repositories. `Newtonsoft.Json` and
`SQLitePCLRaw.bundle_e_sqlite3` join the packages Renovate leaves alone: the zip does not ship them, the server does.

## 2026-12-26, the title check is the organisation's

#387. `lint_pr.yml` calls the shared title check of streamyfin/.github instead of its own copy. The workflow keeps its
name, which `housekeeping.yml` follows; the check is now "PR title / Conventional Commits".

## 2026-12-26, the admin pages in the dashboard's language

#382, on Crowdin's own pull request. The pages stay written in English; each text is looked up by its English in what
the new administrator route `v1/texts` gives for the dashboard's language. Jellyfin gives a plugin's page no way to its
own translations, which is why there is a route. The English goes to Crowdin in two more files. `Pages.resx` is written
by `scripts/page-texts.js`, which reads the scripts with TypeScript's parser and the HTML with the very function that
translates it. `Settings.resx` is written by `PageTextsTests` from what the server describes. A translation that lost
a `{placeholder}`, a link or a word in bold is left out, and the page shows the English. One whose English was reworded
keeps its old wording until Crowdin's next sync, as the notifications do.

The dashboard changes its language without a reload, and the Home and Notifications tabs keep what they drew. Drawing
them again would lose what was typed or mix two languages, so a tab shown after a change reloads the dashboard.

Found with a build whose French was every English text between two marks, on Jellyfin 12.4 and 10.11: whatever a page
showed without the marks had been forgotten. Left in English on purpose: the server's own refusals, and Jellyfin's
values (`DateCreated`, `Movie`), which the pages show as they are in English too.

## 2026-12-26, the trial asks GitHub again

#386. "keeps its data through an update" failed twice on develop, after #383 and #381, because GitHub answered 503 to
the catalogue. A 5xx is now asked again after 5, 10 and 20 seconds; anything else is taken the first time.

## 2026-12-26, the player gestures switch is read from the app

#385. streamyfin/streamyfin#2440 landed, so `enablePlayerGestures` is in the manifest and no longer declared ahead of
the app. The dashboard says the app 0.56 and later read it, and can put its default back. A lock set before the update
is kept.

## 2026-12-26, the catalog shows the shared Streamyfin image

#373. `logo.png` is the image of the new Streamyfin identity. Both manifests read it from `main`, so Jellyfin's
catalog shows it once develop reaches `main`.

## 2026-12-25, the app replaced its settings screens

#381. streamyfin/streamyfin#2804 deleted `settings.tv.tsx`, one of the screens the generator read to see that a list is
still offered. With the app's manifest in the checkout it now reads only the list, which still has to agree with the
manifest. A screen that held its own list can go with it: the manifest's list is taken, and the run says it was not
compared. A folder that cannot be opened stops the run, rather than pass for a deleted screen. App parity was run by
hand right after, on the app's develop with every new settings page in: nothing moved.

## 2026-12-25, two more things read from the app's settings manifest

#383, for #265 and #304. streamyfin/streamyfin#2742 landed: the app commits one file that describes every setting, and
the plugin takes two more things from it. `AppSettingsManifest.json` now holds the values the app offers for each
setting it types as an enum, and a test compares the plugin's enum with them. The settings only older apps read were
listed by hand in two places. The app lists the ones it retired with the default those apps use, and the generator
writes them to `AppRetiredSettings.json`. The app's latest release tag is not read, as #304 suggested, since the app
keeps that list itself. The settings form answers the same bytes as before on Jellyfin 12.4 and 10.11.

## 2026-12-24, the app fills two rows from their library

#372. streamyfin/streamyfin#2726 landed: from 0.56, the app fills a Next up or a Recently added section from the
library picked on it. The Home tab said the app does not narrow these rows, it now says it does and since which
version, and the empty choice is "Every library" for every kind of section. What the plugin stores and serves is the
same.

## 2026-12-23, the app reads never transcode at Max

#378. streamyfin/streamyfin#2744 landed, so `neverTranscodeAtMax` is in the manifest and no longer declared ahead of the
app. The dashboard says the app 0.56 and later read it, and can put its default back. A lock set before the update is
served the same after it, on 12.4.0 and 10.11.11.

## 2026-12-23, the plugin's pages fit a phone

#376. At 360 px, 64 of the 94 settings of the Application tab had a word of their title under Free, Suggested or
Locked, and 50 of 93 on the Targeting tab. The buttons go to a second line when the title's longest word does not fit
beside them. So does the save bar, whose Save changes ended past the screen with a value to fix, and the endpoint's
address breaks, so Targeting and Notifications no longer scroll sideways. Measured on every row at six widths, on
12.4.0 and 10.11.11.

## 2026-12-23, never transcode at Max is declared ahead of the app

#375, for streamyfin/streamyfin#2744. `neverTranscodeAtMax` plays the original file at Max and never asks for a
transcode. It ships no default and says that no released app reads it yet, like the player gestures switch. Locked, a
user's app is served it on 12.4.0 and 10.11.11. Not seen on a device: the app applying it.

## 2026-12-23, the Yaml tab offers the libraries and collections for a parentId

#374. The tab has asked for both since #72, and never showed one: the dashboard's `ajax` gives the raw response unless
the request asks for JSON, so no `Items` was found in it and only `null` was offered. Each line now shows a name and what
it is, and a collection says it is for an items section, the only kind both versions of Jellyfin fill from one. A pick
now replaces the whole value, which is found by reading the line key by key: it was written against the colon, after a
name holding one of its own, or in front of the end of the id already there. Tried in the real editor on Jellyfin 12.4
and 10.11, and against js-yaml with the cursor at 480,012 places.

## 2026-12-23, every pull request runs on a real Jellyfin

#371, part of #249. CI checked that a build finds in each Jellyfin what it calls, and never started a server. Each of the
five jobs now starts one with the build in it and calls every route as nobody, a user, a user who sees two libraries out
of four, a disabled account, an administrator and an API key. The status codes, not the bodies, are compared to
`scripts/trial/routes.json`, and a warning or an error of the plugin in the log fails the job, unless
`scripts/trial/known-log-entries.json` lists it. A push to `develop` also updates a server from the latest release, from
0.68.1.0 and from Jellyfin 10.11 to 12, and what was written before has to be served the same. 160 servers started
without one false failure, and five faults put in on purpose were all caught. Stopping a release on it comes in a second
pull request, once it has been green for seven days.

## 2026-12-22, new episodes wait for their own ratings

#369, for #362. An episode can be rated above its show, Stargate SG-1 is TV-PG and most of its episodes TV-14, and
Jellyfin judges it by its show's rating until its own came. A scan adds every episode at once and describes them one
after the other, so an import of more than a minute told an account limited to PG-13 about all ten seasons, six of
which it may not open. The message for the accounts with parental control now waits for each episode it counts, as
long as for a new title, then leaves out the ones still without metadata. With that wait set to 0 it waits for none
and counts them all. Seen on 12.4.0 and 10.11.11, with a large import and with the metadata providers cut off.

## 2026-12-22, a file that is not a backup is refused

#367, found by the server trial of #249. Any JSON file without groups or users, `{}` included, was restored as an empty
backup, which removed every group and every user's settings: both lists were empty by default, so the check for a
missing one never fired. Both are required now. Every backup since #162 has them.

## 2026-12-22, an awaited title waits for its rating

#368, for #361. "Now on the server" went out as soon as Jellyfin had the title's id, which a folder name gives before
the rating, so an account with parental control heard of a title it may not open, and one that blocks unrated items
could miss one it may. These accounts are now told once the metadata came, and their request stays open until then,
without an end: they asked for the title by name. The scheduled task looks at every copy of the title, so a copy in a
library closed to them does not hide the one they may open. Seen on 12.4.0 and 10.11.11, with the metadata providers
cut off and a restart in between.

## 2026-12-22, a number field shows its default whole

#365. On the Notifications tab, "600 by default" was cut in an empty number field, most of it on a phone: the browser
keeps room for the up and down arrows, and on a narrow page the field gave way to the setting's name. An empty field
has no arrows until a value is typed, and a number field keeps its width. Seen on 12.4.0 and 10.11.11, at 1440 and
360 px.

## 2026-12-22, a new title is announced with its metadata, and only to who may open it

#364, for #296, in place of #299. A new item message went a minute after its title arrived, with
what Jellyfin had: when Jellyfin was late, many titles at once or a provider out of reach, it
carried the folder's name, no poster, and reached an account limited by rating before the rating
was known. The message of a title added in the last two hours now waits for its metadata, a
minute more at most unless set otherwise ("Wait for the title's metadata"), and goes as soon as
they come. An account with parental control is told once they came, within "Wait for the title's
id or rating", and not at all when they do not. With that one set to 0, it is told with everybody
else. A title counts as described when its refresh is stamped or it has a
rating, read from the database: the reason Jellyfin gives for an update is also set when no
provider answered. `IdentifiedTitles` and the copies it kept are gone.

Left as it is: in an import longer than that wait, an account with parental control is not told
about the last titles, and a title without a rating that a provider failed on is a minute late
for everyone and never reaches those accounts.

## 2026-12-22, GitHub signs the zips

#356, for #291. A job of its own has GitHub attest both zips of a release and of an unstable build, and the
publishing job checks that signature before the tag, the commit on main and the release. `actions/attest` rather
than the `cosign` and Trivy the issue planned: one action instead of two, and Trivy's own had been taken over in
March. No SBOM: the zip has four libraries, all named in the project file.

The first signed build is the unstable 0.71.0.7, made from main at 80dcedb. Both zips, downloaded from its release,
pass `gh attestation verify`, and are refused with one byte added, or when `release.yml` is asked for as the workflow
that signed them. The stable zips up to 0.71.0.0 have no signature.

## 2026-12-22, the app's settings can be read from its own manifest

#331, the plugin's half of streamyfin/streamyfin#2742. `scripts/app-settings-manifest.js` reads the manifest the app
will carry and checks it against the TypeScript, and stops where the two disagree. Once `settings.ts` no longer holds
the settings, it reads the manifest alone and says so as a warning on the run. Until #2742 lands in the app, it reads
the TypeScript as before, and `AppSettingsManifest.json` came out the same.

## 2026-12-22, an account keeps its fifty most recent devices

#357, the last point of #242. A device past fifty takes the place of the one registered longest ago, at a
registration and at a start. A device stamped in the future goes first, and the one being registered always stays.
On 10.11.11 and 12.4, 55 devices became the 50 most recent, and no other account lost any.

## 2026-12-22, what SignPath asks for is on the page

#360, for #359. The README says what the plugin sends and to whom, how to uninstall it, and who approves the
signature of a release. SignPath reads the page of main, so main was moved to develop without a release. The form
is with the owner of the organisation. No release carries that signature yet.

## 2026-12-22, 0.71.0.0 released

develop's head, 5f74783, went to main as a fast-forward, so main's tree was develop's. Create release
published both builds, 29 pull requests on top of 0.70.1.0, with the number it computed. The manifest's two
entries carry the zips' checksums, `targetAbi` 10.11.9.0 and 12.0.0.0, and a fresh Jellyfin 10.11.11 and 12.4
each installed its own build from the catalogue and loaded it. The release commits came back to develop as a
fast-forward too. `release-notes-0.71.0.md` holds the text as published, with three screenshots and the advice
to back up first, which was added five minutes after the notes.

## 2026-12-22, the five settings the app dropped are gone from the manifest

#330, the plugin's half of streamyfin/streamyfin#2589. `downloadQuality`, `deviceProfile`, `mediaListCollectionIds`,
`showHomeTitles` and `usePopularPlugin` had no reader left in the app. The plugin never declared them, so what it
serves does not change: the manifest and the reasons `SettingsParityTests` held for leaving them out are what goes.

## 2026-12-22, a test can set the time

#354, for #253. The plugin read the clock directly in 9 files, so what depends on a duration was tested at
real speed or not at all. Every read and wait goes through the `TimeProvider` a class is given, and
`BannedSymbols.txt` stops the build on `DateTime.UtcNow`, `Task.Delay` without a clock and the like.

## 2026-12-22, one script finishes a release in both publishing workflows

#353, for #317. `release.yml` and `prerelease.yml` each wrote how they list the releases of a tag and finish
the one an earlier attempt left, and each had its own stand-in for `gh`: the fix for #250 was written four
times. `scripts/publish-release.sh` does it for both, tested once. Making the tag and creating the release stay
in each workflow. An unstable build can be made from a commit older than the script, so `prerelease.yml` takes
it from the commit the workflow runs from.

## 2026-12-22, a title added just before a restart is still announced

#352, for #295. A title added without a TMDB or TVDB id is watched in memory until its metadata brings one,
and a restart emptied that memory. The plugin asks the library once, when the server starts, which movies
and shows have neither id, and watches those again for a day. A show counts as arrived with its first
episode, which is asked when its id comes: at the start it would be a read per show, and a library identified
by AniDB alone has none of these ids. Matching every update of a scan against the people waiting was the
other way, at a read per item. An old title that gets its id within a day of a restart is told too.

## 2026-12-22, who waited for a show is found without its id

#351, for #297. Jellyfin can hand a show back from its database as it was before its ids were saved. Who was
told is matched by those ids, so the batch of episodes went to everyone, the people just told included. The
record names the show itself too, and a show without any id is matched by that. With an id only the id
counts: a show identified again as another one is not the one they were told about.

## 2026-12-22, an administrator is told before a save replaces another one's

#344, for #284. Every tab saves the whole configuration, so the last save won and the other was gone. The
stored configuration has a version, a digest of what is stored: the page sends it back with a save, and the
server refuses one made from another version. The page then reads again and keeps what was changed on screen,
and a second Save stores it. The Yaml Editor tab keeps the whole text instead, so there a second Save replaces
what the other one changed. Merging by itself was the other way: it gave the first version eight defects. A
caller that sends no version, a script or an older page, is stored as before.

## 2026-12-22, Live TV and Playlists stay hidden after a move to Jellyfin 12

#350, for #255. Jellyfin 12 gave the Live TV view and each account's Playlists view another id, and keeps no
record of the former ones, so the hidden libraries no longer matched. The plugin works the former ids out
again from Jellyfin's own keys and replaces them at the three levels, on every start and in a backup being
restored. It asks the server for its version, since the `jf11` build runs on 12 too. The "Movies" and
"Shows" views of an account that groups its libraries moved the same way and are not covered.

## 2026-12-22, an administrator chooses the Cast receiver channel

#326, for streamyfin/streamyfin#2646. `castReceiverChannel` proposes or locks the receiver a cast launches,
Stable or Beta. It is a string offered from a list and not an enum: an enum would refuse the whole
configuration the day the app adds a channel. It has no default, which would have been written into every app
that refreshes. It went in two hours ahead of the app: "The manifest matches the app's develop" failed here
for that key until streamyfin/streamyfin#2646 was merged.

## 2026-12-22, a home section of the episodes about to air

#349, for #328. A layout served by the plugin replaces the app's home, Upcoming row included, and no kind
of section drew it. `upcoming` is the fifth kind, for every TV library or one of them; the app draws it
with streamyfin/streamyfin#2726, and an older one leaves the row out. Adding the row by itself when the
app's setting is on was the other way, and would have changed layouts already written.

The builds before this one throw on a kind they do not know and then serve an empty configuration. The
section is stored without its `kind`, which the query beside it says, so one rolled back to still reads
everything else. It refuses to save that level, or to restore a backup of it, until the row is removed: the
release notes have to say so. The next kind added has to do the same.

## 2026-12-22, a group has its own Chromecast quality

#347, for #327. The form drew only settings made of switches and choices, and this one holds its choice one
level down, so it was "edited on the Yaml Editor tab" and a group could not have one. The form follows the
path to it now. The app reads this setting only when it is locked, so the row offers "Locked" alone:
suggested on a group, it lifted the server's lock there and put nothing in its place.

## 2026-12-22, a button says which server and account it is for

#346, for #273. "Pause for 8 hours" acts on the server the app is signed in to when it is pressed, not the
one that sent the notification. The data of a message with buttons carries `serverId` and `userId`, so
each person gets a message of their own; the devices without buttons still share one. The app checks them
once streamyfin/streamyfin#2277 is done.

## 2026-12-22, the zips ship the libraries NuGet restores

#345, for #244. `packages/` held copies made by hand, two of them built for .NET Framework, and nothing tied
them to the project: #338 had to replace one by hand. The project lists the packages to ship, and a test
holds that list to what the plugin uses.

## 2026-12-22, each zip is compiled against every Jellyfin it is offered to

#348, for #247. A server that moves from 10.11 to 12 keeps the `jf11` build until the next release, and twice
that build called something 12 had changed (#241, #288). `scripts/abi-check` loads the zip as Jellyfin does
and has .NET compile each of its methods, on 10.11.9, 10.11, 12.0, 12 and the nightly, which is reported
without failing. A generic method whose type it cannot guess is skipped, and counted. A method kept for one
line and never called on another is named in the job.

## 2026-12-22, a movie Jellyfin adds twice is announced once

#342, for #308. Jellyfin can add one file twice within minutes, when its monitor sees the folder and
when it walks the library. The plugin keeps in memory who was told about a movie, by the file's path
and by its TMDB or TVDB id, and leaves them out of another message for the time "Copies of a title
within" sets. A copy counts only while the file people were told about is still there: a file that
takes its place is news, also among several movies in one folder and on 10.11, where Jellyfin does not
say that a file was replaced. A message that did not go is taken back, and an id that a file got since its
message finds a later copy too. A season's batch that is being
sent takes no other episode, which closes the last part of #297.

Two things are left as they are. When Expo takes the first hundred devices of a message and refuses
the rest, the rest count as told. And a copy dropped because of a message that then fails is not sent
in its place.

## 2026-12-22, a sign in refused for an unknown name is told

#340, for #315. Jellyfin publishes a refused sign in for a wrong password only: for a name no account
has it throws first, on 10.11 and on 12. A filter on that one route calls the plugin's own event, not
Jellyfin's, which every other listener would hear too. Anybody can type that name, and it lands on the
administrators' phones, so the message carries it only when it is a short word or two joined together,
and the address alone otherwise. A made-up name and a wrong password wait apart: with one wait for
both, a made-up name tried first hid the attempts on a real account.

## 2026-12-22, the cached configuration is held by a test

#341, for #245. The read paths work on the cached configuration, not on a copy, which is safe as long
as what depends on the caller replaces instead of editing. A test serves two people who see different
libraries, in both orders, and compares the whole configuration before and after. A copy per request
was the other way, at the cost of a deserialization each time.

## 2026-12-22, the locks around YamlDotNet are gone

#339. They were there because YamlDotNet 16.0.0 corrupted a cache when the first calls arrived together,
which the dashboard does after a restart. That cache takes concurrent writes since 16.1.0, and #338 moved
the plugin to 18.1.2. `YamlConcurrencyTests` starts eight first calls at once, 150 times: it fails with
16.0.0 and passes without the locks.

## 2026-12-22, YamlDotNet 18.1.2

#338. GHSA-r5w3-c3gf-w53h covers every version before 18.1.2, and the build turns the audit's warning
into an error, so every pull request and develop itself went red the day it was published. The plugin
does not call `YamlStream.Load`, which the advisory is about. The dll in `packages/`, which the zips
ship, moves with the reference: a test refuses one without the other. On Jellyfin 12.4.0 and
10.11.11 the configuration reads, saves and refuses as it did with 16.0.0, line for line.

## 2026-12-22, a file that replaces another is announced as updated

#321, by @swiizyy, finished here. Jellyfin reports a replacement file as an added item, so an upgrade
told people a second time that a title was new. It removes the old file's item and adds the new
one in the same pass, so the plugin keeps the removals of the last ten minutes and matches them to
what arrives: a movie by its own folder, which a DVD is, and an episode by its season and number, read
from the file's name while Jellyfin has not numbered it. A movie's message waits a minute like a
batch's, as Jellyfin 12 can remove the old item after adding the new one.

The first version kept an inventory of the whole library, read while the server started. It could not tell a
replacement from a second file that arrives with the first, so a new movie with two versions, a second DVD
folder or a movie replaced before its message went were announced as updated: seen on Jellyfin 12.4.0 and
10.11.11. The inventory is gone. A file replaced before its message went leaves the next one new, unless it
had itself replaced another one, and a removal counts only once the file is gone, since 10.11 removes the
first version's item when a second one becomes the main version. Two things cannot be told: which movie of a
folder that holds several was replaced, and, on 10.11, the episodes of a season removed whole, as it reports
the folder only.

## 2026-12-22, a bare number is no longer another Chromecast quality

#337, found while reviewing #321. The Yaml reader takes a number for an enum, and the qualities #320
declared were numbered by their place in the list, so `cast: 4` was saved as 2 Mb/s and `cast: 1` as
Max. They are numbered by their bitrate now, like the playback quality: 4 is refused with the list of
what the setting takes, and 4000000 is 4 Mb/s. No release carried the setting yet. Seen on Jellyfin
12.4.0.

## 2026-12-22, a schema that does not come no longer stops every tab

#334, found while looking into #322. `shared.js` asked for the schema while it was being imported,
so a schema that failed made the import fail and every tab stop, those that never read the schema
included. The failure goes to the browser's console now and the configuration is read either way. The
Application and Targeting tabs also say which request failed and with what, where they used to point
to the server's log for a refused request or a script that never came, which that log says nothing
about. The function that says it is written in both tabs on purpose: a module they would share may be
what did not load. Each failure was played in the browser on Jellyfin 12.4.0 and 10.11.11. This does
not claim to fix #322, whose cause is not known.

## 2026-12-22, a start killed while migrating no longer blocks the next ones

#333, for #329. EF Core holds a row in `__EFMigrationsLock` while it migrates, on every start, even
with nothing to migrate, and waits without a limit for a row that is already there. SQLite does not
drop it with the process, so one kill at the wrong moment left Jellyfin waiting in the plugin's
constructor for good. `PluginDatabase` deletes the row before it migrates. The row does not say who
wrote it, so two servers started together on one data folder could each take the other's away: that
case is accepted, since waiting instead would bring the hang back. Seen with the row put in by hand:
the released plugin never finished starting on 10.11.11, 12.4.0 and 13.0.0, and this one did on all
three. The reporter has not confirmed it yet.

## 2026-12-22, the title check and the conflict label run again

#335. GitHub blocks `pull_request_target` on public repositories by default, so both workflows had
ended in `startup_failure` since 2 December with no red check to say so. The title check runs on
`pull_request`, with a token that only reads, and no longer comments: what is wrong is in the check.
The conflict label follows it through `workflow_run`, from `develop`, and a daily run labels the pull
requests GitHub starts no check for because they already conflict. A test refuses
`pull_request_target` from now on.

#336 changes a test only: the stand-in for `gh` started one `cat` per release it holds, and a test
that gives it a hundred ran past its 5 seconds on a busy machine.

## 2026-12-22, the player gestures master switch

#306, by @SaiBarathR. `enablePlayerGestures` is the switch over every player gesture that
streamyfin#2440 adds to the app. It is declared ahead of the app, like the next episodes keys:
`DeclaredAheadOfTheApp` names the pull request, the description says that no released app reads it
yet, and it ships no default. The six gestures do not depend on it in the form, since greying them
out under a switch no released app reads would mislead an administrator. Once #2440 lands on the
app's develop, the parity tests ask for that entry to go.

## 2026-12-10, the Chromecast quality can be locked

#320. `remotePlaybackQuality` holds the quality a cast plays at by kind of receiver, by receiver, and
the receivers a device knows. Only `byKind.cast` is declared, as the other two belong to one device
and a lock would freeze its own list. The app applies it only when it is locked (streamyfin#2580),
and its description says so. The dashboard has no control for the object, so its row points to the
Yaml tab. On Jellyfin 10.11.11, a standard account was served the locked `4 Mb/s`, where the save was
refused before.

## 2026-12-10, the audiobook settings

#325, for #324. The five settings of the app's audiobook player (streamyfin#2532) are declared
without a default, in an Audiobooks section after Music, with the ends of the app's own lists as
bounds. On Jellyfin 12.4.0 a standard account was served the five locked values, where saving one was
refused before. A locked speed does not close the player's own speed menu: a speed picked there plays
and is not kept, which is the app's side.

## 2026-11-26, 0.70.1.0 released

develop's head, 643692f, went to main as a fast-forward, with no merge commit, so main's tree was
develop's. Create release, with 0.70.1.0 typed in since the computed number would have been 0.71.0.0,
published both builds. The manifest's two entries carry the zips' checksums, `targetAbi` 10.11.9.0 and
12.0.0.0, and a fresh Jellyfin 10.11.11 and 12.4 each installed its own build from the catalogue and
loaded it, with Auto, Max and the five new settings in the form. The release commit came back to
develop as a fast-forward too. `release-notes-0.70.1.md` now holds the text as published, with two
screenshots of the released build. #306, the lock on the player's gestures, waits for the app's
streamyfin#2440 and is not in it.

## 2026-11-26, the plugin declares Auto's four rows and the refresh rate matching

Five keys the app's develop reads had no plugin pull request yet, as streamyfin#2556, which adds
the parity check to the app's pull requests, notes: Auto's `autoBitrateRatio`, `autoBitrateTtlMinutes`, `autoBitrateInNetworkMin` and
`autoBitrateAdapt`, and Android TV's `matchRefreshRate`. They are declared without a default, as
the app 0.56 that reads them is not out yet, in the order the app shows them, which a form test
holds. The manifest is regenerated from the app's develop at 9c49bf0, which also records that the
app reads an empty `defaultBitrate` as Auto.

On the beta's Jellyfin 12.4.0 instance, its stored configuration gave the app nothing for the five,
so the app keeps its own. Locked through the YAML tab, the app received `{"locked": true, "value":
0.5}`, 15, 0, `false` and `true`, and a share of 1.5 was refused with `Share of the measured speed
accepts 0.1 to 1, and this is 1.5.` Not seen on a device: the app applying them, read in its code,
where a locked key wins over the person's value and a write to one is dropped.

## 2026-11-25, an event that waits says how long

#293, the two leftovers the second full review of #292 found on the wait between two of the same
event. `BaseEvent.GetRecentEventThreshold` fell back to 5 seconds, so an event that called
`HasRecentlyProcessed` without saying its wait waited that long, with no field on the
Notifications tab and nothing checking it. The fallback now throws, and a test holds the events
that say their wait to the five whose block carries `[RecentEventWait]`, each reading its own.

The cleanup each of those five runs first read every remembered event each time, and since #292
each stays as long as the longest wait in force, 5 minutes by default for a refused sign in. It now
runs at most once a minute. An entry kept a minute longer changes nothing, as an event compares
its own time to its wait. The minute is counted on `Environment.TickCount64`, which never goes
back: on the wall clock, a clock set back would have held every cleanup until it caught up while
the entries piled up. On the beta's Jellyfin 12.4.0 instance with the build, two wrong
passwords for a test account told the administrators once, and three sign ins of another, the
second 0.16 s after the first and the third 6 s later, went through the session start twice.

## 2026-11-25, a Yaml value of the wrong type names its setting

#283. A document that gave a setting a value of the wrong type was refused in the deserializer's
words, which name a CLR type and not the setting, so on a long document only the line and column
led to the mistake. `YamlWrongType` now finds what the reader stopped on: one setting's `value`, its
`locked`, or the setting written as a bare value, and says the setting's title, its path and what
it takes, as the bounds checks do. A setting written under the name it also answers to, such as
`autoLoginSeerr`, is named under that name. Anything else keeps the deserializer's words, a value
with a tag the reader does not know included: `!unknown 10` has its tag to fix, not its type.
A whole number too large for its type is told the range it takes, the setting's own bounds when
it has them, `from 0 to 60` for `99999999999`, rather than that it is not a whole number. A choice
lists the names a document is written with, `gpu-next` and not `GpuNext`, and the value shown
stays on one line.

It reads the document event by event with YamlDotNet's parser rather than as a tree. The first
version loaded a `YamlStream` and walked its nodes, which overflowed the stack on the 200,000 lists
deep document `HostileYamlTests` sends and would have walked the aliases of the expanding one once
for every use; the event reader goes no deeper than 64 levels and never expands an alias. On the
beta's Jellyfin 12.4.0 instance, the four documents of the issue and a quality named `fast` were
refused with the new sentences, where 0.70.0.0 said `No node deserializer was able to deserialize
the node into type System.Int32` and `Requested value 'fast' was not found`.

## 2026-11-25, the release workflows read every page of releases and wait for each other

#250. Both workflows counted the releases on a tag from the newest hundred, `gh release list
--limit 100`, so past a hundred releases a draft an earlier attempt left read as absent, and a
rerun created a second release beside it. They now read every page with `gh api --paginate
--slurp`. On the repository, with 20 to a page, the oldest release, `0.1`, is on page 4 of 4 and
the first page alone does not see it; with 100 to a page the 67 releases are one page and
`0.70.0.0` counts 1.

They also share one concurrency group, `publish-to-main`, with `queue: max`: an unstable build
dispatched during a release waits for it instead of moving main under it, and a waiting run is
not cancelled by the next one dispatched. A release dispatched during an unstable build still
waits and is refused when main moved, since its release commit is made on top of the commit it
was dispatched on. One script for the resume logic of both workflows, with one gh stand-in for
both tests, is left to #317.

## 2026-11-25, the second Home example lists new movies by date added too

#311. "Libraries first" ended with Recently Added, a `latest` row with no type. On the beta, for an
account that opens every library, Jellyfin 10.11.11 filled it with 18 movies of 20, while 12.4.0
gave 9 series and 13.0.0 3 series, 3 seasons and an episode: no movie. It is now two rows, as in
"Watching, then new": Recently Added Movies, an `items` row of movies by `DateCreated`, descending
(20, newest first, on all three), and Recently Added Episodes, a `latest` row of episodes (10, 9
and 7). The test over the examples now asks every `latest` row to name its types and none to name
movies. Music and the other types the row could show no longer have a row in this example; the
Home tab can add one.

## 2026-11-25, the first Home example lists new movies by date added

#310, for #307. The app asks for a `latest` row with `getLatestMedia`, the user, the types and the
limit, and no library. On the beta, for an account that opens every library, Jellyfin 10.11.11
answered it with 1 movie, 12.4.0 and 13.0.0 with none, so the app hid the row. The Latest Movies row
of "Watching, then new" is now an `items` row, movies sorted by `DateCreated`, descending, which the
app asks for with `getItems` and `recursive: true`: 20 movies, newest first, on all three. A server
that loaded the example before keeps its row.

The same pass found the "Recently Added" row of "Libraries first", a `latest` row with no type,
filled with series, seasons and episodes only on 12.4.0 and 13.0.0, where 10.11.11 gives 18 movies
of 20. An `items` row would list every episode on its own, so it stays, in #311.

`release-notes-0.70.0.md` follows the release text again: on 2026-11-25 the release got shorter
highlights and its pull requests in a folded list. #306, the master switch over the player's
gestures, waits for streamyfin/streamyfin#2440 to land in the app before it is merged.

## 2026-11-25, the empty playback quality is the app's own default

The app's Auto quality (streamyfin/streamyfin#2388) measures the connection to the server and
becomes the app's default. It reads the plugin's empty `defaultBitrate`, which Jellyfin leaves out
of the JSON, as that default. The plugin labelled the empty value Max, so the form now says Auto,
and Max is a member of `Bitrate` of its own, sent to the app by its key, `Max`, which the app finds
in its qualities whatever its version. It is stored as the largest `int`: 0.70.0.0, rolled back to,
sends a stored quality as its number, and the app takes that one as a cap no stream reaches, where 0
was a cap of 0, which Jellyfin's transcoding raises to 64 kb/s.

CodeRabbit's review of the app pull request found the case this leaves: an administrator who
locked the empty value meant Max, the only meaning it had. At its first start 0.70.1 locks
such a quality at Max, once, behind the `locked-max-bitrate` marker, so that an administrator who
locks the app's default afterwards keeps it. At the server's level an unlocked empty value was the
app's default then too, and stays empty.

A group or a person who held it empty is set at Max at that start too, locked or not, as those
levels win over the server's and hold only what an administrator picked there: the released app
pre-filled Max from an unlocked empty value. A row that does not parse is left as it is and
logged, and so is one whose save fails, so neither holds back the rows after it nor the marker: a
second pass could not tell an old empty value from the app's default chosen since. A backup says
its empty quality is the app's Auto (`emptyBitrateIsAuto`) once the carry-over is done: a file
without it is older, or was taken before, and its restore carries it the same way.

The full review of #305 found the rollback, the unlocked rows above the server, the failed save and
the backup taken too early. It also found what this leaves: an administrator who goes back to
0.70.0.0 and chooses Max there stores it empty, and the marker keeps the next start from carrying
it, which the 0.70.1 notes say. Its other points were wording, and two it left: the routes'
wiring to the carry-over is reached by no test, and the app's reader of `Max` takes that key only,
which only the plugin writes.

This waited for 0.70.0.0 and goes out in 0.70.1. Its line moved from the 0.70.0 notes, kept as
published, to `release-notes-0.70.1.md`.

## 2026-11-24, the generator reads the app's develop again

The weekly App parity check had failed since 2026-11-02 on an error rather than on a difference, so
it said nothing about what the app had moved. Three things in the app's develop stopped the
generator, one behind the other. The default of `autoBitrateTtlMinutes` is
`BITRATE_DETECTION_TTL_MS / 60_000` (streamyfin/streamyfin#2388), a constant of another module
divided, and the generator only ran arithmetic on literals: it now works out `+ - * / % **` when
both sides read as numbers, wherever they come from. `normalizePluginValue` now returns
`AUTO_BITRATE` for the empty quality the plugin sends, and the generator handed it three names: it
now gets every name `settings.ts` imports from the app's own modules, each read from its source the
first time it is asked for, so the next import needs nothing here, and the note on `defaultBitrate`
says null is Auto. A package's code is still not run for it. Arithmetic on a built-in such as
`Math.PI * 2` goes to `runPure` as before.
Last, the TV settings screen moved to `app/(auth)/(tabs)/(more)/settings.tv.tsx` with the Expo SDK
58 move (streamyfin/streamyfin#2458), and `CHOICES` still named the old path.

The manifest is not regenerated here. The app's develop now has five settings the plugin does not
declare, `autoBitrateAdapt`, `autoBitrateInNetworkMin`, `autoBitrateRatio`, `autoBitrateTtlMinutes`
(streamyfin/streamyfin#2388 and #2482) and `matchRefreshRate` (streamyfin/streamyfin#2418), and Auto
as its default quality, which #305 brings in. Until they are declared the check fails on that
difference, which is what it is for. The app now runs the generator on each of its own pull
requests too, so the next one is seen before it lands.

## 2026-11-24, 0.70.0.0 released

The last pass ran on the beta with release candidate 7 (develop 15c92e3) and the app as the stores
have it, 0.55.2, on an iPhone and on a Google TV Streamer. The locks reached the app: on the TV, a
group's forward skip locked at 45 and the server's rewind locked at 20 moved a paused video by 45
and 20 seconds, and a locked subtitle row showed greyed out, passed over by the focus. Back during
playback still asked "Stop playback?" on 0.55, as #303 expects of the apps before 0.56. A movie
requested in Seerr arrived, and its message reached the iPhone without the folder's ids, as #298
meant. The steps that need the app 0.56 were not part of it, nor were an Apple TV and an Android
phone, for want of one.

#121 went into main as a merge commit, the one merge here that is not squashed, and main's tree
after it was develop's at 15c92e3, the candidate tested. Create release, with 0.70.0.0 typed in
since the computed number would have been 1.0.0.0, published both builds. The manifest has their two
entries, `targetAbi` 10.11.9.0 and 12.0.0.0, and a fresh Jellyfin 10.11.11 and 12.4.0 each
installed its own build from the catalogue. `release-notes-0.70.0.md` now holds the text as
published, with screenshots of the released build and the changes sorted by kind. The merge closed
the 22 issues #121 named that were still open.

The pass left two things for later. The "Watching, then new" example of the Home tab, new in 0.70,
has a Latest Movies row that stays empty on Jellyfin 12 and 13, since Jellyfin answers no movie for
it without a library (#307). And a movie Jellyfin adds twice, when a library walk removes a folder
item of its name and adds the movie again, is announced twice, as 0.68 did too (#308).

## 2026-11-24, the app 0.56 on stopping playback and on casting

#303, after the weekly App parity check failed on the morning of 2026-10-26. Two pull requests had
reached the app's develop on 2026-10-21. streamyfin/streamyfin#2317 adds
`confirmBeforeStoppingPlayback`: on Apple TV and Android TV, Back now stops playback straight away
unless it is on, where the apps before 0.56 always ask "Stop playback?". It is declared without a
default, like the four other settings of the app 0.56. streamyfin/streamyfin#2075 casts through
Jellyfin's own receiver, which runs the playback negotiation itself, and drops
`enableH265ForChromecast` with the two Chromecast device profiles it picked between. The 0.55 apps
in the field still pick their profile from it, so it stays, in `KeptForAppsInTheField` beside
`maxAutoPlayEpisodeCount`, and its description says it is for the app before 0.56.

The full review found that leaving the manifest also left its declared default unchecked: flipped
to `true`, every parity test still passed. A test now holds the declared default of a kept key to
the one `AppDefaults` keeps for the apps in the field. The two lists of kept keys, and their
defaults copied from the app's source, are still written by hand: #304.

Seen on the beta's 12.2.0 test instance, the release candidate's DLL swapped for the branch's and
put back: 94 fields in the settings form instead of 93, the new one under Playback controls, Video
player, and the setting reaching an account that is not an administrator as
`{"locked": true, "value": true}` once locked, then absent again.

## 2026-10-22, a new title's message without its folder's ids

#298, from the pass on the beta. Until its metadata names it, Jellyfin names a new movie after its
folder, and a new show too on 10.11, and on 12 for a folder without a year, with the ids Radarr or
Sonarr write there. A new item message goes before that, so since 0.46 it could read
"Nosferatu  [tmdbid-653] (1922)". It now leaves out what Jellyfin itself reads as an id in a folder
name, `tmdbid`, `imdbid`, `tvdbid` and the others in any of the brackets Jellyfin 12 reads, and an
IMDb id on its own, and gives a bracketed year once, through the `NameAndYear` wording. Nothing else
in a name changes: the old strip of every number in round brackets, which took "(500)" out of
"(500) Days of Summer", is gone. The Playback started message, which names a movie or an episode's
show the same way, changes with it.

Three full reviews and CodeRabbit shaped it. The first version read names with
`ILibraryManager.ParseName`, which drops real words: "Step Up 3D" became "Step Up". The second
cleaned only a name still equal to its folder, which Jellyfin 10.11 breaks by changing the dots of a
show's folder name, and gave a year twice after a tag. The third held the message until Jellyfin
named the title; its review found that the hold for the name and #289's hold for the id shared one
deadline, which brings #289's second message back when a metadata provider fails. That hold is #299,
a draft for after 0.70, with the review's eleven findings as its checklist. CodeRabbit then found an
IMDb id a word runs into taken with the space before it, and a name that is only its year given that
year twice.

Seen on the beta's 10.11.11 and 12.2.0 test instances with a stand-in for Expo, RC 5 beside the
branch: "Faust  [tmdbid-10728] (1926)" became "Nosferatu (1922)", "Sunrise  tt0018455 (1927)"
became "Metropolis (1927)", and on 10.11 a batch of "Zzyzx Other Show (2008) [tvdbid-999999992]"
became one of "Zzyzx Test Show (2008)".

## 2026-10-21, one message when an awaited title arrives

#294 closes #289. A person who waited for a title got "Now on the server" and the new item message
about the same title, "Movie added" or the batch of episodes the show arrived with. They now get the
first one only. The record of who was told is kept a little over a day instead of deleted, and the
new item message leaves out the people it names: told about this item during its arrival, about
another copy of the title in another library within the hour, or held back by a pause until the
task tells them.

The id is what says who waited, and a movie's message went before its metadata brought it. Where
the message may leave somebody out, a person waiting for a title of its kind, one a pause holds
back, or one told about such a title within the window for copies, a new movie's message or a new
show's batch now waits for the title's TMDB or TVDB id, or for its metadata to come without one,
which Jellyfin marks by stamping `DateLastRefreshed`. That is ten minutes at most, a wait "Wait for
the title's id" on the Item added card sets. Everywhere else the message goes at once, as before,
since Jellyfin brings a new title's metadata in a walk over its whole library, minutes on a large
one. A message still waiting, and a batch still gathering, go out as the server stops.

Four full reviews, after CodeRabbit's, shaped most of it, and each case was seen on a throwaway
Jellyfin 12.2 before and after. The first version held every message without an id for ten minutes
whoever waited, dropped held messages on a restart, matched who was told by item, so a 4K copy sent
the second message anyway, and told nobody when Expo did not take the awaited one. The second sent
again an awaited message Expo refused for what it is, every 15 minutes with no end, and one Expo may
have sent, which could reach the person twice. The third sent an awaited message to more than a
hundred devices as one send, which took the answer to the first request for the whole. The fourth
found a mistake of the third round itself: holding every new title's message until its metadata
made every server's messages minutes late on a large library, so the hold went back to where
somebody may be left out. It also found a batch dropped whole when one of its episodes was replaced
while it waited, and a message held just after the server stopped that never went. A fifth review,
cut short, left three smaller things for later, none of them a blocker: #297.

Worth remembering: a send to Expo is told again only when Expo said it did not take it, a 429 after
its retries, or never got it. Everything else, a 5xx, a timeout, an answer lost on the way, may have
gone out, and Expo takes no key to tell a second send from the first. Jellyfin saves a new item once
before its first refresh asks for the ids, unstamped, so an update is not the end of the metadata.
And Jellyfin's item cache keeps the copy it read: `UpdateItemsAsync` does not put the updated item
back, so a later read can hand back the title without the ids its refresh saved.

The titles watched for their ids are still forgotten on a restart, as since #225: #295. A new item
message is still decided on an item Jellyfin has not rated yet, wherever it goes before the
metadata: #296.

## 2026-10-20, two last fixes from the pass on the beta

The pass on the beta before 0.70.0 found two things worth fixing before the release.

#290 makes the cross that hides a tab's legend a 2rem square, which is 29.75 px in Jellyfin's
dashboard since its root font size is 14.88 px, set in the banner's corner on whichever side the
dashboard reads from, so it stays in place in a right to left language. The logo on the plugin's
card leaves more room around itself.

#292 is about the wait between two of the same event, the "Recent event threshold". Both tabs
offered it on every event, but only five events read it, a session started, a playback started, a
failed task, a changed plugin and a refused sign in, and only the server's own: no caller ever
resolved a group's or a user's. The Notifications tab now offers it on those five only, with each
one's own wait shown when it is empty, and the Targeting tab no longer offers it. Working on it found
a crash, a session or playback start with no block of its own in the configuration throwing and
losing the notification a group had turned on, and a cleanup that cut one event's long wait short
with another's. Two full reviews and CodeRabbit's then found the branch's own mistakes: a wait that
is not a number failing the save with "Error processing request." instead of saying why, a cleanup
that overflowed on the longest wait, a wait greyed out while it still applies, a level that kept
a negative wait no longer saving from a tab that had lost the field to fix it, and a raised wait
not reaching an event already sent. Two small leftovers, neither losing a notification in normal
use, are #293.

Worth remembering from #292: a field taken off a tab can leave behind a check the tab can no longer
satisfy. Every value the tab still sends back has to pass the same checks with nothing on screen to
change it.

## 2026-10-20, the app's half landed

The app's side of P2 and P4.5 is on the app's `develop`, through its merge queue.
streamyfin/streamyfin#2004 reads the settings the server resolved for the person, on
`v1/config/resolved`, and falls back to `config` when a plugin older than this release answers
404 there. The fallback goes once the app requires 0.70.0 or newer, at the earliest two app
releases after 0.70.0 is out, as written down in streamyfin/streamyfin#2281.
streamyfin/streamyfin#2076, streamyfin/streamyfin#2216 and streamyfin/streamyfin#2244, merged as
one stack, tell the plugin each device's language and server, give each person a screen to choose
their notifications, and let them wait for a title from its Seerr page. With them, P2 and P4.5
are complete.

The review of streamyfin/streamyfin#2244 asked what a person gets when a title they wait for
arrives while they keep new movies and episodes on: both messages, the new item one and the
awaited title one, since neither path looks at the other. One message instead of two is #289,
after this release.

## 2026-10-16, the last bugs before the release

The release notes say what each person chooses about their own notifications, and that a server
moved to Jellyfin 12 keeps the build for 10.11 until the next release, a build that runs there
(#278), and that the notification route answers 502 when Expo took none of the notifications
(#287). CodeQL's alert 18, a cache poisoning warning on the unstable build's version step, was
dismissed as a false positive: only people who can write may start that workflow, the step
before it refuses a ref that is not already on `develop`, the job's token only reads, and no
step restores or saves a cache.

A group name stays on one line and within 100 characters a person sees, its spaces trimmed as
the page trims them, and names stored before that are repaired at start-up and logged; the store
itself refuses a name the routes refuse, so a restored backup stores the same names. A group
deleted twice at once answers 204 both times, and members sent for a group deleted meanwhile are
not stored. The countdown that gathers a season's episodes no longer ends the server's process
when the series is gone, nor reads its list while the scan adds to it (#280, closes #277 and #248
with #121, and part of #242).

The example text earlier versions stored where a value goes, `Enter jellyseerr server url` and
its kind since 0.38, is taken out of the stored configuration at start-up and named once in the
log, before the block Seerr's settings were once stored in is folded, so the text in the block
no longer writes over a real address beside it; the app no longer receives it as an address or a
library. A document still holding it is refused by name, a key written twice in one mapping is
refused with the place of the second, and Seerr's block and its key a space apart agree (#281,
closes #279, #263 and #266 with #121).

The notification routes await the send to Expo, so a slow Expo no longer holds the threads the
whole server shares, and the build refuses every way of waiting on a task (BannedSymbols.txt). A
disabled or deleted account is told nothing on that route either, as on every other; a send
Expo took nothing of answers 502 instead of 200 with nothing in it; and the store holds a device's
token, language and server address to the route's rules (#285, closes #246 with #121, and part of
#242).

A rerun of the unstable build finds the draft its earlier attempt left, uploads the zips that
differ and publishes it, and leaves a draft somebody else made, or two releases on one tag, as
they are; the zip no longer ships Json.NET Schema, which nothing in the plugin calls, and a check
holds `packages/` to the libraries the plugin uses, at the versions it references (#286, the
first point of #250 and of #244).

A refused save on the Application or Home tab puts back only the settings its edit changed, so a
change another tab made meanwhile stays, and a save the server stored whose answer was lost, a
proxy giving up on the way back, is read back from the server instead of being undone by the next
save from any tab. Every answer is settled against what the server is known to hold, each setting
compared the way the server writes it back. Save waits for the answer, only what was sent is marked
saved, and nothing is sent while the configuration could not be read, where the Home, Notifications
and Other tabs stored their part alone over every other setting. A tab's controls answer after a
visit to Jellyfin's home screen, and the settings form reads a refusal's sentence as JSON (#282,
closes #262 with #121, whose Yaml half is #284, and part of #242).

The build for 10.11 starts on Jellyfin 12 again. The repair of the group names called
`ExecuteUpdate`, whose argument EF Core 10 changed, and a server moved from 10.11 to 12 keeps
that build until the next release: on 12 Jellyfin marked the plugin Malfunctioned. The repair
loads and saves the groups, the build refuses `ExecuteUpdate` in both of its shapes, and each
start-up step runs on a context of its own, behind a try around its call, so a step the host
cannot compile costs a warning rather than the plugin (#288, found by the scenario that moves a
server from 10.11.11 to 12.2 on the final release candidate; #247 holds the check in CI that
would catch the next one).

## 2026-10-15, what rehearsing the release found

Before 0.70.0.0 (#121), the release was rehearsed on throwaway servers, 10.11.11 and 12.2 among
them, the routes were fuzzed from their OpenAPI description and every change went through a
review. What that found landed today, each with its tests and a proof on a server:

- **Cutting the release.** The build job now gets the version the release is cut as, where it
  built 1.0.0.0 and then failed on its manifest, and a version the workflow refuses stops the run
  (#235). A release whose first run pushed its tag and then failed is finished by a rerun, and
  the tag and `main` go out together or not at all (#237). `make test` runs in Release, as the
  release builds, where one test failed in Debug and would have stopped it (#240).
- **The Yaml editor.** The first requests for `config/yaml` after a restart, made at once, no
  longer answer 500 (#236). A document that sets nothing, `{}` or a setting with nothing under
  it, is refused instead of replacing the configuration with nothing, NaN and the infinities are
  refused by name, and a `null` in a list of notifications no longer fails the others (#257). The
  emptiness is judged on the document as written, read event by event: its first version
  followed aliases into themselves, and a document of two lines took the server down. The Yaml
  tab keeps the configuration when a save is refused and takes what the server stored (#260),
  and a document written with Seerr's block is stored as the keys alone (#261).
- **The API.** A group name already in use answers 400 instead of 500, and a push token has a
  length bound (#243). The plugin is out of Jellyfin's API document, which three of its type
  names broke for the whole server (#256). A refused group name and the plugin a restored backup
  names are logged on one line, every control character out, so neither writes an entry that
  reads as the server's or hides one behind an escape sequence; the warning about a settings
  level that cannot be read cleans its name the same way (#276, CodeQL's log forging alerts 19
  and 20, and its review).
- **Notifications.** The sentences an administrator rewrites are the ones sent (#239). A
  person's choice about an event or a library they are not offered for a while is kept, where
  their next switch erased it and the notifications came back once it was offered again; a
  library the server deletes is forgotten, and the most a person can turn off is counted on what
  is kept (#274, found reviewing the app's Notifications screen, streamyfin/streamyfin#2216).
- **The app 0.56.** Its four new settings are declared, and `maxAutoPlayEpisodeCount` stays for
  the 0.55 apps that still read it (#264).
- **Jellyfin 12 with the 10.11 build.** Jellyfin offers no update for a version it already has,
  and both builds of a release share their number, so a server moved from 10.11 to 12 keeps the
  build for 10.11. For You and My Media answer there again instead of 500 (#241).
- **The drawer's mark** shows on Jellyfin 10.11 too, where the drawer draws the Folder icon for
  every plugin whatever the plugin asks for (#268).
- **The tests.** A test's cleanup emptied every SQLite pool while other classes ran, which failed
  a build now and then; it empties the pools of its own databases only (#269).
- **Ahead of the app.** The three settings of the app's coming next episodes downloads,
  streamyfin/streamyfin#2275, are declared before any app reads them: no default, a sentence on
  the dashboard that no released app reads them yet, and Wi-Fi only as the network a lock without
  a value takes (#259, from a contributor). Showing which app version reads a setting is #271.
- **CI.** The build can be started by hand on a branch, `gh workflow run build.yml --ref
  <branch>`, and a run started by hand never cancels the build of a push (#270). On `main`, the
  PR title check, which every pull request runs from there with a token that can write, takes
  its two actions by commit instead of by a tag and a branch, as on `develop` (#275).
- **The release notes** say what reaches an administrator's app, what each app gets and what
  Jellyfin 12 changes, with the view ids measured on a server moved from 10.11.11 to 12.2 (#267).
- **Translations.** Crowdin's weekly sync brought the two sentences #233 added, in
  Luxembourgish and Traditional Chinese, and reworded twelve Luxembourgish ones (#251).

Left for later, each with its issue: the views Jellyfin 12 gives new ids (#255), the two ways
the pages save (#262), a Seerr address that differs by a space (#263), the enums the parity
check does not compare (#265), a Yaml key written twice (#266), the server and the user a
notification is for, which a button needs to act on the right account (#273), what the
review of #276 found around group names and the titles in the log (#277), and the placeholder
addresses earlier versions stored, which a server upgraded from a default configuration still
serves as its Seerr address (#279, found by the final candidate's run).

## 2026-10-08, Crowdin's sync opens its own pull request

Since the first run on 2026-10-05, the weekly Crowdin sync uploaded and downloaded but could not
open its pull request: GitHub refused it with a 403, since the repository did not let Actions
create pull requests. That setting is on now, and the run after #233 opened #234 by itself,
twelve Luxembourgish sentences corrected. The sentences #233 added go through Crowdin like the
others.

## 2026-10-08, a person is told when a title they wait for arrives

Seerr tells the person who requested a title when it is available, and nobody else. Somebody who
wanted the same movie, or a movie an administrator added by hand, heard nothing (#225). A person
can now wait, from their own account, for a movie or a show that is not on the server yet, and is
told when it arrives, however it arrives (#233).

A title is matched by its TMDB id, or for a show by TMDB or TVDB, the ids Seerr and Jellyfin
share, and a show counts as arrived with its first episode. An item has its ids when it is added
only if its folder carries them, so one added without is kept for a day and settled by the update
that brings them, its own or one of its episodes'. Every waiting row is settled in the database's
write lock before anything is sent, so a season arriving at once tells each person once.

The alert goes past the person's other choices, since they asked for the title by name: new items,
a library or a show turned off do not stop it, as long as they can open what arrived. A pause holds
it, and a task every 15 minutes sends what the pause held once it is over, each arrival on its own
so one that fails to send does not lose the next. The event is on by default, and an administrator
or the person can turn it off like any other. The backup carries what each person waits for.

The app's half, a button on Seerr's pages and a list in the Notifications screen, comes on top of
streamyfin/streamyfin#2216.

## 2026-10-07, a restore checks the whole file and keeps the notifications

A backup file with the same user twice, two groups with the same id or name, or an empty entry
passed every check a restore made before writing (#228). The configuration was saved, then
writing the levels failed on a unique key, so the route answered 500 and left the server with
the file's configuration next to its old groups. Those files are now refused before anything is
written, with a sentence that names the repeat (#230). Names are compared the way the database
compares them, so "Kids" and "kids" stay two groups.

Fixing it showed the restore dropping what each group and each user says about the
notification events, which arrived with #191: the file carried the groups' but not the users',
and the restore wrote neither back. A server restored from its own backup lost every
notification aimed at a group or a person. The file now carries both and the restore writes
both back, after checking them the way the pages do, for the users this server has (#231).
Building the rows a restore writes moved into `ConfigurationBackup.ToRows`, so it is tested
without a server.

The two went in as one stack on GitHub, #231 on top of #230, merged together.

## 2026-10-07, Seerr reaches the app as its block only

The app no longer receives Seerr under the three flat keys `jellyseerrServerUrl`,
`jellyseerrApiKey` and `autoLoginJellyseerr`, only as the `seerr` block, on both routes it
reads its settings from (#227). That completes P6.1. The flat keys stay what is stored, what
the Yaml Editor shows and edits, and what validation and the targeting levels read, so an
administrator may still write either shape. An administrator's app gets the block too: their
configuration was served as stored, which holds Seerr only as the flat keys, so CodeRabbit's
review had the JSON they receive written from a copy that carries the block.

The block has been served beside the flat keys since #198, and the app reads it since
streamyfin#2104, first published in 0.55.0. The removal waited as a draft until the oldest app
in service would read it. On 2026-10-07 the maintainers took 0.55.0 as that oldest app, so an
app older than 0.55.0 loses Seerr with this release.

## 2026-10-07, a switch no longer takes back a notification's button

A review of the app's screen, streamyfin#2216, found that its switches sent every choice back,
the pause and the muted shows as the screen last saw them: pausing from a notification's
button, then moving a switch on a screen opened before, took the pause back without a word, and
the same went for a show turned off from its notification (#229). The person's update now
replaces the events, the libraries and the followed shows only, read and changed in one step,
and the pause and the muted shows keep their own routes. Neither route was in a release, so no
client broke, and an app that still sends them has them left out.

The same review made the app act on a notification's show id only when it is an id, since
anyone holding a device's push token can send a notification, and end on what the server kept
when a change fails. Both are in streamyfin#2216.

## 2026-10-07, each person chooses their notifications

P4.5 landed (#226). A person now narrows, for themselves, what their levels send them: a pause
of 1 hour to a week or until lifted, each event on or off, the libraries whose new items they
skip, the shows they turned off, and which shows count as followed, favorites and started ones
by default, whose new episodes arrive even with new items or their library off. The choices
live in a table of their own, apart from the user level an administrator writes, behind six
routes on the caller's own account and never an API key's. Messages now carry their family as
the Android channel, a category for their buttons and an iOS thread, and a channel or buttons
only go to a device that said at registration it shows them. New items are matched to their
library by whole folder, which also fixed the server's own library filter. The Targeting tab
shows what a person chose, and the backup carries it.

The review before merging found what the person's routes did with two changes at once, two
buttons tapped in a row or two devices of one account: each read the choices before the other
stored them, so one change was lost, and a first change failed on the row the other was adding.
A change is now read, made and stored while the write lock is held. A restore refuses a file
with one person twice, or with longer lists than a person can keep, and whether somebody
follows a show is asked last, since asking costs library queries on every new episode. The same
review showed that a file with one user or one group twice already stopped a restore with a
500, after the configuration was saved; that predates P4.5 and is #228.

The app's screen is streamyfin#2216, a draft until streamyfin#2076 lands and a plugin release
carries these routes.

## 2026-10-06, a build without a warning

The last nine warnings a build of `develop` printed were tests blocking on a task with `Wait`
or `Result`, one of them added by #216 (#223). They await it now, and both targets build from
scratch with no warning. The long list in a Security run on `main` comes from the 0.68.1 code
still there, which the rewrite replaces.

## 2026-10-06, the dashboard from afar

Moving between the plugin's tabs no longer waits on the network a second time (#222). What a
tab is drawn from, the settings and notification forms, the events, the cultures and the
version, the schema, the libraries and the Home tab's examples, is kept five minutes in the
dashboard's memory, and once a tab has drawn, what the other tabs start with is fetched in the
background. Only descriptions are kept, never the configuration, which every tab reads again;
a save of the configuration forgets them, and a failed request is never kept, which the review
caught for the cultures and the version. The Home tab asks for its three answers at once and
the Notifications tab for its two. At 120 ms of latency, the Home tab went from 0.8 s to
0.19 s and the Notifications tab from 0.8 s to 0.29 s.

## 2026-10-06, the README for 0.70

The README describes the plugin as the rewrite left it (#220): what it is and needs, a table of
its features, a screenshot of every tab taken on a throwaway Jellyfin 12.2, the install paths,
the way back to 0.68.1.0, a quick start tab by tab, configuration examples and the
integrations. The release notes of the 0.70.0 preview are drafted in
`docs/rewrite/release-notes-0.70.0.md`, their images linked from `develop`, so the text can be
pasted into the release as it is.

The weekly check that the manifest still matches the app's settings also runs from `main` now
(#221), where a schedule has to live; its first run there found the manifest current.

## 2026-10-06, the Home tab, and editors where values were typed

The Home tab says what it does (#217): a home screen saved there replaces the app's own, every
section is one row scrolling sideways, filled by one source, and the kinds have plain names, each
with a line saying what fills the row. A section starts from one of three examples the plugin
ships, which a server test holds to the schema; nothing is saved before Save. Sections are
dragged by a handle onto another card, or moved by their arrows, which keep the focus, and both
moves are read out. Beside the list, a preview draws the rows in order, with posters or wide
cards as each row says. A section's library is picked by name from the server's libraries; on
next up and recently added it only decides who sees the row. An empty list of sections is now
stored and served as no list, so a group whose home is empty leaves its members the app's own
home screen rather than a blank one. With it, P5 is complete.

The Application tab stopped asking for typed values where the app offers a choice (#216). The
app language is a menu, the device's own language first, then the app's 34. The hero carousel's
filters are boxes, the library options are fields, with the titles greyed out under the poster
style as the app's sheet does, and the libraries to hide are boxes named after the server's
libraries. Every setting the app has a default for, 77 of the 86, gets a Reset at the end of its
line that says the value it puts back and follows what is typed. Where the plugin declares no
default, so as not to push one to every user, the value comes from the app's own source:
`AppSettingsManifest.json` moved from the tests into the plugin, which reads it at run time. The
Yaml tab's descriptions name the values a list takes, and that the libraries to hide are ids.
`app-parity.yml` regenerates the manifest from the app's `develop` every week and fails when the
app has moved; its schedule only fires from `main`, which gets the file in a pull request of its
own.

## 2026-10-06, the Application tab matched to the app

The Application tab offers what the app reads, the way the app offers it (#215). Four settings
the app declares in its type but reads nowhere are gone: the device profile, the media list
collections, the popular lists and the titles on the home screen. So is the video player, which
picked the engine and the controls for every platform at once, so that ExoPlayer, which Android
TV needs for HDR, also took every iPhone off the native controls; the two switches that each
name one platform stay. The auto play episode count went too, being the counter the player
keeps against the maximum rather than a setting. A configuration an unstable build stored with
any of them still loads.

Labels and order follow the app's pickers, and eleven numbers take the bounds of the app's
steppers and option lists. The subtitle size had the wrong ones: it is a percentage here and a
scale in the app, which reads anything under 10 as a scale, so the old range let a 5 through as
five times the normal size. A value a level already stores outside the new bounds is left
alone, since every tab saves the whole configuration and a restore checks every level; only a
value that changes is held to them.

Descriptions and Keys are on every tab that lists settings, with one remembered choice. The
legend is a banner of its own at the top of the Application, Targeting and Notifications tabs,
in the shape each tab's rows draw: the three states beside the boxes, a level's states, the
boxes alone. Its cross closes it on that tab only. A maintainer went through all of it on the
beta server, on Jellyfin 13.0.0, with #216 and #217, which merge next.

## 2026-10-06, the drawer's mark, and Jellyfin 13

The plugin's row in the dashboard drawer shows its mark the way the icons beside it are drawn
(#219): one colour, on Material's 24 px grid, the play triangle as a 2 px line and the wave
filled below it. It is a mask filled with the row's own colour, so it follows the theme, hover
and selection. It still comes through File Transformation; without it the row keeps the
Material glyph. A maintainer picked it among four marks drawn from the base logo, each tried in
the drawer of a real server.

Jellyfin 13 was checked against its newest prerelease (#218): the `jf12` build compiles against
13's own assemblies with no error and no warning, and runs on a 13.0.0 nightly and on a
throwaway server upgraded from 12.2. `master` still targets `net10.0` and pins EF Core 10.0.11,
so a `jf13` target would differ by a package version and a `targetAbi` only, and waits for
13.0.0 on nuget.org. `Compat/README.md` now says how to compile against a prerelease without
the feed's token. #202, which the NuGet watch opened for those prereleases, is closed.

## 2026-10-06, the dashboard's wording, and the Yaml schema

The texts the admin pages show were proofread while taking the 0.70 screenshots (#214): two
descriptions were not English, Jellyfin was lower case in places, and the last Title Case names
now follow the sentence case of the others. The default home configuration titles the next up
row "Next Up", as Jellyfin does; only a fresh install gets it, since every running server stored
its sections at its first start.

The Yaml editor flagged `enabled`, `recentEventThreshold` and `enabledLibraries` under
`itemAdded` on every configuration, because the schema described the event as `allOf` two
closed objects. The schema now flattens each settings type into one object. Flattening also
reached `SerializableDictionary`, which derives from `Dictionary`, and closed a custom
section's `query` and `headers`; the review caught it before the merge, and the dictionary
stays out of the flattening. A test now validates every shipped example against the schema the
editor uses. Besides that regression it found older mistakes in the examples: notification
keys in a casing the plugin no longer writes, `autoRotate`, which the app renamed and the
plugin no longer declares, numbers where the schema names an enum value, and booleans in a
query map whose values are strings.

## 2026-10-05, the notifications translated on Crowdin

The notifications' sentences are translated on Crowdin now (#212), in the app's Streamyfin
project rather than in one of their own: its translators and its languages are already there,
and its translation memory and glossary keep the plugin's words the same as the app's. The
plugin has the `jellyfin-plugin-streamyfin` folder there, one file, `Strings.resx`, 52
sentences. The first round fills all 29 languages .NET can build a satellite for (Klingon is
the project's thirtieth, and excluded), with every placeholder checked. The Mexican Spanish
written here by hand went into Crowdin's Spanish, and `es-MX` falls back to `es` now.

The files are named after .NET cultures rather than Crowdin's codes, because the resource
manager only walks up from a culture to its parents: a device that says "zh" or "pt", which is
what the app sends, never reaches a file named `zh-Hans` or `pt-PT`. `crowdin.yml` writes
zh-CN to `zh`, zh-TW to `zh-Hant`, pt-PT to `pt` (the app reads a bare "pt" as European
Portuguese), keeps `pt-BR`, and puts the rest under the neutral culture, `es`, `sv`, `nb` and
so on. A device saying "no" is stored as Bokmål, which .NET keeps apart from "no". A test
fails on a file named after a region, so a language Crowdin adds later gets a mapping rather
than a file nobody reaches.

The administrator notifications take the words of Jellyfin's own activity log in each
language, set on Crowdin, so the dashboard and the phone say the same thing. Three of
Jellyfin's translations say something else and were not copied: the Czech locked out sentence
says unlocked, the Traditional Chinese task title says plugin task, and the Vietnamese one
leaves "User" in English.

The sync works as in the app, with the same action (v3.3.0, CLI 5.3.0). A push to `develop`
that touches `Strings.resx` sends the English up, and a weekly run early on Mondays (02:40 UTC) and a
manual one bring the translations back as a pull request against `develop`. A schedule only
fires from the default branch, so the same workflow file went onto `main` in #210, where it
checks out `develop` whichever branch started it. Translations are never uploaded from here:
the files are Crowdin's output, and sending them back could only replace newer work with an
older copy. A pull request the action opens starts no CI by itself, as in the app; closing and
reopening it starts the build.

Two things the work turned up. An episode without a season number was announced as the
literal word "SeriesEpisode" in every language, because the code asked for a key the resources
spell "Series Episode" (#211); a test now reads the sources for every key they name. And a
translation that `string.Format` cannot read used to throw inside the event handler, losing
the notification for every device in the batch; it now gives way to the English sentence,
with a warning in the log.

The first run after the merge found two things. GitHub Actions is not allowed to open a pull
request in this repository: the run uploaded, downloaded and pushed its branch, then got a 403.
The setting, "Allow GitHub Actions to create and approve pull requests", is on in the app's
repository and needs an administrator here; until it is ticked, a run that finds new
translations stops after pushing `l10n_crowdin_translations`, and the pull request is opened by
hand. And the English file uploaded while the project was set up had lost its `<!-- region -->`
comments, which Crowdin writes into every translation, so all 29 files came back with them. #213
took them as the run wrote them, and closed the locked out region under its own name rather than
as SessionStartEvent. The run that #213 started, and one started from `main` the way the
schedule starts it, both found nothing to commit.

Checked: 754 tests on both targets, the action's CLI run locally against the project, a clean
`make zip` with 29 satellite assemblies, and those two runs. Not checked: a notification on a
real server in a language that had none before, since the beta was out of reach.

## 2026-10-02, the parity test follows the app's Seerr rename, and the subtitle mode goes out by name

The app's Seerr stack reached its `develop` on 2026-10-01, with streamyfin#2104 among it: the
three Seerr settings are `seerrServerUrl`, `seerrApiKey` and `autoLoginSeerr` there, read from the
`seerr` block first and from the jellyseerr keys after it. The plugin serves both since #198, so
nothing broke, but the regenerated manifest no longer had the keys the plugin declares (#208).

The script that wrote the first manifest was never kept, so `scripts/app-settings-manifest.js`
replaces it, with tests. It reads `settings.ts` with the TypeScript compiler, runs the app's own
`readIntegrationBlocks` and `normalizePluginValue` rather than copying them, and stops on anything
it cannot work out. The manifest gains `wireNames`, the other names the app reads a setting under,
and the parity test follows them: a setting is declared under any of its names, its default is
compared through the name the plugin declares it under, a block carries every field the app reads
and nothing else, and `KeptForAppsInTheField` is where the jellyseerr keys go the day the app stops
reading them, since apps from before the block read nothing else.

Regenerating the manifest of 2026-08-27 from the app of that day gave back 88 of its 95 entries;
the other seven were the first script's guesses. One of them hid a bug: `subtitleMode` was recorded
as `0`, the number the plugin sends, where the app holds the SDK's string `"Default"`. The unlocked
default reached every user once as `0`, which replaced their mode and left the settings screen with
none selected, and a locked mode did nothing. #209 sends the mode to the app by name, in `v1/config`
and `v1/config/resolved`, and keeps storing the number: a build from before reads the stored mode
with a number converter only, and a rollback would have served an empty configuration. Every device
takes `"Default"` once more as a new default; an app migration that would have spared a mode picked
since was weighed and left out. Seen on a throwaway 12.1, upgrade and rollback both.

## 2026-09-30, the unstable manifest back on develop

#121 could no longer merge: `develop` and `main` had each added `manifest-unstable.json`,
so git had no common version to merge from. The prerelease workflow runs from `main` and
writes the manifest there, and `main`'s copy carries `unstable-0.68.1.59`, one entry per
Jellyfin line, while `develop` still had the empty list #165 started it with. `develop`
takes `main`'s copy as it is, the one servers read, and #121 merges cleanly again.

## 2026-09-29, a line from Seerr in the log, and the watch's single issue

Code scanning flagged the Seerr webhook mapper for writing the notification type and the
user name into the log as Seerr sent them. A line break in either starts an entry of its
own in the server's log file, one that reads as the server's. They go through `ForLog` now
(#203), which puts each run of line breaks as one space: `\r`, `\n`, `\v`, `\f`, and the
three Unicode ones a log viewer also breaks on. The two other alerts of that rule, in the
controller, log a `Guid`, which has no line break to forge with, and were dismissed as false
positives with that reason.

The Jellyfin watch opened a new issue for every weekly build of 13.0 (#193, #201, #202),
because the title names the newest build, and it put the versions in its headings. It keeps
one issue up to date now (#204): the newest if several are open, the others closed as
superseded by it, and a report written without the prerelease feed touches no open issue.
Each section is a table with a row per line and the full list folded under it. Nothing older
than 12.0 is watched: Jellyfin renamed 10.12 to 12.0 before releasing it, and the weekly
builds from before the rename are still on the feed. The schedule runs the workflow file
from `main`, so #205 carried it there; the scripts come from `develop`, which the run checks
out.

Two decisions taken on the way. Replacing the watch with Renovate was weighed and dropped:
Renovate cannot read a version set as `$(JellyfinVersion)` in `Directory.Build.props`, it
skips it as `contains-variable`, and its answer to a new line would be to raise a target
rather than add one. And the other code scanning alerts stay until `develop` reaches
`main`: the six in `prerelease.yml` are answered by the workflow itself (manual dispatch
only, a ref that has to be on `develop`, the build checking out the commit that passed that
check, no cache to poison), and the three in `lint_pr.yml` are on `main` only, pinned
already on `develop`.

## 2026-09-17, the poster in a notification

A notification about something that was added carries its poster. The app says where it
reaches the server when it registers, the address is stored beside the token, and the image
is `{server}/Items/{id}/Images/Primary?maxHeight=640` on that address. A server is reached
at different addresses by different devices, at home and away, and its own idea of its
address is the one nobody outside can use, so the address comes from the device that just
used it.

The grouping that the language introduced carries it: devices are written for once per
audience, which is now the language and the address together. Two phones in French, one at
home and one away, are two messages.

Nothing of ours travels with it. Jellyfin serves an item's images without a token, which is
what makes the image fetchable by Expo and by the phone, and what was checked on the
throwaways rather than assumed.

Proven on 10.11.11 and 12.0.0: a device registered with the server's address and a movie
added. The debug line reads
`Poster for fde12217-...: http://127.0.0.1:8097/Items/fde122178d6a3534c969b8227d6a9015/Images/Primary?maxHeight=640`,
the devices that named no server got none, and fetching that address with no token answers
`200 image/jpeg`.

A notification posted to the plugin's own endpoint carries its image the same way, which is
the half of #30 that is not about what the plugin sends itself: whoever posts it knows where
the image is and the server does not. An address a phone could not fetch is dropped rather
than sent, since Expo refuses the whole message for a bad one.

On iOS the image needs a notification service extension in the app, which is the app's half
of #30.

## 2026-09-18, the answer Expo sends back, and two settings that say what they mean

**The hourly failure.** A server was told every hour that `Streamyfin push receipts` had
failed with `'0x1F' is an invalid start of value`. 0x1F is the first byte of a gzip stream:
the request said `Accept-Encoding: gzip, deflate` and nothing unwrapped what came back,
and .NET decompresses only when it is the one that asked. Expo compresses above a size
threshold, which is why it looked intermittent: one device's answer is one ticket and
parses, while the receipts of a few hundred devices are a document worth compressing.

It cost more than the task. The answer to a send is what prunes a token Expo reports as no
longer registered and what queues its receipt, so neither had been happening on any server
whose answers are large enough. Reproduced against the real Expo on a throwaway with 150
devices registered, fixed, and the same server then answered 200 and pruned 300 rows. On
the beta where it was failing hourly, the next run after the fix completed with no error.

**P6.4, the search engine.** The app carried a rule and carried it the wrong way round: a
Streamystats URL set in the plugin forced `searchEngine` to Streamystats on every refresh,
so an administrator who had chosen Jellyfin search got it changed back under them. The
plugin states the rule now: the administrator picks, and an engine that needs a server it
has not been given is served as Jellyfin, because searching nothing is worse than searching
Jellyfin. The review caught that writing the fallback reached into the stored
configuration, since the resolver carries each level's own objects into what it hands back
and the first level is the live configuration.

**P6.1, Seerr as a block.** Seerr was renamed from Jellyseerr and the keys were not,
because every copy of the app in the field reads `jellyseerrServerUrl` by name. An alias
fixes a spelling; a block is a shape, so both go out: an administrator writes either, what
a block says lands on the keys everything else reads, and what leaves carries both. One
truth underneath, and a document that writes one setting twice and disagrees with itself is
refused rather than resolved by precedence.

The review's second finding there was the one worth having, and it was the opposite of what
it claimed: the block could not leak the Seerr key, because the redaction rebuilds the
settings from the described ones and a block is deliberately not one. What that meant is
that the block never reached a plain user, which is exactly who the app runs as. It is
built after the redaction now, from what is left, which fixes the reach and makes the leak
impossible by construction.

## 2026-09-18, the update every server will do on release day

Run before the release rather than after it. A throwaway on 10.11.11, given the published
0.68.1.0 from the stable manifest the way an administrator installs it, then handed this
branch's build in its place.

It kept everything it had: one device token imported out of the old `streamyfin_plugin.db`,
which is byte identical afterwards, the configuration imported out of
`Jellyfin.Plugin.Streamyfin.xml`, which is never written, and both migrations applied.
`config`, `v1/groups`, `v1/notifications/events`, `v1/notifications/sentences`,
`v1/for-you` and `v1/my-media` all answer, and nothing of the plugin's own is in the log
beyond those two import lines.

The whole of `develop` as it stands: 623 tests against `jf11` and against `jf12`, 187 for
the pages and the release scripts, Release builds at 0 errors on both targets, and a smoke
pass on throwaway 10.11.11 and 12.0.0 after the merges.

## 2026-09-18, a row of libraries, and a sentence written differently

**#78, "my media".** Jellyfin has the endpoint and it cannot be scrolled: `/UserViews`
ignores `startIndex` and `limit`, measured on 10.11.11, where asking for two rows starting
at the third of three answers all three with `StartIndex: 0`. The app's home rows are
infinite lists that ask for the next page as somebody reaches the end of the one they have,
so a section pointed straight at it repeats its libraries for as long as they keep
scrolling. `GET /streamyfin/v1/my-media` asks the same question the web client's home
screen asks and pages the answer. An account given one library gets that library.

**#34, the wording.** Every sentence the plugin writes can be written differently, per
language or for all of them, with the placeholders that sentence already has and nothing
new to fill them with. That last part is the answer herrrta gave on the issue: the webhook
plugin waits for an item's metadata before it fires, while this one waits for the opposite
reason, to say "eight episodes" rather than eight times "one episode".

Two mistakes are refused rather than found when the event fires, since one of them is an
exception inside a handler the server is waiting on: a sentence this server does not write,
and a wording asking for a placeholder the sentence does not have. `String.Format` refuses
`{99999999999}` the way it refuses `{2}` with two things to say, so both are refused here.

The sentences the admin page offers are read from the English resources rather than listed
beside them, which is why the raw `.resx` is embedded a second time under another name:
`ResourceManager` carries values and not the comments that say what each placeholder is.

**#29 landed with it**, and the events an administrator hands out now resolve through the
same levels as every setting. The screen marks the events that name somebody else and asks
before handing one to an account that does not administer the server.

## 2026-09-18, a row of recommendations, and a question that was never asked

Two things landed together, one asked for and one found on the way.

**#21, "for you".** The triage said Jellyfin already had the endpoint and this would be a
thin wrapper. Measured, that wrapper would have shipped a shuffle: `/Items/Suggestions`,
which the app draws as "Suggested movies", is `OrderBy Random` on `release-10.11.z` and on
`master` alike, and 10.11's `/Movies/Recommendations` builds each row with a query that
never names the film the row is about. Jellyfin 12 exposes `ISimilarItemsManager`; 10.11
exposes nothing of the kind.

What already exists and is better than any of it is **Streamystats**, which recommends by
vector similarity over the watch history and says which watched item led to each
suggestion. The app already draws those rows and this plugin already serves the two
switches that turn them on, so a server running it needs nothing from us. `GET
/streamyfin/v1/for-you` is therefore the row for the servers that do not run it, and the
only personalised one available on 10.11: the twelve things watched most recently plus
whatever is playing now, everything unwatched sharing a genre or a tag with any of them,
scored with Jellyfin 12's own weights, ordered by what several of those agree on.

The review caught the failure that mattered: with a history carrying no genre and no tag,
the two narrowing queries asked for nothing, and the server reads an empty list as no
filter, so the pool was the library. Each is asked for only when it has something to ask.

**The question that was never asked.** `shared.confirmed` read the dialog's return value.
Both dashboards return `undefined` and answer through a callback, so every confirmation in
the admin pages was read as a yes: deleting a settings group, clearing everything aimed at
one user and removing a home section each asked and then did it anyway.

    Dashboard.confirm.length === 3
    function (message, title, callback) { confirm(message, title).then(() => callback(true)).catch(() => callback(false)) }

The callback is what is read now, the promise shape is still handled, and a dialog that
answers neither way leaves the promise pending so the thing that cannot be undone does not
happen.

## 2026-09-17, the language a device is in

A notification is written in the language of the device it goes to. The app says which one
when it registers, as a BCP 47 tag, and the server stores it beside the token. A tag is
kept the way .NET names it, so `FR-fr` and `fr_FR`, which is what Android hands a client,
are both `fr-FR` and one language when the messages are written. Anything that is not a
tag is stored as none rather than refused, and a device with none is written to in the
server's language, which is what every device got before.

The sending changed shape for it. A send used to build one message and address it to
everybody; it now takes something that writes the messages in one language, and calls it
once per language among the devices it is sending to. Fifty phones in two languages are
two messages, not fifty, and the batching Expo needs is unchanged underneath.

One thing moved with it: the wait between two playback notifications was keyed on the
sentence, which now varies by language, so it is keyed on the item and the user.

Proven on throwaway 10.11.11 and 12.0.0: three devices registered, one saying `  FR-fr `,
one saying nothing and one saying `the user's language`. The first is stored as `fr-FR` and
the other two as none, and a failed task produced `Sending 2 notification(s) to N device(s)
in 2 language(s)`.

The app has to send the tag for any of this to show, which is #34 on its side.

## 2026-09-17, later still: three things an administrator should hear about

P4.4 starts with what the plugin can say. Three events, all to administrators, each with
its own switch and its own wait between two of the same:

- **A scheduled task failed**, with the first line of what it said went wrong, cut at 120
  characters since a push is a sentence and a stack trace is not.
- **A plugin was installed, updated or uninstalled**, with its version.
- **A sign in was refused**, with the name that was tried and the address it came from.
  Five minutes per address by default: a server anyone can reach is tried by machines that
  never stop, and a notification for each of those is a reason to turn the whole thing off.

The wording is Jellyfin's own, taken from the strings its activity log uses for these
events, in the four languages the plugin carries. The culture is a parameter of each
builder rather than the server's, which is what the per device language of #34 will need.

Two things reading the server's own code changed:

**Nothing publishes a task completion.** `TaskCompletionEventArgs` is never handed to the
event manager on either line: `TaskManager` raises the plain C# event and no one forwards
it, so Jellyfin's own `TaskCompletedLogger` and the webhook plugin's task notifier never
run either, and the activity log has said nothing about a failed task for years. This
listens to `ITaskManager.TaskCompleted` instead, which is what the dashboard's own web
socket does.

**Jellyfin calls an upgrade an install.** Its `InstallationManager` publishes the updated
event only when the version being installed is the one already there, a repair, so a
plugin going from 17 to 19 arrives as an install. The version being replaced stays loaded
until the restart, beside the arriving one the install adds straight away, so a copy under
another version is what says it is an update.

### Proven

On throwaway 10.11.11 and 12.0.0, with the three switched on and a registered device.
`ActivityLogRetentionDays` set to -1 makes **Clean Activity Log** throw, which reports
`Failed`: the administrators were told, and the same failure a moment later was not, since
it is inside the wait. Bookshelf installed fresh was an install, Playback Reporting at an
older version was an install, the newest over it was an update, and removing it was an
uninstall. A sign in with the wrong password was reported, and a second from the same
address was not.

A server that was already running has the three off, since its stored configuration does
not mention them, which the throwaways showed before they were turned on. A fresh install
has them on.
## 2026-09-17, after the merge: two the review found late

CodeRabbit answered #181 a minute after it landed, with two things outside the diff it had
been shown. Both were real.

**A batch nobody could check was still sent.** The message about a season counts the
episodes that arrived, and each of them is read back from the library to be checked against
a user. An episode that has gone in the meantime reads back as nothing, and it was dropped
from the list while the count still named it, so a user who could not open that episode
could be told it existed. Nothing is sent now when one of them cannot be read.

**A push still waiting for its answer moved the cutoff of one that had died.** A dead token
carries the moment the push Expo answered about was sent, and that moment was taken as the
latest of every ripe receipt for the token rather than of the dead one. A device that
registered the same token between the dead send and the pending one was deleted by an
answer that said nothing about it. The receipts are now read one by one, and only the ones
Expo reported dead give the moment.

On a throwaway 12.0.0: two episodes added, one of them deleted before the batch timer
fired, and the log says `One of the 2 episode(s) added to Gone ... is no longer in the
library, so nothing was sent`. The other half is held by tests, with a pending send beside
a dead one.

### What one owner per token was worth, measured

The build went onto a real server, a beta on Jellyfin 13 carrying 37 registrations from 16
accounts. The start removed 12 of them: six tokens were each on more than one row, and one
of those six was on six rows, five under an administrator and the last under the restricted
account the phone is signed in as now. That phone had been receiving the administrator's
notifications, session by session, for a year. After the sweep the administrator's account
had no registered device left, which is right: the device is the phone, and the phone is
signed in as somebody else.

A new movie in a library only that account can open reached it. A scheduled task made to
fail reached the two devices of the other administrator and not that phone. Neither would
have been true a day earlier.

## 2026-09-17, later: what a user is told about libraries they cannot open

### Home sections, #69

A section built on a library a user may not open was served to them all the same.
Jellyfin refuses the request that fills it with a 401, "is not permitted to access
Library", so the row stayed empty, but its title named the library. The server now leaves
such a section out of what it serves that user, on `config`, `config/yaml` and
`v1/config/resolved`.

The check is Jellyfin's own rather than a copy of it: `GetItemById` with a user answers
only an item that user may see, which covers the libraries they were given, their
parental rating and their tags, and it reads the same on 10.11 and 12 although the two
implement it differently. The library is read from every place a section can name one:
the items, next up and latest payloads, and a `ParentId` among the query parameters of a
custom endpoint, whether in its query map or in its own address, which the app sends as
written and Jellyfin binds whatever the case.

The administrator editing the configuration still gets every section, since the page
saves what it loads. And the filter replaces the home it hands out rather than editing
it: resolution passes the stored sections through by reference, so removing one in place
would have removed it for every later caller and then from the stored copy. A test holds
that, and so did the real servers: the administrator's read after the restricted user's
still listed all five.

Reading the app for this showed it ignores `parentId` on `latest` and `nextUp` sections,
so those two show everything the user may see whatever the administrator named. That is
the app's to fix. The plugin leaves such a section out all the same, since its title still
names the library.

### New items

A new movie or episode was announced to every registered device, so its title reached
people who could not open its library, or were not allowed its rating. It now goes to the
devices of the users who may open it, asked with `IsVisibleStandalone`, which is how
Jellyfin filtered its own new content notifications before it dropped them. A disabled
account is told nothing either, the administrator notifications included: Jellyfin
refuses every request such an account makes, and its devices were still registered here.
The season send also had its awaitable discarded, so a failure went unobserved; it goes
through the same detached path as the movie send now.

### One owner per push token

Review found a way around that filter. An Expo token belongs to an installation of the
app, and Expo keeps an iOS token through an uninstall and a reinstall while the app starts
over with a new device id. Someone who deleted the app while signed in, and whoever signed
in on it after the reinstall, then shared a token on two rows, and the first account's
notifications reached the second, the administrator ones included. Expo never reports such
a token as gone, so the row stayed.

A registration now removes every other row carrying its token, in the same transaction as
its own write, and opening the database leaves each token already stored on one row, the
newest. Two tests from #180 registered one token under several devices, which registration
no longer allows: the race is held with three dead tokens instead, and the test for several
rows of one dead token is gone with the state it described.

Review then found what that made possible. The two device routes were authorized and that
was all they checked: the account asking was never compared with the account the body
named, so anybody signed in could register a device under somebody else and be sent what
that person is sent, and could remove a device that was not theirs. With registration
removing the other rows carrying its token, the same request became a way to take a device
away from its owner. A registration is now for the account making it, or for whoever an
API key names, since a key is an administrator's; one that carries no push token is refused
rather than stored, since it could receive nothing and would take the other tokenless rows
with it; and a removal only reaches a device of the account asking.

The pruning of dead tokens had the other half of the same problem. Expo answers about the
installation a push went to, and a receipt is collected up to a day later, so a device that
registered the same token in between was removed by an answer that said nothing about it.
Each dead token now carries the moment its push was sent, and a row written after it stays.

Three more from the second review. The resolved settings route filtered an administrator's
own sections as well, since it passed the library question whatever the caller was, while
the configuration route skipped it for an elevated one: the question is now answered in one
place, and it is no question at all for an administrator or an API key. A registration
stamped itself before waiting for the write lock, so a push sent in between could take the
row that landed after it for the device it was sent to; it is stamped once the lock is
held. And a message about a season's episodes was authorized on the season alone, while it
names how many arrived and, for a single one, its number and its id: an episode carries its
own rating and its own tags, and `IsVisibleStandalone` looks at what it is given and its
parents, never at its children, so every episode in the batch is checked now.

On both throwaways, a token stored under the administrator and then the restricted user was
cut to the user's row at the next start, and a movie in the other library went to one of
two devices, the administrator's own. The same token registered by the administrator and
then by the user moved to the user, and the next movie went to one of three, a control
device of the administrator. The routes answered the same way on both lines: the restricted
user registering under the administrator was refused with a 403, a registration with no
token with a 400, one naming nobody was stored as the user's own, and the user's attempt to
remove the administrator's device left it where it was, which the administrator then removed
themselves. Two episodes of one season added together were sent as one message, to the
devices of the users who may open all three of the items it names.

### Proven

On throwaway 10.11.11 and 12.0.0: two libraries with a generated movie in each, and a user
limited to one of them. That user was served two of the five sections on all three routes,
the administrator all five, before and after. A movie added to the other library went to
three of four devices, and one added to the shared library to all four. A second pass,
after review, put the private library in a custom endpoint's own address, which that user
was not served either, and disabled the account: Jellyfin refused it with a 401, and a
movie added to the library it could open went to the other device only.

The same pass caught a race in the pruning of dead tokens: two sends told by Expo about
the same dead tokens at once, and the second one's delete failed. It is fixed in #180.

## 2026-09-17, through the catalogue and back

### An update the server makes by itself

The path a stable user will take, run end to end on two fresh throwaway servers,
Jellyfin 10.11.11 and 12.0.0, instead of dropping a DLL over another. 0.68.1.0
installed from `manifest.json`, given a configuration through its own Yaml tab and a
device through `POST /Streamyfin/device`, then `manifest-unstable.json` added and the
**Update Plugins** task started.

Each line took the build it can run. 10.11 is never offered the `12.0.0.0` entry and
installed the net9 zip; 12 lists both entries and installed the net10 one. At the
restart the old version was marked superseded and deleted, four migrations ran, the
configuration and the token were imported, and the old file and the old database were
left alone, the XML to the bit. The task also runs on its own at startup, so a server
carrying both repositories updates without anybody starting it.

### Going back, and staying there

Uninstalling from the dashboard deletes the plugin's folder at once and leaves the XML
and both databases where they are. 0.68.1.0, installed again from the catalogue, reads
its configuration back exactly as it wrote it, and its token rows are the ones it had
before the update.

Staying on it is the less obvious half. The dashboard has no switch for automatic
updates: `InstallationManager` skips a plugin whose `meta.json` says
`"autoUpdate": false`, or one that is disabled, and nothing else. With that set, both
repositories listed, the task started by hand and two restarts, 0.68.1.0 stayed. Once
0.70.0.0 is out that is the only way to keep the older version, so the README now says
it, beside the three steps back.

### What coming back up lost

Updating again after going back served the configuration as it stood before going
back. A skip time changed from 45 to 60 under 0.68.1.0 came back as 45, on both lines,
and nothing in the log said so. The import had run, its marker was set, and the file
was not read again.

This version never writes that file, so whatever differs between the file now and the
file as last read was written by something else. The copy is kept as a second row
beside the configuration, and every start compares the two. Each entry the file changed
or gained, and that differs from the value used here, is named once in a warning. Names
only: one of those entries is the Seerr key.

The first version of the repair took those changes over, and the review of it found why
it must not. The file is not a record of what an administrator chose. 0.68.1.0 knows 43
of the 92 settings and writes the file without the others, so a fresh 0.70.0.0 server
that went back and saved once would have lost 49 settings on the way up. And when the
file is missing or unreadable, Jellyfin fills it with the running version's defaults:
under 0.68.1.0 that is a rewind of 15 seconds, subtitles at 80, and a hidden library
called "Enter library id(s)", which the update would have applied to every user. Making
that safe meant a table of old defaults and a list of settings simple enough to trust.
Naming the changes costs an administrator a minute, once, and cannot apply a value
nobody chose, so that is what shipped, decided on the day.

The rest follows from the same two facts. An entry the file lost is not named, since that
is what an older version does to every setting it never had. A file holding exactly this
version's defaults is not a change either; one an older version filled with its own is
named like any other, and the warning says those may be defaults to ignore. The
comparison treats an empty list as no list at all, because that is all the file can say:
Jellyfin's XML serializer creates every list it meets, so a list left null comes back
empty. The real 12.0.0 server showed that one. A deleted file was rewritten with the
defaults, which was recognised, and the next start read the same file back with an empty
genre list in every home section the defaults never had. A server imported by a build
that kept no copy is compared from its first start on a build that keeps one.

A second review found the copy written before the warning, so a start failing in between
would have lost the change for good while its log line promised another comparison. The
copy is written last now, and a test breaks the stored configuration to prove it.

Proven on the 12.0.0 throwaway, in the case the review described: a file holding this
version's defaults, 0.68.1.0 installed through the dashboard, five settings saved there,
which rewrote the file from 351 lines to 26. Up again: four settings named, the fifth
left out because it already matched the value used here, none of the settings the rewrite
dropped mentioned, nothing applied, and the next start said nothing. The net9 build
loaded on 10.11.11 and kept its copy.

Device tokens are left as they are. One registered while the older version ran is
missing after the update, but the app posts its token at every cold start, so it comes
back by itself. What does not come back is a device that signed out while the older
version ran: its row stays until that device signs in again or loses the app.

## 2026-09-16, the last three pages, and the admin UI put through its paces

### One plugin, not two

Application and Targeting had been on the cards, rows and three state segments of
`settings-form.css` since P3.6. Notifications, Other and the Yaml editor were still
wearing the dashboard's own form controls, so two tabs of the same plugin looked like two
different plugins. They now share the vocabulary: the top row with the page's name, a
card per subject, a row per setting with its key underneath, and the save dock that says
whether there is anything to save rather than offering a button that is always ready.

Porting them turned up two defects that had nothing to do with styling.

**The start page select never reached the configuration.** The Other tab wrote the chosen
value nowhere, and a save dumps the configuration the page is holding, so Save on that tab
stored what was already there. The setting could not be changed from the page that offers
it. It is written on change now, and a save was watched storing `Targeting` and surviving
a reload.

**Every page looked its elements up in the whole document.** The dashboard keeps the views
it has already shown. Once Application had been opened, its hidden copy of a shared id
answered first, so the theme attribute landed on the wrong page and the page behind it
stayed dark on a light dashboard. The dock these pages gained would have written into
Application's for the same reason. Each page resolves inside its own view now, which is
what Application was already doing.

The theme is no longer read once and hoped for either: the dashboard swaps its stylesheet
after the view is shown and announces nothing, so `applyTheme` watches the head for the
swap, settles over the first frames when the theme was already applied, and tells the Yaml
editor when it changes, since Monaco cannot re-read a CSS variable.

### The pass

Section 2 of the release checklist, done as a script rather than by hand, on the beta in
Jellyfin 13.0.0, in both themes. Fifteen scenarios, fifteen green, each one acting in the
page and then asking the server what it stored.

A toggle through all three states and the key disappearing when it goes back to free. A
number refusing 100 against its bounds and 2.5 against its integer, the dock saying
`1 unsaved · 1 to fix`, Save going dark and `Show me` appearing, then 30 stored. Text
stored as typed. A select locked on its value. A list of two lines arriving as an array of
two. A secret revealing and hiding with nothing to save behind it. A dependency inert only
while its parent is locked off, with Free still reachable. A setting the app declares no
default for saying `App default` and refusing an empty suggestion. The search reaching
across categories and the Set filter showing only what is set. The two switches and the
banner surviving a reload. One column at 760px with nothing hanging off the side. An
ordinary account seeing a save at once and no key anywhere in what it receives. A broken
Yaml file refused with the configuration unchanged. Five tabs in a row with no ghost Monaco
editor, one dock in view and a clean console. And a group created on Targeting with an
override, found on the server afterwards.

The configuration was backed up through the plugin's own route before the pass and restored
after it, and the backup taken afterwards matches the one taken before section for section.
The throwaway accounts are deleted. The harness stays out of the repository: it carries a
server address and two passwords.

## 2026-09-15, later: the findings nobody had read, and a pass on Jellyfin 13

### Merged on a green check that says nothing

#165 to #168 went in on `CodeRabbit: pass` in `gh pr checks`. That check passes with
ten findings open; it says a review ran, not that it found nothing. The reviews on
#166 and #167 had been rate limited when the branches were pushed and arrived later,
and nobody looked again before merging.

#168 was carrying five. Four were real, and the worst of them was mine. The guard I
had added against publishing the same commit twice refused every tag that already
existed. The tag and the release are created before the manifest is pushed, so a
failure between those two steps left a release nobody could reach and a rerun that
stopped on the guard. A publication could get stuck half way with no way out.

On `main`, where these workflows live and fire from, #170 splits the two cases the guard
confused: a tag on the very commit being published means an earlier attempt got that far,
so the run carries on and replaces the assets; a tag on a different commit is a real
collision and still stops. It also bounds what the publish job will run, since that job
holds `contents: write` and the dispatch input decides which `Makefile` and which scripts
it executes: the ref has to be an ancestor of `develop`. `persist-credentials: false` on
the build checkout, which never pushes. And `housekeeping.yml` gets `actions: write`,
without which `actions/stale` cannot save its place and starts from the first item every
time, plus a concurrency group so a manual dispatch cannot overlap the schedule.

One of the five was wrong: CodeRabbit read the `Makefile` as naming both targets'
archives identically. It names them per target and has since #126, and the published
release carries both zips. Answered with that and resolved, without a commit to make
the bot happy.

The review of #170 itself then found something real in the repair. `git ls-remote`
against an exact tag ref answers with the id of the tag object, not of the commit,
so an annotated tag would have compared unequal to the commit it points at and read
as a collision with itself. Ours are lightweight and the published tag answers with
the commit, so nothing was broken, but a tag pushed by hand would have been. The probe
now takes the peeled line when it is there, checked on a scratch repository against no
tag, a lightweight tag, an annotated tag and a sibling tag sharing the prefix.

The catch-up path is not argued, it ran: the workflow was dispatched twice against a
commit that already carried its tag, and the log says `unstable-0.68.1.59 already
points at d95c6ed..., so a previous run got this far. Carrying on.` Both zips were
replaced and `manifest-unstable.json` was rewritten with two entries and no duplicate.

#171 carries the same two files back to `develop`, since #170 had to land on `main`
and the copies would otherwise drift until the integration branch silently reverted
them. Until that one merges, the branch this entry is written on still carries the old
workflow, which is why the paragraph above says where each change lives.

### The admin pages, on Jellyfin 13

All five, in a real dashboard on the beta, captured rather than asserted: Application
with its 92 settings and the three states, Targeting with a group and a locked
override, Notifications, Other with the backup section, and the Yaml editor. Dark and
light for the first four.

The Yaml editor looked dead at first and is not. `monaco-editor.bundle.js` is 11.1 MB.
The server hands it over in 7 ms from inside the container and in 47 seconds across a
VPN link, so a page that waits twelve seconds sees an empty editor and concludes it is
broken. Worth saying in the release notes for an administrator working remotely.

### The app against the plugin, end to end

The chain that had only ever been checked one half at a time. A build of the app's
`develop` on an iOS 27 simulator, signed in to the beta on Jellyfin 13.0.0, its
"refresh settings from the server" reaching the plugin controller. Then a per user
override, `PUT v1/users/{id}/settings` with `defaultVideoOrientation` set to landscape
and locked: the app moves to that value and greys the row out. Override removed, the
app goes back to its own value and the row is editable again.

An ordinary account gets no secret from any of the four read paths, `config`,
`v1/config`, `v1/config/resolved` and `config/yaml`, all answering 200 with no key or
token anywhere in the body.

The app half of #110 is settled by the same screen: it offers five orientations and
one of them is the automatic landscape, which is what the reporter said in the first
place.

One thing that is app side and worth recording because it decides how this gets tested
from now on. A local build with Xcode 27 links against the iOS 27 SDK, and iOS 27
refuses to launch an app that has not adopted the UIKit scene life cycle. Expo adopts
it in SDK 58; the app is on 57. Until it moves, a local iOS build needs a scene
delegate added by hand in the generated `ios/` folder, which is not in the repository.

## 2026-09-15, the unstable channel, and four things that were wrong

### Loaded on a real server, at last

The load test this dossier has been deferring since 2026-08-25 is done. The whole
of `develop`, built as `jf12`, on the beta running **Jellyfin 13.0.0**: no load
error, nothing of its own in the log, the four satellite assemblies loaded, the
drawer logo registered with File Transformation.

The database half is the part that was really waiting, and it reads better than a
fixture ever could. Four EF migrations applied. `ImportMarkers` holds
`legacy-device-tokens` with 34 rows imported on 2026-08-25 and `legacy-global-config`
with 1. The old `streamyfin_plugin.db` still holds exactly those 34 rows and is dated
May, so it has not been written to since. The new table holds 37 across 20 users, so
three devices have registered through EF since. That is the P0.4 contract, read off
production data.

### The channel

`develop` is the unstable channel and `main` is the stable one, and that is now in
the plumbing rather than in a convention. `prerelease.yml` publishes a build of
`develop` as a prerelease and writes it into `manifest-unstable.json`.

Numbering was the decision worth taking care over. An unstable build is numbered
**above the release it follows**, 0.68.1.1 upwards counting commits, rather than
below the one it is heading towards. Jellyfin updates a plugin by comparing versions
and nothing else, so the tempting scheme strands the tester: on 0.69.0.5 they would
never be offered the 0.69.0.0 that eventually ships. This way, removing the URL is
the whole way back.

The first build, `0.68.1.59`, is published, installed on the beta from the
catalogue, and loaded. The beta tracks the channel from here.

### One manifest, not one per line

Pull request #126 gave each Jellyfin line a manifest of its own and that was the wrong shape: it
turns a server upgrade into a configuration change, since somebody moving from 10.11
to 12 has to know the URL they pasted a year ago is now the wrong one. #165 collapses
it to one file per channel, which is what `manifest.json` always did anyway, its 62
entries carrying three different `targetAbi` values between them.

Checked on the live Jellyfin 13.0.0 rather than argued: an entry with `targetAbi`
99.0.0.0 is dropped by the server, and two entries sharing a version both survive
with the higher ABI listed first, which is the order the writer produces and the one
the install path depends on.

### Four things that were written down and were not true

Worth recording as a class, because they were all reached the same way: by checking
one source and concluding.

**No Jellyfin 13 package exists.** It does. `13.0.0-20260914101923`, published
2026-09-14 on GitHub Packages, `https://nuget.pkg.github.com/jellyfin/index.json`,
which is where the weekly builds of `master` go and where a new line appears first by
months. nuget.org and the abandoned Azure DevOps feed had been checked; that third
one had not. `nuget-watch.yml` read only nuget.org too, so the watch that exists to
catch exactly this would never have said a word. It reads both now.

**Jellyfin refuses a plugin folder with no `meta.json`.** It does not.
`PluginManager.LoadManifest` falls back to the folder name and returns the plugin as
supported. The real consequence is worse: the id becomes the MD5 of the folder name,
so the server never matches it to the catalogue entry and the plugin never receives
an update again.

**The app is missing "Landscape auto" in one of its two orientation pickers.** The
second picker, `OtherSettings.tsx`, is dead code, orphaned since #1178 and imported
by nothing. The live one has offered it since January. The issue body said so all
along: the reporter wrote that the app has the option and the plugin does not. A pull
request had already been opened on the app repository before anyone read that
sentence; it is closed.

**No scheduled run has ever happened in this repository.** `runs schedule: 0`.
`security.yml` and `housekeeping.yml` had ten runs each, all of them pushes. Both
triggers need the workflow file to be on the default branch before they exist at all,
and these lived only on `develop`. What each does from there differs and is worth
keeping straight: `schedule` runs the default branch's copy, while `workflow_dispatch`
becomes available and can then be pointed at whichever branch you choose, which is how
the first unstable build was published from `develop`. Either way the weekly CodeQL
scan, the stale sweep and the NuGet watch had been decorative since the day they were
written. #168 puts the four that need it on `main`.

### #81, picked up

The Seerr webhook, open since 2025-11-18 with no review, whose author said on
2026-09-01 that they no longer had the bandwidth. Ported rather than rebased, since
the branch predates EF Core, the settings model and the rename.

Three things changed from what it proposed: it is Seerr everywhere; the payload is
not logged, since Seerr sends the requester's email and Discord id beside their
username; and an event naming no requester goes to administrators rather than
producing the target-nobody combination that makes the endpoint send to every device
on the server.

Verified end to end on the beta: 401 without a key, 202 on an issue event, and a
`MEDIA_APPROVED` that reached one iPhone, in French, with the deliberately planted
email appearing nowhere in the log.

## 2026-09-12

### A probe that grew too big, and what cutting it back taught

P6.2 and P6.3 landed in #160 and then lost 188 lines in #161, which is worth
writing down because the second half is the lesson.

The feature is small: ask a service whether it answers, say what came back, and
let the app know. What it grew instead was a cache of lazily started rounds each
timing its own completion, and a copy of the server's address rule in the browser
so a bad address could be marked on the field. Those two blocks carried ten of
the defects found while reviewing it, including a cache that never expired on a
normal server and a client rule that disagreed with .NET in both directions at
every revision.

Both are gone. The cache is one answer kept for half a minute. The form checks
that a value starts with a scheme and leaves the rest to the server, which
already refuses an address by name. Nothing an administrator sees changed.

The rule that came out of it: reviewing the same branch over and over stops
paying once the corrections start introducing as many defects as they remove. On
three of those rounds, three to four of the findings were regressions from the
round before.

### P3.4, and the backup Jellyfin does not take

Jellyfin backs up its own XML, which holds the plugin's configuration. It does
not back up the plugin's database, which holds the targeting levels, and those
are the work: the groups, who is in them, and what each one overrides.

The Other tab hands over one file with all three and takes one back. It carries
the Seerr key, because a backup that cannot restore a working server is not one,
and the page says so above the button.

Two things only a real server showed, both found by taking a backup of the beta
and putting it straight back. The restore reads the body itself rather than
letting the framework bind it, because a setting is a required member on
`Lockable<T>` and the serializer omits a null, so model validation refused a file
this plugin had produced. And the backup is written with the plugin's own
serializer, since the framework writes an enum as its name where the reader
expects the number it stores.

The review found two more that matter. The restore was five separate writes with
no rollback, so a failure partway through left a server with neither what it had
nor what the file carried; the levels are replaced in one transaction now. And a
restored group kept a fresh id, which silently reorders groups that share a
priority, so restoring a file onto the server it came from was not a no-op.

### P3.5, and the fifteen megabytes that are not what they looked like

The question was whether to keep serving the admin pages as resources embedded in
the DLL, or to move to `jellyfin-plugin-pages` and File Transformation the way
`jellyfin-plugin-custom-tabs` does. The reason to consider moving was size: the
DLL is fifteen megabytes and the pages were assumed to be why.

They are not. Measured:

| | |
|---|---|
| The pages this plugin wrote | 168 KB |
| Monaco, vendored for the Yaml tab | 11 MB |
| Its three web workers | 3.8 MB |

So the mechanism costs 168 KB and the choice of editor costs 14.8 MB. Moving to
File Transformation would move the 168 KB and leave the rest exactly where it is,
which answers the question: **the pages stay embedded.**

What that keeps is worth saying. `IHasWebPages` is Jellyfin's own interface,
supported on both lines this plugin targets, and it needs nothing installed
beside it. File Transformation is a third party plugin an administrator would
have to install first, and reaching it means reflection across
`AssemblyLoadContext` boundaries, since every plugin loads into its own. That is
a real dependency and a real fragility to take on, and the thing it was supposed
to buy is not there.

**The size is a separate question, and it is Monaco.** A code editor with a
language server, three web workers and completion, shipped so an administrator
can edit the one part of the configuration the form does not draw: the home
sections. Once P3.2 gives those an editor of their own, the Yaml tab is a
fallback, and fifteen megabytes for a fallback is the wrong shape. Worth
revisiting then rather than now, and worth measuring against CodeMirror, which
does the same job for about 200 KB.

## 2026-09-11, later

### The repository catches up with its siblings

The app and seerr both carry a set of workflows this repository never had, and the
plugin had two: a build and a pull request title lint. Read tab by tab against
`streamyfin/streamyfin`, `streamyfin/seerr` and `intro-skipper/intro-skipper`, and what
applies here was taken:

- **`security.yml`**: CodeQL over the C# and over the workflows themselves, and a Trivy
  filesystem scan for a vulnerable dependency, a leaked secret or a misconfiguration.
  Both on what lands and weekly, never on a pull request, since uploading to code
  scanning needs a write token a fork never gets.
- **A dependency review on every pull request**, which is the half a scheduled scan
  cannot do and the only one that runs on a fork, since it needs no write.
- **`--frozen-lockfile` as the lockfile check**, now that `bun.lock` exists: it fails
  when `package.json` asks for something the lockfile does not carry.
- **A comment pointing at the build.** Two DLLs, one per Jellyfin line, are already
  uploaded on every pull request; nothing said so, so nobody used them. It now says
  where the file goes on a server and that the replaced one is the way back.
- **`housekeeping.yml`**: a label on a pull request that stopped merging, which a stack
  of pull requests onto `develop` produces every time one of them lands, and a stale
  sweep that only touches threads waiting on their author. An issue nobody has answered
  is waiting on us, and closing it for our own silence is how a tracker stops being
  read: #81 sat nine months for that reason.
- **Issue templates and a pull request template**, which this repository had none of,
  and a Renovate configuration, which it also had none of. Renovate leaves the Jellyfin
  and EF Core packages alone: those pin the oldest server each target supports and the
  runtime the host provides, which are decisions rather than versions to keep current.

What was deliberately not taken: the app's Crowdin sync, its Expo build matrix, seerr's
Helm and Cypress jobs, and intro-skipper's SPDX header pass. The duplicate issue
detector and the notification workflow are worth a second look once the release is out.

**On sharing these across the organisation**: the `.github` repository gives every
repository its community health files (issue templates, contributing, security policy,
a pull request template) automatically, and workflow templates that are offered when
someone creates a workflow. It does not run a workflow on other repositories. The rule
that does, required workflows in an organisation ruleset, is a GitHub Enterprise
feature, and this organisation is on the free plan. What works everywhere is a reusable
workflow called by a few lines in each repository, which is the shape to move these into
once they have proven themselves here.

### The release takes the number it is given

`scripts/next-version.js` reads the commits since the last tag, which answers what a
change deserves: a `feat:` is a minor bump, so this release computed 0.69.0.0. A release
is sometimes a decision instead, and no commit subject says 0.70 without also claiming a
breaking change. The Create release workflow now takes an optional version, and the
script uses it when it is given one and computes as before when it is not. A value that
is not a version stops the release rather than tagging something nobody meant.

`bun test` now looks at the whole test project rather than only its pages, since the
release scripts are JavaScript this repository owns too.

### The Targeting tab moves onto the renderer, and json-editor goes

The screen P3.3 built kept its shape and changed what draws a level's overrides. The
renderer now has two modes: the Application tab asks what this server defaults to and
lists every setting, a level asks what it changes and lists only that, as one list,
with Suggested and Locked and a drop button where the other has Free. Adding an
override is a select and a button, which is what json-editor's property picker never
managed: it rendered nothing and saved nothing, so an override could be read and
edited and never created.

Each override says what it falls through to, in words rather than a value: *everyone
gets 15*, *everyone gets Max*, *everyone gets the app's default*. For a group that is
the server; for one user it is their groups too, applied in ascending priority, which
is the order the server resolves in.

**json-editor is gone**, and with it `legacy-settings-form.js`, the four schema
reshapings that existed only for it, and the five tests that pinned those workarounds.
The served schema is the generated one again, plus `x-secret` and `x-category`, which
describe the configuration rather than a form. The assembly is 516 KB smaller. The
Application page's stylesheet moved to `Pages/settings-form.css`, which both tabs load.

### Two defects the beta pass found

**A level that set the playback quality to Max lost everything it carried.** Max is a
null; Jellyfin's JSON options omit a null when writing, so the stored document lost the
`value` key, and reading it back tripped the required `value` on `Lockable<T>`. The
tolerant read answered null and the level came back empty: the group looked saved until
the page was reopened, and its members got nothing at all. Proven on the beta, fixed by
letting an absent value mean null on the plugin's own store, which is what omitting it
meant.

**The same null was refused by the form.** That choice arrives with no `value` key, so
compared strictly against null it looked absent and Max was held invalid with *Choose a
value*. That one had reached the Application tab in #145. The fixtures had spelled the
option as `{ value: null }`, a shape the server never sends; they carry the wire shape
now, and three tests failed the moment they did.

The scenario `admin-ui-targeting.md` had been carrying since P3.3 ran and passed: a
group created from the screen with one member and a locked override reaches exactly
that member through `config/resolved`, an outsider gets their own group's value, a user
override wins over their group, and both reopen showing what was stored. The casing gap
that document flagged is not real.

## 2026-09-11

### P4.2 on a real phone, and what the pass found

#143 merged on the 10th. The receipt half of P4.2 needs a push token a real
installation registered, so the pass ran with an iPhone 15 Pro Max on the TestFlight
build, signed in to the beta as a test account with one device:

- The app registered its token. One notification targeted at that account reached the
  phone; fifteen minutes later the task collected its receipt, `ok`, and forgot the
  ticket, token kept.
- After the app was uninstalled, two more sends both came back `ok` from Expo,
  asked directly, so the token stayed. That is APNs, which on iOS takes hours or
  days to report an uninstalled app, and the plugin did what the receipts said. The
  `DeviceNotRegistered` receipt stays covered by the unit tests on `ExpoTickets`,
  and the send time prune was proven against the real Expo with a token it never
  issued: `DeviceNotRegistered` in the ticket, row removed, nothing else targeted.
- Reinstalled, the app registered under a new device id; signing out removed it
  through `DELETE device/{id}`. The old token stays until APNs speaks, which is the
  real world case, and the hourly task will log it when it does.

Two things the pass found, neither in P4.2 itself:

- **The app posts its token twice on sign in**, within a second, and the second post
  failed on the device id with a 500 while the first was still saving. #149 makes the
  registration one upsert statement, and streamyfin/streamyfin#2068 posts once.
- **Any signed in account could post a notification to every device.** The route
  carried a plain `Authorize`; the app never calls it. #148 takes an administrator,
  and an API key still passes, so integrations keep working.

### Jellyfin 12.0.0, and a report that did not reproduce

Jellyfin 12.0.0 shipped on the 8th; #147 compiles `jf12` against it and makes it the
default target, as `Directory.Build.props` promised for that day. It needs EF Core
10.0.11 and, through it, Newtonsoft.Json 13.0.4.

#146 says 0.68.1.0 on 12.0 breaks Home Screen Sections through a bundled Harmony.
The published zip carries no Harmony at all, checked byte by byte, and on the beta,
Jellyfin 12.0.0 with File Transformation 3.0.0.0 and Home Screen Sections 3.0.0.0 for
12, that plugin starts, injects its script and completes its startup task with our
net10 build present, with the published 0.68.1.0 present, and with Streamyfin absent.
Whatever fails on that server is not what the report names; asked for the plugin list
and the exact build.

### A probe on the store

`value: null` on an integer setting is accepted by `config/yaml` and stored as `0`,
silently. The form now never writes one, which is what the second review of #145
caught, and a server side validator that refuses it, along with values outside their
`[Bounds]`, is owed as its own pull request.

The beta carries the production server's plugins since the 10th, binaries only, so a
pass there sees the same neighbours a real server has.

## 2026-09-10

### P3.6, the audit before the merge

The renderer had sat in #145 for a week with its CI red and a second pass of polish
uncommitted. Read in full against the rest of the plugin before asking for the merge.
What it found is recorded in
[admin-ui-renderer.md](admin-ui-renderer.md#what-the-audit-found); the short version:

**The `[Range]` attributes broke the targeting routes.** ASP.NET validates
DataAnnotations on every body it binds, and a `[Range]` on a `Lockable<int>` is asked
about the `Lockable`, not its value. Every group or user override carrying a skip time
or the subtitle size was refused with a 400 that named the bounds as the reason, for
any value. Proven on the beta before the fix and after it. The bounds are now a
`[Bounds]` attribute of the plugin's own, and a test refuses any validation attribute
on a setting.

**Three smaller things on the page**: the search and the filter outlived the form
across a tab switch, a page drawn without the configuration could post one without
its other sections, and clearing a search came back to the first category.

**The CI was red on packaging, not on tests.** The `package.json` that gives the page
tests a runner declares `"type": "module"`, which turned `scripts/*.js` into ES modules,
and `make update-manifest` failed on `require`. A `package.json` in `scripts/` pins them
back to CommonJS.

**The second pass of polish** lands with it: each pill says how many of its settings
are set, an *All / Set / Locked* filter looks across every category, a *Keys* switch
shows the YAML keys, the banner can be dismissed for good, Home and appearance is
subdivided like the other large categories, and the page keeps the dashboard's own
materials. 45 tests on the renderer, 209 on the plugin.

**Jellyfin 12.0.0 was released on 2026-09-08** and `jf12` still compiles against
`12.0.0-rc5`. The bump to the release needs EF Core 10.0.11, which is what 12.0 pins,
and that needs Newtonsoft.Json 13.0.4, or the restore fails on NU1605 under the
warning policy. Checked on a throwaway worktree: three lines, 0 errors, tests green
on net10.0. It goes in its own pull request after this one.

## 2026-09-02

### P3.6, the form drawn by the plugin

The Application tab no longer renders through json-editor. The server describes the
form at `GET v1/settings/form`, one entry per setting with its control, bounds,
choices and dependency, and `Pages/settings-form.js` draws it. The reasoning, what
was measured on the way and what is deferred are in
[admin-ui-renderer.md](admin-ui-renderer.md); the audit that decided the shape is
[admin-ui-references.md](admin-ui-references.md).

**Why json-editor went.** Seen on the beta after P3.3: its property picker never
added a setting, so an override could be edited and never created. Its DOM could
only be styled from outside, four passes reshaped the schema for it alone, and a
`locked` box shows two states where the app has three. Free, suggested and locked
are now the three answers every row offers, and a save writes exactly the settings
that are not free.

**Two things the tests found before the beta did.** A dropdown offered `Left` where
the store writes `left`, because the first descriptor used the member name and not
the `EnumMember` value; the round trip test failed on `subtitleAlignX` and the
choices now carry the stored spelling. And the audit's premise that the accent could
follow Jellyfin's own CSS variable was wrong: the 12 web client defines four `--jf-*`
properties, none a colour, and 10.11 none. The page carries Jellyfin's greys and
accent itself and picks light or dark from the background the theme paints.

**Dependencies are declared, four of them, each read in the app.** A dependent
setting is inert only while its toggle is locked off at this level; suggested off
still lets a user turn the toggle on.

**A review of the diff caught four things the beta pass had not reached**: the language
settings written with the cultures API's spelling where the config wants camel case, a
whole number accepting `2.5`, a dependent setting that could be inert and invalid at once
with no way out, and a refused save leaving its edit in the shared config. Each has its
test now; the detail is in the renderer document.

**The repository tests JavaScript for the first time.** 41 tests on the renderer run
under a test DOM with `bun test`, in a `pages` job beside the two Jellyfin targets.
The json-editor form stays as `legacy-settings-form.js` for the Targeting tab, and
goes with the schema reshaping when that tab moves onto the renderer.

**Seen on the beta**, Jellyfin 12, through a real Chrome: the page renders in the
dashboard with all 92 settings, and a setting locked from the page, saved, reloaded,
released and saved again is stored, read back and removed as the states say.

## 2026-09-01

### P3.3, the targeting screen

The engine P1.2 to P1.4 built had seven routes, its own tables, its tests, and no
screen: creating a group meant writing HTTP by hand with a user id nothing in the
interface would show you. That is the same failure mode P3.1 closed for the 72
unreachable settings, and it is why P3.3 was taken before P3.2 and P3.4.

A new **Targeting** tab: the groups with their priority, members and override count,
an editor for one group or one user, and a delete that says what it takes with it.

**The plan called this a hand written screen and half of it is not.** Its list and its
member picker are hand written; the settings a level overrides are the generated form
from P3.1, with `required_by_default` false and the property picker left on. That one
flip is the whole difference between "what does this server default to" and "what does
this group change", and it also means the Targeting page needs none of the save-diff
logic the Application page needs: the editor only ever holds the keys the level carries,
so its value is the answer. `Pages/settings-form.js` is the part they share.

**One route was missing and nobody had noticed**: `users/{userId}/settings` had a PUT
and a DELETE and no GET, because the resolution only ever reads the *caller's* override,
never a named user's. Added as `GET v1/users/{userId}/settings`, versioned only, since
unlike its siblings it is not a path any app in the field ever called.

**`Plugin.cs` gave up a static field assigned from its constructor.** `_prefix` came from
`GetType().Namespace` at construction, so the page list only answered correctly on a
running server, and the test for it could only check a hand written copy of the list.
Taken from the type instead, `PluginPagesTests` now enumerates the plugin's own pages and
holds every `EmbeddedResourcePath` to account. 167 tests green on jf11 and jf12, Release
builds clean on both.

**Not yet seen in a browser.** The screen is JS, the beta pass is owed, and the scenario
to run is written down in [admin-ui-targeting.md](admin-ui-targeting.md) along with a
casing gap on `LanguagePreference` that the same pass should confirm or dismiss.

### P4.2, the dead tokens nobody was collecting

Expo says a token is dead in two places and the plugin read neither, so a device that
uninstalled the app kept its row forever and every notification aimed at it was accepted,
queued and thrown away.

- **At send time**, as a ticket whose `details.error` is `DeviceNotRegistered`. That
  field was typed `object` and read by nothing.
- **Later, in a receipt**, because a delivery can still fail after the ticket said ok.
  `/push/getReceipts` was never called at all, which is the line the issue names.

Both now prune. The receipts half needs to outlive the request, since Expo takes minutes
to produce one, so an accepted push is stored as a ticket and token pair in a new
`ExpoReceipts` table and a scheduled task collects them hourly: it asks about pushes
older than fifteen minutes, a thousand at a time, prunes what comes back dead, forgets
what was answered, and drops rows older than twenty-four hours because past that Expo has
no answer left to give.

**The part that had to be got right.** An error ticket carries no id and no token. The
only thing tying it to a device is its position, since Expo answers with one ticket per
recipient in the order they were sent. Acting on that means a miscount deletes someone
else's token and their notifications stop with nothing to show why, which is worse than
the bug being fixed. So the mapping is only used when the two counts agree exactly,
otherwise it logs and prunes nothing; and only `DeviceNotRegistered` prunes, never
`MessageRateExceeded` or the others, which are about the message and not the device.

That decision lives in `ExpoTickets`, deliberately apart from the helper and free of the
database, because it is the only code in the plugin that deletes something a user
registered. Thirteen tests on it alone, ten more on the store, 195 green on both targets.

**A note for P4.3.** `SendToAll` still puts every token in one `to` field while Expo caps
a message at a hundred recipients. The count guard means that cannot cause a wrong
prune — a refused request is not an answer about anybody's token — but the send itself
still fails silently past a hundred, and that is P4.3's to fix.

### P4.1, and a detour that says something about ordering

[#141](https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/141): the push
notification client. `new HttpClient()` per send is gone, replaced by a named client from
`IHttpClientFactory` with a 30 second timeout instead of the default 100, the HTTP status
is checked before the body is parsed (a 429 was reading exactly like a success), and
`_userManager` is guarded before it is dereferenced. Five tests with a stubbed handler.
Deployed to the beta on Jellyfin 12 and it loads with no unresolved service, which was
the real risk of the injection and the only part unit tests could not answer.

The detour worth recording: P4 was picked over the rest of P3 **because Tailscale was
down and P4 was the only large piece provable without a browser**. That is a tooling
constraint deciding a priority, and it was the wrong reason. P3 is the admin interface,
which is what was asked for. Noted here so the next gap in connectivity does not quietly
reorder the plan again.

## 2026-08-31

### P3.1 landed, and the two fixes it uncovered

[#136](https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/136) generates the
Application form from the schema, and
[#139](https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/139) groups it into
the sections the app uses. The reasoning, what a real dashboard found that the unit tests
could not, and why a per setting "platforms" field was investigated and dropped, are all
in [admin-ui-generated.md](admin-ui-generated.md).

Two things the generated form surfaced by offering settings the hand written page never
had:

- [#137](https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/137), the default
  audio and subtitle languages could not be saved at all. `LanguagePreference` is the one
  settings type with PascalCase members, because the app matches them against the SDK's
  `CultureDto`, and the YAML reader rejected the names its own schema described.
- [#138](https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/138), each video
  player setting now says in its own description which platform it decides, rather than
  leaving an administrator to guess.

### The plugin is licensed

[#140](https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/140) merged into
`main`: MPL-2.0, the same licence the app uses, so the two halves of one project do not
disagree about their terms. It also credits SignPath, which is a condition of their free
open source programme and the prerequisite for P0.10.

## 2026-08-27

### #1900 merged, and both written exceptions are gone

[streamyfin#1900](https://github.com/streamyfin/streamyfin/pull/1900) merged into
the app's `develop`, so the two exceptions P1.7 wrote down rather than fixed both
expired on the same day. `AppSettingsManifest.json` was regenerated from the app
source: `subtitlesOnMute` defaults to `true` there now, and
`subtitlesOnMuteAllowRestart` exists, which takes the manifest from 94 keys to 95.
`KnownDisagreements` and `DeclaredAheadOfTheApp` are both empty.

Nothing in `Settings.cs` or `DefaultSettings()` moved. The defaults #109 declared
were that branch's defaults all along, which is the whole reason the exceptions
were safe to write. The plugin declares 92 of the 95, and the three it does not
are the three that carry a written reason: `downloadQuality`,
`playbackSpeedPerMedia` and `playbackSpeedPerShow`.

**Checked that the comparison bites rather than passing by absence.** Emptying
`KnownDisagreements` means `subtitlesOnMute` is compared for the first time, so
its manifest default was flipped back to `false` and the test failed with
`subtitlesOnMute: app False, plugin true` before the manifest was restored. 148
tests green on jf11 and jf12.

Regenerating the manifest is the review step
[settings-parity.md](settings-parity.md) asks for on any app pull request that
touches `utils/atoms/settings.ts`. This was the first time it was owed, and the
only key that moved was the one the exception named.

## 2026-08-26

### P1.7, settings parity, and seven defaults that were lying

The plugin declared 43 of the 94 settings the app reads. More than half of what
the app offers was outside an administrator's reach: every subtitle appearance
control, the player gestures, the mpv tuning, the TV options, the choice of
video player. It now declares 92. The decision about each key, and the rules a
declaration follows, are in [settings-parity.md](settings-parity.md).

Nothing else was needed to make them work. P1.1 built `SettingsSchema` to read
`Settings.cs` by reflection and P1.3 resolves whatever that schema reports, and
neither holds a list of its own, so declaring the property was the whole change.
That is the part of P1 paying off rather than a new mechanism.

**The count was wrong twice before the manifest existed.** One grep matched two
properties that were commented out, so the plugin looked like it declared 45.
One awk missed a key whose declaration sat outside the range it scanned, so the
app looked like it had 93. Both numbers went into the dossier before
`AppSettingsManifest.json` was generated from the app source, and both were
wrong in opposite directions. The file is now the count.

**Seven shipped defaults contradicted the app, and three of those were help
text.** `hiddenLibraries` held `["Enter library id(s)"]`, `jellyseerrServerUrl`
held `"Enter jellyseerr server url"` and `marlinServerUrl` held `"Enter Marlin
server URL"`. `hasMeaningfulSettingValue` accepts any non-empty string, so
`pendingPluginDefaults` seeded each one once into every user's settings: a fresh
install handed the app a sentence where it expected a server address. The other
four turned off remembering the audio and subtitle track, rewound 15 seconds
instead of 10, and shrank subtitles to 80 per cent. All seven now match the app.

None of that was found by looking. The manifest was written, the test compared
it against `DefaultSettings()`, and it printed them.

**Two exceptions are written down rather than fixed.** `subtitlesOnMute` stays
`true`, which is the app branch of streamyfin/streamyfin#1900 rather than the
app's published `false`, because #109 was deliberately aligned with that branch.
`subtitlesOnMuteAllowRestart` is declared ahead of the same branch. Both name the
pull request that removes them, and a fourth test refuses an excuse that outlives
the setting it names.

**Three keys reach the app in a different shape than they are stored in**,
because `normalizePluginValue` reshapes them: `subtitleSize` is divided by 100,
and `maxAutoPlayEpisodeCount` and `defaultBitrate` are rebuilt from a scalar into
`{ key, value }`. The manifest records the wire form for those, since it is a
contract and not a disagreement.

**Three keys stay out.** `playbackSpeedPerMedia` and `playbackSpeedPerShow` are
not settings, they are maps the player writes by itself keyed by item and series
id. `downloadQuality` is typed `{ label, value }` in the app while the generic
fallback in `normalizePluginValue` only rebuilds `{ key, value }`, so its app
side has to move first.

**Two settings that had sat commented out since before the rewrite are back.**
`defaultAudioLanguage` and `defaultSubtitleLanguage` carried a TODO saying
Jellyfin's `CultureDto` has no parameterless constructor, so the schema generator
fails on it. The app reads exactly two of its fields, so the plugin declares its
own small type carrying those two.

**Verified on the beta**, Jellyfin 12 at `10.0.20.132`: the schema serves **92**
settings, up from the 43 measured on 2026-08-25, and `openSubtitlesApiKey`
carries `x-secret`. The resolved endpoint still answers 18 keys, which is the
right answer: a declared setting is not a pushed one, and the stored
configuration predates them all. The build it is running is backed up at
`/seedbox/jellyfin/streamyfin-backup-2026-08-26-pre-parity.dll`, outside the
plugin folder, and `autoUpdate` is still `false`.

**Noticed, then fixed in the same pull request:** `make update-manifest
DRY_RUN=1` wrote the manifest before it decided to skip anything. `DRY_RUN` was
only skipping the remote checksum verification, so running it locally left a
version entry for a release that does not exist. The write now sits behind the
same early return, everything else the dry run exercises still runs, and the
entry it would have written is printed instead.

## 2026-08-25

### The load test that P0.3 was waiting on

Done, on both lines, and it passes. The plugin was loaded on a throwaway
`jellyfin/jellyfin:10.11.11` and on `jellyfin/jellyfin:12.0-rc5`, each with a
handwritten `streamyfin_plugin.db` carrying three device tokens in
`applicationPaths.DataPath`, which is where the old store wrote it.

Both servers log `Loaded plugin: Streamyfin 0.68.1.0`, then
`Imported 3 device token(s) from /config/data/streamyfin_plugin.db`. The new
database comes out with `DeviceTokens` at three rows, one `ImportMarkers` row
recording the count, and `__EFMigrationsHistory` holding `InitialCreate` stamped
`9.0.11` on 10.11 and `10.0.10` on 12. The old file's md5 is identical before and
after, and a second start does not import again. `GET /streamyfin/config` answers
401 rather than 404 on both, so the controller is routed, and the embedded admin
page serves 200. No error in either log.

So the question the pull request left open is answered:
**`Microsoft.EntityFrameworkCore.Sqlite` is provided by the server on both
lines**, and the plugin does not need to ship it. The versions line up rather
than merely coexist: every 10.11 patch from the declared floor 10.11.9 through
10.11.11 pins EF Core 9.0.11, which is exactly what `jf11` compiles against, and
12 pins 10.0.11 against the plugin's 10.0.10, so the server is the newer of the
two and satisfies the reference.

Worth writing down for whoever repeats this: the official `jellyfin/jellyfin`
image sets `JELLYFIN_DATA_DIR=/config`, so plugins live in `/config/plugins/` and
the plugin's own database in `/config/data/`. The linuxserver image puts plugins
under `/config/data/plugins/`. Getting that wrong looks exactly like a plugin
that fails to load, with nothing in the log to say why.

### P1 is complete

**#132, P1.5.** The part the plan wrote as "one time migration of the old XML
config", assuming the earlier parts had replaced the config model. They had not.
So the question was whether there was anything to migrate at all, and the answer
turned out to be yes, but not the thing anyone had written down.

The server level now lives in the plugin's database with the other two, so all
three targeting levels are in one store and can be read inside one transaction.
The XML is read once and then left alone, byte for byte, as the way back, which is
the same rollback path the device token import took in P0.4.

**Jellyfin has been dropping settings silently.** The XML deserializer discards an
element it has no property for, before anything in the plugin sees it. An
administrator who set a key that was later removed or renamed has been running
with a value that does nothing and no way to find out. A real server's file,
checked while writing this, still carries three: `downloadMethod`,
`remuxConcurrentLimit` and `autoDownload`. The import now reads the file directly
and names them. It reports rather than guesses: a removed setting has no new home,
and inventing one would be worse than saying the value is unused. #109 renamed two
keys, so this was about to happen again.

**#133, P1.6.** The surface grew a route at a time with no version at all, so
renaming any of them would have broken every app in the field at once. Every route
now answers under `v1/` as well as at the path it has always had. The shims are
extra attributes on the same action, never a second method that delegates: two
methods drift, one gets a fix and the other does not, and the shim quietly stops
behaving like the route it stands in for.

`ApiSurfaceTests` is what makes that a mechanism rather than a promise. Removing an
entry from the list in it is now how a route stops being supported, which should
take a deliberate edit and a note about which app versions are being cut off.

**Noted and not changed:** `GET config/schema` has no authorization attribute and
answers 200 to anyone. It carries no server data, being generated from the C#
types and identical on every install, and the same content sits in
`examples/full.yml` in a public repository. Closing it breaks the admin page,
which fetches it with a bare `fetch` and hands the URL to Monaco to fetch again,
and that JavaScript needs a browser signed in to the dashboard to verify. Worth a
separate change rather than a blind one.

### P1.2 to P1.4, and the finding at the top of the dossier is closed

Three parts on `develop`. A hundred tests, still 0 warnings and 0 errors on both
targets.

**#129, P1.2 and P1.3.** Three targeting levels, each a `Settings` with only the
keys it means to speak about filled in, which works because every property on it
is nullable. Groups, memberships and per user overrides in three tables, the
overrides stored as JSON rather than as forty one columns so adding a setting is
not a migration.

The rule is that **the most specific level wins, including the lock**. That was
worth getting wrong once: the obvious reading is that the most restrictive lock
should win, and issue #29, which `plan.md` quotes as evidence the design was not
imposed from outside, has an override setting `lock: false` to hand a setting back
to named users. A resolver that could only tighten would make the design it
implements impossible.

Two things checked rather than assumed, and both mean no `Compat` entry:
`TaskTriggerInfo` is identical on 10.11 and on 12, and the review found that
`SerializationHelper` had a `SerializeToJson` with no matching reader.
`Deserialize` goes through YamlDotNet, which reads most JSON but not the three
settings this plugin deliberately writes as numbers.

**#130, the drawer.** The plugin was reachable from the plugin list and a direct
URL and nowhere else. Three fields on `PluginPageInfo` it never set fix that. The
icon can only be a Material ligature, since the web client renders it through
MUI's icon **font** component, so the real logo needs File Transformation, which
is now wired as a soft dependency. Worth writing down: **that plugin has no
Jellyfin 12 release**. Its `v12` branch rewrites it around an `IStartupFilter`
middleware and bumps to 3.0.0, but the published manifest serves ABI 10 only, so
the logo cannot appear on a 12 server today. The code is correct and dormant.

**#131, P1.4.** `GET config` was guarded by `Authorize` alone, so every account on
the server received the entire configuration. `examples/full.yml` has warned in
capitals for months that the Seerr admin key is readable by anyone with an
account. It is not a warning any more.

An administrator still gets it untouched, and gets the **raw** set rather than
their own resolved view, because the admin pages save what they load: a resolved
set would write their own group's overrides into the global configuration on the
next save. Everyone else gets their settings resolved, with credentials removed
**last**, so no level can hand a key back out.

The notification block goes with the key. It is not per user, so it cannot be
resolved for a caller, and the app never reads it:
`refreshStreamyfinPluginSettings` takes `data.settings` and nothing else. Serving
a user the list of accounts that receive notifications is the same kind of leak,
just quieter.

**The cost, taken deliberately.** A non administrator no longer receives
`jellyseerrApiKey`, so the passwordless Seerr sign-in falls back to the password
login the app already has. ⚠️ **The Seerr key has to be rotated.**
`Jellyseerr.tsx:118` persists it into each device's own storage, so filtering it
server side does not remove it from the devices that already connected. Without a
rotation this part is cosmetic for existing installations.

### P1.1, and #109 finally answered

Two more on `develop`. Fifty one tests now, still 0 warnings and 0 errors on both
targets.

**#128, P1.1.** `SettingsSchema` reads `Settings.cs` once and hands back a
descriptor per key: the type unwrapped from `Lockable`, whether it locks, whether
it holds a credential, and the label the property already carries. P1.3 resolving
a value across three levels, P1.4 deciding what leaves the config endpoint, and
P3.1 rendering a form all need to walk the settings, and without this each of them
keeps its own property list. The first one to drift is the one that leaks a key
nobody remembered to add.

Secrecy is an attribute on the property rather than a third field on `Lockable`,
because it belongs to the key and not to the value an admin writes. So an admin
cannot mark the Seerr key public by editing their YAML, and the file format every
installation already writes is unchanged. The generated schema carries it as
`x-secret` **on the property**, not on the shared `LockableOfString` definition
that three plain URLs also point at. There is a test for that, because it is the
mistake the design exists to avoid.

**#109.** Open since 30 July, and the triage was right about all three of its
problems. The keys were renamed to the ones the app actually resolves, the app
grew the second key and the `disabled` bindings on `feat/subtitles-on-mute`, and
the defaults now agree at `true` and `false`. Three tests pin the names, the
defaults, and the fact that neither ships locked, in the same spirit as the
orientation tests pinning the Expo contract. Rebased from `main` onto `develop`
and merged with no conflicts.

### Seerr authentication, decided

Not to be proxied through the plugin. Recorded here because it is the kind of
decision that otherwise lives in one comment thread.

The mechanism today is worse than the finding suggests.
`hooks/useJellyseerr.ts:263` does not sign a user in: `loginWithApiKey` calls
`GET /user/jellyfin/{id}` to *resolve* the Seerr account, and every call after
that goes out with the admin key. The app's own comment says it, at line 159:
"API-key calls act as the key's owner, so requests must carry the Seerr id of the
signed-in user to be attributed to them." Attribution is a parameter the client
chooses. So any user who reads the key can request as anyone, and approve. The key
is also held on every device and sent over the network on every session.

A server side proxy cannot be small, which is what settles it. Seerr has no
endpoint that mints a scoped session for another user, which is exactly what
[seerr#2244](https://github.com/seerr-team/seerr/pull/2244) adds and that pull
request is still open. So the plugin could not hand out a per user token; it would
have to relay every Seerr call, injecting the key and the `actAsUserId` itself.
That makes the plugin a Seerr client, and it becomes dead code the day #2244
lands.

Jellyfin 12 does not force the issue either. What is `[Obsolete]` on `master` is
`AuthenticateUser`, the one taking a user id and a password, plus three `*Legacy`
update endpoints. `POST /Users/AuthenticateByName` and `GET /Users/Me` are
untouched, and those are the two Seerr needs, for its current login and for
validating a token under #2244.

And the break is smaller than the triage assumed.
`components/settings/Jellyseerr.tsx:91-113` falls back to the classic password
login when no key is present. Filtering the key for non administrators costs the
passwordless convenience, not the integration.

So P1.4 filters it like any other secret, and the passwordless path returns
with #2244, using the user's own token rather than an admin key. One thing not to
forget when that lands: `Jellyseerr.tsx:118` persists the key into each device's
own settings storage, so filtering it server side does not remove it from the
devices that already connected. **The Seerr key has to be rotated** or the fix is
cosmetic for existing installations.

### P0 landed on `develop`

The six open pull requests merged in the order #121 gave: #122, #123, #124, and
after those #125, #127, #126. `develop` is now eleven commits ahead of `main`
and P0 is complete apart from P0.10.

**The squash bit back, exactly where it was expected to.** The repository allows
squash merging only, so merging #125 put its work on `develop` as a new commit
with a different hash from the one #127 was carrying. #127 went from clean to
conflicting the moment its base moved to `develop`. Both conflicts were additions
git could not place rather than disagreements about content, the `SQLitePCLRaw`
pin in the csproj and a `using` in `StreamyfinController.cs`, and keeping the
branch side resolved them. Worth stating plainly for the next stacked pair: a
squash merge breaks the parent link, so the child always has to be brought back
onto the branch by hand.

**What was verified before merging**, on both targets, from a clean tree:
`--configuration Release` builds with 0 errors and 0 warnings on the plugin, the
7 remaining warnings are the `xUnit1031` calls in the test project that P0.12
deliberately left out of the policy, 37 tests pass on `jf11` and on `jf12`, and
the packaging chain runs, `make zip` plus `make update-manifest DRY_RUN=1` for
both manifests.

**Two pull requests merged without a CodeRabbit review.** The free tier gives two
reviews an hour and the queue was saturated all day, so #126 and #127 carry a
`Validate PR title` and a build, and nothing else. Their diffs were read by hand
instead. #121 will get the cumulative review when it comes out of draft, which is
the right place for it anyway, but the gap is worth knowing rather than assuming
every merged part was bot reviewed.

**The issues those fixes close are still open.** GitHub only closes an issue when
the `Fixes` keyword reaches the default branch, and these merged onto
`develop`. #74, #110 and #88 close when #121 lands on `main`, or by hand before
then.

## 2026-08-24

### The chantier opened

Scoped the rewrite, wrote issue #114, and settled the decisions that everything
else hangs off: breaking change with a migration, three targeting levels, plugin
and app moving together, dual Jellyfin support through an MSBuild switch, admin
forms generated from the JSON schema. Reasoning in [plan.md](plan.md).

Studied four reference projects first rather than inventing: KefinTweaks for the
hybrid form approach, intro-skipper for the EF Core model and for the migration
pattern of its pull request #871, File Transformation and the JavaScript Injector
for the page injection question and for the multi target build.

### `develop` became the integration branch

`main` keeps serving the published plugin. Every sub part gets its own branch and
its own pull request onto `develop`, chained with `gh stack`. #121 is the draft
pull request from `develop` onto `main` that shows the cumulative diff.

Consequence nobody predicted: CodeRabbit only auto reviews pull requests based on
the default branch, so the whole stack silently stopped being reviewed and the
check went green as `Review skipped`. Fixed by #120, which adds `.coderabbit.yaml`
listing `develop` and `refonte/.*`. Worth remembering as a shape of failure: a
skipped check looks exactly like a passing one.

### P0.1, P0.2 and P0.11 landed

- **#116, P0.11.** The suite only passed on an English Linux box. `DatabaseTests`
  deleted the SQLite file without draining the connection pool, which throws on
  Windows, and a localization test asserted the English string without pinning the
  culture, so it failed on any French machine. Fixed before turning CI on, not
  after, because red that everyone ignores is worse than no CI.
- **#115, P0.1.** `JellyfinTarget` switch, a single `Compat/` folder, and a test
  that fails the build if a version conditional appears anywhere else.
- **#117, P0.2.** `build.yml`, building and testing both targets on every pull
  request.

Two findings from doing it:

**The plugin compiles against Jellyfin 12 with zero source changes**, 0 errors on
both targets. `Compat/` starts empty. The only structural break between 10.11 and
12 is `net9.0` to `net10.0`.

**`IUserManager.Users` became `IUserManager.GetUsers()` in 10.11.9**, a breaking
change inside a patch line. No single artifact can cover 10.11.0 through 10.11.11,
so the floor is 10.11.9. That is still wider than the published manifest, which
demands 10.11.11 by accident rather than by choice.

### The dossier

Pull request #119 added [state-of-the-plugin.md](state-of-the-plugin.md),
[issue-triage.md](issue-triage.md) and [plan.md](plan.md). Reading the code to
write the first one turned up three things that were not in anyone's head:

- `Pages/Libraries/` is 16 MB of vendored JavaScript embedded in the DLL, and
  523 KB of it is `json-editor`, imported by nothing. That is the form generator
  P3 needs, already paid for.
- The third party assemblies in `packages/` are committed binaries, not build
  output. We compile against `Newtonsoft.Json.Schema` 3.0.16 and ship 4.0.1, and
  no source file references that namespace at all. A paid package, referenced,
  shipped, unused.
- `GET config` and `GET config/yaml` are guarded by `[Authorize]` alone, so every
  account on the server reads the whole configuration including the Seerr admin
  key. `examples/full.yml` already warns about it in capitals.

### Issue triage, and two fixes that needed none of the rewrite

Diagnosed all sixteen open issues against the code, in
[issue-triage.md](issue-triage.md). Results worth naming:

- **#74**, open eleven months with 26 comments, is a missing null.
  `EnabledLibraries` was declared non nullable with no initializer, so a default
  configuration left it null and the handler read `.Length` on it. Fixed in #122.
  The compiler had been emitting `CS8618` on that exact property the whole time,
  into a build where warnings are ignored. That is P0.12 argued in one property.
- **#110** is a value dropped when `OrientationLock` was hand copied from Expo.
  Fixed in #123, with a test pinning every member to its Expo counterpart, since
  the values are served as numbers and go straight to `lockAsync`.
- **#100 and #90 can be closed.** One was fixed and shipped in 0.67.0.0 and both
  reporters were waiting on a release, the other asks for a setting that exists.
- **#88 is not a bug.** `includeItemTypes` already accepts collections, Jellyfin
  just calls them `BoxSet` and nothing documents the legal values. That single
  issue is the argument for P3.1.

### P0 finished, in four larger pull requests

CodeRabbit gives two included reviews an hour, and one pull request per sub part
was saturating it permanently, so the rest of P0 landed in four pieces instead of
ten.

**#125, P0.3 to P0.5.** `Storage/` deleted, EF Core in its place. The three could
not land apart: the hand written store cannot go until its data has moved, and
its data cannot move until there is somewhere to move it to. Device tokens are
imported once from `streamyfin_plugin.db`, read only, in one transaction with a
marker row, and the old file is never written to or deleted, so a downgrade still
finds it. CodeRabbit caught a real regression on the first pass: the replacement
of a device token used two `SaveChanges` calls, which is two transactions, and a
failure between them left the device with no token. Fixed by updating in place.

**#126, P0.6 to P0.9.** The release chain assumed a single artifact. The zip path
was hardcoded on `net9.0` twice, `targetAbi` was hardcoded to 10.11.11, and
nothing removed an existing entry before adding one. Now: one tag, one release,
both zips, and a manifest per Jellyfin line with the `targetAbi` its own build
was compiled against. The `Makefile` gave up tagging and pushing to `main`, which
never belonged to it.

The part that matters more than the fixes: **packaging now runs on every pull
request**, in dry run. The release chain being exercised only by a release is how
a zip path pinned to `net9.0` survived unnoticed in the first place.

**#127, P0.12 and P0.13.** The warning policy. Five rules turned off in
`.editorconfig` with the reason written next to each, everything else fixed, and
`TreatWarningsAsErrors` turned on. Both targets now build at 0 warnings and 0
errors. Turning it on immediately promoted a NuGet advisory on a transitive
`SQLitePCLRaw` to an error, which is the policy working on its first day.

P0.13 was the three `CS4014`. Jellyfin's event handlers are synchronous, so a
notification send cannot be awaited from one, and the exception landed in a task
nobody observed. A failing send looked exactly like a working one. They now go
through `SendDetached`, which logs the failure.

**P0.10, SignPath artifact signing, is not done.** It was optional, it needs an
account and an application to the free open source programme, and it is the
maintainer's call rather than a code change.

### Not verified yet

The plugin has not been loaded on a real server since the EF Core change. The
evidence says `Microsoft.EntityFrameworkCore.Sqlite` is present on both Jellyfin
lines, since intro-skipper ships nothing but its own dll against the same
dependency, but that deserves a load test before a release goes out. The beta
server is stopped and the workstation is off the network, so it is deferred
rather than skipped. See `project_plugin_test_servers` for the access details.

### Pull request triage

The three pull requests that were already open, diagnosed in
[pull-request-triage.md](pull-request-triage.md). #71 to close, #81 needs a
decision after nine months of nobody answering, #109 declares keys the app does
not read.

The app side work that came out of it is tracked in
[app-side-work.md](app-side-work.md).
