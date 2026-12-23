# The server download can be reached from other devices

## In the app now

I downloaded the real Linux server, `coral-v2.1.0-beta.2-linux-amd64.zip` from Releases, unzipped it and started
`./Coral.Api` with an empty data folder and no `--urls`.

- The log says `Now listening on: http://localhost:5000`, between many lines of database warnings. Nothing says how
  to open Coral from another device.
- `http://127.0.0.1:5000/api/auth/status` answers 200. The box's own network address (`http://172.20.0.3:5000`)
  gets no answer (connection refused). A phone on the same network gets the same.
- `./Coral.Api --urls http://10.9.9.9:5000` (an address this computer doesn't have): the workers start, the model
  download starts, then the server crashes with `Unhandled exception. System.Net.Sockets.SocketException (99):
  Cannot assign requested address`, 40 lines of stack trace, and `Aborted (core dumped)`, exit code 134.
- `docs/hosting.md`, "Connect from other devices", says to open `http://192.168.1.20:5000`. With the download that
  never works.

Windows is checked by the coordinating agent. The Windows part below is what I know about Windows Defender
Firewall. It must be confirmed there before the code relies on it.

## Goal

The server download answers on the whole network by default. At the start it says which address to open, on this
computer and on other devices. A wrong address or a busy port gives one clear line. On Windows it says when the
firewall blocks Coral and how to allow it. `--urls` and `ASPNETCORE_URLS` still win. Docker and the server inside
Coral Desktop work as now.

## Decided

The user decided: the download listens on the whole network by default, for new and existing config files. Whoever set
`--urls` or `ASPNETCORE_URLS` keeps it. The built-in server in Coral Desktop stays without a network port. It goes in
the release notes (the PR title, see below).

## What changes

### 1. The setting (config.json v6)

A new section `Listen` in `ServerConfiguration` (`src/lib/Coral.Configuration/Models/ServerConfiguration.cs`):

```json
"Listen": {
  "Address": "Network",
  "Port": 5000
}
```

- `Address`: `"Network"` (every network of this computer), `"ThisComputer"` (localhost only), or one IP address of
  this computer, like `"192.168.1.20"`. Default `"Network"`.
- `Port`: default `5000`.
- One string for the address keeps it easy to type by hand. `ListenSettings` documents the three forms.
- `CurrentVersion` goes to 6. `ConfigMigrator5` adds the missing `Listen` keys with the model's defaults, as
  `ConfigMigrator4` does. A config file that exists gets `"Network"` too.
- `ConfigMigrationTests.SettingsPerVersion` gets `[6] = Listen.Address, Listen.Port`.
- `CORAL_Listen__Address` and `CORAL_Listen__Port` work too, like every other setting.

### 2. Which address Kestrel uses (`src/server/Coral.Api`)

A small pure class `ListenAddress` (new file `src/server/Coral.Api/ListenAddress.cs`) decides it, so it can be tested
without a server:

- Embedded (Coral Desktop): nothing changes. It uses TestServer and has no port.
- When the host configuration already has `urls` (that is `--urls`, `ASPNETCORE_URLS`, a launch profile),
  `http_ports`/`https_ports` (`ASPNETCORE_HTTP_PORTS`) or a `Kestrel:Endpoints` section: Coral leaves them alone.
  Docker sets `ASPNETCORE_URLS=http://+:5000`, `.kiruna/scratch-api.sh`, `check-server.py` and the embedded tests set
  it too, so they all keep working as now.
- Else `CoralServer.Build` calls `builder.WebHost.ConfigureKestrel`: for `Network`, `Listen(IPAddress.Any, port)` and
  `Listen(IPAddress.IPv6Loopback, port)` when the computer has `::1`; `ListenLocalhost(port)` for `ThisComputer`;
  `Listen(ip, port)` for an address.
- `Network` listens on every IPv4 address and on localhost (both families), and on no other IPv6 address. A phone that
  resolves `name.local` to a global IPv6 address gets no connection there and falls back to IPv4. It is never let in
  and then refused.
- An `Address` that is not one of the three forms stops the start with one line (see 4).

Only local networks may connect when Coral itself picked `Network`. A computer with a public address (a VPS, a laptop
on some hotel networks) would otherwise be open to the internet. A connection middleware closes connections whose
remote address is not `LocalNetwork.IsLocal` (loopback, private, link-local, Tailscale, IPv6 unique local). That is the
same set that may sign in without a password, so it widens nothing. It logs the first refused address once. With
`--urls`, `ASPNETCORE_URLS` or one given address, this check is off, as now. It works on the connection's own
address, before any forwarded header.

Copy, before → after (a warning in the server log, once per start):

- — → `Coral refused a connection from 203.0.113.7. It is outside your local network.`
- — → `To allow connections from any address, start Coral with --urls "http://*:5000".`

### 3. The start lines (`Program.cs`, standalone only)

After Kestrel started (`ApplicationStarted`), Coral reads the real addresses (`IServerAddressesFeature`) and prints
plain lines with `Console.WriteLine`, like the other start lines. For `Network` it lists this computer's IPv4
addresses on private networks (`NetworkInterface`, up, not loopback), at most 4:

- First the addresses of adapters with a default gateway (the home network).
- Adapters without a gateway are left out: Hyper-V's switch, WSL, Docker and VirtualBox make them, and no other device
  reaches them. This holds on Windows, Linux and macOS.
- Tailscale (100.64.0.0/10) comes last, with its own line: a phone without Tailscale can't open it.

Copy, before → after:

- — → `Open Coral on this computer: http://localhost:5000`
- — → `Open Coral on other devices: http://192.168.1.20:5000` (one line per address)
- — → `Open Coral on devices with Tailscale: http://100.101.102.103:5000`
- — → `Coral answers only on this computer.` and `To open it on other devices, set Address to "Network" under Listen in config.json.` (for `ThisComputer`)
- — → `This computer has no network address. Connect it to a network and start Coral again.` (for `Network` with no private address)
- — → `Coral answers only at http://192.168.1.20:5000.` (one given address, or `--urls` with one address)

With `--urls` or `ASPNETCORE_URLS` Coral prints the same lines from the addresses Kestrel really uses. A wildcard
(`+`, `*`, `0.0.0.0`, `[::]`) counts as `Network`. In Coral's Docker image the container's own address is not the one
other devices use. So in a container (`DOTNET_RUNNING_IN_CONTAINER`) whose address came from `ASPNETCORE_URLS` or
`--urls`, the "other devices" line becomes the one below. The download run in some other container lists its addresses
as usual.

- — → `Open Coral on other devices with this computer's address and port 5000.`

### 4. Clear errors at the start (`Program.cs`)

Before the database and the workers start, Coral binds each address for a moment, the way Kestrel will
(`ListenAddress.CheckBeforeStart`). That also covers `--urls` and `ASPNETCORE_URLS`. A failure prints two lines, and
Coral exits with code 1, before it downloads models or scans. No stack trace. `app.Run()` becomes
`await app.StartAsync()` in a `try`, then `await app.WaitForShutdownAsync()`: a program that takes the port in the
moment between the check and the start gets the same lines.

- — → `Coral can't use the address 10.9.9.9. This computer doesn't have it.` and `Change Address under Listen in config.json.` (`AddressNotAvailable`)
- — → `Port 5000 is in use by another program.` and `Close that program or change Port under Listen in config.json.` (`AddressAlreadyInUse`)
- — → `Coral can't use the port 80. Pick a port from 1024 up.` and `Change Port under Listen in config.json.` (`AccessDenied`, Linux and macOS)
- On Windows, `AccessDenied` (WSAEACCES) comes from a reserved port range (Hyper-V, WSL, Docker Desktop) or a port another
  program holds for itself. It gets the two lines of a port in use.
- — → `Coral can't use this address. This computer doesn't have it.` and `The port is in use by another program.` and `Coral can't use this port. Pick a port from 1024 up.` (with `--urls` when Coral can't tell which address failed)
- — → `Address under Listen in config.json must be "Network", "ThisComputer" or an IP address of this computer.` (a typo)

When the address came from `--urls` or `ASPNETCORE_URLS`, the second line says `Check --urls or ASPNETCORE_URLS.`

### 5. Windows firewall (`src/server/Coral.Api`, Windows only, standalone only)

What Windows does (to confirm on Windows by the coordinating agent):

- The first time a program listens on a network address, Windows Defender Firewall shows "Windows Security Alert"
  with boxes for private and public networks. "Allow access" needs admin rights (a UAC prompt).
- "Cancel", or a user without admin rights, makes Windows add **Block** inbound rules for that program (TCP and UDP).
  A block rule wins over any allow rule. So after one Cancel, adding an allow rule does not help. The block rule must
  go.
- The alert shows once per program path. A new version unzipped into a new folder asks again.
- On a network set to "Public", a rule for private networks does not apply.
- Listening on `localhost` only shows no alert.

What Coral does, after the start, when it listens on the network. It stays small, and all of it is in
`WindowsFirewall.cs` with one call in `Program.cs`, so it can be removed without touching the rest:

- It reads two things with the `HNetCfg.FwPolicy2` COM object, which works without admin rights: an enabled inbound
  **Block** rule for this program's path on the current profile, and whether Public is the only current profile. The
  Hyper-V switch is an unidentified (Public) network, so a PC whose real networks are Private also has the Public bit.
- The `[ComImport]` interfaces list only the slots up to the last property Coral reads. The COM part is about 60 lines.
  Had it gone past about 100, the plan was one line that names the firewall part of the guide.
- Coral never changes the firewall and never asks for admin rights.
- The coordinating agent checks what Windows really does before the merge.

Copy, before → after (one case at a time):

- — → `Windows Firewall blocks Coral. Other devices can't open it.` then `To allow Coral, run this in PowerShell as administrator:` then the command, with the real path and port:
  `Get-NetFirewallApplicationFilter -Program '<path>\Coral.Api.exe' | Get-NetFirewallRule | Where-Object Action -eq Block | Remove-NetFirewallRule; New-NetFirewallRule -DisplayName "Coral" -Direction Inbound -Action Allow -Protocol TCP -LocalPort 5000 -Program '<path>\Coral.Api.exe' -Profile Private`
- — → `This network is set to Public. Other devices may not be able to open Coral.` and `Set the network to Private in Windows Settings › Network & internet.`

If the COM call fails, Coral prints nothing about the firewall. The guide still has the steps.

### 6. `docs/hosting.md`

- "With the server download": open `http://localhost:5000`, and the start lines show the address for other devices.
- New "Listen address" part: `Listen.Address` and `Listen.Port`, the three forms, and that `--urls` and
  `ASPNETCORE_URLS` win.
- "Connect from other devices": the firewall on Windows (the alert, Cancel, the PowerShell command and that it also
  removes block rules someone made on purpose, Public networks),
  macOS (System Settings › Network › Firewall, allow Coral.Api) and Linux (`sudo ufw allow 5000/tcp`,
  `sudo firewall-cmd --permanent --add-port=5000/tcp` then `sudo firewall-cmd --reload`).
- A VPN on the phone or the computer can block the local network. Mullvad has a setting "Local network sharing".
- The part about sign-in without a password stays next to it, with two more lines about the first account:
  `Before the first account exists, anyone on your network who opens Coral can create it.` and
  `Create your account when you first start the server.`

### 7. Release notes

The PR title says it for people who use Coral, for example: "The server download opens on other devices on your
network". The PR body says that existing installs listen on the network after the update, and how to go back
(`"Address": "ThisComputer"`).

## What someone on the same network can do

Before the first account exists (a new install, from the start until the owner finishes setup):

- Open the server's address and see the setup screen.
- Create the first account (`POST /api/auth/register` is open while there are no users). That account is the owner
  and an admin.
- As that admin, see every folder the server's user can read (`/api/onboarding/list-directories`), add music folders,
  and read the music in them.
- After that, every device on the network signs in as that owner without a password (`LocalNetworkSignIn`). The real
  owner finds setup done by someone else.

After the first account exists (this is how it is now for anyone who used `--urls`, and for Docker):

- Every device on the local network or Tailscale signs in as the owner without a password, while `LocalNetworkSignIn`
  is on (the default). It is the owner's full access, with the folder browser.
- With `LocalNetworkSignIn` off, they need a username and password.

This task does not widen who may sign in without a password. It makes the download reachable, so these rules now
apply to it by default.

## Answers from the user

1. **The first account:** not in this task. It changes how people set up and sign in, so the user decides it later. The
   pull request says so. Until then the guide says that anyone on the network can create the first account.
2. **Public addresses:** refused when Coral itself picked `Network`, as connection middleware, before any forwarded
   header. `Network` listens on IPv4 and localhost only (section 2).
3. **Windows firewall:** small. Only a block rule for this program and a Public network (section 5).
4. **Addresses from `--urls`:** their lines never tell people to change config.json. They say
   `Check --urls or ASPNETCORE_URLS.`
5. **The command** also removes block rules someone made on purpose. The guide says so.

## Files

- `src/lib/Coral.Configuration/Models/ServerConfiguration.cs`: `ListenSettings`, `CurrentVersion = 6`
- `src/lib/Coral.Configuration/Migrator/ConfigMigrator5.cs`: new
- `src/server/Coral.Api/ListenAddress.cs`: new, picks the endpoints and writes the start lines and errors
- `src/server/Coral.Api/CoralServer.cs`: `ConfigureKestrel` when no `urls`, the local-network connection check
- `src/server/Coral.Api/Program.cs`: start lines, bind errors, the firewall check
- `src/server/Coral.Api/WindowsFirewall.cs`: new, the COM wrapper (reads only) and its lines, called once from `Program.cs`
- `src/server/Coral.Api/openapi.json`, `src/clients/Coral.Web/src/api/schema.d.ts`,
  `src/clients/Coral.Desktop/Api/Models.g.cs`: GET /api/configuration returns the whole `ServerConfiguration`, so
  `ListenSettings` is new in the API (an addition; `VERSION` is 2.2.0, above the last tag v2.1.0-beta.2)
- `docs/hosting.md`
- `tests/lib/Coral.Api.EmbeddedTests/ChildProcesses.cs`: a standalone server can take its own variables, and remove
  inherited ones
- Tests: `tests/lib/Coral.Services.Tests/ConfigMigrationTests.cs`, new tests next to the Api tests, and
  `tests/lib/Coral.Api.EmbeddedTests` for a real standalone server

## How I will test it

- Unit tests: `ListenAddress` for each case (config `Network`, `ThisComputer`, one IP, a typo; `urls` set;
  `http_ports` set; embedded), the start lines for each case, and the bind error lines for each socket error.
- Config: migration test v5 → v6 (adds `Listen` with `Network`/5000, keeps a value that is there), and the
  `SettingsPerVersion` test.
- `Coral.Api.EmbeddedTests`: start the real `Coral.Api` as a child process without `ASPNETCORE_URLS`, with
  `CORAL_Listen__Port` set to a free port: with `Network` it answers on the box's own network address, with
  `ThisComputer` it doesn't. With `Network`, a connection to another IPv6 address of the computer is refused by the
  system (no listener there), and `[::1]` answers. On a machine without IPv6 (the agent box) there is nothing to
  connect to, so this part checks nothing there. A taken port and an address the box doesn't have exit with code 1 and the one line,
  and no stack trace in the output.
- The real download on Linux: build the zip with `src/server/Coral.Api/Packaging/package.sh` and run it as a user
  would, with no options. Open `http://<box address>:5000` from Playwright, and with `curl` from the box's address.
  This box has no second machine and no root for a network namespace. If I find a way to reach it from another
  container of this run, I use it; else I say so.
- Docker and Coral Desktop: `ASPNETCORE_URLS` keeps the Docker path; `tests/clients/Coral.Desktop.EmbeddedTests` and
  `tests/lib/Coral.Api.EmbeddedTests` still pass.
- Windows: the coordinating agent runs the download and checks the alert, Cancel, the block rule, the printed command,
  and the Public network line.
