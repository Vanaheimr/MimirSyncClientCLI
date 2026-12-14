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

using System.Globalization;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// How much a log entry matters.
    /// </summary>
    public enum LogLevel
    {
        Debug,
        Info,
        Warning,
        Error
    }


    /// <summary>
    /// The log: on the console from a level up, sharing the screen with the
    /// command line - and into a file a day in config/logs/, from info up,
    /// where a sync in the background has nobody to show it to.
    /// </summary>
    /// <remarks>
    /// Written straight to the console, an entry lands in the middle of a
    /// half-typed command. So this one asks whoever owns the screen to write
    /// for it - the command line, once it is up, which takes the command off
    /// the screen, writes the entry whole and puts the command back. One entry
    /// is one line.
    /// </remarks>
    public sealed class CLILogger : IDisposable
    {

        #region Data

        private readonly  Lock             padlock   = new();
        private readonly  Lock             filelock  = new();
        private           Action<Action>?  shareConsole;
        private           StreamWriter?    file;
        private           DateOnly         fileDay;

        #endregion

        #region Properties

        /// <summary>
        /// From which level up the console shows the log; null for nothing.
        /// </summary>
        public LogLevel?  MinimumLevel    { get; set; }

        /// <summary>
        /// Where the files of the log are; null for none.
        /// </summary>
        public String?    Directory       { get; }

        /// <summary>
        /// The file of today.
        /// </summary>
        public String?    FilePath
            => Directory is not null
                   ? Path.Combine(Directory, $"sync-{DateTime.Now:yyyy-MM-dd}.log")
                   : null;

        #endregion

        #region Constructor(s)

        /// <summary>
        /// The log, on the console from the given level up, and into files in
        /// the given directory.
        /// </summary>
        /// <param name="MinimumLevel">From which level up the console shows it; null for nothing.</param>
        /// <param name="Directory">Where its files are; null for none.</param>
        public CLILogger(LogLevel?  MinimumLevel,
                         String?    Directory = null)
        {
            this.MinimumLevel  = MinimumLevel;
            this.Directory     = Directory;
        }

        #endregion


        #region ShareConsoleWith(Write)

        /// <summary>
        /// Write every entry through the given writer from now on - the command
        /// line's WriteBlock while there is one - or by itself again, given null.
        /// </summary>
        public void ShareConsoleWith(Action<Action>? Write)

            => shareConsole = Write;

        #endregion

        #region Log(Level, Message)

        /// <summary>
        /// One entry.
        /// </summary>
        public void Log(LogLevel  Level,
                        String    Message)
        {

            var now   = DateTime.Now;
            var line  = $"{Prefix(Level)} {Message.ReplaceLineEndings(" ")}";

            if (Level >= LogLevel.Info)
                ToFile(now, line);

            if (MinimumLevel is not LogLevel minimum || Level < minimum)
                return;

            var shown  = $"{now:HH:mm:ss.fff} {line}";
            var color  = Color(Level);

            (shareConsole ?? WriteLocked)(() => {

                var previous = Console.ForegroundColor;

                if (color is ConsoleColor colored)
                    Console.ForegroundColor = colored;

                Console.WriteLine(shown);

                Console.ForegroundColor = previous;

            });

        }

        #endregion


        #region (static) Name(Level) / TryParse(Text, out Level) / Levels

        /// <summary>
        /// A level as it is typed: debug, info, warning, error - or off.
        /// </summary>
        public static String Name(LogLevel? Level)

            => Level?.ToString().ToLowerInvariant() ?? "off";

        /// <summary>
        /// A level from what was typed: debug, info, warning, error or off.
        /// </summary>
        public static Boolean TryParse(String Text, out LogLevel? Level)
        {

            Level = null;

            switch (Text.ToLowerInvariant())
            {
                case "debug":    Level = LogLevel.Debug;    return true;
                case "info":     Level = LogLevel.Info;     return true;
                case "warning":  Level = LogLevel.Warning;  return true;
                case "error":    Level = LogLevel.Error;    return true;
                case "off":                                 return true;
                default:                                    return false;
            }

        }

        /// <summary>
        /// Every level that can be typed, from the most to the least.
        /// </summary>
        public static readonly String[] Levels = [ "debug", "info", "warning", "error", "off" ];

        #endregion

        #region (private) ToFile(Now, Line)

        /// <summary>
        /// The line into the file of the day - a new one at midnight, and the
        /// files older than <see cref="Configuration.LogDays"/> gone then.
        /// A log that cannot be written does not stop the sync.
        /// </summary>
        private void ToFile(DateTime  Now,
                            String    Line)
        {

            if (Directory is null)
                return;

            lock (filelock)
            {

                try
                {

                    var today = DateOnly.FromDateTime(Now);

                    if (file is null || fileDay != today)
                    {

                        file?.Dispose();

                        System.IO.Directory.CreateDirectory(Directory);

                        file     = new StreamWriter(new FileStream(Path.Combine(Directory, $"sync-{today:yyyy-MM-dd}.log"),
                                                                   FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete));
                        fileDay  = today;

                        RemoveOld(today);

                    }

                    // At the end as it is now: another process - a start that
                    // finds this one running - may have written there meanwhile.
                    file.BaseStream.Seek(0, SeekOrigin.End);
                    file.WriteLine($"{Now:yyyy-MM-dd HH:mm:ss.fff} {Line}");
                    file.Flush();

                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    file?.Dispose();
                    file = null;
                }

            }

        }

        private void RemoveOld(DateOnly Today)
        {

            foreach (var old in System.IO.Directory.EnumerateFiles(Directory!, "sync-*.log"))
            {

                var name = Path.GetFileNameWithoutExtension(old);

                if (DateOnly.TryParseExact(name["sync-".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) &&
                    day < Today.AddDays(-Configuration.LogDays))
                {
                    try { File.Delete(old); } catch (IOException) { }
                }

            }

        }

        #endregion

        #region (private static) Color(Level) / Prefix(Level)

        private static ConsoleColor? Color(LogLevel Level)

            => Level switch {
                   LogLevel.Debug    => ConsoleColor.DarkGray,
                   LogLevel.Warning  => ConsoleColor.Yellow,
                   LogLevel.Error    => ConsoleColor.Red,
                   _                 => null
               };

        private static String Prefix(LogLevel Level)

            => Level switch {
                   LogLevel.Debug    => "[DBG]",
                   LogLevel.Info     => "[INF]",
                   LogLevel.Warning  => "[WRN]",
                   LogLevel.Error    => "[ERR]",
                   _                 => "[???]"
               };

        #endregion

        #region (private) WriteLocked(Write)

        private void WriteLocked(Action Write)
        {
            lock (padlock)
            {
                Write();
            }
        }

        #endregion

        #region Dispose()

        public void Dispose()
        {
            lock (filelock)
            {
                file?.Dispose();
                file = null;
            }
        }

        #endregion

    }

}
