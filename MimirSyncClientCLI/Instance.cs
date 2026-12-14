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

using System.Text.Json;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// The one sync that runs for a configuration: two would sync the same
    /// folders against each other.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It holds config/running.lock open for itself alone while it runs - on
    /// Windows a file nobody else may open then, elsewhere a lock (flock) -
    /// which the system lets go of when the process ends, however it ends.
    /// </para>
    /// <para>
    /// Another start asks it to stop by making config/stop, which it looks
    /// for twice a second. A file rather than a signal: Windows has none to
    /// send to a process without a window, and a file works the same
    /// everywhere.
    /// </para>
    /// <para>
    /// How it is doing is in config/status.json, written whenever that
    /// changes, and once more as it stops - for --status, and for a start
    /// that finds it running.
    /// </para>
    /// </remarks>
    public sealed class Instance : IDisposable
    {

        #region Data

        private readonly FileStream  lockFile;

        private static readonly JsonSerializerOptions json = new (JsonSerializerDefaults.Web) { WriteIndented = true };

        #endregion

        #region Properties

        /// <summary>
        /// The settings it runs with.
        /// </summary>
        public ClientSettings  Settings    { get; }

        #endregion

        #region Constructor(s)

        private Instance(ClientSettings  Settings,
                         FileStream      LockFile)
        {
            this.Settings  = Settings;
            this.lockFile  = LockFile;
        }

        #endregion


        #region (static) TryAcquire(Settings)

        /// <summary>
        /// The configuration for this process alone; null where another sync
        /// runs for it.
        /// </summary>
        public static Instance? TryAcquire(ClientSettings Settings)
        {

            Directory.CreateDirectory(Settings.ConfigDirectory);

            FileStream lockFile;

            try
            {
                lockFile = new FileStream(Settings.LockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                return null;
            }

            // A request to stop that nobody saw - the one it was meant for had
            // ended already - is not meant for this one.
            try
            {
                File.Delete(Settings.StopFilePath);
            }
            catch (IOException)
            { }

            return new Instance(Settings, lockFile);

        }

        #endregion

        #region (static) IsRunning(Settings)

        /// <summary>
        /// Whether a sync runs for the configuration.
        /// </summary>
        public static Boolean IsRunning(ClientSettings Settings)
        {

            if (!File.Exists(Settings.LockFilePath))
                return false;

            try
            {
                using var probe = new FileStream(Settings.LockFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return false;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (IOException)
            {
                return true;
            }

        }

        #endregion

        #region (static) RequestStop(Settings) / WaitUntilStoppedAsync(Settings, Timeout)

        /// <summary>
        /// Ask the sync that runs for the configuration to stop.
        /// </summary>
        public static void RequestStop(ClientSettings Settings)
        {
            Directory.CreateDirectory(Settings.ConfigDirectory);
            File.WriteAllText(Settings.StopFilePath, $"{Environment.ProcessId}\n");
        }

        /// <summary>
        /// Whether no sync runs for the configuration any more, within the given time.
        /// </summary>
        public static async Task<Boolean> WaitUntilStoppedAsync(ClientSettings  Settings,
                                                                TimeSpan        Timeout)
        {

            var until = DateTimeOffset.UtcNow + Timeout;

            while (IsRunning(Settings))
            {

                if (DateTimeOffset.UtcNow > until)
                    return false;

                await Task.Delay(200).ConfigureAwait(false);

            }

            return true;

        }

        #endregion

        #region WaitForStopRequestAsync(CancellationToken)

        /// <summary>
        /// Until another start asks this one to stop.
        /// </summary>
        public async Task WaitForStopRequestAsync(CancellationToken CancellationToken)
        {

            while (!File.Exists(Settings.StopFilePath))
                await Task.Delay(500, CancellationToken).ConfigureAwait(false);

        }

        #endregion


        #region WriteStatus(Status) / (static) ReadStatus(Settings)

        /// <summary>
        /// How it is doing, for others to read. Never throws: a status that
        /// could not be written is one that is a little older.
        /// </summary>
        public void WriteStatus(StatusSnapshot Status)
        {

            var temporary = Settings.StatusFilePath + $".{Environment.ProcessId}.tmp";

            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(Status, json));
                File.Move(temporary, Settings.StatusFilePath, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(temporary); } catch { }
            }

        }

        /// <summary>
        /// How the sync that runs - or ran last - for the configuration is
        /// doing, as it said last; null where none ever said.
        /// </summary>
        public static StatusSnapshot? ReadStatus(ClientSettings Settings)
        {

            for (var attempt = 0; attempt < 5; attempt++)
            {

                try
                {

                    if (!File.Exists(Settings.StatusFilePath))
                        return null;

                    using var file = new FileStream(Settings.StatusFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

                    return JsonSerializer.Deserialize<StatusSnapshot>(file, json);

                }
                catch (IOException)
                {
                    // Being replaced just now.
                    Thread.Sleep(50);
                }
                catch (JsonException)
                {
                    return null;
                }

            }

            return null;

        }

        #endregion


        #region Dispose()

        /// <summary>
        /// Let go of the configuration.
        /// </summary>
        public void Dispose()
        {

            try
            {
                File.Delete(Settings.StopFilePath);
            }
            catch (IOException)
            { }

            lockFile.Dispose();

        }

        #endregion

    }

}
