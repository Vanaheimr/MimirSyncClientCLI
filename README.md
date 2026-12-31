# MimirSyncClientCLI

[![CI](https://github.com/Vanaheimr/MimirSyncClientCLI/actions/workflows/ci.yml/badge.svg?branch=master&event=push)](https://github.com/Vanaheimr/MimirSyncClientCLI/actions/workflows/ci.yml)

The sync client of [Mimir](https://github.com/Vanaheimr/Mimir), the file
server of [MimirCLI](https://github.com/Vanaheimr/MimirCLI): it keeps folders
of this computer alike with folders on the servers. What changes here goes
there, and what changes there comes here — to and from whichever server is up.
On Windows, macOS and Linux.

What the sync *is* lives in Mimir's library
[MimirSyncClient](libs/Mimir/README.md#the-sync-clients). This repository is
the program around it, in the style of the other Vanaheimr CLIs: defaults in
code ([`Configuration.cs`](MimirSyncClientCLI/Configuration.cs)), a banner that
says what matters, and a command line with Tab completion while it runs. Once
it is set up, it starts at every sign-in and runs in the background.

> **Status: in use, built from source — there are no releases yet.** Folders are synced
> both ways: moves stay moves, a file changed on both sides keeps the servers'
> version and gets a conflict copy beside it, and a change wins over a
> removal. When the server it talks to goes down, it goes on with another
> one that replicates with it, without loading everything again. It is set up
> at its prompt, starts at sign-in on each of the three systems, and can be
> asked from a second terminal how it is doing. It signs in with the login's
> password, with an SSH key the login has, or with time-based one-time
> passwords — the last two keep no password on this computer. There is no tray
> icon yet.

## Run it

```powershell
git clone --recurse-submodules https://github.com/Vanaheimr/MimirSyncClientCLI.git
```

```powershell
dotnet run --project MimirSyncClientCLI\MimirSyncClientCLI
```

You need .NET 11 and nothing else: no Node.js, because the client has no web
frontend. The banner says what it still needs. Type the rest at its prompt.

```text
mimir-sync> server add https://files.example.org:8443/
mimir-sync> account alice
Password of 'alice':
mimir-sync@alice> folder add D:\Mimir
mimir-sync@alice> status
mimir-sync@alice> autostart on
mimir-sync@alice> quit
```

- **`server add`** needs one server only. The others that replicate with it are
  learned from it, kept, and used when it is down.
- **Self-signed certificates.** A server with a self-signed certificate (the
  one a fresh MimirCLI makes) is added only with its SHA-256. `server add`
  shows the SHA-256 it was given. Compare it with the one in the server's
  banner, then type `server add <url> <sha-256>`. If a server later shows
  another certificate, it is refused.
- **`account`** asks for the password without showing it. Then it asks the
  server whether the login and password are right, and only then keeps them.
  Two ways keep no password here — see [Signing in without a password](#signing-in-without-a-password).
- **`folder add <directory> [<path there>]`** syncs the directory with the
  login's private directory, `/home`, unless a path on the servers is given,
  for example `/team/photos` for a mount. A directory that does not exist yet
  is made, here and on the servers; a path the servers cannot make, such as
  one beside `/home` and the mounts, is refused. What is on both sides at the
  start ends up on both sides, and files that are alike are not copied.
- **`autostart on`** starts the sync at every sign-in. `quit` then hands the
  sync over to that start right away.

All commands, from the folder the clone is in:

```powershell
dotnet run --project MimirSyncClientCLI\MimirSyncClientCLI -- --help
```

## Signing in without a password

Both of these keep no password on this computer, and both work with every
server, because the servers replicate the keys and secrets among themselves.

**With an SSH key** the login has on the servers — the same one as for SFTP:

```text
mimir-sync> account alice --key C:\Users\alice\.ssh\id_ed25519
```

The administrator gives the login the public key at the server's prompt,
with `user keys alice add ssh-ed25519 AAAA...`. The client signs a challenge
of the server's with the key, as `ssh-keygen -Y sign` does, and gets a
session for it. The private key stays where it is; `client.json` only names
the file.
- **Key types:** ed25519, ECDSA and RSA, in OpenSSH's format. PuTTYgen
  saves a key in that format with *Conversions → Export OpenSSH key*.
- **Encrypted keys:** the program asks for the passphrase and keeps it as it
  would keep a password, so that the sync can start at sign-in without you.
- **Taking the key away** at the server (`user keys alice remove <fingerprint>`)
  ends the client's sessions at once.

**With time-based one-time passwords:** at the server,
`user totp alice new` makes a secret and shows it once. Then:

```text
mimir-sync> account alice --totp
One-time password secret of 'alice':
```

- **What crosses the network:** every request carries a one-time password
  made of the secret just before it goes out (Hermod's TOTP: 12 characters,
  made anew every 30 seconds). Each one is good for a minute and a half at
  most, wherever it ends up.
- **Where the secret is kept:** in the same place as a password would be.
- **The clock:** this computer's clock has to be right to within about half
  a minute.
- **Over SSH:** the same secret also signs in to SFTP, as keyboard-interactive.

## Over SSH

A server can be talked to over its SSH port instead of HTTPS, where only
SSH gets through to it, or where it has no certificate worth the name:

```text
mimir-sync> server add ssh://files.example.org:8022
ssh://files.example.org:8022/ shows the host key
  SHA256:Xx0y...
Compare it with the one the server's banner shows. If they are alike:
  server add ssh://files.example.org:8022/ SHA256:Xx0y...
```

- **What runs over it:** everything the sync does over HTTPS — the feed, the
  files up and down, moves, removals — in one channel of one SSH connection,
  as CBOR. A feed that waits holds up nothing else on it.
- **The host key:** a server is taken only with the fingerprint of its host
  key, and a server that shows another one is not talked to at all.
- **Signing in:** with `--key` or `--totp`, never with a password; a login
  with a password passes SSH servers over and says so in `server list`.
- **Another server:** SSH and HTTPS servers can be mixed — the order of
  `server list` is the order they are tried in. The servers a server names
  are its HTTPS URLs.

## At the prompt

`help` lists the commands, and Tab completes them.

| Command | What it does |
|---|---|
| `status` | The login, the servers (`*` marks the one that answered last, and down ones say why), the folders with their last pass, whether the sync starts at sign-in, and where the log is |
| `server [list \| add <url> [<sha-256>] \| remove <url or n> \| first <url or n>]` | The servers, asked in this order |
| `account [<login> [<password>] \| <login> --key <file> \| <login> --totp [<secret>] \| forget]` | The login, and how it signs in. Without a password it asks for one, and a password typed on the line stays out of the history |
| `folder [list \| add <dir> [<path>] \| remove <name, n or dir>]` | The folders. A folder that is removed keeps its files, and if it is added again later it is begun anew |
| `sync [<folder>]` | A pass now, rather than when the next change comes |
| `pause [<folder>]`, `resume [<folder>]` | Leave a folder (or every folder) alone. This also holds after a restart. What changed meanwhile is synced on `resume` |
| `conflicts [<folder>]` | The conflict copies, `name.sync-conflict-<when>-<client>.ext`: the version from here, beside the one from the servers. Look at them, merge them by hand, and delete them |
| `autostart [on \| off]` | Whether the sync starts at sign-in |
| `log [debug\|info\|warning\|error\|off]` | How much of the log this console shows |

Without these commands, the sync keeps going on its own. A change here is
synced about a second after it is made. A change on the servers arrives
because the servers hold the client's request open until there is one.
Everything is looked through once every five minutes as well.

## In the background

`autostart on` sets up the sync to start at sign-in, for this user only and
without administrator rights:

| System | How it starts |
|---|---|
| Windows | A value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (the same place OneDrive and Dropbox use) |
| Linux | A systemd user unit, `~/.config/systemd/user/mimir-sync-client.service`, enabled for `default.target` |
| macOS | A launchd agent, `~/Library/LaunchAgents/org.graphdefined.mimir-sync-client.plist` |

That start runs this program with `--background`: no prompt, and the log
goes into `config/logs/`, one file a day, kept for 14 days. Only one sync runs
per configuration. A second start in the background ends quietly. A start at
a terminal stops the one in the background and takes over, and on `quit` it
hands back to it.

From a second terminal:

```powershell
dotnet run --project MimirSyncClientCLI\MimirSyncClientCLI -- --status
```

```powershell
dotnet run --project MimirSyncClientCLI\MimirSyncClientCLI -- --stop
```

`--once` makes one pass over every folder and ends. It exits with 0 if every
folder went well and 1 if not, for a script or a scheduled task.

## What is kept, and where

Everything this client keeps on this computer is in `MimirSyncClientCLI/config/`,
or in the folder given with `--config`. None of it goes into git; see
[`config/README.md`](MimirSyncClientCLI/config/README.md). The password — or
the passphrase of the key, or the one-time password secret — is protected
with DPAPI for the Windows user. On Linux and macOS it is in a file only that
user may read (0600).

Inside every synced folder, the client keeps its own state in `.mimir-sync/`.
This is the state both sides last agreed on, and that state is how it tells
which side changed. It never syncs `.mimir-sync`, links, or what operating
systems and office programs leave beside files (`.DS_Store`, `Thumbs.db`,
`desktop.ini`, `~$…`, `.~lock.…`, `*.tmp`, `*.partial`).

A few safeguards:

- **A missing folder.** If a synced folder is not there (a disk not plugged
  in), it is not taken for "everything removed". Nothing is removed on the
  servers, and the folder is synced again once it is back.
- **Refused folders.** A folder cannot be the root of a drive, the home
  directory itself, a folder inside another synced folder, or a folder that
  holds this client's configuration.

## Tests

```powershell
dotnet test MimirSyncClientCLI.slnx
```

They start real Mimir servers in the test process, two that replicate with
each other, and drive the client against them:

- the commands as somebody setting up the sync would type them;
- learning the second server, and going on with it when the first goes down;
- a server over SSH: taken with its host key alone, synced with a key and
  with one-time passwords, and passed over with a password;
- pause and resume, conflict copies, removing a folder and adding it again;
- `--once`, and `--background` until `--stop`;
- one sync per configuration;
- the start at sign-in on each system.

That last group writes into a home directory of the test's own and a registry
that only records what it was told: nothing of yours is touched.

## Limits of this version

- **Tested so far:** on Windows, in tests and as real processes. Linux and
  macOS are covered by CI, which runs the tests and the background start
  there, but nobody has signed in on them yet with the start at sign-in
  turned on.
- **Window at sign-in on Windows:** a program like this one gets a console
  window when Windows starts it. The sync lets go of that window at once, so
  it may flash briefly.
- **The password:** with `account <login> <password>`, the login's own
  password is kept on this computer, and changing it on the server means
  typing `account` here again. `--key` and `--totp` keep none.
- **SSH agents:** `--key` reads a key file. Keys held only in an SSH agent
  (Windows' OpenSSH agent, 1Password, ...) are not used yet.
- **No tray icon or menu bar icon yet.** `--status` and the log are what there
  is.

## Layout

| Path | What is there |
|---|---|
| `MimirSyncClientCLI/` | The program: `Program.cs` (switches, how it runs), `SyncService.cs` (the folders, the servers, the login), `Autostart.cs`, `Instance.cs` (one sync per configuration), `CLI/CLICommands/` (one file per command) |
| `MimirSyncClientCLITests/` | The tests, with real Mimir servers |
| `libs/Mimir`, `libs/Hermod`, `libs/Styx` | The libraries, as pinned submodules: the sync and the servers of the tests, HTTP and SSH, and the command line |
| `libs/MetrologicalCBOR.NET`, `libs/TOTP.NET` | What those need: CBOR, and time-based one-time passwords |
| `SECURITY.md` | How to report a vulnerability |

## License

AGPL-3.0, see [LICENSE](LICENSE).
