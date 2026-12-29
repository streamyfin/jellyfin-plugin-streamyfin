# Streamyfin Client Notifications

Our plugin can consume any event and forward them to your Streamyfin users

There are currently a few Jellyfin events directly supported by our plugin

Events:
- Item added (everyone who can open the library it went into)
- Session started (admins)
- User locked out (admins, and the user who was locked out)
- Playback started (admins)
- Scheduled task failed (admins), with the reason the task gave
- Plugin changed (admins), when one is installed, updated or uninstalled
- Failed sign in (admins), for a wrong password or a name no account has, with the name that
  was tried and where it came from. A name no account has is given only when it is one short
  word, or two joined by a dash, an underscore or an apostrophe, since anybody can type it

These can be enabled or disabled inside the plugin settings page. Five of them wait between
two of the same event, so a server that keeps failing does not keep notifying: a session
started, a playback started, a failed task and a changed plugin wait five seconds unless you
set another wait, and failed sign ins wait five minutes per address, since a server anyone can
reach is tried by machines that never stop. Wrong passwords and names no account has wait
apart, and an IPv6 address counts as its /64 network. The wait is set for the whole server, on
the Notifications tab, which offers it only on those five. A new item, an awaited title and a
locked account never wait, and a wait set on a group or a user is not read.

A server that was already running when the last three events of the list arrived has them
off, since its stored configuration does not mention them. A fresh install has them on.

## Posters

A notification about something that was added carries its poster, which Android shows
beside the text. The app says where it reaches the server when it registers a device, and
the image is fetched from that address: a server is reached at different addresses by
different devices, at home and away, and the server's own idea of its address is often the
one nobody outside can use. A device that says nothing gets a notification without an
image.

Jellyfin serves an item's images without a token, so nothing of yours travels to Expo or to
a phone with the address. On iOS the image needs a notification service extension in the
app, so it shows there once the app carries one.

## A new title's name

Until its metadata names it, Jellyfin names a new movie or show after its folder, with the year
and the ids Radarr or Sonarr write there: "Nosferatu (1922) [tmdbid-653]". The metadata usually
comes within seconds, and a new item message goes a minute after its movie, or the last episode of
a batch, arrived, so it carries the name and the poster the library shows. When Jellyfin is late, with many titles added at once
or a metadata provider out of reach, the message of a title added in the last two hours waits for
the metadata, a minute more at most: "Wait for the title's metadata" on the Item added card sets
another wait, up to ten minutes, and 0 does not wait. A title that was already in the library
does not wait: a new batch of episodes of a show Jellyfin already has goes after its minute, except to
the accounts below.

For two hours after the server starts, the plugin cannot tell a show that came just before the
start from an old one. So a show without metadata counts as new until then: its new episodes
wait like those of a new show, and are not announced to the accounts below if the metadata does
not come in time. A show Jellyfin already described does not wait.

When Jellyfin's database cannot be read as a message is about to go, the plugin tries again after
10 seconds, 30 seconds, 1 minute and 2 minutes, then gives the message up with an error in the
server's log.

A message that goes before the metadata keeps the folder's name. It leaves out the ids Jellyfin
reads in a folder name, and gives a year the name carries in brackets once, in the year's place:
"Nosferatu (1922)". The rest of the name stays as the folder has it.

## Accounts with parental control

An account with parental control, a maximum rating, blocked or allowed tags, or unrated items
blocked, only gets the new item message of a title it may open, and Jellyfin cannot tell before
the title's metadata brings its rating and its tags. So when a new title's message goes before the metadata,
it goes to everyone else, and those accounts are told once the metadata came, if they may open
the title. They wait ten minutes at most: "Wait for the title's id or rating" on the Item added
card sets another wait, up to an hour, and "Wait for the title's metadata" counts instead when it
is the longer of the two. If the metadata does not come in that time, they are not
told about that title, and a line in the server's log says so. With 0 their message is not held
back: it goes with everyone's, decided on what Jellyfin knows then.

An episode can be rated above its show, and Jellyfin judges it by its show's rating until its own
came. So the message about a batch of episodes, of a new show or of one already there, goes to these
accounts once every episode it counts has its metadata, within the same wait. When the wait is over
it leaves out the episodes still without, and nothing goes when none has it.

In an import larger than Jellyfin can describe within that wait, such an account is told about
the first titles only. A title a metadata provider failed on and no other provider rated counts
as never described.

The awaited title message waits for the metadata too, for these accounts only, and without an end:
the title was asked for by name, so the request stays open. They are told by the update that brings
the metadata, or by the scheduled task "Streamyfin awaited titles", which looks again at every copy
of the title every 15 minutes, also after a restart. Until then the new item messages about that title leave them out too.
If the title turns out to be one they may not open, they are not told and go on waiting for a copy
they may open. Everyone else is told once Jellyfin knows the title's id, which a folder name can give
before the metadata does. The two waits above do not change this. A title without an id is watched for a day,
counted again from each restart: an id that comes later goes unnoticed.

## A file that replaces another

A movie or an episode whose file is replaced, by a better one from Radarr or Sonarr for example, is
announced as updated instead of added. Jellyfin removes the item of the old file and adds one for
the new file, so the plugin looks at what was removed in the last ten minutes: a movie in the same
folder, or an episode with the same number in the same season. To see both, a new movie's message
goes a minute after the movie arrives, as a batch of episodes already did.

- A file replaced before its message went is still announced as added, once.
- In a batch, the episodes that replace a file and the new ones get a message each.
- Movies that share one folder are always announced as added: nothing says which one was replaced.
- A second version put beside the first is announced as added, since the first one stays.
- On Jellyfin 10.11, a season or a show removed whole and added again is announced as added: Jellyfin
  reports the folder it removed, not the episodes that were in it.

## Buttons

The app acts on a button with the server and the account it is signed in to when the button is
pressed, which may not be the ones the notification came from. A notification that offers buttons
names both in its data, as Jellyfin gives them to the app: `serverId` and `userId`. An app can
compare them with its own session before it carries a button out; Streamyfin does not do it yet, see
[streamyfin#2277](https://github.com/streamyfin/streamyfin/issues/2277). What the plugin relays from
Seerr names them too; a notification an administrator posts has no buttons, and its data stays empty.

## Languages

A notification is written in the language of the device it goes to. The app says which one
it is in when it registers, as a BCP 47 tag such as `fr-FR`, and the server writes one
message per language among the devices it is sending to rather than one per device. A
device that says nothing, or something that is not a language tag, is written to in the
server's language, which is what every device got before.

The plugin carries English and the 32 languages of the `Strings.*.resx` files in
[Resources](Jellyfin.Plugin.Streamyfin/Resources). A device asking for anything else falls
back to English, the same way the server does.


## Custom Webhook Notifications
If you want to start using the notification endpoint directly with other services, see our examples below

Custom webhook examples:
- [Jellyfin](#Jellyfin)
- [Seerr](#seerr)

---

# Endpoint (Authorization Required)

`http(s)://server.instance/Streamyfin/notification`

This endpoint requires two headers:

key: `Content-Type`<br>
value: `application/json`

key: `Authorization`<br>
value: `MediaBrowser Token="{apiKey}"`

**You can generate a Jellyfin API key by going to**  
`Dashboard -> Advanced (bottom left) -> API Keys -> Click (+) to generate a key` 

## Template
```json
[
  {
    "title": "string",    // Notification title (required)
    "subtitle": "string", // Notification subtitle (Visible only to iOS users)
    "body": "string",     // Notification body (required)
    "userId": "string",   // Target Jellyfin user id this notification is for
    "username": "string", // Target Jellyfin username this notification is for
    "isAdmin": false,     // Boolean to determine if notification also targets admins.
    "image": "string"     // Address of an image to show beside the text, such as a poster
  }
]
```

The image is an address a phone can fetch without credentials. Jellyfin serves an item's
images that way, so `http(s)://your-server/Items/<id>/Images/Primary?maxHeight=640` is the
usual one. Anything that is not an http address is dropped rather than sent, since Expo
refuses the whole message for a bad one. Android shows the image as it is; on iOS it needs
a notification service extension in the app.

## Notifying All Users
To do this, all you have to do is populate the title and body. Other fields are not required.

---

# Examples

## Jellyfin
You can use the [jellyfin-webhook-plugin](https://github.com/jellyfin/jellyfin-plugin-webhook) to create a notification based on any event they offer.

- Visit the Webhooks configuration page
- Click "Add Generic Destination"
- Webhook URL should be the URL example from above
- Selected notification type

If we don't directly support an event, you'll want to create a separate webhook destination for each event so we can avoid filtering on our end.

**We are currently working on supporting as many Jellyfin events as possible so you don't have to worry about configuring them!**

### Examples

- [Item Added](#item-added-notification) 
  - We currently support this on our end with the following enhancements:
    - Reducing spam when multiple episodes are added for a season in a short period of time
    - Deep linking to the item page to start playing the item directly from the notification


### Item added notification
- Select event "Item Added"
- Paste in template below

```json
[
    {
        {{#if_equals ItemType 'Movie'}}
          "title": "{{{Name}}} ({{Year}}) added",
          "body": "Watch movie now"
        {{/if_equals}}
        {{#if_equals ItemType 'Season'}}
          "title": "{{{SeriesName}}} season added",
          "body": "Watch season '{{{Name}}}' now"
        {{/if_equals}}
        {{#if_equals ItemType 'Episode'}}
          "title": "{{{SeriesName}}} S{{SeasonNumber00}}E{{EpisodeNumber00}} added",
          "body": "Watch episode '{{{Name}}}' now"
        {{/if_equals}}
    }
]
```

---

## Seerr

Seerr is the project formerly called Jellyseerr. Two ways to connect it, and they can
be used together.

### Requests, without writing a template

`http(s)://server.instance/Streamyfin/v1/notifications/seerr`

This route takes Seerr's own webhook body, unchanged, and decides who each event is
for. That routing is the reason it exists: an approval is addressed to the person who
asked for the media and goes to nobody else, while what the server operator has to act
on goes to administrators.

| Seerr event | Who receives it |
|---|---|
| Request Pending | Administrators |
| Request Automatically Approved | Administrators |
| Request Processing Failed | Administrators |
| Request Approved | The person who requested it |
| Request Declined | The person who requested it |
| Media Available | The person who requested it |
| Anything with an issue | Nobody, see below |

To set it up:

- Go to Settings > Notifications > Webhook
- Check "Enable Agent"
- Webhook URL: the route above
- Authorization Header: `MediaBrowser Token="{apiKey}"`, the same key as the generic
  endpoint
- Leave the JSON Payload at its default. It is Seerr's own payload that is expected
  here, so editing it will stop this working
- Select the notification types in the table above

A user only receives their own notifications if their Seerr account signs in through
Jellyfin, since the routing matches Seerr's requester against Jellyfin usernames. A
Seerr account that is local to Seerr matches nothing and the notification goes nowhere.

An event this route does not know about, one Seerr adds later, is passed through with
Seerr's own subject and message rather than dropped.

### Titles people wait for

Seerr tells the person who requested a title when it is available, and nobody else. From
the Seerr page of a movie or a show that is not on the server yet, anybody can ask the app
to tell them when it arrives. The plugin keeps the title for them and, when it lands in
Jellyfin, through Seerr or added by hand, notifies everyone who waited for it and can open
it, then takes it off their list. It needs no webhook: it watches Jellyfin's own library.

That is their one message about the title. The new item message about it, the movie added or
the batches of episodes the show arrived with, leaves them out, and so does the message about a
copy of the title in another library, a 4K one beside the main one, within the hour after they
were told: "Copies of a title within" on the Item added card sets another window, up to a day,
and 0 never leaves them out of a copy's message. Everyone else gets it as before, and a later
batch of episodes reaches them like anyone.

The same window holds for a movie nobody waited for: whoever got its new item message does not get
another one for a copy, or for the same file when Jellyfin adds it twice, as it can when its monitor
sees a folder and its next scan reads it again. A copy is known by the movie's TMDB or TVDB id, so
one that has none yet when its message goes is announced as before. A file that replaces another
still gets its updated message. The plugin keeps who was told in memory, until the server restarts.

While the message may leave somebody out, a person waiting for a title of its kind, one a pause
holds back, or one told about such a title within that window, a new movie's message waits until
Jellyfin knows the movie's TMDB or TVDB id, which is what tells who waited for it, and a batch of
episodes of a new show waits for the show's id the same way. It goes as soon as Jellyfin's
metadata came, with or without an id, ten minutes at most: "Wait for the title's id or rating" on
the Item added card sets another wait, up to an hour, and 0 does not wait for it. Once the title
has its id, the message waits no longer than "Wait for the title's metadata" says. Jellyfin
brings the metadata of new titles a few at a time, one at a time on a small server, so the last
titles of a large import can wait minutes for theirs, and a title a metadata provider failed on,
left without a rating, waits the whole wait. Everywhere else the message does not wait for an
id. A message still waiting, and a batch of episodes still gathering, go out as the server stops.
When the metadata has not come, the accounts with parental control are left out, unless the wait
for the id or rating is 0. A batch counts
the episodes still in the library when it goes. A message that goes without the id cannot tell
who waited for the title, so it reaches them too, and their own still comes with the id, also
after a restart.

If Expo turns an awaited title message away as too many, or the server cannot reach Expo, the
scheduled task "Streamyfin awaited titles" sends it again at its next run, every 15 minutes. One
Expo may have sent, an error or an answer lost on the way, is not sent again, like every other
notification: Expo could not tell it from the first.

A person who paused their notifications hears about it once the pause is over. The event is
"Awaited title" on the Notifications tab, on by default.

### Issues, and anything else, with a template

Issue events are not handled by the route above. They are a conversation rather than a
request, and the comment body is not something the plugin models, so they stay on the
generic endpoint with a template you write.

- Go to Settings > Notifications > Webhook
- Check "Enable Agent"
- Enter the generic notification endpoint as "Webhook URL"
- Copy the example below

[Template variable help](https://docs.overseerr.dev/using-overseerr/notifications/webhooks#template-variables)


## Issues Notification 

- Copy the JSON below and paste in as JSON Payload
- Select Notification Types 
  - Issue Reported
  - Issue Commented
  - Issue Resolved
  - Issue Reopened

```json
[
  {
    "title": "{{event}}",
    "body": "{{subject}}: {{message}}",
    "isAdmin": true
  },
  {
    "title": "{{event}} - {{subject}}",
    "body": "{{commentedBy_username}}: {{comment_message}}",
    "isAdmin": true
  }
]
```

