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

using System.Text.Json;
using System.Text.Json.Nodes;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// A server of the client: where it is, the SHA-256 of its certificate
    /// where that is self-signed, and whether a server named it rather than
    /// somebody at the prompt.
    /// </summary>
    public sealed record ServerEntry(Uri      Url,
                                     String?  Certificate  = null,
                                     Boolean  Learned      = false)
    {

        /// <summary>
        /// As the sync library knows it.
        /// </summary>
        public SyncServer ToSyncServer()
            => new (Url, Certificate);

    }


    /// <summary>
    /// A folder on this computer and the path on the servers it is kept alike
    /// with; paused, it is left as it is.
    /// </summary>
    public sealed record FolderEntry(String   Local,
                                     String   Remote,
                                     Boolean  Paused  = false)
    {

        /// <summary>
        /// The folder's own name, as it is shown and can be typed.
        /// </summary>
        public String Name
            => Path.GetFileName(Path.TrimEndingDirectorySeparator(Local)) is { Length: > 0 } name
                   ? name
                   : Local;

    }


    /// <summary>
    /// What the client keeps in config/client.json: the login, the servers and
    /// the folders. The password is not in it - see <see cref="SecretStore"/>.
    /// </summary>
    /// <remarks>
    /// Changed at the prompt and saved at once, whole, into a file that
    /// replaces the one before - a client that stops halfway leaves the old
    /// one or the new one, never half of each.
    /// </remarks>
    public sealed class ClientConfig
    {

        #region Data

        private readonly Lock               padlock  = new();
        private          String?            login;
        private          String?            keyFile;
        private          Boolean            totp;
        private readonly List<ServerEntry>  servers  = [];
        private readonly List<FolderEntry>  folders  = [];

        #endregion

        #region Properties

        /// <summary>
        /// Where it is kept; null for nowhere.
        /// </summary>
        public String?                     FilePath    { get; }

        /// <summary>
        /// The login; null before 'account' named one.
        /// </summary>
        /// <summary>
        /// Whether the login signs in with one-time passwords - of the secret
        /// kept where the password would be.
        /// </summary>
        public Boolean                     Totp
        {
            get { lock (padlock) return totp; }
        }

        /// <summary>
        /// The SSH private key the login signs in with; null where it signs in
        /// with its password.
        /// </summary>
        public String?                     KeyFile
        {
            get { lock (padlock) return keyFile; }
        }

        public String?                     Login
        {
            get { lock (padlock) return login; }
        }

        /// <summary>
        /// The servers, the preferred first.
        /// </summary>
        public IReadOnlyList<ServerEntry>  Servers
        {
            get { lock (padlock) return [ .. servers ]; }
        }

        /// <summary>
        /// The folders, in the order they were added - their numbers at the prompt.
        /// </summary>
        public IReadOnlyList<FolderEntry>  Folders
        {
            get { lock (padlock) return [ .. folders ]; }
        }

        #endregion

        #region Constructor(s)

        private ClientConfig(String? FilePath)
        {
            this.FilePath = FilePath;
        }

        #endregion


        #region (static) Load(FilePath)

        /// <summary>
        /// What the file says; nothing at all where there is none yet.
        /// </summary>
        /// <param name="FilePath">The file; null for a configuration that is kept nowhere.</param>
        public static ClientConfig Load(String? FilePath)
        {

            var config = new ClientConfig(FilePath);

            if (FilePath is null || !File.Exists(FilePath))
                return config;

            JsonNode? json;

            try
            {
                json = JsonNode.Parse(File.ReadAllText(FilePath));
            }
            catch (JsonException e)
            {
                throw new InvalidDataException($"'{FilePath}' is no JSON: {e.Message}");
            }

            config.login   = json?["login"]?.GetValue<String>();
            config.keyFile = json?["keyFile"]?.GetValue<String>();
            config.totp    = json?["totp"]?.GetValue<Boolean>() ?? false;

            foreach (var server in json?["servers"]?.AsArray() ?? [])
            {

                if (server?["url"]?.GetValue<String>() is not String url || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
                    throw new InvalidDataException($"'{FilePath}' has a server without a URL.");

                config.servers.Add(new ServerEntry(uri,
                                                   server["certificate"]?.GetValue<String>(),
                                                   server["learned"]?.GetValue<Boolean>() ?? false));

            }

            foreach (var folder in json?["folders"]?.AsArray() ?? [])
            {

                if (folder?["local"]?.GetValue<String>() is not String local)
                    throw new InvalidDataException($"'{FilePath}' has a folder without its directory here.");

                config.folders.Add(new FolderEntry(local,
                                                   folder["remote"]?.GetValue<String>() ?? Configuration.DefaultRemotePath,
                                                   folder["paused"]?.GetValue<Boolean>() ?? false));

            }

            return config;

        }

        #endregion


        #region SetLogin(Login, KeyFile = null)

        /// <summary>
        /// Another login, or none - signing in with the given SSH private key,
        /// or, without one, with its password.
        /// </summary>
        public void SetLogin(String?  Login,
                             String?  KeyFile  = null,
                             Boolean  Totp     = false)
        {
            lock (padlock)
            {
                login    = Login;
                keyFile  = KeyFile is not null ? Path.GetFullPath(KeyFile) : null;
                totp     = Totp && KeyFile is null;
                Save();
            }
        }

        #endregion

        #region AddServer(Server) / RemoveServer(Server) / PreferServer(Server) / LearnServers(Servers)

        /// <summary>
        /// One more server, after the others - or, where it is known, the one
        /// known with what is said of it now. Whether it was new.
        /// </summary>
        public Boolean AddServer(ServerEntry Server)
        {
            lock (padlock)
            {

                var index = servers.FindIndex(server => SameServer(server.Url, Server.Url));

                if (index >= 0)
                    servers[index] = Server;
                else
                    servers.Add(Server);

                Save();

                return index < 0;

            }
        }

        /// <summary>
        /// The server gone; whether it was there.
        /// </summary>
        public Boolean RemoveServer(ServerEntry Server)
        {
            lock (padlock)
            {

                var removed = servers.RemoveAll(server => SameServer(server.Url, Server.Url)) > 0;

                if (removed)
                    Save();

                return removed;

            }
        }

        /// <summary>
        /// The server the one asked first.
        /// </summary>
        public void PreferServer(ServerEntry Server)
        {
            lock (padlock)
            {

                var index = servers.FindIndex(server => SameServer(server.Url, Server.Url));

                if (index <= 0)
                    return;

                var preferred = servers[index];

                servers.RemoveAt(index);
                servers.Insert(0, preferred);

                Save();

            }
        }

        /// <summary>
        /// The servers a server named, added after the others where they are
        /// not known yet; how many were new.
        /// </summary>
        public Int32 LearnServers(IEnumerable<SyncServer> Servers)
        {
            lock (padlock)
            {

                var learned = 0;

                foreach (var server in Servers)
                {
                    if (!servers.Any(known => SameServer(known.Url, server.Url)))
                    {
                        servers.Add(new ServerEntry(server.Url, server.Certificate, Learned: true));
                        learned++;
                    }
                }

                if (learned > 0)
                    Save();

                return learned;

            }
        }

        #endregion

        #region AddFolder(Folder) / RemoveFolder(Folder) / Pause(Folder, Paused)

        /// <summary>
        /// One more folder.
        /// </summary>
        public void AddFolder(FolderEntry Folder)
        {
            lock (padlock)
            {
                folders.Add(Folder);
                Save();
            }
        }

        /// <summary>
        /// The folder gone; whether it was there.
        /// </summary>
        public Boolean RemoveFolder(FolderEntry Folder)
        {
            lock (padlock)
            {

                var removed = folders.RemoveAll(folder => SamePath(folder.Local, Folder.Local)) > 0;

                if (removed)
                    Save();

                return removed;

            }
        }

        /// <summary>
        /// The folder paused or going on; it as it is now.
        /// </summary>
        public FolderEntry Pause(FolderEntry  Folder,
                                 Boolean      Paused)
        {
            lock (padlock)
            {

                var index = folders.FindIndex(folder => SamePath(folder.Local, Folder.Local));

                if (index < 0)
                    return Folder with { Paused = Paused };

                folders[index] = folders[index] with { Paused = Paused };

                Save();

                return folders[index];

            }
        }

        #endregion


        #region (static) SameServer(A, B) / SamePath(A, B)

        /// <summary>
        /// Whether two URLs are the same server.
        /// </summary>
        public static Boolean SameServer(Uri A, Uri B)

            => new SyncServer(A).IsAt(B);

        /// <summary>
        /// Whether two paths are the same directory of this computer.
        /// </summary>
        public static Boolean SamePath(String A, String B)

            => String.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(A)),
                             Path.TrimEndingDirectorySeparator(Path.GetFullPath(B)),
                             PathComparison);

        /// <summary>
        /// How names of this computer's file system compare.
        /// </summary>
        public static StringComparison PathComparison
            => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                   ? StringComparison.OrdinalIgnoreCase
                   : StringComparison.Ordinal;

        #endregion

        #region (private) Save()

        /// <summary>
        /// Into the file, whole: written beside it, then put in its place.
        /// Under the lock.
        /// </summary>
        private void Save()
        {

            if (FilePath is null)
                return;

            var json = new JsonObject {
                           ["login"]    = login,
                           ["keyFile"]  = keyFile,
                           ["totp"]     = totp ? true : null,
                           ["servers"]  = new JsonArray([ .. servers.Select(server => (JsonNode) new JsonObject {
                                                                                  ["url"]          = server.Url.ToString(),
                                                                                  ["certificate"]  = server.Certificate,
                                                                                  ["learned"]      = server.Learned
                                                                              }) ]),
                           ["folders"]  = new JsonArray([ .. folders.Select(folder => (JsonNode) new JsonObject {
                                                                                  ["local"]        = folder.Local,
                                                                                  ["remote"]       = folder.Remote,
                                                                                  ["paused"]       = folder.Paused
                                                                              }) ])
                       };

            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

            var temporary = FilePath + ".tmp";

            File.WriteAllText(temporary, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, FilePath, overwrite: true);

        }

        #endregion

    }

}
