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

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI.Tests
{

    /// <summary>
    /// The switches, and the ways it runs - for one pass, in the background
    /// until it is asked to stop, beside another that runs - against a real
    /// server.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class ProgramTests
    {

        #region Set-up

        private TextWriter      originalError  = null!;
        private TextWriter      originalOut    = null!;
        private StringWriter    error          = null!;
        private StringWriter    output         = null!;
        private String          root           = null!;
        private ClientSettings  settings       = null!;
        private TestServer?     server;

        private static readonly SyncTimings Timings = new() {
                                                          FeedWait        = TimeSpan.FromSeconds(2),
                                                          Debounce        = TimeSpan.FromMilliseconds(200),
                                                          RetryDelay      = TimeSpan.FromMilliseconds(500),
                                                          ConnectTimeout  = TimeSpan.FromSeconds(2)
                                                      };

        [SetUp]
        public void CaptureConsole()
        {

            originalError  = Console.Error;
            originalOut    = Console.Out;
            error          = new StringWriter();
            output         = new StringWriter();

            Console.SetError(TextWriter.Synchronized(error));
            Console.SetOut  (TextWriter.Synchronized(output));

            root           = Path.Combine(Path.GetTempPath(), "mimir-sync-cli-tests", Guid.NewGuid().ToString("N"));
            settings       = new ClientSettings { ConfigDirectory = Path.Combine(root, "config"), ConsoleLogLevel = null };

        }

        [TearDown]
        public async Task RestoreConsole()
        {

            Console.SetError(originalError);
            Console.SetOut  (originalOut);

            error.Dispose();
            output.Dispose();

            if (server is not null)
                await server.DisposeAsync();

            server = null;

            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);

        }

        /// <summary>
        /// A server, alice's login and a folder - in the configuration, as the
        /// prompt would have kept them.
        /// </summary>
        private async Task<String> Configured()
        {

            server = await TestServer.Start("a", root);

            var local  = Path.Combine(root, "here", "Docs");
            var config = ClientConfig.Load(settings.ClientFilePath);

            Directory.CreateDirectory(local);

            config.AddServer(new ServerEntry(server.Base));
            config.SetLogin(TestServer.Login);
            config.AddFolder(new FolderEntry(local, "/home"));

            new SecretStore(settings.PasswordFilePath).Write(TestServer.Password);

            return local;

        }

        /// <summary>
        /// A start of its own, with settings of its own - as another process would be.
        /// </summary>
        private Task<Int32> Run(RunMode Mode)

            => Program.Run(new ClientSettings { ConfigDirectory = settings.ConfigDirectory, ConsoleLogLevel = null, Mode = Mode },
                           Timings,
                           new FakeAutostartHost(Path.Combine(root, "home")),
                           [ "MimirSyncClientCLI" ]);

        #endregion


        #region The switches

        [Test]
        public void NoSwitches_SyncWithAPrompt()
        {

            var defaults = new ClientSettings();

            Assert.That(Program.Parse([], defaults), Is.Null);
            Assert.That(defaults.Mode,               Is.EqualTo(RunMode.Prompt));
            Assert.That(defaults.ConfigDirectory,    Does.EndWith(Path.Combine("MimirSyncClientCLI", "config")), "beside the project in a checkout");
            Assert.That(defaults.ConsoleLogLevel,    Is.EqualTo(LogLevel.Info));

        }

        [Test]
        public void Switches_ChangeTheirSetting()
        {

            var changed = new ClientSettings();

            Assert.That(Program.Parse([ "--background", "--config", root, "--log-level", "warning" ], changed), Is.Null);
            Assert.That(changed.Mode,             Is.EqualTo(RunMode.Background));
            Assert.That(changed.ConfigDirectory,  Is.EqualTo(Path.GetFullPath(root)));
            Assert.That(changed.ConsoleLogLevel,  Is.EqualTo(LogLevel.Warning));

            var quiet = new ClientSettings();

            Assert.That(Program.Parse([ "--once", "--once", "--quiet" ], quiet), Is.Null, "a switch said twice is said once");
            Assert.That(quiet.Mode,               Is.EqualTo(RunMode.Once));
            Assert.That(quiet.ConsoleLogLevel,    Is.EqualTo(LogLevel.Warning));

        }

        [Test]
        public void SwitchesThatMakeNoSense_EndWith2()
        {

            Assert.That(Program.Parse([ "--once", "--background" ], new ClientSettings()), Is.EqualTo(2));
            Assert.That(error.ToString(),                                                  Does.Contain("contradict each other"));
            Assert.That(Program.Parse([ "--config" ],               new ClientSettings()), Is.EqualTo(2));
            Assert.That(Program.Parse([ "--log-level", "loud" ],    new ClientSettings()), Is.EqualTo(2));
            Assert.That(Program.Parse([ "--port", "1" ],            new ClientSettings()), Is.EqualTo(2));
            Assert.That(error.ToString(),                                                  Does.Contain("Unknown switch '--port'"));

        }

        [Test]
        public void Help_AndVersion_SayAndEnd()
        {

            Assert.That(Program.Parse([ "-h" ],        new ClientSettings()), Is.EqualTo(0));
            Assert.That(output.ToString(),                                    Does.Contain("Usage: MimirSyncClientCLI"));
            // 80 columns - but for a line that is one word alone, the path
            // of the default folder where it is long.
            Assert.That(output.ToString().Split('\n').Select(line => line.TrimEnd('\r')).
                                                      Where (line => line.Length > Usage.Width && line.Trim().Contains(' ')),
                        Is.Empty);

            Assert.That(Program.Parse([ "--version" ], new ClientSettings()), Is.EqualTo(0));
            Assert.That(output.ToString(),                                    Does.Contain("MimirSyncClient"));

        }

        #endregion

        #region --once

        [Test]
        public async Task Once_MakesOnePass_AndSaysHowItWent()
        {

            var local = await Configured();

            await server!.WriteAsync("/home/there.txt", "from there");
            File.WriteAllText(Path.Combine(local, "here.txt"), "from here");

            Assert.That(await Run(RunMode.Once), Is.EqualTo(0), error.ToString());

            Assert.That(output.ToString(),                                   Does.Contain($"{local}: 1 down, 1 up"));
            Assert.That(File.ReadAllText(Path.Combine(local, "there.txt")),  Is.EqualTo("from there"));
            Assert.That(await server.ReadAsync("/home/here.txt"),            Is.EqualTo("from here"));

            Assert.That(Program.ShowStatus(settings), Is.EqualTo(0));
            Assert.That(output.ToString(),            Does.Contain("Not running - it stopped"));
            Assert.That(output.ToString(),            Does.Contain("last synced"));

            Assert.That(Directory.GetFiles(settings.LogDirectory, "sync-*.log"), Has.Length.EqualTo(1));

        }

        [Test]
        public async Task Once_WithNothingSetUp_EndsWith1()
        {

            Assert.That(await Run(RunMode.Once), Is.EqualTo(1));
            Assert.That(error.ToString(),         Does.Contain("it needs a server"));

        }

        [Test]
        public async Task Once_WithNoServerThatAnswers_EndsWith1()
        {

            var local = await Configured();

            await server!.StopServerAsync();

            Assert.That(await Run(RunMode.Once), Is.EqualTo(1));
            Assert.That(output.ToString(),        Does.Contain($"{local}: No server could be reached"));

        }

        #endregion

        #region --background, --status, --stop

        [Test]
        public async Task Background_SyncsWhatChanges_UntilItIsAskedToStop()
        {

            var local    = await Configured();
            var running  = Run(RunMode.Background);

            try
            {

                await Wait.Until(() => Instance.IsRunning(settings) && Instance.ReadStatus(settings)?.Folders.FirstOrDefault()?.LastPass is not null);

                await server!.WriteAsync("/home/came.txt", "by itself");

                await Wait.Until(() => File.Exists(Path.Combine(local, "came.txt")));

                File.WriteAllText(Path.Combine(local, "went.txt"), "by itself");

                await Wait.Until(async () => await server.ReadAsync("/home/went.txt") == "by itself");

                Assert.That(Program.ShowStatus(settings), Is.EqualTo(0));
                Assert.That(output.ToString(),            Does.Contain("in the background"));
                Assert.That(output.ToString(),            Does.Contain("[syncing]"));

                // Another start for the same configuration in the background
                // ends quietly; one for one pass says why it does not sync.
                Assert.That(await Run(RunMode.Background), Is.EqualTo(0));
                Assert.That(await Run(RunMode.Once),       Is.EqualTo(1));
                Assert.That(error.ToString(),              Does.Contain("runs for").And.Contain("in the background"));

                Assert.That(await Program.Stop(settings),  Is.EqualTo(0));
                Assert.That(output.ToString(),             Does.Contain("The sync stopped."));

            }
            finally
            {
                Instance.RequestStop(settings);
                Assert.That(await running.WaitAsync(TimeSpan.FromSeconds(30)), Is.EqualTo(0));
            }

            Assert.That(Instance.IsRunning(settings),        Is.False);
            Assert.That(Instance.ReadStatus(settings)!.Mode, Is.EqualTo("stopped"));

            var log = File.ReadAllText(Directory.GetFiles(settings.LogDirectory, "sync-*.log").Single());

            Assert.That(log, Does.Contain("Started in the background"));
            Assert.That(log, Does.Contain("Stopping, as asked."));

        }

        [Test]
        public async Task Stop_WithNothingRunning_SaysSo()
        {

            Assert.That(await Program.Stop(settings), Is.EqualTo(0));
            Assert.That(output.ToString(),            Does.Contain("No sync runs"));

            Assert.That(Program.ShowStatus(settings), Is.EqualTo(0));
            Assert.That(output.ToString(),            Does.Contain("none ever ran"));

        }

        #endregion

    }

}
