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
    /// The login the folders are synced as, and its password - or, in place
    /// of one, the SSH key it signs in with, or the secret of its one-time
    /// passwords.
    /// </summary>
    /// <remarks>
    /// Without the password on the line it is asked for, and not shown as it
    /// is typed - the way to prefer. Given on the line it is shown on the
    /// screen, but kept out of the history of the command line. The same goes
    /// for the passphrase of an encrypted key.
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

            if (Arguments.Length == 3 && SyncClientCLI.Is(CommandName, Arguments[0]))
                return SyncClientCLI.CompleteWord($"{CommandName} {Arguments[1]}", Arguments[2], [ "--key", "--totp" ]);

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
                    service.Config.Login is String keyLogin && service.Config.KeyFile is String keyFile
                        ? $"Syncing as '{keyLogin}', signing in with the SSH key in {keyFile}" + (service.Key is KeyFile key
                                                                                                  ? $", {key.Fingerprint}" + (service.Secrets.Read() is not null ? $"; its passphrase is kept in {service.Secrets.FilePath}, {SecretStore.Protection}." : ".")
                                                                                                  : $" - which cannot be used: {service.Missing}")
                    : service.Config.Login is String totpLogin && service.Config.Totp
                        ? $"Syncing as '{totpLogin}', signing in with one-time passwords" + (service.Totp is not null
                                                                                                 ? $"; their secret is kept in {service.Secrets.FilePath}, {SecretStore.Protection}."
                                                                                                 : $" - but without their secret: {service.Missing}")
                    : service.Config.Login is String login
                        ? $"Syncing as '{login}'" + (service.Secrets.Read() is not null
                                                         ? $", the password kept in {service.Secrets.FilePath}, {SecretStore.Protection}."
                                                         : ", but without a password: 'account " + login + "' gives it.")
                        : "No login yet: 'account <login>' gives one, and asks for its password; 'account <login> --key <file>' signs in with an SSH key instead."
                ];

            if (Arguments.Length == 2 && Arguments[1].Equals("forget", StringComparison.OrdinalIgnoreCase))
                return await service.ForgetPasswordAsync()
                           ? [ "The password (or passphrase) is forgotten: nothing is synced until 'account <login>' gives one again." ]
                           : [ "No password was kept." ];

            var name      = Arguments[1].Trim();

            if (name.Length == 0 || name.Any(Char.IsWhiteSpace) || name.Contains(':'))
                return [ $"'{name}' is no login." ];

            if (Arguments.Length >= 3 && Arguments[2] == "--totp")
                return Arguments.Length is 3 or 4
                           ? await WithTotp(name, Arguments.Length == 4 ? Arguments[3] : null, CancellationToken)
                           : [ $"Usage: {Help()}" ];

            if (Arguments.Length >= 3 && Arguments[2] == "--key")
                return Arguments.Length is 4 or 5
                           ? await WithKey(name, Arguments[3], Arguments.Length == 5 ? Arguments[4] : null, CancellationToken)
                           : [ $"Usage: {Help()}" ];

            if (Arguments.Length > 3)
                return [ $"Usage: {Help()}" ];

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

            => Arguments.Length < 3 ||
               (Arguments.Length == 4 && Arguments[2] == "--key") ||
               (Arguments.Length == 3 && Arguments[2] == "--totp");

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} [<login> [<password>] | <login> --key <private key file> | <login> --totp [<secret>] | forget] - the login the " +
                "folders are synced as; without the password it is asked for, and not shown; with --key it signs in with an SSH key the login " +
                "has on the servers, with --totp with one-time passwords of the secret 'user totp' made at the server - and no password is " +
                "kept; 'forget' drops what is kept here";

        #endregion


        #region (private) WithKey(Login, Path, Passphrase, CancellationToken)

        /// <summary>
        /// Sign in as the login with the SSH key in the given file from now on.
        /// </summary>
        private async Task<String[]> WithKey(String             Login,
                                             String             Path,
                                             String?            Passphrase,
                                             CancellationToken  CancellationToken)
        {

            var service = cli.Service;
            var full    = System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(Path.StartsWith('~')
                                                                                                ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Path.TrimStart('~', '/', '\\'))
                                                                                                : Path));

            if (!File.Exists(full))
                return [ $"There is no file '{full}'." ];

            if (Passphrase is null && KeyFile.NeedsPassphrase(full))
            {

                Passphrase = await ReadPassword($"Passphrase of '{full}': ", CancellationToken);

                if (String.IsNullOrEmpty(Passphrase))
                    return [ "No passphrase given: nothing changed." ];

            }

            if (!KeyFile.TryLoad(full, Passphrase, out var key, out var problem))
                return [ problem, "Nothing changed." ];

            var (accepted, said) = await service.CheckLoginAsync(Login, key, CancellationToken);

            if (accepted == false)
                return [ said, "Nothing changed." ];

            await service.SetAccountAsync(Login, key, Passphrase);

            return [
                accepted == true
                    ? said
                    : $"Not checked: {said}",
                $"Syncing as '{Login}' now, signing in with the SSH key {key.Fingerprint} in {full}. No password is kept here.",
                .. Passphrase is not null
                       ? [ $"The key is encrypted: its passphrase is kept in {service.Secrets.FilePath}, {SecretStore.Protection}, so that the sync can start without you." ]
                       : Array.Empty<String>()
            ];

        }

        #endregion

        #region (private) WithTotp(Login, Secret, CancellationToken)

        /// <summary>
        /// Sign in as the login with one-time passwords of the given secret from now on.
        /// </summary>
        private async Task<String[]> WithTotp(String             Login,
                                              String?            Secret,
                                              CancellationToken  CancellationToken)
        {

            var service  = cli.Service;
            var onLine   = Secret is not null;

            Secret ??= await ReadPassword($"One-time password secret of '{Login}': ", CancellationToken);

            if (String.IsNullOrWhiteSpace(Secret))
                return [ "No secret given: nothing changed." ];

            if (!SyncService.TryReadTotp(Secret, out var totp, out var problem))
                return [ $"That is no one-time password secret: {problem}", "Nothing changed." ];

            var (accepted, said) = await service.CheckLoginAsync(Login, totp, CancellationToken);

            if (accepted == false)
                return [ said, "Nothing changed." ];

            await service.SetAccountAsync(Login, totp);

            return [
                accepted == true
                    ? said
                    : $"Not checked: {said}",
                $"Syncing as '{Login}' now, signing in with one-time passwords: what goes to the servers is good for a minute and a half at most.",
                $"Their secret is kept in {service.Secrets.FilePath}, {SecretStore.Protection}. No password is kept here.",
                .. onLine
                       ? [ "It was typed on the line, so it may be on the screen still - but it is in no history." ]
                       : Array.Empty<String>()
            ];

        }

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
