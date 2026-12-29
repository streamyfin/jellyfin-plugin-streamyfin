# Which app reads a setting, and how many devices run it

An administrator could lock a setting that no device of theirs reads, and nothing said so (#271).
The pages now say it, from two things put together: the version of the app that first reads each
setting, and the versions the server's devices run.

## The versions

`AppSettingsVersions.json`, written from the app's tags. [settings-parity.md](settings-parity.md)
says how. The form serves them with each field: `since`, `until` and `unread`. No description
names a version of the app any more, and `PageTextsTests` holds every language to it.

The Home tab is the exception. The app says nothing of its home sections, so `READ_SINCE` in
`home-editor.js` is written by hand, and a test refuses a kind without a line or a version the
app does not have.

## The devices

`GET streamyfin/v1/devices/versions`, for administrators:

```json
{ "days": 30, "latest": "0.55.2", "users": { "<account id>": { "0.55.2": 2, "0.56.0": 1 } } }
```

It counts the rows of Jellyfin's own device list whose client is exactly `Streamyfin`, used in the
last 30 days, once for each device and account, at the version the device ran last. `?days=` takes 1
to 365, and the pages do not send it. A version that is not `x.y.z` is not counted.

The answer holds counts and nothing else: no name, no device id, no address, no date. They are
kept apart by account because the Targeting tab adds up a group while its members are being
ticked, before anything is saved.

## What the pages say

On the Application and Targeting tabs, a line above the settings gives the devices and their
versions. Under a setting, `appReads` in `shared.js` decides:

| | Left free | Suggested or locked |
|---|---|---|
| Every device reads it | nothing | nothing |
| Some do | nothing | how many |
| None does | how many | how many, and a warning that it changes nothing for now |
| Retired | how many, always | the same, never a warning |
| No app reads it | says so | says so, with the warning |
| No device to count | the version, when it is newer than the last release | the same, never a warning |

The Home tab has no such line. When `appReads` has something to say of a section, it is said once,
under the section's help. A field of it speaks only when `READ_SINCE` gives it a version of its own:
the fields of Upcoming would otherwise all repeat what the section has just said.

A retired setting is never called useless: the app that replaced it still carries a locked value
over. Neither is the library of a home section, which the server reads itself to leave the section
out for whoever cannot open it.

When the route fails, the line, the counts and the sentences that depend on the devices go. Only
the retired settings and the ones no app reads still say so, and the form works as before.

## Limits

- A development build counts as the version in the app's `app.json`: the next release, or still the last
  one until that number is raised.
- An app installed again is a new device: the old one counts until its 30 days are over.
- A tablet two people sign in on counts for each of them, so twice in the server's total. It is what
  Jellyfin's own Devices page lists, and each person's count stays right on the Targeting tab.
- Jellyfin keeps nothing that tells a TV from a phone, so a TV setting counts phones too.
