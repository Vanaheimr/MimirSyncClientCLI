/*
 * Copyright (c) 2010-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of Vanaheimr MimirSyncClientCLI <https://www.github.com/Vanaheimr/MimirSyncClientCLI>
 *
 * Licensed under the Affero GPL license, Version 3.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.gnu.org/licenses/agpl.html
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using System.Diagnostics.CodeAnalysis;
using System.Net;

using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.SSH;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// How long the sync waits for what - the library's defaults, shorter in
    /// the tests.
    /// </summary>
    public sealed record SyncTimings
    {

        /// <summary>How long the servers are asked to wait for a change, in one request.</summary>
        public TimeSpan  FeedWait        { get; init; } = TimeSpan.FromSeconds(30);

        /// <summary>How often a folder is looked through, besides when it says it changed.</summary>
        public TimeSpan  ScanInterval    { get; init; } = TimeSpan.FromMinutes(5);

        /// <summary>How long it waits for more after a change here.</summary>
        public TimeSpan  Debounce        { get; init; } = TimeSpan.FromSeconds(1);

        /// <summary>How long it waits after a pass that could reach no server.</summary>
        public TimeSpan  RetryDelay      { get; init; } = TimeSpan.FromSeconds(10);

        /// <summary>How long a server that was down is passed over at first.</summary>
        public TimeSpan  ServerRetryMin  { get; init; } = TimeSpan.FromSeconds(5);

        /// <summary>How long a server that was down is passed over at most.</summary>
        public TimeSpan  ServerRetryMax  { get; init; } = TimeSpan.FromMinutes(5);

        /// <summary>How long a server may take to accept a connection.</summary>
        public TimeSpan  ConnectTimeout  { get; init; } = TimeSpan.FromSeconds(5);

    }


    /// <summary>
    /// The sync of this computer: the login, the servers and every folder of
    /// <see cref="ClientConfig"/> - each folder a <see cref="SyncFolder"/> of
    /// Mimir's library, all of them with the same servers.
    /// </summary>
    /// <remarks>
    /// <para>
    /// What is changed at the prompt is changed here: a folder added starts at
    /// once, one paused stops, another login or server set starts all of them
    /// anew with it. One change at a time.
    /// </para>
    /// <para>
    /// The servers a server names - those it replicates with - are kept in
    /// client.json as they are learned, so that a start while the first one
    /// is down still knows where else to go.
    /// </para>
    /// </remarks>
    public sealed class SyncService : IAsyncDisposable
    {

        #region (private class) Runner

        /// <summary>
        /// A folder that is synced.
        /// </summary>
        private sealed class Runner(FolderEntry  Entry,
                                    SyncFolder   Folder)
        {
            public FolderEntry               Entry        { get; }      = Entry;
            public SyncFolder                Folder       { get; }      = Folder;
            public CancellationTokenSource?  Stop         { get; set; }
            public Task?                     Running      { get; set; }
            public String?                   LastProblem  { get; set; }
        }

        #endregion

        #region Data

        private readonly SemaphoreSlim  changing  = new (1, 1);
        private readonly Lock           padlock   = new();
        private readonly List<Runner>   runners   = [];
        private          ServerPool?    pool;
        private          MimirApi?      api;
        private          Boolean        watch     = true;
        private          String?        password;
        private          KeyFile?       key;
        private          TOTPConfig?    totp;
        private          String?        keyProblem;

        #endregion

        #region Properties

        /// <summary>The settings of this start.</summary>
        public ClientSettings  Settings    { get; }

        /// <summary>The login, the servers, the folders.</summary>
        public ClientConfig    Config      { get; }

        /// <summary>Where the password is kept - or the passphrase of the key.</summary>
        public SecretStore     Secrets     { get; }

        /// <summary>The log.</summary>
        public CLILogger       Logger      { get; }

        /// <summary>How long it waits for what.</summary>
        public SyncTimings     Timings     { get; }

        /// <summary>When it started.</summary>
        public DateTimeOffset  Started     { get; } = DateTimeOffset.UtcNow;

        /// <summary>How it runs: "prompt", "background" or "once".</summary>
        public String          Mode        { get; set; } = "prompt";

        /// <summary>
        /// Whether it syncs: a login with its password and a server are known.
        /// </summary>
        public Boolean         IsSyncing
        {
            get { lock (padlock) return pool is not null; }
        }

        /// <summary>
        /// The SSH key the login signs in with; null where it signs in with its
        /// password, or the key cannot be had.
        /// </summary>
        public KeyFile?        Key
        {
            get { lock (padlock) return key; }
        }

        /// <summary>
        /// The one-time password configuration the login signs in with; null
        /// where it signs in otherwise.
        /// </summary>
        public TOTPConfig?     Totp
        {
            get { lock (padlock) return totp; }
        }

        /// <summary>
        /// What it needs before it can sync, in words; null where nothing.
        /// </summary>
        public String?         Missing
        {
            get
            {

                if (Config.Servers.Count == 0)
                    return "a server - 'server add <url>'";

                if (Config.Login is not String login)
                    return "a login - 'account <login>'";

                if (Config.KeyFile is String keyFile)
                {
                    if (key is null)
                        return $"the key of '{login}' - {keyProblem ?? $"'{keyFile}' cannot be read"} - 'account {login} --key <file>'";
                }

                else if (Config.Totp)
                {
                    if (totp is null)
                        return $"the one-time password secret of '{login}' - 'account {login} --totp'";
                }

                else if (password is null)
                    return $"the password of '{login}' - 'account {login}'";

                if (Config.Folders.Count == 0)
                    return "a folder - 'folder add <directory> [<path on the servers>]'";

                return null;

            }
        }

        #endregion

        #region Events

        /// <summary>
        /// How it is doing changed: a pass ended, a folder was added or paused,
        /// another server answers.
        /// </summary>
        public event Action?  Changed;

        #endregion

        #region Constructor(s)

        /// <summary>
        /// The sync of the given configuration. Nothing runs before <see cref="StartAsync"/>.
        /// </summary>
        public SyncService(ClientSettings  Settings,
                           ClientConfig    Config,
                           SecretStore     Secrets,
                           CLILogger       Logger,
                           SyncTimings?    Timings = null)
        {

            this.Settings  = Settings;
            this.Config    = Config;
            this.Secrets   = Secrets;
            this.Logger    = Logger;
            this.Timings   = Timings ?? new SyncTimings();
            this.password  = Secrets.Read();

            LoadKey();

        }

        #endregion


        #region StartAsync(Watch = true) / StopAsync()

        /// <summary>
        /// Every folder that is not paused synced - and, watched, synced again
        /// whenever something changes, here or there. Where a server, a login
        /// or its password is missing, nothing yet.
        /// </summary>
        /// <param name="Watch">Whether to keep syncing; without, a pass is made only when asked for - see <see cref="SyncNowAsync"/>.</param>
        public async Task StartAsync(Boolean Watch = true)
        {

            await changing.WaitAsync().ConfigureAwait(false);

            try
            {
                watch = Watch;
                StartLocked();
            }
            finally
            {
                changing.Release();
            }

            RaiseChanged();

        }

        /// <summary>
        /// Nothing synced any more. What a pass was doing is left where the
        /// next one goes on from.
        /// </summary>
        public async Task StopAsync()
        {

            await changing.WaitAsync().ConfigureAwait(false);

            try
            {
                await StopLocked().ConfigureAwait(false);
            }
            finally
            {
                changing.Release();
            }

            RaiseChanged();

        }

        #endregion

        #region CheckLoginAsync(Login, Password, CancellationToken)

        /// <summary>
        /// Whether the servers take the login with the password: true, false,
        /// or null where none could be asked - and what was said.
        /// </summary>
        public Task<(Boolean? Accepted, String Said)> CheckLoginAsync(String             Login,
                                                                      String             Password,
                                                                      CancellationToken  CancellationToken)

            => CheckLoginAsync(Login,
                               servers => new ServerPool(servers, Login, Password) {
                                              ConnectTimeout  = Timings.ConnectTimeout,
                                              RequestTimeout  = TimeSpan.FromSeconds(20),
                                              OpenChannel     = SshSyncChannel.Opener(null, null, DNS: Settings.DNS)
                                          },
                               "with that password",
                               CancellationToken);

        /// <summary>
        /// Whether the servers take the login with the SSH key: true, false,
        /// or null where none could be asked - and what was said.
        /// </summary>
        public Task<(Boolean? Accepted, String Said)> CheckLoginAsync(String             Login,
                                                                      SyncKey            Key,
                                                                      CancellationToken  CancellationToken)

            => CheckLoginAsync(Login,
                               servers => new ServerPool(servers, Login, Key) {
                                              ConnectTimeout  = Timings.ConnectTimeout,
                                              RequestTimeout  = TimeSpan.FromSeconds(20),
                                              OpenChannel     = SshSyncChannel.Opener(Key as KeyFile, null, DNS: Settings.DNS)
                                          },
                               $"with the key {Key.Fingerprint} - is it one of the login's? 'user keys {Login}' at the server's prompt says",
                               CancellationToken);

        /// <summary>
        /// Whether the servers take the login with one-time passwords of the
        /// given secret: true, false, or null where none could be asked.
        /// </summary>
        public Task<(Boolean? Accepted, String Said)> CheckLoginAsync(String             Login,
                                                                      TOTPConfig         Totp,
                                                                      CancellationToken  CancellationToken)

            => CheckLoginAsync(Login,
                               servers => new ServerPool(servers, Login, () => HermodTotpKeyboardInteractive.Generate(Totp)) {
                                              ConnectTimeout  = Timings.ConnectTimeout,
                                              RequestTimeout  = TimeSpan.FromSeconds(20),
                                              OpenChannel     = SshSyncChannel.Opener(null, Totp, DNS: Settings.DNS)
                                          },
                               "with one-time passwords of that secret - is it the one 'user totp' made at the server, and does this computer's clock go right?",
                               CancellationToken);

        private async Task<(Boolean? Accepted, String Said)> CheckLoginAsync(String                                     Login,
                                                                             Func<IEnumerable<SyncServer>, ServerPool>  Pool,
                                                                             String                                     With,
                                                                             CancellationToken                          CancellationToken)
        {

            if (Config.Servers.Count == 0)
                return (null, "There is no server to ask yet.");

            using var probe = Pool(Config.Servers.Select(server => server.ToSyncServer()));

            try
            {

                await new MimirApi(probe).GetServersAsync(CancellationToken).ConfigureAwait(false);

                return (true, $"{probe.Current} takes '{Login}'.");

            }
            catch (MimirApiException e) when (e.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return (false, $"{probe.Current} does not take '{Login}' {With}.");
            }
            catch (MimirApiException e)
            {
                return (null, $"{probe.Current} answers, but not as a server for sync clients does: {e.Message}");
            }
            catch (ServersUnavailableException e)
            {
                return (null, e.Message);
            }

        }

        #endregion

        #region SetAccountAsync(Login, Password) / ForgetPasswordAsync()

        /// <summary>
        /// Sync as the given login from now on: kept, and every folder started anew with it.
        /// </summary>
        public async Task SetAccountAsync(String  Login,
                                          String  Password)
        {

            await changing.WaitAsync().ConfigureAwait(false);

            try
            {

                await StopLocked().ConfigureAwait(false);

                Config.SetLogin(Login);
                Secrets.Write(Password);
                password = Password;
                LoadKey();

                Logger.Log(LogLevel.Info, $"Syncing as '{Login}' now.");

                StartLocked();

            }
            finally
            {
                changing.Release();
            }

            RaiseChanged();

        }

        /// <summary>
        /// Sync as the given login from now on, signing in with the SSH key:
        /// kept - the passphrase of the key, where it has one, where a password
        /// would be, and no password - and every folder started anew with it.
        /// </summary>
        public async Task SetAccountAsync(String   Login,
                                          KeyFile  Key,
                                          String?  Passphrase)
        {

            await changing.WaitAsync().ConfigureAwait(false);

            try
            {

                await StopLocked().ConfigureAwait(false);

                Config.SetLogin(Login, Key.Path);

                if (Passphrase is not null)
                    Secrets.Write(Passphrase);
                else
                    Secrets.Delete();

                password = Passphrase;
                LoadKey();

                Logger.Log(LogLevel.Info, $"Syncing as '{Login}' now, signing in with the SSH key {Key.Fingerprint}.");

                StartLocked();

            }
            finally
            {
                changing.Release();
            }

            RaiseChanged();

        }

        /// <summary>
        /// Sync as the given login from now on, signing in with one-time
        /// passwords of the given secret: kept where a password would be, and
        /// every folder started anew with it.
        /// </summary>
        public async Task SetAccountAsync(String      Login,
                                          TOTPConfig  Totp)
        {

            await changing.WaitAsync().ConfigureAwait(false);

            try
            {

                await StopLocked().ConfigureAwait(false);

                Config.SetLogin(Login, Totp: true);
                Secrets.Write(Totp.ToJSON().ToString(Newtonsoft.Json.Formatting.None));

                password = Secrets.Read();
                LoadKey();

                Logger.Log(LogLevel.Info, $"Syncing as '{Login}' now, signing in with one-time passwords.");

                StartLocked();

            }
            finally
            {
                changing.Release();
            }

            RaiseChanged();

        }

        /// <summary>
        /// Keep no password any more - nor the passphrase of a key - and so
        /// sync no more, until one is given.
        /// </summary>
        public async Task<Boolean> ForgetPasswordAsync()
        {

            await changing.WaitAsync().ConfigureAwait(false);

            Boolean forgotten;

            try
            {
                await StopLocked().ConfigureAwait(false);
                forgotten  = Secrets.Delete();
                password   = null;
                LoadKey();
            }
            finally
            {
                changing.Release();
            }

            RaiseChanged();

            return forgotten;

        }

        #endregion

        #region AddServerAsync(Server) / RemoveServerAsync(Server) / PreferServerAsync(Server)

        /// <summary>
        /// One more server - or one known with what is said of it now - and
        /// the sync started anew with it.
        /// </summary>
        public Task<Boolean> AddServerAsync(ServerEntry Server)

            => ChangeServers(() => Config.AddServer(Server));

        /// <summary>
        /// A server gone, and the sync started anew without it.
        /// </summary>
        public Task<Boolean> RemoveServerAsync(ServerEntry Server)

            => ChangeServers(() => Config.RemoveServer(Server));

        /// <summary>
        /// A server the one asked first.
        /// </summary>
        public Task<Boolean> PreferServerAsync(ServerEntry Server)

            => ChangeServers(() => { Config.PreferServer(Server); return true; });

        private async Task<Boolean> ChangeServers(Func<Boolean> Change)
        {

            await changing.WaitAsync().ConfigureAwait(false);

            Boolean changed;

            try
            {
                await StopLocked().ConfigureAwait(false);
                changed = Change();
                StartLocked();
            }
            finally
            {
                changing.Release();
            }

            RaiseChanged();

            return changed;

        }

        #endregion

        #region (static) CheckFolder(Local, Config, ConfigDirectory)

        /// <summary>
        /// Why the given directory cannot be a folder; null where it can.
        /// </summary>
        public static String? CheckFolder(String        Local,
                                          ClientConfig  Config,
                                          String        ConfigDirectory)
        {

            String full;

            try
            {
                full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Local));
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return $"'{Local}' is no path here: {e.Message}";
            }

            if (Path.GetPathRoot(full) is String root && ClientConfig.SamePath(root, full))
                return $"'{full}' is the root of a drive: give a directory in it.";

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            if (home.Length > 0 && ClientConfig.SamePath(home, full))
                return $"'{full}' is your home directory itself, with all a program keeps there: give a directory in it, such as {Path.Combine(home, "Mimir")}.";

            if (File.Exists(full))
                return $"'{full}' is a file.";

            if (ClientConfig.SamePath(full, ConfigDirectory) || IsInside(ConfigDirectory, full))
                return $"'{full}' holds the configuration of this client - its password among it - which is not to go to the servers.";

            foreach (var folder in Config.Folders)
            {

                if (ClientConfig.SamePath(folder.Local, full))
                    return $"'{full}' is synced already.";

                if (IsInside(full, folder.Local))
                    return $"'{full}' lies inside '{folder.Local}', which is synced already.";

                if (IsInside(folder.Local, full))
                    return $"'{full}' holds '{folder.Local}', which is synced already.";

            }

            return null;

        }

        /// <summary>
        /// Whether the one path lies inside the other.
        /// </summary>
        public static Boolean IsInside(String  Path,
                                       String  Directory)
        {

            var inner = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(Path));
            var outer = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(Directory)) + System.IO.Path.DirectorySeparatorChar;

            return inner.StartsWith(outer, ClientConfig.PathComparison);

        }

        #endregion

        #region AddFolderAsync(Local, Remote)

        /// <summary>
        /// One more folder, synced at once - made where it is not there yet.
        /// Throws an <see cref="ArgumentException"/> saying why where it cannot be.
        /// </summary>
        /// <param name="Local">The directory on this computer.</param>
        /// <param name="Remote">The path on the servers, as the login sees it.</param>
        /// <returns>The folder, whether its directory was made, and whether its path on the servers was.</returns>
        public async Task<(FolderEntry Folder, Boolean Made, Boolean MadeThere)> AddFolderAsync(String  Local,
                                                                                                String  Remote)
        {

            await changing.WaitAsync().ConfigureAwait(false);

            FolderEntry  folder;
            Boolean      made;
            Boolean      madeThere = false;

            try
            {

                if (CheckFolder(Local, Config, Settings.ConfigDirectory) is String problem)
                    throw new ArgumentException(problem);

                var segments = Remote.Split('/', StringSplitOptions.RemoveEmptyEntries);

                if (segments.Length == 0 || segments.Any(segment => segment is "." or ".."))
                    throw new ArgumentException($"'{Remote}' is no path on the servers: it is a path as the login sees it there, such as /home or /home/photos.");

                var local  = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Local));
                var remote = "/" + String.Join("/", segments);

                // The path there, where a server is at hand: made where it is
                // not there, as the directory here is - and refused where it
                // cannot be. Where none is, the first pass makes it.
                MimirApi? now;

                lock (padlock)
                    now = api;

                if (now is not null)
                {
                    try
                    {
                        madeThere = await now.EnsureFolderAsync(remote).ConfigureAwait(false);
                    }
                    catch (MimirApiException e)
                    {
                        throw new ArgumentException($"{remote} is not there on the servers, and cannot be made: {e.Message}");
                    }
                    catch (Exception e) when (e is ServersUnavailableException or ServerFailedException or HttpRequestException)
                    { }
                }

                made       = !Directory.Exists(local);

                Directory.CreateDirectory(local);

                folder     = new FolderEntry(local, remote);

                Config.AddFolder(folder);

                lock (padlock)
                {
                    if (api is not null)
                        AddRunner(folder);
                }

            }
            finally
            {
                changing.Release();
            }

            Logger.Log(LogLevel.Info, $"{folder.Local} is synced with {folder.Remote} now.");

            RaiseChanged();

            return (folder, made, madeThere);

        }

        #endregion

        #region RemoveFolderAsync(Folder)

        /// <summary>
        /// A folder no longer synced. Its files stay as they are; what the
        /// client kept beside them in .mimir-sync goes, so that the folder,
        /// added again later, is begun anew - files removed meanwhile are not
        /// taken for removed then.
        /// </summary>
        public async Task<Boolean> RemoveFolderAsync(FolderEntry Folder)
        {

            await changing.WaitAsync().ConfigureAwait(false);

            Boolean removed;

            try
            {

                await StopRunner(Folder).ConfigureAwait(false);

                removed = Config.RemoveFolder(Folder);

                var state = Path.Combine(Folder.Local, SyncFolder.StateDirectoryName);

                if (removed && Directory.Exists(state))
                    Directory.Delete(state, recursive: true);

            }
            finally
            {
                changing.Release();
            }

            if (removed)
                Logger.Log(LogLevel.Info, $"{Folder.Local} is not synced any more.");

            RaiseChanged();

            return removed;

        }

        #endregion

        #region PauseAsync(Folder) / ResumeAsync(Folder)

        /// <summary>
        /// A folder left as it is, until it is resumed - also after a restart.
        /// </summary>
        public Task<FolderEntry> PauseAsync(FolderEntry Folder)

            => SetPaused(Folder, true);

        /// <summary>
        /// A folder synced again; what changed meanwhile, on either side, is
        /// synced then.
        /// </summary>
        public Task<FolderEntry> ResumeAsync(FolderEntry Folder)

            => SetPaused(Folder, false);

        private async Task<FolderEntry> SetPaused(FolderEntry  Folder,
                                                  Boolean      Paused)
        {

            await changing.WaitAsync().ConfigureAwait(false);

            FolderEntry now;

            try
            {

                if (Paused)
                    await StopRunner(Folder).ConfigureAwait(false);

                now = Config.Pause(Folder, Paused);

                if (!Paused)
                {
                    lock (padlock)
                    {
                        if (api is not null && !runners.Any(runner => ClientConfig.SamePath(runner.Entry.Local, now.Local)))
                            AddRunner(now);
                    }
                }

            }
            finally
            {
                changing.Release();
            }

            Logger.Log(LogLevel.Info, $"{Folder.Local} {(Paused ? "is paused" : "is synced again")}.");

            RaiseChanged();

            return now;

        }

        #endregion

        #region SyncNowAsync(Folder, CancellationToken)

        /// <summary>
        /// A pass now, over the given folder or every one that is not paused -
        /// what each did, or why it did not reach its end.
        /// </summary>
        public async Task<IReadOnlyList<(FolderEntry Folder, SyncReport? Report, String? Error)>> SyncNowAsync(FolderEntry?       Folder,
                                                                                                                CancellationToken  CancellationToken)
        {

            Runner[] chosen;

            lock (padlock)
                chosen = [ .. runners.Where(runner => Folder is null || ClientConfig.SamePath(runner.Entry.Local, Folder.Local)) ];

            var results = new List<(FolderEntry, SyncReport?, String?)>();

            foreach (var runner in chosen)
            {
                try
                {
                    results.Add((runner.Entry, await runner.Folder.SyncAsync(CancellationToken).ConfigureAwait(false), null));
                }
                catch (Exception e) when (e is not OperationCanceledException || !CancellationToken.IsCancellationRequested)
                {
                    results.Add((runner.Entry, null, e.Message));
                }
            }

            return results;

        }

        #endregion

        #region Status()

        /// <summary>
        /// How it is doing, now.
        /// </summary>
        public StatusSnapshot Status(String? Mode = null)
        {

            var configured  = Config.Servers;
            var folders     = Config.Folders;

            IReadOnlyList<ServerStatus>?  servers;
            Runner[]                      running;

            lock (padlock)
            {
                servers  = pool?.Status();
                running  = [ .. runners ];
            }

            var serverLines = servers is not null
                                  ? servers.Select(status => new ServerLine(status.Server.Url.ToString(),
                                                                            status.IsCurrent,
                                                                            configured.FirstOrDefault(entry => ClientConfig.SameServer(entry.Url, status.Server.Url))?.Learned ?? true,
                                                                            status.DownUntil,
                                                                            status.LastError)).
                                            ToArray()
                                  : configured.Select(entry => new ServerLine(entry.Url.ToString(), false, entry.Learned, null, null)).
                                               ToArray();

            var folderLines = folders.Select((folder, index) => {

                                  var runner = running.FirstOrDefault(runner => ClientConfig.SamePath(runner.Entry.Local, folder.Local));

                                  var state  = folder.Paused                          ? "paused"
                                             : runner is null                         ? "stopped"
                                             : runner.Folder.LastError is not null    ? "problem"
                                             : runner.Running is not null             ? "syncing"
                                             :                                          "ready";

                                  return new FolderLine(index + 1,
                                                        folder.Local,
                                                        folder.Remote,
                                                        state,
                                                        runner?.Folder.LastPass,
                                                        StatusSnapshot.Changes(runner?.Folder.LastReport),
                                                        runner?.Folder.LastError);

                              }).
                              ToArray();

            return new StatusSnapshot(Environment.ProcessId,
                                      Mode ?? this.Mode,
                                      Started,
                                      DateTimeOffset.UtcNow,
                                      Config.Login is String shown && key is not null
                                          ? $"{shown}, with the SSH key {key.Fingerprint}"
                                          : Config.Login is String shownTotp && totp is not null
                                              ? $"{shownTotp}, with one-time passwords"
                                              : Config.Login,
                                      Missing,
                                      serverLines,
                                      folderLines);

        }

        #endregion


        #region (private) LoadKey()

        /// <summary>
        /// The key of the configuration read - with the passphrase kept where a
        /// password would be - or why not.
        /// </summary>
        private void LoadKey()
        {

            KeyFile?     loaded   = null;
            String?      problem  = null;
            TOTPConfig?  secret   = null;

            if (Config.KeyFile is String path &&
                !KeyFile.TryLoad(path, password, out loaded, out problem))
            {
                Logger.Log(LogLevel.Warning, $"The SSH key of '{Config.Login}' cannot be used: {problem}");
            }

            if (Config.Totp && password is not null && !TryReadTotp(password, out secret, out var why))
                Logger.Log(LogLevel.Warning, $"The one-time password secret of '{Config.Login}' cannot be used: {why}");

            lock (padlock)
            {
                key         = loaded;
                keyProblem  = problem;
                totp        = secret;
            }

        }

        #endregion

        #region (static) TryReadTotp(Text, out Config, out Problem)

        /// <summary>
        /// A one-time password configuration: the secret alone - Hermod's
        /// defaults for the rest - or the JSON of a TOTPConfig.
        /// </summary>
        public static Boolean TryReadTotp(String                                Text,
                                          [NotNullWhen(true)]  out TOTPConfig?  Config,
                                          [NotNullWhen(false)] out String?      Problem)
        {

            Config   = null;
            Problem  = null;

            var text = Text.Trim();

            try
            {

                if (text.StartsWith('{'))
                {
                    if (!TOTPConfig.TryParse(Newtonsoft.Json.Linq.JObject.Parse(text), out Config, out Problem))
                        return false;
                }
                else
                    Config = new TOTPConfig(text);

                // What the generator refuses - a short secret, white space in it -
                // is refused here, and not at the first request.
                HermodTotpKeyboardInteractive.Generate(Config, DateTimeOffset.UnixEpoch);

                if (Config.TLSChannelBinding == true)
                {
                    Problem = "it asks for the binding to the TLS session, which an HTTPS client of .NET cannot make.";
                    Config  = null;
                    return false;
                }

                return true;

            }
            catch (Exception e) when (e is ArgumentException or Newtonsoft.Json.JsonException)
            {
                Problem = e.Message;
                Config  = null;
                return false;
            }

        }

        #endregion

        #region (private) StartLocked() / StopLocked()

        /// <summary>
        /// The servers, and every folder that is not paused. Under the change lock.
        /// </summary>
        private void StartLocked()
        {

            lock (padlock)
            {

                if (pool is not null)
                    return;

                var servers = Config.Servers;

                if (servers.Count == 0 || Config.Login is not String login)
                    return;

                if (Config.KeyFile is not null ? key is null : Config.Totp ? totp is null : password is null)
                    return;

                var known = servers.Select(server => server.ToSyncServer());

                var made = totp;

                pool = made is not null
                           ? new ServerPool(known, login, () => HermodTotpKeyboardInteractive.Generate(made)) {
                                 ConnectTimeout  = Timings.ConnectTimeout,
                                 RetryMin        = Timings.ServerRetryMin,
                                 RetryMax        = Timings.ServerRetryMax,
                                 OpenChannel     = SshSyncChannel.Opener(null, made, DNS: Settings.DNS)
                             }
                       : key is not null
                           ? new ServerPool(known, login, key) {
                                 ConnectTimeout  = Timings.ConnectTimeout,
                                 RetryMin        = Timings.ServerRetryMin,
                                 RetryMax        = Timings.ServerRetryMax,
                                 OpenChannel     = SshSyncChannel.Opener(key, null, DNS: Settings.DNS)
                             }
                           : new ServerPool(known, login, password!) {
                                 ConnectTimeout  = Timings.ConnectTimeout,
                                 RetryMin        = Timings.ServerRetryMin,
                                 RetryMax        = Timings.ServerRetryMax,
                                 OpenChannel     = SshSyncChannel.Opener(null, null, DNS: Settings.DNS)
                             };

                pool.Switched += OnSwitched;

                api = new MimirApi(pool);

                foreach (var folder in Config.Folders.Where(folder => !folder.Paused))
                    AddRunner(folder);

            }

        }

        /// <summary>
        /// Every folder stopped and the servers let go of. Under the change lock.
        /// </summary>
        private async Task StopLocked()
        {

            Runner[]     stopping;
            ServerPool?  stopped;

            lock (padlock)
            {
                stopping  = [ .. runners ];
                stopped   = pool;
                runners.Clear();
                pool      = null;
                api       = null;
            }

            foreach (var runner in stopping)
                await Stop(runner).ConfigureAwait(false);

            if (stopped is not null)
            {
                stopped.Switched -= OnSwitched;
                stopped.Dispose();
            }

        }

        #endregion

        #region (private) AddRunner(Folder) / StopRunner(Folder) / Stop(Runner)

        /// <summary>
        /// A folder synced - and, where the sync is watched, kept synced. Under
        /// both locks, with the servers there.
        /// </summary>
        private void AddRunner(FolderEntry Folder)
        {

            var folder = new SyncFolder(api!, Folder.Local, Folder.Remote) {
                             FeedWait      = Timings.FeedWait,
                             ScanInterval  = Timings.ScanInterval,
                             Debounce      = Timings.Debounce,
                             RetryDelay    = Timings.RetryDelay
                         };

            var runner = new Runner(Folder, folder);

            folder.Logged += (level, message) => FromFolder(runner, level, message);
            folder.Passed += _                => OnPassed(runner);

            runners.Add(runner);

            if (watch)
            {
                runner.Stop     = new CancellationTokenSource();
                runner.Running  = Task.Run(() => folder.RunAsync(runner.Stop.Token));
            }

        }

        /// <summary>
        /// The given folder no longer synced, where it was. Under the change lock.
        /// </summary>
        private async Task StopRunner(FolderEntry Folder)
        {

            Runner? runner;

            lock (padlock)
            {

                runner = runners.FirstOrDefault(runner => ClientConfig.SamePath(runner.Entry.Local, Folder.Local));

                if (runner is not null)
                    runners.Remove(runner);

            }

            if (runner is not null)
                await Stop(runner).ConfigureAwait(false);

        }

        private static async Task Stop(Runner Runner)
        {

            Runner.Stop?.Cancel();

            if (Runner.Running is Task running)
            {
                try
                {
                    await running.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                { }
            }

            await Runner.Folder.DisposeAsync().ConfigureAwait(false);

            Runner.Stop?.Dispose();

        }

        #endregion

        #region (private) FromFolder(Runner, Level, Message) / OnPassed(Runner) / OnSwitched(Before, Now)

        /// <summary>
        /// What a folder says, into the log with its name in front. A problem
        /// said again and again while it lasts - a server down, a disk not
        /// plugged in - is shown once; after that it is a debug entry.
        /// </summary>
        private void FromFolder(Runner        Runner,
                                SyncLogLevel  Level,
                                String        Message)
        {

            var level = Level switch {
                            SyncLogLevel.Debug    => LogLevel.Debug,
                            SyncLogLevel.Info     => LogLevel.Info,
                            SyncLogLevel.Warning  => LogLevel.Warning,
                            _                     => LogLevel.Error
                        };

            if (level >= LogLevel.Warning)
            {

                if (Runner.LastProblem == Message)
                    level = LogLevel.Debug;

                Runner.LastProblem = Message;

            }

            Logger.Log(level, $"[{Runner.Entry.Name}] {Message}");

        }

        private void OnPassed(Runner Runner)
        {

            if (Runner.Folder.LastError is null)
            {

                if (Runner.LastProblem is not null)
                    Logger.Log(LogLevel.Info, $"[{Runner.Entry.Name}] Synced again.");

                Runner.LastProblem = null;

            }

            ServerPool? servers;

            lock (padlock)
                servers = pool;

            if (servers is not null)
            {

                var learned = Config.LearnServers(servers.Servers);

                if (learned > 0)
                    Logger.Log(LogLevel.Info, $"{learned} more server(s) learned, which the others replicate with: kept in {Settings.ClientFilePath}.");

            }

            RaiseChanged();

        }

        private void OnSwitched(SyncServer?  Before,
                                SyncServer   Now)
        {

            if (Before is null)
                Logger.Log(LogLevel.Info, $"Syncing with {Now}.");

            RaiseChanged();

        }

        #endregion

        #region (private) RaiseChanged()

        private void RaiseChanged()
        {
            try
            {
                Changed?.Invoke();
            }
            catch
            {
                // A listener that fails does not stop the sync.
            }
        }

        #endregion


        #region DisposeAsync()

        public async ValueTask DisposeAsync()
        {
            await StopAsync().ConfigureAwait(false);
        }

        #endregion

    }

}
