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
    /// The defaults of this sync client.
    ///
    /// Everything it needs lives here and in its config/ folder - there are NO environment variables
    /// to set. To change a default for good, edit the values below and rebuild; the switches (-h lists
    /// them) change a few for a single start. What changes while it runs - the login, the servers, the
    /// folders - is kept in config/client.json and changed at its prompt.
    /// </summary>
    public static class Configuration
    {

        #region Folders

        /// <summary>
        /// The path on the servers a folder is kept alike with when 'folder add' names none: the
        /// login's private directory.
        /// </summary>
        public const String    DefaultRemotePath        = "/home";

        #endregion

        #region The log

        /// <summary>
        /// How many days of the log are kept in config/logs/, one file a day.
        /// </summary>
        public const Int32     LogDays                  = 14;

        #endregion

        #region Running in the background

        /// <summary>
        /// The name of the start at sign-in: the value under HKCU\...\Run on Windows.
        /// </summary>
        public const String    AutostartName            = "MimirSyncClient";

        /// <summary>
        /// The systemd user unit on Linux, in ~/.config/systemd/user/.
        /// </summary>
        public const String    SystemdUnitName          = "mimir-sync-client.service";

        /// <summary>
        /// The label of the launchd agent on macOS, in ~/Library/LaunchAgents/.
        /// </summary>
        public const String    LaunchdLabel             = "org.graphdefined.mimir-sync-client";

        /// <summary>
        /// How long a sync that runs is given to stop when another start - or --stop - asks it to.
        /// </summary>
        public static readonly TimeSpan StopWait        = TimeSpan.FromSeconds(30);

        #endregion

    }

}
