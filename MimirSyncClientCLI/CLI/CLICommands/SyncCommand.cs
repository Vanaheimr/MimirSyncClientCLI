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
    /// A pass now, rather than when the next change comes - over one folder,
    /// or every one that is not paused.
    /// </summary>
    public class SyncCommand(SyncClientCLI CLI) : ACLICommand<SyncClientCLI>(CLI),
                                                  ICLICommand
    {

        #region Data

        public const String CommandName = "sync";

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

        public override async Task<String[]> Execute(String[]           Arguments,
                                                     CancellationToken  CancellationToken)
        {

            if (Arguments.Length > 2)
                return [ $"Usage: {Help()}" ];

            var service  = cli.Service;
            var folder   = Arguments.Length == 2 ? cli.FindFolder(Arguments[1]) : null;

            if (Arguments.Length == 2 && folder is null)
                return [ $"There is no folder '{Arguments[1]}': 'folder list' shows them." ];

            if (folder is { Paused: true })
                return [ $"{folder.Local} is paused: 'resume {folder.Name}' first." ];

            if (!service.IsSyncing)
                return [ $"Nothing is synced yet: it needs {service.Missing}." ];

            var results = await service.SyncNowAsync(folder, CancellationToken);

            if (results.Count == 0)
                return [ "There is no folder that is not paused." ];

            return [ .. results.Select(result => result.Error is String error
                                                     ? $"  {result.Folder.Name}: {error}"
                                                     : $"  {result.Folder.Name}: {StatusSnapshot.Changes(result.Report) ?? "nothing to do"}" +
                                                       (result.Report?.Server is SyncServer server ? $" - with {server}" : "")) ];

        }

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} [<folder>] - a pass now, over the folder or every one that is not paused, rather than when the next change comes";

        #endregion

    }

}
