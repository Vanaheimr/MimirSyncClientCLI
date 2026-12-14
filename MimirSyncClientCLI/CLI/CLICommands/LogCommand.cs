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
    /// How much of the log the console shows: from which level up, or none.
    /// The file in config/logs/ has it from info up, whatever is said here.
    /// </summary>
    public class LogCommand(SyncClientCLI CLI) : ACLICommand<SyncClientCLI>(CLI),
                                                 ICLICommand
    {

        #region Data

        public const String CommandName = "log";

        #endregion

        #region Suggest(Arguments)

        public override IEnumerable<SuggestionResponse> Suggest(String[] Arguments)
        {

            if (Arguments.Length == 1)
                return SyncClientCLI.Is(CommandName, Arguments[0])
                           ? SyncClientCLI.CompleteNext   (CommandName, CLILogger.Levels)
                           : SyncClientCLI.CompleteCommand(CommandName, Arguments[0]);

            if (Arguments.Length == 2 && SyncClientCLI.Is(CommandName, Arguments[0]))
                return SyncClientCLI.CompleteWord(CommandName, Arguments[1], CLILogger.Levels);

            return [];

        }

        #endregion

        #region Execute(Arguments, CancellationToken)

        public override Task<String[]> Execute(String[]           Arguments,
                                               CancellationToken  CancellationToken)
        {

            var logger = cli.Service.Logger;

            if (Arguments.Length > 2)
                return Task.FromResult<String[]>([ $"Usage: {Help()}" ]);

            if (Arguments.Length == 1)
                return Task.FromResult<String[]>([ Shows(logger.MinimumLevel, ""), $"The file: {logger.FilePath}" ]);

            if (!CLILogger.TryParse(Arguments[1], out var level))
                return Task.FromResult<String[]>([ $"'{Arguments[1]}' is no level. Use one of {String.Join(", ", CLILogger.Levels)}." ]);

            logger.MinimumLevel = level;

            return Task.FromResult<String[]>([ Shows(level, " now") ]);

        }

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} [{String.Join("|", CLILogger.Levels)}] - how much of the log this console shows; the file in config/logs/ has it from info up";

        #endregion

        #region (private static) Shows(Level, Now)

        private static String Shows(LogLevel? Level, String Now)

            => Level is LogLevel shown
                   ? $"The console shows the log from {CLILogger.Name(shown)} up{Now}."
                   : $"The console shows no log{Now}.";

        #endregion

    }

}
