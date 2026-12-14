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
    /// The folders of this computer and the paths on the servers each is
    /// kept alike with.
    /// </summary>
    public class FolderCommand(SyncClientCLI CLI) : ACLICommand<SyncClientCLI>(CLI),
                                                    ICLICommand
    {

        #region Data

        public const String CommandName = "folder";

        private static readonly String[] subcommands = [ "list", "add", "remove" ];

        #endregion

        #region Suggest(Arguments)

        public override IEnumerable<SuggestionResponse> Suggest(String[] Arguments)
        {

            if (Arguments.Length == 1)
                return SyncClientCLI.Is(CommandName, Arguments[0])
                           ? SyncClientCLI.CompleteNext   (CommandName, subcommands)
                           : SyncClientCLI.CompleteCommand(CommandName, Arguments[0]);

            if (!SyncClientCLI.Is(CommandName, Arguments[0]))
                return [];

            var what = Arguments[1].ToLowerInvariant();

            if (Arguments.Length == 2)
                return what == "remove"
                           ? SyncClientCLI.CompleteNext($"{CommandName} remove", cli.FolderWords())
                           : SyncClientCLI.CompleteWord(CommandName, Arguments[1], subcommands);

            if (Arguments.Length == 3 && what == "remove")
                return SyncClientCLI.CompleteWord($"{CommandName} remove", Arguments[2], cli.FolderWords());

            return [];

        }

        #endregion

        #region Execute(Arguments, CancellationToken)

        public override async Task<String[]> Execute(String[]           Arguments,
                                                     CancellationToken  CancellationToken)
        {

            var service  = cli.Service;
            var what     = Arguments.Length > 1 ? Arguments[1].ToLowerInvariant() : "list";

            switch (what)
            {

                case "list" when Arguments.Length <= 2:
                {

                    var folders = service.Status().Folders;

                    if (folders.Count == 0)
                        return [ "No folder yet: 'folder add <directory> [<path on the servers>]' gives one." ];

                    return [ .. folders.Select(folder => $"  {folder.Number}. {folder.Local}  <->  {folder.Remote}  [{folder.State}]") ];

                }

                case "add" when Arguments.Length is 3 or 4:
                {

                    try
                    {

                        var (folder, made, madeThere) = await service.AddFolderAsync(Arguments[2], Arguments.Length == 4 ? Arguments[3] : Configuration.DefaultRemotePath);

                        var where = (made, madeThere) switch {
                                       (true,  true)  => " - the directory was made, here and there",
                                       (true,  false) => " - the directory was made",
                                       (false, true)  => " - the directory there was made",
                                       _              => ""
                                   };

                        return [
                            $"{folder.Local} is synced with {folder.Remote} now{where}.",
                            service.IsSyncing
                                ? "What is there comes here, and what is here goes there; a file that is on both sides alike is not copied."
                                : $"It is synced once it has {service.Missing}."
                        ];

                    }
                    catch (ArgumentException e)
                    {
                        return [ e.Message, "Nothing was added." ];
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        return [ $"The directory could not be made: {e.Message}" ];
                    }

                }

                case "remove" when Arguments.Length == 3:
                {

                    if (cli.FindFolder(Arguments[2]) is not FolderEntry folder)
                        return [ $"There is no folder '{Arguments[2]}': 'folder list' shows them." ];

                    await service.RemoveFolderAsync(folder);

                    return [
                        $"{folder.Local} is not synced any more. Its files stay here as they are, and on the servers.",
                        "Added again, it is begun anew: what is on either side then is on both afterwards."
                    ];

                }

                default:
                    return [ $"Usage: {Help()}" ];

            }

        }

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} [list | add <directory> [<path on the servers>] | remove <name, number or directory>] - " +
               $"the folders here and the paths on the servers each is kept alike with (default {Configuration.DefaultRemotePath}, " +
                "the private directory); a directory that is not there is made, here and there";

        #endregion

    }

}
