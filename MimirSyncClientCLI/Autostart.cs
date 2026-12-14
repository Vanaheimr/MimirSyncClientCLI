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

using System.Diagnostics;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// What the start at sign-in needs of the system - so that the tests can
    /// give it something else than this user's registry and home directory.
    /// </summary>
    public interface IAutostartHost
    {

        /// <summary>The user's home directory.</summary>
        String   Home    { get; }

        /// <summary>A value under HKCU\Software\Microsoft\Windows\CurrentVersion\Run; null where there is none.</summary>
        String?  GetRunValue(String Name);

        /// <summary>A value under HKCU\...\Run set.</summary>
        void     SetRunValue(String Name, String Value);

        /// <summary>A value under HKCU\...\Run removed.</summary>
        void     DeleteRunValue(String Name);

        /// <summary>A program run to its end: its exit code, and what it said.</summary>
        (Int32 ExitCode, String Output) Run(String Program, params String[] Arguments);

        /// <summary>A program started and left running, without a window.</summary>
        void     Start(String Program, IReadOnlyList<String> Arguments);

    }


    /// <summary>
    /// This user's registry, home directory and processes.
    /// </summary>
    public sealed class SystemAutostartHost : IAutostartHost
    {

        private const String RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public String Home
            => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        public String? GetRunValue(String Name)
            => OperatingSystem.IsWindows()
                   ? Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)?.GetValue(Name) as String
                   : null;

        public void SetRunValue(String Name, String Value)
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
                key.SetValue(Name, Value);
            }
        }

        public void DeleteRunValue(String Name)
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                key?.DeleteValue(Name, throwOnMissingValue: false);
            }
        }

        public (Int32 ExitCode, String Output) Run(String Program, params String[] Arguments)
        {

            try
            {

                var start = new ProcessStartInfo(Program, Arguments) {
                                UseShellExecute         = false,
                                RedirectStandardOutput  = true,
                                RedirectStandardError   = true
                            };

                using var process = Process.Start(start)!;

                var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();

                process.WaitForExit();

                return (process.ExitCode, output.Trim());

            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                return (-1, $"{Program} could not be run: {e.Message}");
            }

        }

        public void Start(String Program, IReadOnlyList<String> Arguments)
        {

            var start = new ProcessStartInfo(Program, Arguments) {
                            UseShellExecute  = false,
                            CreateNoWindow   = true
                        };

            Process.Start(start)?.Dispose();

        }

    }


    /// <summary>
    /// The start of the sync at sign-in, in the background - the way each
    /// system has for it, for this user alone and without administrator
    /// rights:
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    ///   <item>Windows: a value under HKCU\Software\Microsoft\Windows\CurrentVersion\Run - where OneDrive and Dropbox have theirs.</item>
    ///   <item>Linux: a systemd user unit in ~/.config/systemd/user/, enabled for default.target.</item>
    ///   <item>macOS: a launchd agent in ~/Library/LaunchAgents/.</item>
    /// </list>
    /// <para>
    /// What is started is this program, as it was started now, with
    /// --background and the configuration directory of this start.
    /// </para>
    /// </remarks>
    public abstract class Autostart
    {

        #region Properties

        /// <summary>The program and its arguments, as started at sign-in.</summary>
        public IReadOnlyList<String>  Command    { get; }

        /// <summary>This user's registry, home directory and processes.</summary>
        public IAutostartHost         Host       { get; }

        /// <summary>Where it is kept, in words.</summary>
        public abstract String        Where      { get; }

        /// <summary>Whether the sync starts at sign-in.</summary>
        public abstract Boolean       IsOn       { get; }

        #endregion

        #region Constructor(s)

        protected Autostart(IReadOnlyList<String>  Command,
                            IAutostartHost         Host)
        {
            this.Command  = Command;
            this.Host     = Host;
        }

        #endregion


        #region (static) For(Settings, Host = null, Command = null)

        /// <summary>
        /// The start at sign-in of this system, for the configuration of the given settings.
        /// </summary>
        public static Autostart For(ClientSettings          Settings,
                                    IAutostartHost?         Host     = null,
                                    IReadOnlyList<String>?  Command  = null)
        {

            Host    ??= new SystemAutostartHost();
            Command ??= CommandFor(Settings.ConfigDirectory);

            return OperatingSystem.IsWindows() ? new WindowsAutostart(Command, Host)
                 : OperatingSystem.IsMacOS()   ? new LaunchdAutostart(Command, Host)
                 :                               new SystemdAutostart(Command, Host);

        }

        #endregion

        #region (static) CommandFor(ConfigDirectory)

        /// <summary>
        /// This program as it was started now - its executable, or dotnet and
        /// its assembly - with --background and the given configuration.
        /// </summary>
        public static IReadOnlyList<String> CommandFor(String ConfigDirectory)
        {

            var process   = Environment.ProcessPath ?? "MimirSyncClientCLI";
            var assembly  = Assembly.GetEntryAssembly()?.Location;
            var command   = new List<String> { process };

            // Started as "dotnet MimirSyncClientCLI.dll": the assembly as well.
            if (Path.GetFileNameWithoutExtension(process).Equals("dotnet", StringComparison.OrdinalIgnoreCase) && !String.IsNullOrEmpty(assembly))
                command.Add(assembly);

            command.Add("--background");
            command.Add("--config");
            command.Add(Path.GetFullPath(ConfigDirectory));

            return command;

        }

        #endregion


        #region TurnOn() / TurnOff() / StartNow()

        /// <summary>
        /// Start the sync at every sign-in from now on - and say what was done.
        /// It is not started now.
        /// </summary>
        public abstract IReadOnlyList<String> TurnOn();

        /// <summary>
        /// Start it at sign-in no more - and say what was done.
        /// </summary>
        public abstract IReadOnlyList<String> TurnOff();

        /// <summary>
        /// Start the sync in the background now, as the sign-in would; whether
        /// it was asked to.
        /// </summary>
        public abstract Boolean StartNow();

        #endregion

    }


    /// <summary>
    /// Windows: a value under HKCU\...\Run.
    /// </summary>
    public sealed class WindowsAutostart(IReadOnlyList<String>  Command,
                                         IAutostartHost         Host) : Autostart(Command, Host)
    {

        public override String   Where
            => $@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run, value '{Configuration.AutostartName}'";

        public override Boolean  IsOn
            => Host.GetRunValue(Configuration.AutostartName) is not null;

        /// <summary>
        /// The command as the Run key keeps it: every word in quotes that needs them.
        /// </summary>
        public String Value
            => String.Join(" ", Command.Select(Quote));

        public override IReadOnlyList<String> TurnOn()
        {
            Host.SetRunValue(Configuration.AutostartName, Value);
            return [ $"The sync starts at every sign-in to Windows now, in the background: {Where}." ];
        }

        public override IReadOnlyList<String> TurnOff()
        {

            if (!IsOn)
                return [ "The sync did not start at sign-in." ];

            Host.DeleteRunValue(Configuration.AutostartName);

            return [ "The sync does not start at sign-in any more." ];

        }

        public override Boolean StartNow()
        {
            Host.Start(Command[0], [ .. Command.Skip(1) ]);
            return true;
        }

        private static String Quote(String Word)

            => Word.Length > 0 && !Word.Any(c => Char.IsWhiteSpace(c) || c == '"')
                   ? Word
                   : "\"" + Word.Replace("\"", "\\\"") + "\"";

    }


    /// <summary>
    /// Linux: a systemd user unit.
    /// </summary>
    public sealed class SystemdAutostart(IReadOnlyList<String>  Command,
                                         IAutostartHost         Host) : Autostart(Command, Host)
    {

        /// <summary>Where the unit is.</summary>
        public String UnitPath
            => Path.Combine(Host.Home, ".config", "systemd", "user", Configuration.SystemdUnitName);

        public override String   Where
            => $"the systemd user unit {UnitPath}";

        public override Boolean  IsOn
            => File.Exists(UnitPath);

        /// <summary>
        /// The unit. Restarted after a crash, not after a stop that was asked
        /// for: --stop and a start at the terminal end it with exit code 0.
        /// </summary>
        public String Unit

            => String.Join("\n", [
                   "[Unit]",
                   "Description=Mimir sync client: keeps folders alike with Mimir file servers",
                   "Wants=network-online.target",
                   "After=network-online.target",
                   "",
                   "[Service]",
                   "Type=simple",
                   $"ExecStart={String.Join(" ", Command.Select(Quote))}",
                   "Restart=on-failure",
                   "RestartSec=30",
                   "",
                   "[Install]",
                   "WantedBy=default.target",
                   ""
               ]);

        public override IReadOnlyList<String> TurnOn()
        {

            Directory.CreateDirectory(Path.GetDirectoryName(UnitPath)!);
            File.WriteAllText(UnitPath, Unit);

            var lines   = new List<String> { $"The sync starts at every sign-in now, in the background: {Where}." };

            var reload  = Host.Run("systemctl", "--user", "daemon-reload");
            var enable  = reload.ExitCode == 0
                              ? Host.Run("systemctl", "--user", "enable", Configuration.SystemdUnitName)
                              : reload;

            if (enable.ExitCode != 0)
                lines.Add($"systemctl --user could not enable it, so it is written but not started at sign-in yet: {enable.Output}");

            return lines;

        }

        public override IReadOnlyList<String> TurnOff()
        {

            if (!IsOn)
                return [ "The sync did not start at sign-in." ];

            Host.Run("systemctl", "--user", "disable", Configuration.SystemdUnitName);

            File.Delete(UnitPath);

            Host.Run("systemctl", "--user", "daemon-reload");

            return [ "The sync does not start at sign-in any more." ];

        }

        public override Boolean StartNow()

            => IsOn && Host.Run("systemctl", "--user", "start", Configuration.SystemdUnitName).ExitCode == 0;

        /// <summary>
        /// A word of ExecStart=: in quotes where it has spaces, and with % as
        /// %%, which systemd would take for one of its own.
        /// </summary>
        private static String Quote(String Word)
        {

            var escaped = Word.Replace("%", "%%");

            return escaped.Length > 0 && !escaped.Any(c => Char.IsWhiteSpace(c) || c is '"' or '\\' or '\'')
                       ? escaped
                       : "\"" + escaped.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        }

    }


    /// <summary>
    /// macOS: a launchd agent.
    /// </summary>
    public sealed class LaunchdAutostart(IReadOnlyList<String>  Command,
                                         IAutostartHost         Host) : Autostart(Command, Host)
    {

        /// <summary>Where the agent is.</summary>
        public String PlistPath
            => Path.Combine(Host.Home, "Library", "LaunchAgents", Configuration.LaunchdLabel + ".plist");

        public override String   Where
            => $"the launchd agent {PlistPath}";

        public override Boolean  IsOn
            => File.Exists(PlistPath);

        /// <summary>
        /// The agent: started at sign-in, and again after a crash - not after
        /// a stop that was asked for, which ends with exit code 0.
        /// </summary>
        public String Plist
        {
            get
            {

                var text = new StringBuilder();

                text.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
                text.Append("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n");
                text.Append("<plist version=\"1.0\">\n");
                text.Append("<dict>\n");
                text.Append($"  <key>Label</key>\n  <string>{Configuration.LaunchdLabel}</string>\n");
                text.Append("  <key>ProgramArguments</key>\n  <array>\n");

                foreach (var word in Command)
                    text.Append($"    <string>{SecurityElement.Escape(word)}</string>\n");

                text.Append("  </array>\n");
                text.Append("  <key>RunAtLoad</key>\n  <true/>\n");
                text.Append("  <key>KeepAlive</key>\n  <dict>\n    <key>SuccessfulExit</key>\n    <false/>\n  </dict>\n");
                text.Append("  <key>ProcessType</key>\n  <string>Background</string>\n");
                text.Append("</dict>\n");
                text.Append("</plist>\n");

                return text.ToString();

            }
        }

        public override IReadOnlyList<String> TurnOn()
        {

            Directory.CreateDirectory(Path.GetDirectoryName(PlistPath)!);
            File.WriteAllText(PlistPath, Plist);

            var lines = new List<String> { $"The sync starts at every sign-in now, in the background: {Where}." };

            // Loaded, launchd starts it at once (RunAtLoad); while this one
            // runs, that one finds the configuration taken and ends quietly.
            var load = Host.Run("launchctl", "load", "-w", PlistPath);

            if (load.ExitCode != 0)
                lines.Add($"launchctl could not load it, so it starts at the next sign-in: {load.Output}");

            return lines;

        }

        public override IReadOnlyList<String> TurnOff()
        {

            if (!IsOn)
                return [ "The sync did not start at sign-in." ];

            Host.Run("launchctl", "unload", "-w", PlistPath);

            File.Delete(PlistPath);

            return [ "The sync does not start at sign-in any more." ];

        }

        public override Boolean StartNow()

            => IsOn && Host.Run("launchctl", "start", Configuration.LaunchdLabel).ExitCode == 0;

    }

}
