# MovieBoxPro for Jellyfin

An unofficial Jellyfin plugin (and optional web client patch) that brings your MovieBoxPro movies and TV
shows into normal Jellyfin libraries. Every Jellyfin app can then browse and play them: Android TV, LG,
Samsung, Chromecast, Infuse and others.

![MovieBoxPro row on the Jellyfin search page](screenshots/search-row.png)

> This project is not connected to MovieBoxPro or Jellyfin. It uses the undocumented MovieBoxPro API
> (taken from the MovieBoxPro Roku client). That API can change at any time. Use your own MovieBoxPro
> account.

## What you get

- **Libraries:** the plugin writes `.strm` pointer files, `.nfo` metadata and artwork into two folders,
  `Movies` and `Shows`. Nothing is downloaded.
- **Playback:** when a player starts a title, Jellyfin asks the plugin for a fresh MovieBoxPro stream link
  and redirects the player to it. Expiring links never end up in your library.
- **Search and add one title:** search the whole MovieBoxPro catalogue from the plugin settings page, or
  from a small standalone page you can bookmark.
- **Search row in Jellyfin (optional):** a small patch for the Jellyfin web client adds a **MovieBoxPro**
  row to the Jellyfin search page, with an **Add** button. Admin users only.

## Requirements

- Jellyfin **12.1 or newer** with the .NET 10 server. The plugin is built for the Jellyfin version you
  name in the build. A plugin built for a newer Jellyfin does not load in an older server.
- A MovieBoxPro account.
- For the web client patch: the official `jellyfin/jellyfin` Docker image (or another install that serves
  the web client from `/jellyfin/jellyfin-web`), and Docker plus Node to build it.

## Download

Ready-made files are on the [Releases](../../releases) page:

- `MovieBoxPro-12.1.0.zip` - the plugin for Jellyfin 12.1.x.
- `jellyfin-web-12.1-movieboxpro.zip` - the patched web client for Jellyfin 12.1.0, with the MovieBoxPro
  search row.

## Install the plugin

1. Stop Jellyfin.
2. Copy the `MovieBoxPro` folder (it holds `Jellyfin.Plugin.MovieBoxPro.dll` and `meta.json`) into the
   Jellyfin plugin folder:
   - Windows: `%ProgramData%\Jellyfin\Server\plugins\MovieBoxPro\`
   - Linux: `/var/lib/jellyfin/plugins/MovieBoxPro/` (or your data folder `plugins/MovieBoxPro/`)
   - Docker (official image, `/config` is the config folder):

     ```bash
     unzip MovieBoxPro-12.1.0.zip
     docker cp MovieBoxPro jellyfin:/config/plugins/MovieBoxPro
     docker restart jellyfin
     ```

     The plugin stays in the `/config` volume, so it survives container updates.
3. Start Jellyfin. Open Dashboard -> Plugins -> MovieBoxPro.

## Setup

1. **Connect your account.** Press **Get login code**. Enter the shown code in the MovieBoxPro app or
   website (device login). Press **Check login** when you approved it. The page shows "Connected as ...".
2. **Library folder.** The default is `<jellyfin data folder>/movieboxpro`. Keep it or pick any folder the
   Jellyfin process can write to. Inside Docker this is a path in the container (for example
   `/config/movieboxpro`). No extra Docker mount is needed.
3. **Jellyfin address for players.** Fill in the address your players use, for example
   `http://192.168.1.10:8096`. For Docker, use the host address and the port that is mapped to port 8096
   (for example `http://192.168.1.10:8097`). The value is written into the `.strm` files, so do not leave
   it on `localhost` unless the players run on the same machine as Jellyfin.
4. **Save settings**, then press **Sync now**. Watch the progress text. When the sync ends, add one
   library:
   - Dashboard -> Libraries -> Add Media Library -> Content type **Mixed Movies and Shows** -> name it
     **MovieBoxPro** -> folder `<Library folder>` (for example `/config/movieboxpro`).

   MovieBoxPro then appears as its own section in every Jellyfin app, next to your Movies and Shows
   libraries. The first page of the section has two folders: **Movies** and **Shows**. You can also add
   `<Library folder>/Movies` as a **Movies** library and `<Library folder>/Shows` as a **Shows** library
   instead. Do not add both variants: the same files would be listed twice.

   If "Scan the Jellyfin library after each sync" is on, the scan starts by itself after the sync.
   Otherwise press "Scan All Libraries" in the Dashboard.
5. Open any Jellyfin app. The movies and shows are in the new libraries and play through MovieBoxPro.

A scheduled Jellyfin task named **MovieBoxPro** -> **Sync MovieBoxPro library** runs every 6 hours. It can
be edited under Dashboard -> Scheduled Tasks.

## Search and add one title

The sync only writes a small part of the MovieBoxPro catalogue (the home feed rows and the configured
list pages). Every Jellyfin app can search the titles that are in the library. For any other title, use
the search box in the plugin settings (Dashboard -> Plugins -> MovieBoxPro -> **4. Search and add a
title**):

1. Type a name and press **Search**. The plugin searches the whole MovieBoxPro catalogue.
2. Press **Add** next to the right result. The plugin writes the title into `Movies` or `Shows` (for a TV
   show: all seasons and episodes) and starts a library scan.
3. The title then shows up in the MovieBoxPro section, and the normal Jellyfin search finds it.

Titles added this way are pinned in `movieboxpro-manifest.json` and stay in the library after later
syncs. A TV show with very many episodes takes longer to add.

### Standalone search page

The same search and add controls are also on a small page of their own. It needs no Jellyfin login: the
page is guarded by the plugin's stream key, like the stream links. Copy the key from the plugin data file
(`StreamKey`) or from any `.strm` file (the `k=` part of the link).

```
http://<your-jellyfin>/MovieBoxPro/Find?k=<stream key>
```

Bookmark the page in a browser or add it to a phone home screen. Press **Add** on a result to put the
title into the library.

## Search row in Jellyfin (web client patch)

The patch adds a **MovieBoxPro** row under the normal results on the Jellyfin search page. Each card has
an **Add** button that writes the title into the library. After that the card shows **In library**.

- The row shows on every search page, also when the library has no results for the text.
- The row is for admin users only. The plugin endpoints behind it need admin rights. Other users see no
  row.
- The row needs no extra settings. It talks to the plugin that is already installed.

Tested on Jellyfin **12.1.0** only. The patched web client must match the Jellyfin server version. After a
Jellyfin update, build the web client again from the matching `jellyfin-web` tag.

### Option A: use the ready-made web client (Docker)

1. Download `jellyfin-web-12.1-movieboxpro.zip` from [Releases](../../releases). Unzip it, for example to
   `/srv/jellyfin-web-movieboxpro`. The folder holds `index.html`, `search.*.js` and the other web files.
2. Add a read-only mount to the `jellyfin` service in your compose file:

   ```yaml
   services:
     jellyfin:
       volumes:
         - /srv/jellyfin-web-movieboxpro:/jellyfin/jellyfin-web:ro
   ```

3. Recreate the Jellyfin container:

   ```bash
   docker compose up -d jellyfin
   ```

4. Open Jellyfin in the browser and press **Ctrl+F5**. Sign in as an admin user and search for any title.

To undo the patch, remove the mount line, recreate the container and press **Ctrl+F5**.

### Option B: build it yourself

You need Docker, curl and tar. The script downloads the matching `jellyfin-web` source, copies the three
patched files over it and builds the web client in a `node:24-alpine` container. It takes about 3 minutes.

```bash
cd web-patch
./build.sh              # jellyfin-web v12.1 for Jellyfin 12.1.0
./build.sh v12.1 12.1.0 # same, with explicit arguments
```

The patched web client is written to `web-patch/dist`. Copy that folder to your server and mount it as
shown in Option A.

The patch changes three files in `jellyfin-web-<version>/src/apps/legacy/features/search/components/`:

| File | Change |
| --- | --- |
| `MovieBoxProResultsRow.tsx` | New. The MovieBoxPro row: search, Show more, Add, In library. Hides itself on 401, 403 and 404. |
| `movieboxpro.scss` | New. Styles for the row. |
| `SearchResults.tsx` | Edited. Shows the MovieBoxPro row also when the normal search has no results, and in library searches. |

## Settings

| Setting | Meaning |
| --- | --- |
| Library folder | Where the `Movies` and `Shows` folders are written. |
| Jellyfin address for players | Base address used inside `.strm` files. |
| List pages to sync | 24 movies and 24 TV shows per page. Featured rows of the MovieBoxPro home feed are always added. 0 = only the home feed rows. |
| Sync movies / Sync TV shows | Switches for each content type. |
| Fetch full details for each title | Calls the MovieBoxPro detail API for plots, genres, ratings, year. It also gives the season list for TV shows. Slow, but better metadata. |
| Scan the Jellyfin library after each sync | Calls the Jellyfin library scan at the end of a sync. |

## Files written by the plugin

```
<Library folder>/
  movieboxpro-manifest.json          # list of generated folders, used to remove titles that left the catalogue
  Movies/
    <Title> (<Year>)/
      <Title> (<Year>).strm
      <Title> (<Year>).nfo
      poster.jpg
      fanart.jpg
  Shows/
    <Series> (<Year>)/
      tvshow.nfo
      poster.jpg
      fanart.jpg
      Season 01/
        <Series> - S01E01 - <Episode>.strm
        <Series> - S01E01 - <Episode>.nfo
```

Titles that are no longer in the synced MovieBoxPro lists are removed from the folders on the next sync.
Folders not created by the plugin are never touched.

## Build the plugin from source

The script needs the .NET 10 SDK (`dotnet`). It writes `plugin/dist/MovieBoxPro/` (the files to install),
`plugin/dist/MovieBoxPro-<version>.zip` and a copy as `plugin/MovieBoxPro.zip`.

```bash
cd plugin
./build.sh 12.1.0     # Jellyfin server version to build against
```

Without a version argument it builds against the latest release (12.4.0). The script sets `targetAbi` in
`meta.json` to the Jellyfin version it is built for.

## How it works

- Nothing is downloaded. The plugin only writes small text files: a `.strm` pointer file per title (one
  line, about 80 bytes), a `.nfo` metadata file and artwork. Jellyfin needs one file per title to list it
  in its libraries.
- The `.strm` file points to this Jellyfin server: `/MovieBoxPro/Stream/m/<id>?k=<key>` for movies and
  `/MovieBoxPro/Stream/e/<id>/<season>/<episode>?k=<key>` for episodes.
- When a player starts playback, Jellyfin calls that address. The plugin asks MovieBoxPro for a fresh
  stream link and redirects the player to it.
- The stream address is protected by a random key. Only your Jellyfin server talks to MovieBoxPro.
- Login uses the MovieBoxPro device code flow: `Add_captcha` gives a code, `Login_captcha_v2` returns
  `uid_v2` (the session token) after you approve the code in the MovieBoxPro app.
- Requests are signed the same way as the MovieBoxPro Roku client (DES-CBC + MD5 verify) and are sent
  with a Roku user agent, because MovieBoxPro blocks other user agents.
- The stream endpoint `MovieBoxPro/Stream/...` is anonymous so players can use it; the random `k` key in
  the `.strm` files is the access check.
- Stream links are cached for 8 minutes per title to avoid repeated MovieBoxPro calls during playback
  start.
- The plugin endpoints for search and add (`MovieBoxPro/Search`, `MovieBoxPro/Search/Add`) need admin
  rights.

## Rate limits

MovieBoxPro limits how fast requests may come in (HTTP 429). The plugin sends at most one request every
0.4 seconds. When MovieBoxPro still answers 429, the plugin slows down, waits (5, 10, 20 and 40 seconds,
or the `Retry-After` time when MovieBoxPro sends one) and tries again. If the limit does not clear, the
sync stops early, keeps the files it already wrote and says so in the status line. Wait a few minutes and
press **Sync now** again to finish.

A full sync with one list page is about 400 to 600 requests, so it takes roughly 4 to 6 minutes.

## Troubleshooting

- **Sync fails with "not connected"**: press Get login code again and approve the new code.
- **Playback fails (HTTP 502)**: the MovieBoxPro account lost its VIP state or the session expired. Sync
  again with a fresh login. Check the Jellyfin log at Dashboard -> Logs for the MovieBoxPro line.
- **Sync says it wrote titles but the libraries are empty**: check that the MovieBoxPro library points
  exactly to `<Library folder>` (or the two libraries to `<Library folder>/Movies` and
  `<Library folder>/Shows`), then run a library scan.
- **Players cannot play, server can**: the "Jellyfin address for players" is probably `localhost` or
  `127.0.0.1`. Set the LAN or public address of the server, save, then run **Sync now** again so the
  `.strm` files get the new address.
- **The MovieBoxPro search row does not show**: press **Ctrl+F5** to load the new web client. Sign in as
  an admin user. Check that the mount is active (`docker inspect jellyfin`) and that the browser console
  shows no errors. If the web client does not match the Jellyfin version, the page can fail to load;
  remove the mount and rebuild from the matching tag.
- **A title is missing from the search row**: the MovieBoxPro search API sometimes misses exact titles.
  Try a shorter name or the search box in the plugin settings.

## Notes

- The MovieBoxPro API used here is not documented or official. It comes from the MovieBoxPro Roku client
  and may change.
- When `Fetch full details` is off, TV shows cannot be listed with seasons (the season list comes from the
  detail call), so keep it on for TV shows.
- The web client patch is a modified copy of `jellyfin-web`. Do not share it as an official Jellyfin
  build. Keep the license and source with it.

## Repository layout

```
plugin/       Jellyfin plugin source (C#), build.sh and meta.json
web-patch/    Patched jellyfin-web search files and build.sh
screenshots/  Screenshots of the search row
LICENSE       GNU GPL v2 (same license as jellyfin-web)
```

## License

GNU General Public License v2. See [LICENSE](LICENSE). The web client patch is a modified copy of
`jellyfin-web`, which is also licensed under GPL v2.
