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

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// How a server is doing.
    /// </summary>
    /// <param name="Url">Where it is.</param>
    /// <param name="Current">Whether it is the one talked to now.</param>
    /// <param name="Learned">Whether a server named it, rather than somebody at the prompt.</param>
    /// <param name="DownUntil">Until when it is passed over, where it could not be reached.</param>
    /// <param name="LastError">Why not.</param>
    public sealed record ServerLine(String           Url,
                                    Boolean          Current,
                                    Boolean          Learned,
                                    DateTimeOffset?  DownUntil,
                                    String?          LastError);


    /// <summary>
    /// How a folder is doing.
    /// </summary>
    /// <param name="Number">Its number at the prompt.</param>
    /// <param name="Local">Where it is on this computer.</param>
    /// <param name="Remote">The path on the servers.</param>
    /// <param name="State">"syncing", "paused", "problem" or "stopped".</param>
    /// <param name="LastPass">When the last pass that reached its end ended.</param>
    /// <param name="LastChanges">What that pass changed, in words; null for nothing.</param>
    /// <param name="LastError">Why the last pass did not reach its end.</param>
    public sealed record FolderLine(Int32            Number,
                                    String           Local,
                                    String           Remote,
                                    String           State,
                                    DateTimeOffset?  LastPass,
                                    String?          LastChanges,
                                    String?          LastError);


    /// <summary>
    /// How the sync is doing, as a whole - what 'status' at the prompt and
    /// --status say, and what config/status.json keeps for the second.
    /// </summary>
    /// <param name="ProcessId">The process that said so.</param>
    /// <param name="Mode">"prompt", "background" or "once" while it runs; "stopped" after.</param>
    /// <param name="Started">When it started.</param>
    /// <param name="Updated">When it said so.</param>
    /// <param name="Login">The login.</param>
    /// <param name="Missing">What it needs before it can sync, in words; null where nothing.</param>
    /// <param name="Servers">The servers.</param>
    /// <param name="Folders">The folders.</param>
    public sealed record StatusSnapshot(Int32                       ProcessId,
                                        String                      Mode,
                                        DateTimeOffset              Started,
                                        DateTimeOffset              Updated,
                                        String?                     Login,
                                        String?                     Missing,
                                        IReadOnlyList<ServerLine>   Servers,
                                        IReadOnlyList<FolderLine>   Folders)
    {

        #region Lines()

        /// <summary>
        /// What is said of it, line by line.
        /// </summary>
        public IEnumerable<String> Lines()
        {

            yield return Mode == "stopped"
                             ? $"Not running - it stopped {Local(Updated)}."
                             : $"Running since {Local(Started)}, {(Mode == "background" ? "in the background" : Mode == "once" ? "for one pass" : "at a prompt")} (process {ProcessId}).";

            yield return Login is String login
                             ? $"Login:   {login}"
                             : "Login:   none yet";

            if (Missing is String missing)
                yield return $"Missing: {missing}";

            if (Servers.Count == 0)
                yield return "Servers: none yet";

            else
            {

                yield return "Servers:";

                foreach (var server in Servers)
                    yield return $"  {(server.Current ? "*" : " ")} {server.Url}" +
                                 (server.Learned ? " (named by a server)" : "") +
                                 (server.DownUntil is DateTimeOffset down ? $" - down, tried again {Local(down)}" : "") +
                                 (server.LastError is String error ? $": {error}" : "");

            }

            if (Folders.Count == 0)
                yield return "Folders: none yet";

            else
            {

                yield return "Folders:";

                foreach (var folder in Folders)
                {

                    yield return $"  {folder.Number}. {folder.Local}  <->  {folder.Remote}  [{folder.State}]";

                    if (folder.LastPass is DateTimeOffset pass)
                        yield return $"     last synced {Local(pass)}" + (folder.LastChanges is String changes ? $": {changes}" : ", nothing to do");

                    if (folder.LastError is String error)
                        yield return $"     {error}";

                }

            }

        }

        #endregion

        #region (static) Local(Time)

        /// <summary>
        /// A time as somebody at this computer reads it.
        /// </summary>
        public static String Local(DateTimeOffset Time)

            => Time.ToLocalTime().ToString(Time.ToLocalTime().Date == DateTimeOffset.Now.Date
                                               ? "HH:mm:ss"
                                               : "yyyy-MM-dd HH:mm:ss");

        #endregion

        #region (static) Changes(Report)

        /// <summary>
        /// What a pass changed, in words; null for nothing.
        /// </summary>
        public static String? Changes(SyncReport? Report)
        {

            if (Report is null || (!Report.Changed && Report.Problems == 0))
                return null;

            var said = new List<String>();

            void Say(Int32 Count, String What)
            {
                if (Count > 0)
                    said.Add($"{Count} {What}");
            }

            Say(Report.Downloaded,    "down");
            Say(Report.Uploaded,      "up");
            Say(Report.Moved,         "moved");
            Say(Report.RemovedHere,   "removed here");
            Say(Report.RemovedThere,  "removed there");
            Say(Report.Conflicts,     "conflict(s)");
            Say(Report.Problems,      "problem(s)");

            return String.Join(", ", said);

        }

        #endregion

    }

}
