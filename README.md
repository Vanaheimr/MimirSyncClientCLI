# MimirSyncClientCLI

[![CI](https://github.com/Vanaheimr/MimirSyncClientCLI/actions/workflows/ci.yml/badge.svg)](https://github.com/Vanaheimr/MimirSyncClientCLI/actions/workflows/ci.yml)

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

> **Status: phase 13 of the work plan, the first version.** Folders are synced
> both ways: moves stay moves, a file changed on both sides keeps the servers'
> version and gets a conflict copy beside it, and a change wins over a
> removal. When the server it talks to goes down, it goes on with another
> one that replicates with it, without loading everything again. It is set up
> at its prompt, starts at sign-in on each of the three systems, and can be
> asked from a second terminal how it is doing. There is no tray icon yet, and
> it signs in with the login's own password, because Mimir has no passwords
> for single devices yet.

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
- **`folder add <directory> [<path there>]`** syncs the directory with the
  login's private directory, `/home`, unless a path on the servers is given,
  for example `/team/photos` for a mount. A directory that does not exist yet
  is made. What is on both sides at the start ends up on both sides, and files
  that are alike are not copied.
- **`autostart on`** starts the sync at every sign-in. `quit` then hands the
  sync over to that start right away.

All commands, from the folder the clone is in:

```powershell
dotnet run --project MimirSyncClientCLI\MimirSyncClientCLI -- --help
```

## At the prompt

`help` lists the commands, and Tab completes them.

| Command | What it does |
|---|---|
| `status` | The login, the servers (`*` marks the one that answered last, and down ones say why), the folders with their last pass, whether the sync starts at sign-in, and where the log is |
| `server [list \| add <url> [<sha-256>] \| remove <url or n> \| first <url or n>]` | The servers, asked in this order |
| `account [<login> [<password>] \| forget]` | The login. Without a password it asks for one, and a password typed on the line stays out of the history |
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
[`config/README.md`](MimirSyncClientCLI/config/README.md). The password is
protected with DPAPI for the Windows user. On Linux and macOS it is in a file
only that user may read (0600).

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
- **The password:** the login's own password is kept on this computer. Until
  Mimir has passwords for single devices, changing it on the server means
  typing `account` here again.
- **No tray icon or menu bar icon yet.** `--status` and the log are what there
  is.

## Layout

| Path | What is there |
|---|---|
| `MimirSyncClientCLI/` | The program: `Program.cs` (switches, how it runs), `SyncService.cs` (the folders, the servers, the login), `Autostart.cs`, `Instance.cs` (one sync per configuration), `CLI/CLICommands/` (one file per command) |
| `MimirSyncClientCLITests/` | The tests, with real Mimir servers |
| `libs/Mimir`, `libs/Hermod`, `libs/Styx` | The libraries, as pinned submodules: the sync and the servers of the tests, HTTP, and the command line |

## License

AGPL-3.0, see [LICENSE](LICENSE).
