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

using System.Runtime.InteropServices;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// The sync of this computer's folders with Mimir file servers - at a
    /// prompt, in the background, or for one pass.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every default lives in <see cref="Configuration"/>; a switch changes one
    /// for this start and is written nowhere. What is set up at the prompt -
    /// the login, the servers, the folders - is kept in the config/ folder.
    /// </para>
    /// <para>
    /// The sync is Mimir's library MimirSyncClient. What is here is the wiring
    /// (<see cref="SyncService"/>), the start at sign-in (<see cref="Autostart"/>),
    /// the one sync per configuration (<see cref="Instance"/>), and the
    /// commands of the prompt, one file each in CLI/CLICommands.
    /// </para>
    /// <para>
    /// Exit codes: 0 after a stop that was asked for, 1 when it could not
    /// start or a pass of --once did not go well, 2 when the switches made no
    /// sense.
    /// </para>
    /// </remarks>
    public static class Program
    {

        #region Main(Arguments)

        public static async Task<Int32> Main(String[] Arguments)
        {

            Console.OutputEncoding = System.Text.Encoding.UTF8;

            var settings = new ClientSettings();

            if (Parse(Arguments, settings) is Int32 exitCode)
                return exitCode;

            switch (settings.Mode)
            {

                case RunMode.Status:
                    return ShowStatus(settings);

                case RunMode.Stop:
                    return await Stop(settings);

                case RunMode.Background:
                    LeaveOwnWindow();
                    return await Run(settings);

                default:
                    return await Run(settings);

            }

        }

        #endregion


        #region (internal static) Run(Settings, Timings = null, Host = null, Command = null)

        /// <summary>
        /// The sync, as the settings say: with a prompt, in the background or
        /// for one pass. Its exit code.
        /// </summary>
        /// <param name="Settings">The settings of this start.</param>
        /// <param name="Timings">How long the sync waits for what; the library's defaults when null.</param>
        /// <param name="Host">The registry, home directory and processes of the start at sign-in; this user's when null.</param>
        /// <param name="Command">The command the start at sign-in runs; this program's when null.</param>
        internal static async Task<Int32> Run(ClientSettings          Settings,
                                              SyncTimings?            Timings  = null,
                                              IAutostartHost?         Host     = null,
                                              IReadOnlyList<String>?  Command  = null)
        {

            var       background  = Settings.Mode == RunMode.Background;
            using var logger      = new CLILogger(background ? null : Settings.ConsoleLogLevel, Settings.LogDirectory);
            var       autostart   = Autostart.For(Settings, Host, Command);

            #region One sync per configuration

            var instance  = Instance.TryAcquire(Settings);
            var tookOver  = false;

            if (instance is null)
            {

                var other = Instance.ReadStatus(Settings);
                var who   = other is not null ? $"process {other.ProcessId}, {Describe(other.Mode)}" : "a process that said nothing yet";

                switch (Settings.Mode)
                {

                    case RunMode.Background:
                        logger.Log(LogLevel.Info, $"A sync runs for {Settings.ConfigDirectory} already ({who}): this one ends.");
                        return 0;

                    case RunMode.Once:
                        Usage.Say(Console.Error, $"A sync runs for {Settings.ConfigDirectory} already ({who}), and syncs anyway. 'MimirSyncClientCLI --stop' ends it.");
                        return 1;

                    default:

                        if (other?.Mode == "background")
                        {

                            Usage.Say(Console.Out, $"The sync runs in the background (process {other.ProcessId}): it is stopped, and this one goes on.");

                            Instance.RequestStop(Settings);

                            if (await Instance.WaitUntilStoppedAsync(Settings, Configuration.StopWait))
                            {
                                instance  = Instance.TryAcquire(Settings);
                                tookOver  = instance is not null;
                            }

                        }

                        if (instance is null)
                        {
                            Usage.Say(Console.Error, $"A sync runs for {Settings.ConfigDirectory} already ({who}). Use that one, or end it with 'MimirSyncClientCLI --stop'.");
                            return 1;
                        }

                        break;

                }

            }

            #endregion

            var exitCode = 0;

            try
            {

                ClientConfig config;

                try
                {
                    config = ClientConfig.Load(Settings.ClientFilePath);
                }
                catch (InvalidDataException e)
                {
                    Usage.Say(Console.Error, e.Message);
                    logger.Log(LogLevel.Error, e.Message);
                    return 1;
                }

                var service = new SyncService(Settings, config, new SecretStore(Settings.PasswordFilePath), logger, Timings) {
                                  Mode = Settings.Mode switch {
                                             RunMode.Background  => "background",
                                             RunMode.Once        => "once",
                                             _                   => "prompt"
                                         }
                              };

                void WriteStatus()
                    => instance.WriteStatus(service.Status());

                service.Changed += WriteStatus;

                try
                {

                    switch (Settings.Mode)
                    {

                        #region --once

                        case RunMode.Once:
                        {

                            await service.StartAsync(Watch: false);

                            if (!service.IsSyncing || config.Folders.Count == 0)
                            {
                                Usage.Say(Console.Error, $"Nothing can be synced: it needs {service.Missing}. Start it without --once to set it up.");
                                exitCode = 1;
                                break;
                            }

                            var results = await service.SyncNowAsync(null, CancellationToken.None);

                            foreach (var (folder, report, error) in results)
                                Console.WriteLine(error is not null
                                                      ? $"{folder.Local}: {error}"
                                                      : $"{folder.Local}: {StatusSnapshot.Changes(report) ?? "nothing to do"}");

                            if (results.Count == 0)
                                Console.WriteLine("Every folder is paused.");

                            exitCode = results.Any(result => result.Error is not null || result.Report?.Problems > 0) ? 1 : 0;

                            break;

                        }

                        #endregion

                        #region --background

                        case RunMode.Background:
                        {

                            logger.Log(LogLevel.Info, $"Started in the background, process {Environment.ProcessId}, for {Settings.ConfigDirectory}.");

                            await service.StartAsync();

                            if (!service.IsSyncing)
                                logger.Log(LogLevel.Warning, $"Nothing is synced: it needs {service.Missing}. Start it at a terminal to set it up.");

                            await UntilStopped(instance);

                            logger.Log(LogLevel.Info, "Stopping, as asked.");

                            break;

                        }

                        #endregion

                        #region The prompt

                        default:
                        {

                            await service.StartAsync();

                            foreach (var line in Banner.Lines(service, autostart))
                                Console.WriteLine(line);

                            using var stopping  = new CancellationTokenSource();
                            var       cli       = new SyncClientCLI(service, autostart);

                            await cli.RunUntilStopped(instance.WaitForStopRequestAsync(stopping.Token));

                            stopping.Cancel();

                            logger.Log(LogLevel.Info, "Stopping...");

                            break;

                        }

                        #endregion

                    }

                }
                finally
                {

                    // Said before the folders stop, which takes their last
                    // passes with them: --status shows those after the end.
                    service.Changed -= WriteStatus;

                    var last = service.Status("stopped");

                    await service.StopAsync();

                    instance.WriteStatus(last with {
                                             Updated  = DateTimeOffset.UtcNow,
                                             Folders  = [ .. last.Folders.Select(folder => folder.State == "paused" ? folder : folder with { State = "stopped" }) ]
                                         });

                }

            }
            finally
            {
                instance.Dispose();
            }

            #region Handed over to the start at sign-in

            if (Settings.Mode == RunMode.Prompt)
            {

                if (autostart.IsOn)
                    Usage.Say(Console.Out, autostart.StartNow()
                                               ? "The sync goes on in the background."
                                               : $"The sync could not be started in the background now; it starts at the next sign-in ({autostart.Where}).");

                else if (tookOver)
                    Usage.Say(Console.Out, "The sync that ran in the background before is not started again: 'autostart on' at the prompt has it start at every sign-in.");

            }

            #endregion

            return exitCode;

        }

        #endregion

        #region (internal static) ShowStatus(Settings) / Stop(Settings)

        /// <summary>
        /// --status: how the sync that runs - or ran last - is doing.
        /// </summary>
        internal static Int32 ShowStatus(ClientSettings Settings)
        {

            var running  = Instance.IsRunning(Settings);
            var status   = Instance.ReadStatus(Settings);

            if (status is null)
            {
                Console.WriteLine(running
                                      ? $"A sync runs for {Settings.ConfigDirectory}, but has said nothing yet."
                                      : $"No sync runs for {Settings.ConfigDirectory}, and none ever ran.");
                return 0;
            }

            // It ended without saying so: killed, or the computer went down.
            if (!running && status.Mode != "stopped")
                status = status with { Mode = "stopped" };

            foreach (var line in status.Lines())
                Console.WriteLine(line);

            return 0;

        }

        /// <summary>
        /// --stop: the sync that runs asked to stop, and waited for.
        /// </summary>
        internal static async Task<Int32> Stop(ClientSettings Settings)
        {

            if (!Instance.IsRunning(Settings))
            {
                Console.WriteLine($"No sync runs for {Settings.ConfigDirectory}.");
                return 0;
            }

            Instance.RequestStop(Settings);

            if (await Instance.WaitUntilStoppedAsync(Settings, Configuration.StopWait))
            {
                Console.WriteLine("The sync stopped.");
                return 0;
            }

            Usage.Say(Console.Error, $"The sync did not stop within {Configuration.StopWait.TotalSeconds:0} seconds" +
                                     (Instance.ReadStatus(Settings) is StatusSnapshot status ? $" (process {status.ProcessId})." : "."));

            return 1;

        }

        #endregion


        #region (internal static) Parse(Arguments, Settings)

        /// <summary>
        /// What the switches said, into the given settings. Null to go on, or the
        /// exit code to end with - after -h or --version, or a switch that made
        /// no sense.
        /// </summary>
        internal static Int32? Parse(String[]        Arguments,
                                     ClientSettings  Settings)
        {

            RunMode? mode = null;

            Boolean Mode(String Flag, RunMode Wanted)
            {

                if (mode is not null && mode != Wanted)
                {
                    Usage.Say(Console.Error, $"{Flag} and --{mode.Value.ToString().ToLowerInvariant()} contradict each other: one way to run at a time.");
                    return false;
                }

                mode = Wanted;

                return true;

            }

            for (var i = 0; i < Arguments.Length; i++)
            {

                var flag = Arguments[i];

                switch (flag)
                {

                    case "-h":
                    case "--help":
                    case "-?":
                    case "/?":
                        foreach (var line in Usage.Lines())
                            Console.WriteLine(line);
                        return 0;

                    case "--version":
                        foreach (var line in Banner.BuiltFrom())
                            Console.WriteLine(line);
                        return 0;

                    case "--background":
                        if (!Mode(flag, RunMode.Background))
                            return 2;
                        break;

                    case "--once":
                        if (!Mode(flag, RunMode.Once))
                            return 2;
                        break;

                    case "--status":
                        if (!Mode(flag, RunMode.Status))
                            return 2;
                        break;

                    case "--stop":
                        if (!Mode(flag, RunMode.Stop))
                            return 2;
                        break;

                    case "--config":
                        if (Value(Arguments, ref i, flag, "a directory") is not String configDirectory)
                            return 2;
                        Settings.ConfigDirectory = Path.GetFullPath(configDirectory);
                        break;

                    case "--verbose":
                        Settings.ConsoleLogLevel = LogLevel.Debug;
                        break;

                    case "--quiet":
                        Settings.ConsoleLogLevel = LogLevel.Warning;
                        break;

                    case "--log-level":
                        if (Value(Arguments, ref i, flag, String.Join(", ", CLILogger.Levels)) is not String levelText)
                            return 2;
                        if (!CLILogger.TryParse(levelText, out var level))
                        {
                            Usage.Say(Console.Error, $"{flag}: '{levelText}' is no level. One of {String.Join(", ", CLILogger.Levels)}.");
                            return 2;
                        }
                        Settings.ConsoleLogLevel = level;
                        break;

                    default:
                        Usage.Say(Console.Error, $"Unknown switch '{flag}'. -h lists them.");
                        return 2;

                }

            }

            Settings.Mode = mode ?? RunMode.Prompt;

            return null;

        }

        #endregion

        #region (private static) Value(Arguments, ref Index, Flag, What)

        /// <summary>
        /// The word after a switch, or null after saying that there is none.
        /// </summary>
        private static String? Value(String[]   Arguments,
                                     ref Int32  Index,
                                     String     Flag,
                                     String     What)
        {

            if (Index + 1 < Arguments.Length && !Arguments[Index + 1].StartsWith("--"))
                return Arguments[++Index];

            Usage.Say(Console.Error, $"{Flag} needs {What} after it.");
            return null;

        }

        #endregion

        #region (private static) Describe(Mode)

        private static String Describe(String Mode)

            => Mode switch {
                   "background"  => "in the background",
                   "once"        => "for one pass",
                   "prompt"      => "at a prompt in another terminal",
                   _             => Mode
               };

        #endregion

        #region (private static) UntilStopped(Instance)

        /// <summary>
        /// Until --stop or another start asks it to stop, or SIGTERM comes.
        /// </summary>
        private static async Task UntilStopped(Instance Instance)
        {

            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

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

            using var waiting = new CancellationTokenSource();

            try
            {
                await Task.WhenAny(stopped.Task, Instance.WaitForStopRequestAsync(waiting.Token));
            }
            finally
            {
                waiting.Cancel();
                terminated?.Dispose();
            }

        }

        #endregion

        #region (private static) LeaveOwnWindow()

        [DllImport("kernel32.dll")]
        private static extern UInt32 GetConsoleProcessList(UInt32[] ProcessList, UInt32 Count);

        [DllImport("kernel32.dll")]
        private static extern Boolean FreeConsole();

        /// <summary>
        /// On Windows, a program like this one started at sign-in gets a window
        /// of its own, which would stay on the screen as long as the sync runs.
        /// Where the window is this process's alone, it lets go of it, and the
        /// window closes. Started at a terminal, the terminal stays as it is.
        /// </summary>
        private static void LeaveOwnWindow()
        {

            if (!OperatingSystem.IsWindows())
                return;

            try
            {

                var processes = new UInt32[4];

                if (GetConsoleProcessList(processes, (UInt32) processes.Length) == 1 && FreeConsole())
                {
                    Console.SetOut  (TextWriter.Null);
                    Console.SetError(TextWriter.Null);
                }

            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            { }

        }

        #endregion

    }

}
