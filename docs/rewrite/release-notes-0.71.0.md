<!-- The text of the 0.71.0.0 release as it was published on 2026-12-22, with the corrections it got the same evening. -->

> [!CAUTION]
> **Back up everything before you update.** Stop your Jellyfin server and take a full backup of its data and configuration folders first, as Jellyfin asks before every upgrade.
> From 0.70 on, the plugin's **Other** tab also saves its settings, its groups and each person's notification choices in one file. That file contains your Seerr API key, so keep it safe.
> Coming from 0.68 or older? Read the [0.70.0.0 notes](https://github.com/streamyfin/jellyfin-plugin-streamyfin/releases/tag/0.70.0.0) too, since that version moved the configuration. Coming from 0.70.0.0 or older, read the [0.70.1.0 notes](https://github.com/streamyfin/jellyfin-plugin-streamyfin/releases/tag/0.70.1.0) if you set the playback quality: left empty, it now means Auto, no longer Max.

Welcome to **0.71.0.0** of the Streamyfin plugin!

The home layout learns the episodes about to air, a group can have its own Chromecast quality, and notifications say when a file is replaced rather than new. It also fixes a start that could block the whole server, and keeps Live TV and Playlists hidden on Jellyfin 12.

> [!IMPORTANT]
> If your server stopped starting after an interrupted restart, with the plugin waiting on its database, this version is the fix (#329). Read [Fixes](#fixes).

## Highlights

- [Upcoming episodes on the home screen](#upcoming-episodes-on-the-home-screen)
- [Updated, not added](#updated-not-added)
- [New settings to propose or lock](#new-settings-to-propose-or-lock)
- [Two administrators at once](#two-administrators-at-once)
- [Fixes](#fixes)

### Upcoming episodes on the home screen

The **Home** tab has a new kind of row, **Upcoming episodes**: what is about to air, in every TV library or in one of them. The app shows it from 0.56; an older one leaves the row out.

<p align="center"><img width="800" alt="The Home tab: a Next Up section, then an Upcoming section filled from every library, 20 episodes at a time, and beside them the preview of the three rows as the app draws them" src="https://github.com/user-attachments/assets/31021bc5-2f9f-4785-9948-12181809f4ad"></p>

### Updated, not added

A movie or an episode whose file is replaced, by an upgrade from Radarr or Sonarr for example, is announced as **updated**: "Movie updated", "Episode updated", "Episodes updated". A new movie's message now goes a minute after the movie arrives, since Jellyfin 12 can report the old file's removal after the new one.

Movies that share one folder are always announced as added: nothing says which one was replaced.

### New settings to propose or lock

In the **Application** tab, each with no default, so the app keeps its own until you set one:

- **Chromecast quality**, for everyone, a group or a user. The app applies it only when it is locked. (#320, #347)
- **The Cast receiver channel**, Stable or Beta. (#326)
- **The five settings of the audiobook player**: skip back, skip forward, playback speed, rewind on resume, and caching the next part. (#325)
- **The player gestures' master switch**: off, it stops every swipe, hold, pinch and double tap. No released app reads it yet, it waits for streamyfin/streamyfin#2440. (#306)

The first three need the app 0.56.

<p align="center"><img width="800" alt="The Quality group of Playback controls, with Chromecast quality locked at 8 Mb/s" src="https://github.com/user-attachments/assets/dc8ef0e2-859c-47e8-9fda-659e6782dee5"></p>

### Two administrators at once

When somebody else saved since you opened the page, your save is no longer stored over theirs. The page says so, reads the configuration again, keeps what you changed on screen, and a second **Save** stores both. In the **Yaml Editor**, your whole text stays, and a second Save replaces everything, the other change included.

<p align="center"><img width="560" alt="The Application tab after a refused save: Forward skip time still shows 45, not saved yet, Rewind skip time shows the 15 somebody else saved, and the message says to save again" src="https://github.com/user-attachments/assets/4bbe0b43-4612-40a7-b3df-86d6512ad07f"></p>

### Fixes

- **A start killed while the plugin opened its database no longer blocks the next ones.** A row left behind made every later start wait forever, and Jellyfin with it. (#329, #333)
- **Live TV and Playlists stay hidden after a move to Jellyfin 12**, which gave both views another id. The "Movies" and "Shows" views of an account that groups its libraries moved the same way and are not covered. (#255, #350)
- **A movie Jellyfin adds twice is announced once.** (#308, #342)
- **A sign in refused for a name no account has is told to the administrators.** The name is given only when it is a short word. (#315, #340)
- **Titles people wait for**: a title whose id comes after a restart is announced to who waited (#295, #352), and who was just told about a show no longer gets its "episodes added" too when Jellyfin hands the show back without its ids (#297, #351).
- **One request that fails no longer stops every tab**, and the Application and Targeting tabs say which one failed. (#322, #334)
- **Notifications with buttons say which server and account they are for**, which the app will check in a later version. (#273, #346)

## Compatibility

| | Versions |
| --- | --- |
| Jellyfin | 10.11.9 and later on the 10.11 line, and 12 (tried on 12.4). Every change is now checked against the oldest and the newest supported release of both lines (#348). |
| Streamyfin app | 0.55.0 and later, best 0.55.2: with 0.55.0 or 0.55.1, after an account switch on a TV, the new account keeps the previous one's settings, and its Seerr account, until the next refresh. The Upcoming episodes row, the Chromecast quality, the Cast receiver channel and the audiobook settings need 0.56, which is not out yet. |

## Before you update

- **Before you move a server to Jellyfin 12**, install the app 0.56 on your devices and open it once, as the [0.70.0.0 notes](https://github.com/streamyfin/jellyfin-plugin-streamyfin/releases/tag/0.70.0.0) say. Until 0.56 is out, wait before moving a server that the apps reach through `/emby` or `/mediabrowser`.
- **Going back to a version before 0.71 with an Upcoming row in the home layout**: everything else is read, but that version refuses to save the layout, or to restore a backup of it, until the row is removed. Remove the row before going back.
- **A script that posts the configuration** without its version is stored as before.

## How to update

Update **Streamyfin** from **Dashboard** → **Plugins**, or let Jellyfin update it, and restart Jellyfin. The repository you already have serves both builds.

## Known issues

- A new item message sent before Jellyfin knows the title's id, after ten minutes or as the server stops, goes to everyone. Who waited for the title then gets their own too, once the id comes.
- #322 is still open: the page of a server on Windows shows no tabs. We wait for the reporter's answer.

## Support

Something wrong? Open an [issue](https://github.com/streamyfin/jellyfin-plugin-streamyfin/issues) with your Jellyfin version, the plugin build (`-jf11` or `-jf12`), the app version, and the plugin's lines from the server log. Questions are welcome on [Discord](https://discord.streamyfin.app).

---

## What's Changed

<details>
<summary>29 pull requests</summary>

### 🚀 Features

* feat(settings): declare the audiobook settings by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/325
* feat(settings): let an administrator lock the Chromecast quality by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/320
* feat(settings): declare the player gestures master switch by @SaiBarathR in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/306
* feat(notifications): distinguish updated media from new arrivals by @swiizyy in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/321
* feat(notifications): say which server and account a button is for by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/346
* feat(home): a section of the episodes about to air by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/349
* feat(settings): let an admin lock the Cast receiver channel by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/326

### 🐛 Bug fixes

* fix(db): start again after a start that was killed while migrating by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/333
* fix(pages): a schema that does not come no longer stops every tab by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/334
* fix(settings): a bare number is no longer another Chromecast quality by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/337
* fix(notifications): a sign in refused for an unknown name is told by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/340
* fix(notifications): a movie Jellyfin adds twice is announced once by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/342
* fix(settings): let a group set its own Chromecast quality by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/347
* fix(settings): keep Live TV and Playlists hidden after a move to Jellyfin 12 by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/350
* fix(pages): a save made from an older configuration no longer replaces a newer one by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/344
* fix(notifications): one message about a show also when Jellyfin forgets its ids by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/351
* fix(notifications): a title whose id comes after a restart is told to who waited by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/352

### 📚 Documentation

* docs(rewrite): log what landed since 0.70.1.0 by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/355

### 🌐 Translations

* chore(i18n): new translations from Crowdin by @github-actions in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/323

### 🧪 Tests

* test(release): read the stand-in's tags without a process each by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/336
* test(settings): one caller's answer stays out of the cached configuration by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/341

### ⚙️ CI and build

* fix(ci): check pull request titles and label conflicts again by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/335
* build: YamlDotNet 18.1.2, past the advisory that stops every build by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/338
* ci: check that each zip finds all it calls on every Jellyfin by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/348
* build: ship the libraries the tests ran against by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/345
* ci: finish a release with one script in both publishing workflows by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/353

### 🧹 Maintenance

* refactor(yaml): drop the two locks around YamlDotNet by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/339
* refactor(time): read the clock through TimeProvider by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/354
* chore(settings): drop the five settings the app no longer has by @Gauvino in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/330

</details>

## New Contributors

* @SaiBarathR made their first contribution in https://github.com/streamyfin/jellyfin-plugin-streamyfin/pull/306

**Full Changelog**: https://github.com/streamyfin/jellyfin-plugin-streamyfin/compare/0.70.1.0...0.71.0.0
