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
    /// The start of the sync at sign-in, in the background - with the log in
    /// config/logs/ and 'MimirSyncClientCLI --status' to see how it does.
    /// </summary>
    public class AutostartCommand(SyncClientCLI CLI) : ACLICommand<SyncClientCLI>(CLI),
                                                       ICLICommand
    {

        #region Data

        public const String CommandName = "autostart";

        private static readonly String[] subcommands = [ "on", "off" ];

        #endregion

        #region Suggest(Arguments)

        public override IEnumerable<SuggestionResponse> Suggest(String[] Arguments)
        {

            if (Arguments.Length == 1)
                return SyncClientCLI.Is(CommandName, Arguments[0])
                           ? SyncClientCLI.CompleteNext   (CommandName, subcommands)
                           : SyncClientCLI.CompleteCommand(CommandName, Arguments[0]);

            if (Arguments.Length == 2 && SyncClientCLI.Is(CommandName, Arguments[0]))
                return SyncClientCLI.CompleteWord(CommandName, Arguments[1], subcommands);

            return [];

        }

        #endregion

        #region Execute(Arguments, CancellationToken)

        public override Task<String[]> Execute(String[]           Arguments,
                                               CancellationToken  CancellationToken)
        {

            var autostart = cli.Autostart;

            switch (Arguments.Length == 2 ? Arguments[1].ToLowerInvariant() : Arguments.Length == 1 ? "" : "?")
            {

                case "":
                    return Task.FromResult<String[]>(
                               autostart.IsOn
                                   ? [ $"The sync starts at every sign-in: {autostart.Where}.",
                                        "Quitting here hands the sync over to it." ]
                                   : [ "The sync does not start at sign-in: 'autostart on' has it start then, in the background." ]
                           );

                case "on":
                    return Task.FromResult<String[]>([
                               .. autostart.TurnOn(),
                               $"It runs as {String.Join(" ", autostart.Command)}",
                               $"and logs into {cli.Service.Settings.LogDirectory}; 'MimirSyncClientCLI --status' says how it does.",
                                "Quitting here hands the sync over to it."
                           ]);

                case "off":
                    return Task.FromResult<String[]>([ .. autostart.TurnOff() ]);

                default:
                    return Task.FromResult<String[]>([ $"Usage: {Help()}" ]);

            }

        }

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} [on | off] - whether the sync starts at every sign-in, in the background";

        #endregion

    }

}
