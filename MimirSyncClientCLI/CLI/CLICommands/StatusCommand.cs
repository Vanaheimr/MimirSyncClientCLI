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
    /// How the sync is doing: the login, the servers - which one answers,
    /// which are down - and every folder with its last pass.
    /// </summary>
    public class StatusCommand(SyncClientCLI CLI) : ACLICommand<SyncClientCLI>(CLI),
                                                    ICLICommand
    {

        #region Data

        public const String CommandName = "status";

        #endregion

        #region Suggest(Arguments)

        public override IEnumerable<SuggestionResponse> Suggest(String[] Arguments)

            => Arguments.Length == 1
                   ? SyncClientCLI.CompleteCommand(CommandName, Arguments[0])
                   : [];

        #endregion

        #region Execute(Arguments, CancellationToken)

        public override Task<String[]> Execute(String[]           Arguments,
                                               CancellationToken  CancellationToken)
        {

            if (Arguments.Length > 1)
                return Task.FromResult<String[]>([ $"Usage: {Help()}" ]);

            var service = cli.Service;

            return Task.FromResult<String[]>([
                       .. service.Status().Lines().Skip(1),
                       $"Autostart: {(cli.Autostart.IsOn ? $"on - {cli.Autostart.Where}" : "off - 'autostart on' starts the sync at every sign-in")}",
                       $"Config:  {service.Settings.ConfigDirectory}",
                       $"Log:     {service.Logger.FilePath}"
                   ]);

        }

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} - the login, the servers and the folders, and how each is doing";

        #endregion

    }

}
