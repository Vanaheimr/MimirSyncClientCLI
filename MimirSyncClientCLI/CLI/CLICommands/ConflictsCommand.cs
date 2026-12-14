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

using org.GraphDefined.Vanaheimr.CLI;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// The conflict copies: what was changed here while it was changed there
    /// as well. The servers' version kept the name; the one from here is
    /// beside it, as name.sync-conflict-&lt;when&gt;-&lt;client&gt;.ext, on the
    /// servers too - to be looked at, merged by hand and removed.
    /// </summary>
    public class ConflictsCommand(SyncClientCLI CLI) : ACLICommand<SyncClientCLI>(CLI),
                                                       ICLICommand
    {

        #region Data

        public const String CommandName = "conflicts";

        /// <summary>
        /// What the name of a conflict copy has in it.
        /// </summary>
        public const String Marker = ".sync-conflict-";

        private const Int32 Shown = 50;

        #endregion

        #region Suggest(Arguments)

        public override IEnumerable<SuggestionResponse> Suggest(String[] Arguments)
        {

            if (Arguments.Length == 1)
                return SyncClientCLI.Is(CommandName, Arguments[0])
                           ? SyncClientCLI.CompleteNext   (CommandName, cli.FolderWords())
                           : SyncClientCLI.CompleteCommand(CommandName, Arguments[0]);

            if (Arguments.Length == 2 && SyncClientCLI.Is(CommandName, Arguments[0]))
                return SyncClientCLI.CompleteWord(CommandName, Arguments[1], cli.FolderWords());

            return [];

        }

        #endregion

        #region Execute(Arguments, CancellationToken)

        public override Task<String[]> Execute(String[]           Arguments,
                                               CancellationToken  CancellationToken)
        {

            if (Arguments.Length > 2)
                return Task.FromResult<String[]>([ $"Usage: {Help()}" ]);

            FolderEntry[] folders;

            if (Arguments.Length == 2)
            {

                if (cli.FindFolder(Arguments[1]) is not FolderEntry folder)
                    return Task.FromResult<String[]>([ $"There is no folder '{Arguments[1]}': 'folder list' shows them." ]);

                folders = [ folder ];

            }
            else
                folders = [ .. cli.Service.Config.Folders ];

            var found = folders.SelectMany(folder => Find(folder.Local).Select(path => (folder, path))).ToArray();

            if (found.Length == 0)
                return Task.FromResult<String[]>([ "No conflict copies." ]);

            return Task.FromResult<String[]>([
                $"{found.Length} conflict cop{(found.Length == 1 ? "y" : "ies")} - the version from here, beside the one of the servers:",
                .. found.Take(Shown).Select(item => $"  {item.path}"),
                .. found.Length > Shown
                       ? [ $"  ... and {found.Length - Shown} more." ]
                       : Array.Empty<String>()
            ]);

        }

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} [<folder>] - the conflict copies: what was changed here and there at once, the version from here beside the other";

        #endregion


        #region (static) Find(Directory)

        /// <summary>
        /// The conflict copies in a directory and below, but for what the
        /// client keeps there of its own.
        /// </summary>
        public static IEnumerable<String> Find(String Directory)
        {

            if (!System.IO.Directory.Exists(Directory))
                return [];

            var options = new EnumerationOptions {
                              RecurseSubdirectories  = true,
                              IgnoreInaccessible     = true,
                              AttributesToSkip       = FileAttributes.ReparsePoint
                          };

            var own = Path.Combine(Directory, SyncFolder.StateDirectoryName) + Path.DirectorySeparatorChar;

            return System.IO.Directory.EnumerateFiles(Directory, $"*{Marker}*", options).
                                       Where(path => !path.StartsWith(own, ClientConfig.PathComparison)).
                                       Order(StringComparer.Ordinal);

        }

        #endregion

    }

}
