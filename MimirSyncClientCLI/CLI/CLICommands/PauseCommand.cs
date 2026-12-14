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
    /// A folder - or every one - left as it is, until 'resume': kept so, also
    /// after a restart. What changes meanwhile is synced on 'resume'.
    /// </summary>
    public class PauseCommand(SyncClientCLI CLI) : ACLICommand<SyncClientCLI>(CLI),
                                                   ICLICommand
    {

        #region Data

        public const String CommandName = "pause";

        #endregion

        #region Suggest(Arguments)

        public override IEnumerable<SuggestionResponse> Suggest(String[] Arguments)

            => PauseOrResume.Suggest(cli, CommandName, Arguments);

        #endregion

        #region Execute(Arguments, CancellationToken)

        public override Task<String[]> Execute(String[]           Arguments,
                                               CancellationToken  CancellationToken)

            => PauseOrResume.Execute(cli, Arguments, Pause: true, Help());

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} [<folder>] - leave the folder, or every one, as it is until 'resume' - also after a restart";

        #endregion

    }


    /// <summary>
    /// A folder - or every one - synced again; what changed meanwhile, on
    /// either side, is synced then.
    /// </summary>
    public class ResumeCommand(SyncClientCLI CLI) : ACLICommand<SyncClientCLI>(CLI),
                                                    ICLICommand
    {

        #region Data

        public const String CommandName = "resume";

        #endregion

        #region Suggest(Arguments)

        public override IEnumerable<SuggestionResponse> Suggest(String[] Arguments)

            => PauseOrResume.Suggest(cli, CommandName, Arguments);

        #endregion

        #region Execute(Arguments, CancellationToken)

        public override Task<String[]> Execute(String[]           Arguments,
                                               CancellationToken  CancellationToken)

            => PauseOrResume.Execute(cli, Arguments, Pause: false, Help());

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} [<folder>] - sync the folder, or every one, again after 'pause'";

        #endregion

    }


    /// <summary>
    /// What 'pause' and 'resume' have alike.
    /// </summary>
    internal static class PauseOrResume
    {

        public static IEnumerable<SuggestionResponse> Suggest(SyncClientCLI  CLI,
                                                              String         Command,
                                                              String[]       Arguments)
        {

            if (Arguments.Length == 1)
                return SyncClientCLI.Is(Command, Arguments[0])
                           ? SyncClientCLI.CompleteNext   (Command, CLI.FolderWords())
                           : SyncClientCLI.CompleteCommand(Command, Arguments[0]);

            if (Arguments.Length == 2 && SyncClientCLI.Is(Command, Arguments[0]))
                return SyncClientCLI.CompleteWord(Command, Arguments[1], CLI.FolderWords());

            return [];

        }

        public static async Task<String[]> Execute(SyncClientCLI  CLI,
                                                   String[]       Arguments,
                                                   Boolean        Pause,
                                                   String         Help)
        {

            if (Arguments.Length > 2)
                return [ $"Usage: {Help}" ];

            FolderEntry[] folders;

            if (Arguments.Length == 2)
            {

                if (CLI.FindFolder(Arguments[1]) is not FolderEntry folder)
                    return [ $"There is no folder '{Arguments[1]}': 'folder list' shows them." ];

                folders = [ folder ];

            }
            else
                folders = [ .. CLI.Service.Config.Folders ];

            if (folders.Length == 0)
                return [ "There is no folder yet." ];

            var lines = new List<String>();

            foreach (var folder in folders)
            {

                if (folder.Paused == Pause)
                {
                    lines.Add($"{folder.Local} {(Pause ? "was paused already" : "was not paused")}.");
                    continue;
                }

                if (Pause)
                    await CLI.Service.PauseAsync(folder);
                else
                    await CLI.Service.ResumeAsync(folder);

                lines.Add(Pause
                              ? $"{folder.Local} is paused: nothing goes there or comes here until 'resume'."
                              : $"{folder.Local} is synced again.");

            }

            return [ .. lines ];

        }

    }

}
