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
    /// What a start is to do.
    /// </summary>
    public enum RunMode
    {

        /// <summary>Sync, with a prompt - the start at a terminal.</summary>
        Prompt,

        /// <summary>Sync, without a prompt and with the log into a file - the start at sign-in.</summary>
        Background,

        /// <summary>One pass over every folder, then end.</summary>
        Once,

        /// <summary>Say how the sync that runs is doing, and end.</summary>
        Status,

        /// <summary>Ask the sync that runs to stop, and end.</summary>
        Stop

    }


    /// <summary>
    /// The settings of one start: the defaults of <see cref="Configuration"/>,
    /// changed by the switches - written nowhere.
    /// </summary>
    public sealed class ClientSettings
    {

        #region Properties

        /// <summary>What this start is to do.</summary>
        public RunMode    Mode                  { get; set; } = RunMode.Prompt;

        /// <summary>
        /// The login, the servers and the folders, the password, the log - all
        /// that is kept on this computer.
        /// </summary>
        public String     ConfigDirectory       { get; set; } = DefaultFolder("config");

        /// <summary>From which level up the console shows the log; null for none.</summary>
        public LogLevel?  ConsoleLogLevel       { get; set; } = LogLevel.Info;

        /// <summary>
        /// Where the host names of the servers over SSH are asked for; null for
        /// the DNS servers of the network configuration. No switch sets it: it
        /// is for a test with a DNS server of its own.
        /// </summary>
        public Hermod.DNS.IDNSClient?  DNS      { get; set; }

        /// <summary>The login, the servers and the folders.</summary>
        public String     ClientFilePath
            => Path.Combine(ConfigDirectory, "client.json");

        /// <summary>The password of the login - protected for this Windows user, or readable by this user only.</summary>
        public String     PasswordFilePath
            => Path.Combine(ConfigDirectory, "password");

        /// <summary>Held while a sync runs for this configuration.</summary>
        public String     LockFilePath
            => Path.Combine(ConfigDirectory, "running.lock");

        /// <summary>Made by --stop, for the sync that runs to see.</summary>
        public String     StopFilePath
            => Path.Combine(ConfigDirectory, "stop");

        /// <summary>How the sync that runs - or ran last - is doing.</summary>
        public String     StatusFilePath
            => Path.Combine(ConfigDirectory, "status.json");

        /// <summary>The log, a file a day.</summary>
        public String     LogDirectory
            => Path.Combine(ConfigDirectory, "logs");

        #endregion


        #region (static) DefaultFolder(Name)

        /// <summary>
        /// Where a folder is when no switch says: beside the project in a
        /// checkout of this repository, wherever the client is started from;
        /// anywhere else in this user's local application data - a published
        /// client is started from anywhere, at sign-in from a directory of the
        /// system's choosing.
        /// </summary>
        /// <remarks>
        /// A checkout is recognised by the solution file at its root, looked
        /// for upwards from the binary and from the current directory.
        /// </remarks>
        /// <param name="Name">The folder's name.</param>
        public static String DefaultFolder(String Name)
        {

            foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            {

                var directory = new DirectoryInfo(start);

                while (directory is not null)
                {

                    if (File.Exists(Path.Combine(directory.FullName, "MimirSyncClientCLI.slnx")))
                        return Path.Combine(directory.FullName, "MimirSyncClientCLI", Name);

                    directory = directory.Parent;

                }

            }

            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MimirSyncClient", Name);

        }

        #endregion

    }

}
