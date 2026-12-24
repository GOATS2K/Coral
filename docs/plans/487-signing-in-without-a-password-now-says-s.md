# 487: Signing in without a password now says so in the iPhone app

## In the app now

On the simulator, against the coral service (it lets this device in without a password):

- I typed the server's address. About half a second later Sign in turned coral. Username and Password stayed
  above it, empty. Nothing said that they can stay empty.
- I pressed Sign in with both fields empty. It signed in and Home opened.

From the code (`SignInView.swift`), not tried: after a password sign-in and Sign out, the username is filled in
again. Then sign-in without a password is off until the user clears it.

## Goal

When the server lets the phone in without a password, the sign-in screen says so. The user's design for web and
desktop (`design/sign-in-available`, `SignInDesign.tsx`), with the same words and native parts.

## What changes

### Done on this branch, approved by the user (UI only)

- `SignInView`: when the server has answered yes, a glass card takes the place of Username and Password. It has the SF
  Symbol `lock.open`, a headline and a line. The server field stands alone above it. Sign in is coral and ready.
- Under Sign in, a text button in the accent text colour, with a 44pt target, switches between the card and the fields.
- All text on the form follows Dynamic Type. The fields had a fixed 17pt; they now use `.body`, which is the same size
  by default. At the accessibility sizes the mark is the small header, and the screen scrolls when it has to.
- `#Preview`s and `ShotCases`: the card, the fields with "Sign in without a password", and the card in large text.
  The screen is always dark, so there are no light pictures.

### To build

1. **What Sign in sends.** With the card showing, send an empty username and password, also when a username is saved
   from before. With the fields showing, Sign in needs both. `AppModel.signIn` stays as it is.
2. **A new address.** A change in the server field sets `local` and `withPassword` back to false at once, so the fields
   are there until the new server has answered. Today `local` is reset at the start of `.task(id: server)`.
3. **Typed already.** The card also comes when the cursor is in an empty Username or Password: the return key in Server
   moves it to Username before the server has answered, so this is the common way. The keyboard then closes. The fields
   stay only when the user has typed in them on this visit: Password has text, or Username has text that differs from
   the saved one filled in at the start. Then `withPassword` is true and "Sign in without a password" shows under
   Sign in.
4. **Focus and the keyboard.** "Use a username and password" puts the cursor in Username. "Sign in without a password"
   closes the keyboard and clears a typed password. The return key in Server closes the keyboard while the
   card shows; it does not sign in.
5. **Errors.** An error on Username or Password goes whenever the card appears, from the server's answer or from "Sign
   in without a password".
6. **VoiceOver.** The card is announced when the server's answer brings it, and reads as one element. The hint on
   Sign in goes, because the card says the same.
7. **Motion.** The card and the fields crossfade. With Reduce Motion it is the 200 ms crossfade of the design rules.
8. **Refused after all (403).** As today: the fields come back with "Enter your username and password".
   A late refusal is dropped when the address has changed since, as in the web app.

**Never:** sign in by itself. After Sign out the server is asked again and the card shows. Only a press on Sign in
signs in. No code calls `signIn()` from the server's answer.

### Copy

- Card title: — → "Sign in available"
- Card line: — → "No password needed on this network."
- Button under Sign in, with the card: — → "Use a username and password"
- Button under Sign in, with the fields: — → "Sign in without a password"
- VoiceOver announcement: — → "Sign in available. No password needed on this network."
- VoiceOver hint on Sign in: "Signs in without a password on this network" → removed

The two buttons are longer than the rule's 1 to 3 words. They are the user's own words from the web design.

## Files

- `src/clients/Coral.iOS/Coral/UI/SignInView.swift`
- `src/clients/Coral.iOS/CoralTests/Shots/ShotCases.swift`
- `src/clients/Coral.iOS/CoralUITests/SignInUITests.swift`
- `src/clients/Coral.iOS/CoralUITests/CoralUITestCase.swift` (`signIn()` types a username and password)
- `docs/design/ios/README.md`, "Sign in": the card, the button under Sign in, and large text

No server or API change.

## Tests

- `testLocalSignIn`: type the address, wait for the card, check that Username is gone, press Sign in, wait for Home.
- `testWrongPasswordShowsError` and the shared `signIn()`: wait for the server's answer, press "Use a username and
  password" when it is there, then type. Without this they fail, since the card replaces the fields.
- New `testUsernameAndPasswordInstead`: the button brings the fields back, "Sign in without a password" brings the
  card back, and the password is empty when the fields show again.
- New `testNewAddressBringsTheFieldsBack`: with the card showing, a changed address brings the fields back at once.
- `testWrongPasswordShowsError` then presses "Sign in without a password" and checks that the error is gone.
- New `testSignOutStaysSignedOut`: sign in without a password, sign out, wait for the card, and check that the sign-in
  screen is still there and Home is not.
- New `testReturnKeyStillShowsTheCard`: type the address, press return, wait for the card, and check that the keyboard
  is closed.
- The rule for item 3 goes in a small plain function with a unit test: both empty, a saved username, a changed
  username, a typed password. Typing before the answer cannot be timed against the real server.
- A refused sign-in cannot be made on the real server. It has its `#Preview`.
- `signIn()` is a shared helper, so the full iOS UI suite runs once before the pull request.
- By hand on the simulator: the largest text size with the keyboard up, and a server that does not offer it.

So far `testLocalSignIn` and the preview shots pass with the new UI. `testWrongPasswordShowsError` has not been run on
it and needs the change above.

## Open questions

None that stop the work. I assumed item 3: the fields stay when the user has already typed in them. The web design
swaps them for the card.
