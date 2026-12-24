# 486: Signing in without a password now says so, in the web and desktop apps

## In the app now

- **Web**, `bun dev` on the `coral` server, which lets this device in without a password. The first visit signs in by
  itself. After Settings › Sign out the page shows Username, Password and a disabled Sign in. `GET /api/Auth/status`
  still says `localSignInAvailable: true`, but the page never looks at it. A reload shows the same page. Without a
  password there is no way back in.
- **Desktop**, the real sign-in page in a headless view test, with Server set to the `coral` server: after the answer,
  Sign in lights up under an empty Username and Password. When the server then refuses, Password gets the ring, with
  "Enter your username and password".
- **The design** (`design/sign-in-available`, 0cdc765c), drawn in the browser: Server in its own group, the card 12
  under it, the coral pill 20 under that, the text button 16 under the pill.

## Goal

When the server says it lets this device in, the card takes the place of Username and Password, and Sign in is ready.
The design is built as it is. The server does not change, so the same devices may sign in as before.

## What the user gets

- **The card** shows once the status says `localSignInAvailable` and the server is set up. Until then, and when the
  server is slow, can't be reached or isn't set up, the page works as today.
- **The text button** under Sign in switches between the card and the fields. It shows only while the server allows
  signing in without a password. Switching clears the error line and ring. To the fields: focus goes to Username.
- **Someone already typing** a username or password when the answer comes keeps the fields. The text button then reads
  "Sign in without a password". Text that the browser, a password manager or Coral's own
  code fills in does not count as typing.
- **Refused after all** (403): the fields come back with the ring on Password and "Enter your username and password".
  The text button goes away.
- **Sign in** is the coral pill for both ways, with the spinner in its text colour while busy.
- **After Sign out** the card shows and waits for a press. A key still held down from Sign out must not press Sign in.
- **Desktop:** another address in Server brings the fields back at once, clears the old error, and asks the new server.
  "Use this computer" stays last. The notes "This server isn’t set up yet." and "This server is set up. Sign in." stay.

## Copy

| Where | Before | After |
|---|---|---|
| Card, title | — | "Sign in available" |
| Card, line | — | "No password needed on this network." |
| Text button, with the card | — | "Use a username and password" |
| Text button, with the fields | — | "Sign in without a password" |
| Web, refused | — | "Enter your username and password" (desktop's line today) |

"Sign in", "Set up", "Use this computer" and the other error lines stay.

## Files

### Web (`src/clients/Coral.Web`)

- `src/App.tsx`: `loadSession` also returns whether this device may sign in without a password: the status's answer,
  or `false` when its own local sign-in was just refused. `App` gives it to `SignIn`. While signed in it is unset, so
  the page asks again after Sign out or a 401.
- `src/pages/Auth.tsx`, `SignIn`:
  - Asks `GET /api/Auth/status` when `App` has no answer, and after coming back from "Can’t reach Coral". It only
    changes what the page shows. An answer after the page closed is dropped, an error leaves the fields.
  - The card way posts to `/api/Auth/local`, as `loadSession` does. It calls `signingIn()` first and removes the
    signed-out mark only after it worked, as the password way does.
  - 403: refused, as above. 409 (not set up): checks the session again, which opens setup. Unreachable: as today.
  - The open lock comes from the design. Its `noFocus` is not needed.
  - Screen readers: the `role="status"` element is always on the page and the card's text goes into it, because
    readers announce a change in a region they already know. When focus was in a field that goes away, it moves to
    Sign in, and repeated key presses on it are ignored.
- `src/index.css`: the design's `.auth-free` and `.auth-other`. The button is today's `.auth-button`.
- `SignInDesign.tsx` is not on main. Its parts are copied from the design branch, so the file never comes in.
- `e2e/mock-api.ts`: a switch for `localSignInAvailable`, and an answer for `POST /api/Auth/local`.
- `e2e/sign-in.spec.ts` (new).

### Desktop (`src/clients/Coral.Desktop`)

- `ViewModels/SignInViewModel.cs`:
  - New `WithPassword`. `IsLocalSignIn` becomes `LocalAvailable && !WithPassword`; empty fields no longer decide.
    This matters after Sign out, where the username of before is still filled in.
  - A failed sign-in to an address the user has since changed changes nothing on the page. A sign-in that works keeps
    the address it was sent to.
  - A refusal stands until the address changes, also when the server on this computer refuses the app
    (`ThisComputerShell.cs`): a status that answers later does not bring the card back.
  - `CheckLocal` resets it. The view sets it when the user types or pastes in
    Username or Password; text that code fills in does not. A command switches it.
  - `OnServerChanged` also clears the message and the ring on Password.
  - The existing guard against late answers (`_asked`) stays. No locks.
- `Views/SignInView.axaml`: Server in its own `authGroup`; 12 under it the card or the second group; 20 to the button;
  then the two text buttons.
- `Views/SignInView.axaml.cs`: focus as on the web, and the guard for a held Enter (Sign in is the window's default
  button, so a repeated Enter reaches it).
- Screen readers: a text element with `LiveSetting="Polite"` that is always there and gets the card's text. Avalonia
  11.3.23 announces a live region only when its name changes (read in its source, Windows and macOS), so showing a
  hidden card alone would stay silent.
- `Views/Styles.axaml`, `App.axaml`: a new `accentButton` class for the coral pill (50 tall, full radius, 17/600, the
  web's colours and shadow for dark and light, .4 when disabled, the focus ring). `authButton` is left alone, so Sign
  out in Settings stays as it is.
- `Theme/Icons.cs`: `LockOpen`, the design's path.

### Docs

- `docs/design/web/README.md`: "Card button" is Sign out's (and desktop setup's); a new part for the accent button;
  "Sign in and setup" gets the card, the text button, desktop's two groups, typing, refused, focus and screen readers.

## Tests

- **Web e2e**, phone and desktop size: the card after Sign out, and no `POST /local` until the press, also after a
  reload; the press signs in; both switches; a 403; a silent status keeps the fields; a late answer while typing keeps
  the fields; not allowed looks as today; Enter held from Sign out signs nothing in; the status element has the card's
  text. `sign-out.spec.ts` and `cache.spec.ts` must pass unchanged.
- **Desktop**, `SignInLocalTests`: the card with a username left from before; switching; typing before the answer; a
  changed address brings the fields back and drops the old answer and error; refused; not set up; after Sign out.
  A view test for the held Enter and for the live text. `ButtonNameTests` and the setup tests must pass.
- **By hand:** the web app on this branch's server (`.kiruna/scratch-api.sh`), with sign-in, Sign out and sign-in again.
  Desktop against the `coral` server.
- `bunx eslint .`, `bun run e2e`, the desktop tests in parts (the box has 3 GB).
- **Pictures** for the pull request, before and after, dark and light: web at 1280×800 and 390×844, desktop at
  1040×720. The card, the fields with the text button, and the refused state.

The server and the API client stay the same: the endpoints and names this needs are all there.

## Open questions

None that stop the work. What I assume:

- **Desktop's setup pages** keep the card button on Continue, Done and Try again, because the task names the sign-in
  pages. "Set up" on the sign-in page is the same button as Sign in, so it becomes coral too.
- **A server that says yes and then refuses:** the status request carries no `Origin`, the sign-in does, so behind some
  proxies the card can show and the press is refused. The user then gets the refused state. On a first visit the app
  has already tried, so the fields show at once.
