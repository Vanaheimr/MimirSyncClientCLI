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

using System.Text;

using org.GraphDefined.Vanaheimr.CLI;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// The login the folders are synced as, and its password.
    /// </summary>
    /// <remarks>
    /// Without the password on the line it is asked for, and not shown as it
    /// is typed - the way to prefer. Given on the line it is shown on the
    /// screen, but kept out of the history of the command line.
    /// </remarks>
    public class AccountCommand(SyncClientCLI CLI) : ACLICommand<SyncClientCLI>(CLI),
                                                     ICLICommand
    {

        #region Data

        public const String CommandName = "account";

        #endregion

        #region Suggest(Arguments)

        public override IEnumerable<SuggestionResponse> Suggest(String[] Arguments)
        {

            if (Arguments.Length == 1)
                return SyncClientCLI.Is(CommandName, Arguments[0])
                           ? SyncClientCLI.CompleteNext   (CommandName, cli.Service.Config.Login is String login ? [ login, "forget" ] : [])
                           : SyncClientCLI.CompleteCommand(CommandName, Arguments[0]);

            if (Arguments.Length == 2 && SyncClientCLI.Is(CommandName, Arguments[0]))
                return SyncClientCLI.CompleteWord(CommandName, Arguments[1], cli.Service.Config.Login is String known ? [ known, "forget" ] : [ "forget" ]);

            return [];

        }

        #endregion

        #region Execute(Arguments, CancellationToken)

        public override async Task<String[]> Execute(String[]           Arguments,
                                                     CancellationToken  CancellationToken)
        {

            var service = cli.Service;

            if (Arguments.Length == 1)
                return [
                    service.Config.Login is String login
                        ? $"Syncing as '{login}'" + (service.Secrets.Read() is not null
                                                         ? $", the password kept in {service.Secrets.FilePath}, {SecretStore.Protection}."
                                                         : ", but without a password: 'account " + login + "' gives it.")
                        : "No login yet: 'account <login>' gives one, and asks for its password."
                ];

            if (Arguments.Length == 2 && Arguments[1].Equals("forget", StringComparison.OrdinalIgnoreCase))
                return await service.ForgetPasswordAsync()
                           ? [ "The password is forgotten: nothing is synced until 'account <login>' gives one again." ]
                           : [ "No password was kept." ];

            if (Arguments.Length > 3)
                return [ $"Usage: {Help()}" ];

            var name      = Arguments[1].Trim();

            if (name.Length == 0 || name.Any(Char.IsWhiteSpace) || name.Contains(':'))
                return [ $"'{name}' is no login." ];

            var password  = Arguments.Length == 3
                                ? Arguments[2]
                                : await ReadPassword($"Password of '{name}': ", CancellationToken);

            if (String.IsNullOrEmpty(password))
                return [ "No password given: nothing changed." ];

            var (accepted, said) = await service.CheckLoginAsync(name, password, CancellationToken);

            if (accepted == false)
                return [ said, "Nothing changed." ];

            await service.SetAccountAsync(name, password);

            return [
                accepted == true
                    ? said
                    : $"Not checked: {said}",
                $"Syncing as '{name}' now; the password is kept in {service.Secrets.FilePath}, {SecretStore.Protection}.",
                .. Arguments.Length == 3
                       ? [ "It was typed on the line, so it may be on the screen still - but it is in no history." ]
                       : Array.Empty<String>()
            ];

        }

        #endregion

        #region MayBeKept(Arguments)

        /// <summary>
        /// A line with a password stays out of the history.
        /// </summary>
        public override Boolean MayBeKept(String[] Arguments)

            => Arguments.Length < 3;

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} [<login> [<password>] | forget] - the login the folders are synced as; without the password it is asked for, " +
                "and not shown; 'forget' drops the password kept here";

        #endregion


        #region (private) ReadPassword(Prompt, CancellationToken)

        /// <summary>
        /// A password, typed without being shown; null where Escape or the end
        /// of the input came first.
        /// </summary>
        private async Task<String?> ReadPassword(String             Prompt,
                                                 CancellationToken  CancellationToken)
        {

            var terminal  = cli.Terminal;
            var typed     = new StringBuilder();

            terminal.Write(Prompt);

            while (true)
            {

                var key = await terminal.ReadKeyAsync(CancellationToken);

                if (key is not ConsoleKeyInfo pressed || pressed.Key == ConsoleKey.Escape)
                {
                    terminal.WriteLine();
                    return null;
                }

                if (pressed.Key == ConsoleKey.Enter)
                {
                    terminal.WriteLine();
                    return typed.ToString();
                }

                if (pressed.Key == ConsoleKey.Backspace)
                {
                    if (typed.Length > 0)
                        typed.Length--;
                    continue;
                }

                if (!Char.IsControl(pressed.KeyChar))
                    typed.Append(pressed.KeyChar);

            }

        }

        #endregion

    }

}
