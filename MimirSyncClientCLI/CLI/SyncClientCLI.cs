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

using System.Reflection;
using System.Runtime.InteropServices;

using org.GraphDefined.Vanaheimr.CLI;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// The command line of the sync: Styx's line editor - Tab, the history, a
    /// log that scrolls past above the line being typed - with the commands
    /// of the sync, from the first prompt until 'quit', Ctrl+C, SIGTERM or
    /// --stop from elsewhere.
    /// </summary>
    /// <remarks>
    /// Commands are not listed anywhere: anything in this assembly that
    /// implements ICLICommand and can be built from a SyncClientCLI is one. A
    /// new command is a new file in CLI/CLICommands and nothing else.
    /// </remarks>
    public class SyncClientCLI : org.GraphDefined.Vanaheimr.CLI.CLI
    {

        #region Properties

        /// <summary>
        /// The sync these commands are about.
        /// </summary>
        public SyncService  Service      { get; }

        /// <summary>
        /// The start at sign-in.
        /// </summary>
        public Autostart    Autostart    { get; }

        #endregion

        #region Constructor(s)

        /// <summary>
        /// The command line of the given sync, on the console of this process.
        /// </summary>
        /// <param name="Service">The sync.</param>
        /// <param name="Autostart">The start at sign-in.</param>
        /// <param name="AssembliesWithCLICommands">Further assemblies to search for commands.</param>
        public SyncClientCLI(SyncService        Service,
                             Autostart          Autostart,
                             params Assembly[]  AssembliesWithCLICommands)

            : base(AssembliesWithCLICommands)

        {

            this.Service    = Service;
            this.Autostart  = Autostart;

            RegisterCLIType(typeof(SyncClientCLI));

        }

        #endregion


        #region (protected override) GetPrompt()

        /// <summary>
        /// The login, where there is one.
        /// </summary>
        protected override String GetPrompt()

            => Service.Config.Login is String login
                   ? $"mimir-sync@{login}> "
                   : "mimir-sync> ";

        #endregion


        #region RunUntilStopped(StopRequested)

        /// <summary>
        /// The prompt, until 'quit', Ctrl+C, SIGTERM or the given task - a
        /// request to stop from elsewhere. Without a terminal to type at, the
        /// sync simply runs.
        /// </summary>
        public async Task RunUntilStopped(Task StopRequested)
        {

            var canBeTypedAt = !Console.IsInputRedirected &&
                               !Console.IsOutputRedirected;

            Console.WriteLine(canBeTypedAt
                                  ? "Type 'help' for what can be typed here, Tab to complete, 'quit' or Ctrl+C to stop."
                                  : "Press Ctrl+C to stop. (No terminal here, so nothing to type at.)");
            Console.WriteLine();

            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            _ = StopRequested.ContinueWith(_ => stopped.TrySetResult(), TaskScheduler.Default);

            void OnCancelKeyPress(Object? Sender, ConsoleCancelEventArgs Event)
            {
                Event.Cancel = true;
                stopped.TrySetResult();
            }

            Console.CancelKeyPress += OnCancelKeyPress;

            PosixSignalRegistration? terminated = null;

            try
            {
                terminated = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context => {
                                 context.Cancel = true;
                                 stopped.TrySetResult();
                             });
            }
            catch (PlatformNotSupportedException)
            {
                // Where there is no SIGTERM there is nothing that sends one.
            }

            var promptLeft = false;

            try
            {

                if (canBeTypedAt)
                {

                    Service.Logger.ShareConsoleWith(WriteBlock);

                    // On a thread of its own, because Console.ReadKey blocks the
                    // one it is called on, and Ctrl+C would have nobody left to wake.
                    var typing = Task.Run(Run);

                    await Task.WhenAny(stopped.Task, typing);

                    if (typing.IsFaulted)
                        Service.Logger.Log(LogLevel.Warning, $"The command line stopped working: {typing.Exception?.GetBaseException().Message}");

                    promptLeft = !typing.IsCompleted;

                }

                else
                    await stopped.Task;

            }
            finally
            {

                Service.Logger.ShareConsoleWith(null);

                if (promptLeft)
                    Console.WriteLine();

                Console.CancelKeyPress -= OnCancelKeyPress;
                terminated?.Dispose();

            }

        }

        #endregion


        #region FindFolder(Typed)

        /// <summary>
        /// The folder that was typed: its number, its name or its directory -
        /// or null.
        /// </summary>
        public FolderEntry? FindFolder(String Typed)
        {

            var folders = Service.Config.Folders;

            if (Int32.TryParse(Typed, out var number) && number >= 1 && number <= folders.Count)
                return folders[number - 1];

            var named = folders.Where(folder => folder.Name.Equals(Typed, ClientConfig.PathComparison)).ToArray();

            if (named.Length == 1)
                return named[0];

            try
            {
                return folders.FirstOrDefault(folder => ClientConfig.SamePath(folder.Local, Typed));
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;
            }

        }

        /// <summary>
        /// What can be typed for a folder: the names, where they are not alike,
        /// and the numbers.
        /// </summary>
        public IEnumerable<String> FolderWords()
        {

            var folders = Service.Config.Folders;

            foreach (var folder in folders)
                if (folders.Count(other => other.Name.Equals(folder.Name, ClientConfig.PathComparison)) == 1 && !folder.Name.Contains(' '))
                    yield return folder.Name;

            for (var number = 1; number <= folders.Count; number++)
                yield return number.ToString();

        }

        #endregion

        #region (static) Is(...) / CompleteCommand(...) / CompleteWord(...) / CompleteNext(...)

        // What every command needs for Tab, said once.

        /// <summary>
        /// Whether the first word is the given command, as typed in any case.
        /// </summary>
        public static Boolean Is(String Command, String Typed)

            => Command.Equals(Typed, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Tab on the first word: the command once it is whole, and before.
        /// </summary>
        public static IEnumerable<SuggestionResponse> CompleteCommand(String Command, String Typed)

            => Command.StartsWith(Typed, StringComparison.OrdinalIgnoreCase)
                   ? [ SuggestionResponse.CommandCompleted(Command) ]
                   : [];

        /// <summary>
        /// Tab on a word after the command: every candidate that begins with
        /// what was typed, completed where it is the only one that is whole.
        /// </summary>
        public static IEnumerable<SuggestionResponse> CompleteWord(String               Before,
                                                                   String               Typed,
                                                                   IEnumerable<String>  Candidates)

            => Candidates.Where (candidate => candidate.StartsWith(Typed, StringComparison.OrdinalIgnoreCase)).
                          Select(candidate => candidate.Equals(Typed, StringComparison.OrdinalIgnoreCase)
                                                  ? SuggestionResponse.ParameterCompleted($"{Before} {candidate}")
                                                  : SuggestionResponse.ParameterPrefix   ($"{Before} {candidate}"));

        /// <summary>
        /// Tab right after a whole command: what can come next.
        /// </summary>
        public static IEnumerable<SuggestionResponse> CompleteNext(String               Command,
                                                                   IEnumerable<String>  Next)
        {

            var next = Next.Select(word => SuggestionResponse.ParameterPrefix($"{Command} {word}")).ToArray();

            return next.Length > 0
                       ? next
                       : [ SuggestionResponse.CommandCompleted(Command) ];

        }

        #endregion

    }

}
