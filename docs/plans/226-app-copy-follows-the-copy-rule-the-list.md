# 226. App copy follows the copy rule

## Goal
Every text a user reads in Coral.Web, Coral.Desktop and Coral.iOS, and every message the server sends them, follows
the copy rule in `docs/design/web/README.md` and `docs/design/ios/README.md` ("Copy"). The same situation uses the
same words in every app. A platform keeps its own word ("this browser", "this computer", "Tap", "Click").

This task builds the web lines and the server lines. It also updates the quoted texts in both design READMEs. The
desktop and iOS lines stay in this list for follow-up tasks.

## The list
Each line: before → after · apps · rule point broken. Rule points: **reassurance**, **inner-workings**, **contrast**,
**filler**, **idiom**, **dash/colon**, **brevity** (long, two ideas, uncommon words), **case** (sentence case).
iOS says "Tap" where web and desktop say "Click". Lines not listed stay as they are.

### Offline (every page)
1. "Can’t reach the server. What’s already loaded keeps playing, and Coral reconnects on its own." → "Can’t reach the server." (Try again stays) · Web · reassurance, inner-workings
2. "Can’t reach {server}." + "What’s already loaded keeps playing, and Coral reconnects on its own." → "Can’t reach {server}." (Try again stays) · Desktop · reassurance, inner-workings
3. "Coral can’t reach {server}. Downloaded music plays; the rest comes back when it reconnects." → "Coral can’t reach {server}. Only downloaded music plays until Coral reaches the server." (the iOS words) · Desktop (Offline pill) · dash/colon, inner-workings

### Sign in
4. "Please enter a valid server address" → "Enter a valid server address" · iOS · filler
5. "This server hasn’t been set up yet. Use Coral’s web UI to complete setup." → "This server isn’t set up yet. Finish setting it up in a browser." (desktop's sign-in words) · iOS sign-in, iOS and Desktop API errors · brevity ("web UI")
6. "This server hasn’t been set up yet. Finish setup in Coral on the web first." → "This server isn’t set up yet. Finish setting it up in a browser." · iOS API error · brevity
7. "Something went wrong signing you in. Check your server logs for details." → "Couldn’t sign in. Check the server log." · iOS · brevity
8. "The server didn’t return a token." → "Couldn’t sign in. Try again." · iOS · inner-workings
9. "Wrong username or password." → "Username or password is incorrect" (the sign-in screen's words) · iOS and Desktop API errors · same words in every app

### Any page (app errors)
10. "The server sent something this app doesn’t understand." → "Coral couldn’t read the server’s answer. Update the app and the server." · Desktop, iOS · inner-workings, says nothing to do

### Home
11. "Point Coral at the folder on the server where your music lives. It finds new files on its own after that." → "Add the folder on the server that has your music. Coral adds new files from it." · Web, Desktop · idiom, reassurance
12. "Play a few albums and music you haven’t heard yet that sounds like them will show up here." → "Play a few albums. New music like them appears here." · Web, Desktop · brevity

### Up next, Queue, Now playing, album page
13. "Nothing up next. More like this keeps playing when this track ends." → "Nothing up next. More like this plays after this track." · Web (Queue, Now playing) · reassurance
14. "Coral hasn’t analysed how this track sounds yet. Similar tracks show up here once it has." → "Similar tracks appear here after Coral analyses this track." · Web, Desktop, iOS · brevity, idiom ("show up", "once it has")
15. "Coral hasn’t analysed how this album sounds yet. Similar albums show up here once it has." → "Similar albums appear here after Coral analyses this album." · iOS · brevity, idiom

### Track, album and queue menus
16. "Go to Album" → "Go to album" · Web, Desktop, iOS · case (the player menu already says "Go to album")
17. "Go to Artist" → "Go to artist" · Web, Desktop, iOS · case
18. "Can’t start radio right now" → "Can’t start radio. Try again." · Web, Desktop, iOS (toast) · filler

### Play on
19. "Pick up where it stopped." (under "{device} went offline") → "Continue here from where it stopped." · Web, Desktop, iOS · idiom

### Playlists
20. "You can also add tracks with Add to playlist in any track’s ··· menu." → "Or use Add to playlist in any track’s ··· menu." · Web, iOS (empty playlist) · brevity

### Favourites
21. "Tracks you favourite show up here. Click ♡ in the player, on Now playing or in any track’s ··· menu." → "No favourite tracks yet. Click ♡ in the player, on Now playing or in any track’s ··· menu." · Web, Desktop, iOS ("Tap ♡ on Now playing or in any track’s ··· menu.") · brevity ("favourite" as a verb), idiom
22. "Albums you favourite show up here. Click ♡ on any album." → "No favourite albums yet. Click ♡ on any album." · Web, Desktop, iOS · brevity, idiom
23. "Artists you favourite show up here. Click ♡ on any artist." → "No favourite artists yet. Click ♡ on any artist." · Web, Desktop, iOS · brevity, idiom

### Settings › Sessions
24. "Signing out a session means that device has to sign in again." → "A device you sign out must sign in again." · Web · brevity

### Settings › Music folders
25. "Folders on the server that Coral watches for music. New files show up on their own." → "Folders on the server with your music. Coral adds new files from them." · iOS · reassurance, inner-workings, idiom

### Settings › Sound analysis
26. "More is faster but uses more of the server’s processor. The server has {n} cores." → "More is faster. It uses more of the server’s processor. The server has {n} cores." · Web, Desktop, iOS · contrast

### Settings › Hidden from recommendations
27. "Coral leaves these tracks out of More like this, radio and playlist suggestions." → "These tracks don’t appear in More like this, radio or playlist suggestions." · Web, Desktop, iOS · idiom

### Settings › Manage artists
28. "Coral checks your library for artists you can merge." (shown when there is nothing to merge) → "No artists to merge." · Web, Desktop · inner-workings, does not say what happened

### Merge and Make one artist dialogs
29. "All {n} releases will be under {name}." → "All {n} releases move to {name}. You can undo this in Manage artists." · Web · same words in every app (desktop says it can be undone)
30. "All {n} releases will be under {name}. Your music files aren’t changed, and you can unmerge in Settings." → "All {n} releases move to {name}. You can undo this in Manage artists." · Desktop · reassurance, brevity
31. "Your music files aren’t changed." (no name typed yet) → cut · Desktop · reassurance
32. "Tags reading “{name}” stay one artist on every rescan. Your music files aren’t changed." → "Tracks tagged “{name}” will show as one artist." (the web words) · Desktop · inner-workings, reassurance
33. "{n} tracks move to {name}, and tags reading “{tag}” stay one artist on every rescan. {artist} keeps their solo tracks. Your music files aren’t changed." → "{n} tracks move to {name}. {artist} keeps their solo tracks." (the web words) · Desktop · inner-workings, reassurance, brevity

### Settings › Playback and Downloads (iOS, Desktop)
34. "Mobile data is also used in Low Data Mode." → "Low Data Mode uses the Mobile data quality." · iOS · brevity (unclear)
35. "Original quality plays your files as they are. AAC uses less data. Choose its bitrate below." → "Original quality plays your files as they are. AAC uses less data." · iOS · inner-workings ("bitrate"), wrong ("below")
36. "Ask lets you choose Original quality or AAC each time. Downloads keep playing when you’re offline." → "With Ask, you choose the quality each time. Downloads play when you’re offline." · iOS · reassurance
37. "Ask shows the quality choice each time. Downloads keep playing when Coral can’t reach the server." → "With Ask, you choose the quality each time. Downloads play when you’re offline." · Desktop · reassurance
38. "This {track|album} is already compressed, so Coral downloads it as it is." → "This {track|album} downloads in its original quality." · iOS · inner-workings

### Audio engine dialog (desktop only)
39. "libmpv is the library Coral plays audio with." → "Coral needs libmpv to play music." · Desktop · inner-workings
40. "You can still browse and play on your other devices." → "You can browse and play on your other devices." · Desktop · reassurance
41. "libmpv is the library Coral plays audio with. It’s installed but didn’t load, so music can’t play on this computer. You can still browse and play on your other devices." → "Coral needs libmpv to play music. It didn’t load, so music can’t play on this computer. You can browse and play on your other devices." · Desktop · inner-workings, contrast, reassurance
42. "libmpv is the library Coral plays audio with. It loaded but didn’t start, so music can’t play on this computer. You can still browse and play on your other devices." → "Coral needs libmpv to play music. It didn’t start, so music can’t play on this computer. You can browse and play on your other devices." · Desktop · inner-workings, contrast, reassurance
43. "libmpv is the library Coral plays audio with. Without it, music can’t play on this computer, but you can still browse and play on your other devices." → "Coral needs libmpv to play music on this computer. You can browse and play on your other devices." · Desktop · inner-workings, contrast, reassurance

### Server messages the apps show today
44. "Something went wrong on the server; see its log." → "Something went wrong on the server. Check the server log." · all apps (page errors, player) · dash/colon
45. "Playlist or entry not found." → "Playlist or track not found." · all apps (playlist page), Desktop (rename, delete) · inner-workings ("entry")
46. "Couldn't start the stream: {error}" → "Couldn’t start this track. Check the server log." (the error stays in the log) · Desktop, iOS (player) · inner-workings (exit codes), dash/colon
47. "This server can't package this track: {program} isn't installed." → "This server can’t prepare this track. Install {program} on the server." · Desktop, iOS (player) · inner-workings, dash/colon
48. "This server can't encode {format}: {program} isn't installed." → "This server can’t encode {format}. Install {program} on the server." · Desktop, iOS · dash/colon
49. "{…}: neither {a} nor {b} is installed." → "{…}. Install {a} or {b} on the server." · Desktop, iOS · dash/colon, brevity
50. "{…}: none of {list} is installed." → "{…}. Install one of these on the server: {list}." · Desktop, iOS · dash/colon
51. "The source codec is {codec}, and the client can't take it unchanged over {delivery}." → "This app can’t play {codec} at original quality. Choose another quality." · Desktop, iOS (player) · inner-workings
52. "The source codec is {codec}, which is lossy and never re-encoded, and the client can't take it over {delivery}." → "This app can’t play {codec} files." · Desktop, iOS · inner-workings, brevity
53. "The client can't take AAC over {delivery}." → "This app can’t play AAC. Choose another quality." · Desktop, iOS · inner-workings
54. "The client can't take any lossless codec over {delivery}. Request quality=aac:<bitrate> instead." → "This app can’t play lossless audio. Choose an AAC quality." · Desktop, iOS · inner-workings, contrast

### Server messages the apps get but do not show today
55. "Not signed in, or the sign-in is invalid or has expired." → "You’re signed out. Sign in again." · brevity
56. "Invalid user claims" and "Invalid session claims" → "Your sign-in isn’t valid. Sign in again." · inner-workings
57. "Session expired or revoked" → "This session has ended. Sign in again." · inner-workings
58. "No track has that id." / "No album has that id." / "No artist has that id." → "Track not found." / "Album not found." / "Artist not found." · inner-workings
59. "No liked-songs entry has that id." → "This track isn’t in your favourites." · inner-workings, words ("songs")
60. "Track {id} not found" / "Artist {id} not found" → "Track not found." / "Artist not found." · inner-workings
61. "playedAt is in the future" → "The play time is in the future." · inner-workings
62. "Unknown suggestion id." → "This suggestion is gone. Reload the list." · inner-workings
63. "Keep apart not found." / "Never-split name not found." → "There’s nothing to undo." · inner-workings
64. "MaxConcurrentInstances must be between 1 and {max}" → "Choose between 1 and {max} tracks at once." · inner-workings
65. "Failed to register library" → "Couldn’t add that folder." · inner-workings
66. "Failed to update configuration: {error}" → "Couldn’t save the settings. Check the server log." · inner-workings, dash/colon
67. "No active scan found with RequestId: {id}" → "This scan isn’t running." · inner-workings, dash/colon
68. "Couldn't make the file: {error}" → "Couldn’t prepare this track. Check the server log." · inner-workings, dash/colon
69. "A valid signature or sign-in is required." → "This link has expired. Sign in, or get a new link." · inner-workings
70. "Sync job not found." → "Download not found." · inner-workings
71. "Signing in without a password needs the server's IP address or a trusted host name, not "{host}" (Auth:TrustedHostNames)" → "To sign in without a password, open Coral by its IP address, or add {host} to Auth:TrustedHostNames." · contrast, dash/colon
72. "Web pages from {origin} can't sign in without a password (Auth:TrustedOrigins)" → "Web pages from {origin} can’t sign in without a password. To allow it, add {origin} to Auth:TrustedOrigins." · dash/colon, says nothing to do
73. "Recommendations are unavailable: the embeddings database can't be opened. See the server log." → "Recommendations are off. Check the server log." · inner-workings, dash/colon (server health)
74. "Cover art is off: libfontconfig1 is missing (install it with your package manager)" → "Cover art is off. Install libfontconfig1 with your package manager." · dash/colon (server health)
75. "Cover art is off: the image library (libSkiaSharp) couldn't load" → "Cover art is off. The image library libSkiaSharp couldn’t load." · dash/colon (server health)
76. "Data migration {id} failed: {reason}" with "{ExceptionType}; see the log" → "Coral couldn’t update its data (step {id}). Check the server log." · inner-workings, dash/colon (server health)
77. "Last.fm API credentials not configured. Please save your API key first." → "Save your Last.fm API key first." · filler, inner-workings
78. "No Last.fm session to disconnect." → "Last.fm isn’t connected." · inner-workings
79. "No Last.fm configuration to delete." → "There are no Last.fm settings to delete." · inner-workings
80. "Scrobble your music listening history to Last.fm" → "Send the tracks you play to Last.fm." · idiom ("scrobble")
81. "A simple track scrobbler." → "Sends the tracks you play to Last.fm." · filler, idiom

## Where the lines live
- **Web** (`src/clients/Coral.Web/src`): 1 `ui/States.tsx`; 11, 12 `pages/Home.tsx`; 13 `pages/Queue.tsx`,
  `pages/NowPlaying.tsx`; 14 `ui/NowPlaying.tsx`, `pages/NowPlaying.tsx`; 16–18 `lib/menus.tsx`; 19 `remote/toasts.tsx`;
  20–23 `pages/Library.tsx`; 24, 26–28 `pages/Settings.tsx`; 29 `ui/ArtistMerge.tsx`.
- **Desktop** (`src/clients/Coral.Desktop`, follow-up): 2 `Views/MainWindow.axaml`; 3 `ViewModels/States.cs`; 5, 9, 10
  `Api/CoralApi.cs`; 11 `Views/HomeView.axaml`; 12 `ViewModels/Pages.cs`; 14 `Views/NowPlayingPanel.axaml`; 16–18
  `ViewModels/Menus.cs`; 19 `Playback/RemoteControl.cs`; 21–23 `ViewModels/LibraryPages.cs`; 26 `ViewModels/Settings.cs`;
  27 `Views/HiddenTracksView.axaml`; 28, 30–33 `ViewModels/ArtistNames.cs`; 37 `Views/DownloadsView.axaml`; 39–43
  `ViewModels/Dialogs.cs`.
- **iOS** (`src/clients/Coral.iOS/Coral`, follow-up): 4, 5, 7 `UI/SignInView.swift`; 6, 9, 10 `API/CoralAPI.swift`; 8
  `App/AppModel.swift`; 14 `UI/NowPlayingView.swift`; 15–18 `UI/LibraryPages.swift`; 19 `App/RemoteControl.swift`; 20
  `UI/PlaylistViews.swift`; 21–23 `UI/CollectionPages.swift`; 25–27, 34, 35 `UI/SettingsView.swift`; 36, 38
  `UI/DownloadsView.swift`.
- **Server**: 44, 55 `src/server/Coral.Api/CoralServer.cs`; 45 `Controllers/PlaylistsController.cs`; 46, 68, 69
  `Controllers/StreamController.cs`; 47–50 `src/lib/Coral.Encoders/EncoderUnavailableException.cs`; 51–54
  `src/lib/Coral.Services/Delivery/DeliveryResolver.cs`; 56 `AdminOnlyAttribute.cs` and the controllers that send it,
  `Middleware/SessionAuthMiddleware.cs`; 57 `SessionAuthMiddleware.cs`; 58, 59 `Controllers/FavoritesController.cs`,
  `Controllers/RecommendationExclusionsController.cs`; 60, 61 `Controllers/HistoryController.cs`; 62, 63
  `Controllers/ArtistNamesController.cs`; 64 `InferenceConcurrency.cs`; 65 `Controllers/OnboardingController.cs`; 66
  `Controllers/ConfigurationController.cs`; 67 `Controllers/ScanController.cs`; 70 `Controllers/DownloadsController.cs`;
  71, 72 `src/lib/Coral.Services/Helpers/LocalSignInPolicy.cs`; 73 `EmbeddingService.cs`; 74, 75 `ArtworkImage.cs`; 76
  `Workers/DataMigrationWorker.cs`, `DataMigrations/DataMigrationRunner.cs`; 77–79 `Controllers/LastFmController.cs`; 80
  `Controllers/IntegrationsController.cs`; 81 `src/plugins/Coral.Plugin.LastFM/LastFmPlugin.cs`.

## What changes in this task
- **Web**: lines 1, 11–14, 16–24, 26–29 in the files above. Text only, no layout change.
- **Server**: lines 44–81. Text only. Line 46 and 68 stop adding the exception text (it is already logged).
- **Design READMEs**: every quoted text that the list changes, in `docs/design/web/README.md` (Up next empty states,
  offline card, No music, New to you, Hidden from recommendations, Play on offline toast, radio toast, menu item names)
  and `docs/design/ios/README.md` (sign-in errors, radio toast, Play on offline, More like this empty, Hidden from
  recommendations, menu item names, and the other iOS lines above).
- Not touched: Desktop and iOS code. Follow-up tasks take the lines marked Desktop or iOS from this file.

## Tests
- Server tests that assert a changed text get the new one: `ArtworkImageTests.cs` (:120, :126),
  `DataMigrationRunnerTests.cs:77`, `RecommendationExclusionsControllerTests.cs:43`, `DeliveryResolverTests.cs`
  (:123 checks "aac:", :156 checks "lossy"), `EncoderFactoryTests.cs:50`, `TranscoderServiceTests.cs:168`. Run
  `dotnet test` for those projects.
- `openapi.json`: no change expected (messages are not in the schema). Rebuild and check.
- Web: `bunx eslint .`, and a grep that no old line is left in `src/clients/Coral.Web/src`.
- Screenshots with `bun dev` against the coral test server: Home (New to you), Up next and Queue empty, More like this
  without analysis, track menu, radio toast, playlist empty, Favourites tabs empty, Sessions, Sound analysis, Hidden
  tracks, Manage artists, merge dialog. States the test server can't show (offline card, no music, device offline toast)
  come from a scratch server with no folders, a stopped API, or a forced state in `kiruna-browse`.

## Open questions
- "Go to Album" and "Go to Artist" are title-cased in both READMEs ("These labels are fixed in every track menu").
  The list makes them sentence case, like "Go to album" in the player menu. Strike 16 and 17 to keep them.
- "Your music files aren’t changed" (merge dialogs, desktop) is cut as reassurance. Keep it if users need to know
  merging never writes tags.
- "Can’t play this track · skipping" stays as it is in every app. The "·" is Coral's separator, not a dash aside.
- Found on the way, not in this task: `ui/ArtistMerge.tsx` checks `preview.error instanceof APIError`, but the error is
  a string, so the server's merge-preview message never shows.
