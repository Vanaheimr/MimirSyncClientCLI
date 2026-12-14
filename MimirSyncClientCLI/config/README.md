# `config/`: what the sync client keeps on this computer

Nothing in here goes into git (see `.gitignore`). It describes this computer
and holds a secret.

| File | What it is |
|------|------------|
| `client.json` | The login (and, where it signs in that way, the SSH private key file it signs in with, or that it signs in with one-time passwords), the servers (the preferred one first, each with the SHA-256 of its certificate where that is self-signed, or the fingerprint of its host key for an `ssh://` one, and marked `learned` where a server named it) and the folders (the directory here, the path on the servers, whether it is paused). The prompt changes this file; edit it by hand only while no sync runs. |
| `password` | The login's password — or the passphrase of its encrypted SSH key, or the secret of its one-time passwords. On Windows it is protected with DPAPI for the Windows user, so the file is no use to anybody else or on another computer. On Linux and macOS it is a file only its user may read (0600). `account forget` deletes it. |
| `logs/sync-YYYY-MM-DD.log` | The log from info up, one file a day, kept for 14 days. It is all there is to see of a sync that runs in the background. |
| `status.json` | How the sync that runs (or ran last) is doing. It is written whenever that changes, and read by `--status`. |
| `running.lock` | Held open by the sync that runs, so that a second one for the same configuration does not start. The system lets go of it when the process ends, however it ends. |
| `stop` | Made by `--stop` and by a start at a terminal, to ask the sync that runs to stop. It is gone again once it has been seen. |

A second configuration (another login, other servers) is another directory,
given with `--config <dir>`. Each configuration runs as a sync of its own.
Only one of them can start at sign-in: the start uses the same name for each
configuration, so the last `autostart on` wins.
