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

using System.Reflection;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// What somebody who just started the sync at a terminal needs to know:
    /// what it was built from, as whom it syncs, with which servers, which
    /// folders - and, where something is missing, what to type next.
    /// </summary>
    public static class Banner
    {

        #region Data

        /// <summary>
        /// Where the values begin.
        /// </summary>
        public const Int32 Column = 16;

        #endregion


        #region Lines(Service, Autostart)

        /// <summary>
        /// The banner, line by line, beginning and ending with an empty one.
        /// </summary>
        public static IReadOnlyList<String> Lines(SyncService  Service,
                                                  Autostart    Autostart)
        {

            var lines   = new List<String> { "" };
            var config  = Service.Config;

            void Add(String Label, String Value)
            {

                var said = Value.Split('\n');

                lines.Add($"  {Label}".PadRight(Column) + said[0]);

                foreach (var more in said.Skip(1))
                    lines.Add(new String(' ', Column) + more);

            }

            Add("Mimir sync",   "keeps folders here alike with folders on Mimir servers");
            Add("built from",   String.Join("\n", BuiltFrom()));
            Add("config",       Service.Settings.ConfigDirectory);

            Add("login",        config.Login is String login
                                    ? Service.Secrets.Read() is not null
                                          ? login
                                          : $"{login} - but no password: 'account {login}'"
                                    : "none yet - 'account <login>'");

            Add("servers",      config.Servers.Count == 0
                                    ? "none yet - 'server add <url>'"
                                    : String.Join("\n", config.Servers.Select(server => server.Url + (server.Learned ? " (named by a server)" : ""))));

            Add("folders",      config.Folders.Count == 0
                                    ? "none yet - 'folder add <directory> [<path there>]'"
                                    : String.Join("\n", config.Folders.Select((folder, index) => $"{index + 1}. {folder.Local} <-> {folder.Remote}" +
                                                                                                 (folder.Paused ? " (paused)" : ""))));

            Add("autostart",    Autostart.IsOn
                                    ? "on - quitting here hands the sync over to it"
                                    : "off - 'autostart on' starts the sync at sign-in");

            Add("log",          $"{Service.Logger.FilePath}\n" +
                                $"on this console from {CLILogger.Name(Service.Logger.MinimumLevel)} up - 'log' changes it");

            lines.Add("");

            if (Service.Missing is String missing)
            {
                lines.Add($"  Before anything is synced, it needs {missing}.");
                lines.Add("");
            }

            return lines;

        }

        #endregion

        #region (static) BuiltFrom()

        /// <summary>
        /// What this was built from: each repository's assembly with the commit
        /// its build stamped into it - see Directory.Build.props.
        /// </summary>
        public static IEnumerable<String> BuiltFrom()
        {

            foreach (var assembly in new[] { typeof(Program).Assembly,
                                             typeof(SyncFolder).Assembly,
                                             typeof(org.GraphDefined.Vanaheimr.CLI.ICLI).Assembly })
            {

                var metadata    = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToArray();
                var repository  = metadata.FirstOrDefault(entry => entry.Key == "GitRepository")?.Value ?? assembly.GetName().Name;
                var commit      = metadata.FirstOrDefault(entry => entry.Key == "GitCommit")?.    Value ?? "unknown";

                yield return $"{repository,-20}{commit}";

            }

        }

        #endregion

    }

}
