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
    /// The commands of the prompt, typed as somebody setting up the sync
    /// would - against two real servers that replicate with each other.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class CommandTests
    {

        #region Set-up

        private String             root      = null!;
        private TestServer         a         = null!;
        private TestServer         b         = null!;
        private ClientSettings     settings  = null!;
        private CLILogger          logger    = null!;
        private SyncService        service   = null!;
        private FakeAutostartHost  host      = null!;
        private SyncClientCLI      cli       = null!;

        private static readonly SyncTimings Timings = new() {
                                                          FeedWait        = TimeSpan.FromSeconds(2),
                                                          Debounce        = TimeSpan.FromMilliseconds(200),
                                                          RetryDelay      = TimeSpan.FromMilliseconds(500),
                                                          ServerRetryMin  = TimeSpan.FromMinutes(1),
                                                          ConnectTimeout  = TimeSpan.FromSeconds(2)
                                                      };

        [SetUp]
        public async Task Start()
        {

            root      = Path.Combine(Path.GetTempPath(), "mimir-sync-cli-tests", Guid.NewGuid().ToString("N"));

            a         = await TestServer.Start("a", root);
            b         = await TestServer.Start("b", root, Seed: false);

            TestServer.Pair(a, b);
            await TestServer.SyncAllAsync(a, b);

            settings  = new ClientSettings { ConfigDirectory = Path.Combine(root, "config"), ConsoleLogLevel = null };
            logger    = new CLILogger(null, settings.LogDirectory);
            service   = new SyncService(settings, ClientConfig.Load(settings.ClientFilePath), new SecretStore(settings.PasswordFilePath), logger, Timings);
            host      = new FakeAutostartHost(Path.Combine(root, "home"));
            cli       = new SyncClientCLI(service, Autostart.For(settings, host, [ "MimirSyncClientCLI", "--background" ]));

            // Passes when 'sync' is typed, not by themselves: what each command
            // did is what the test sees.
            await service.StartAsync(Watch: false);

        }

        [TearDown]
        public async Task Stop()
        {

            cli.Dispose();
            await service.DisposeAsync();
            logger.Dispose();

            await a.DisposeAsync();
            await b.DisposeAsync();

            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);

        }

        private async Task<String> Type(params String[] Words)

            => String.Join("\n", await cli.Execute(Words, CancellationToken.None));

        /// <summary>
        /// A server, a login and a folder - as somebody would set it up.
        /// </summary>
        private async Task<String> SetUp(String Name = "Docs")
        {

            await Type("server", "add", a.Base.ToString());
            await Type("account", TestServer.Login, TestServer.Password);

            var local = Path.Combine(root, "here", Name);

            await Type("folder", "add", local);

            return local;

        }

        #endregion


        [Test]
        public async Task SettingUp_SaysWhatIsMissing_UntilItSyncs()
        {

            Assert.That(service.Missing,          Does.StartWith("a server"));
            Assert.That(await Type("sync"),       Does.Contain("it needs a server"));
            Assert.That(await Type("server"),     Does.Contain("No server yet"));

            Assert.That(await Type("server", "add", "ftp://a.example.org/"), Does.Contain("is no URL of a server"));

            var added = await Type("server", "add", a.Base.ToString());

            Assert.That(added,                    Does.Contain("is a server of this client now"));
            Assert.That(added,                    Does.Contain("Plain HTTP"));
            Assert.That(added,                    Does.Contain("Still missing: a login"));

            Assert.That(await Type("account"),    Does.Contain("No login yet"));

            var refused = await Type("account", TestServer.Login, "not-the-password");

            Assert.That(refused,                  Does.Contain("does not take 'alice'"));
            Assert.That(refused,                  Does.Contain("Nothing changed"));
            Assert.That(service.Config.Login,     Is.Null);

            var taken = await Type("account", TestServer.Login, TestServer.Password);

            Assert.That(taken,                    Does.Contain("takes 'alice'"));
            Assert.That(taken,                    Does.Contain("in no history"));
            Assert.That(service.Secrets.Read(),   Is.EqualTo(TestServer.Password));
            Assert.That(service.Missing,          Does.StartWith("a folder"));
            Assert.That(cli.Commands.OfType<AccountCommand>().Single().MayBeKept([ "account", "alice", "secret" ]), Is.False);

            var local = Path.Combine(root, "here", "Docs");

            Assert.That(await Type("folder", "add", local),  Does.Contain("the directory was made"));
            Assert.That(Directory.Exists(local),              Is.True);
            Assert.That(service.Missing,                      Is.Null);

            Assert.That(await Type("folder", "add", Path.Combine(local, "inner")), Does.Contain("lies inside"));
            Assert.That(await Type("folder", "add", Path.Combine(root, "x"), "/home/../etc"), Does.Contain("no path on the servers"));

            // A path there that is not there: made, as a directory here is -
            // or refused where it cannot be.
            Assert.That(await Type("folder", "add", Path.Combine(root, "photos"), "/home/photos/2026"), Does.Contain("the directory was made, here and there"));
            Assert.That((await a.View.StatAsync(VirtualPath.Parse("/home/photos/2026"))).IsDirectory, Is.True);

            var notThere = await Type("folder", "add", Path.Combine(root, "nowhere"), "/nowhere/photos");

            Assert.That(notThere,                                        Does.Contain("/nowhere/photos is not there on the servers, and cannot be made"));
            Assert.That(notThere,                                        Does.Contain("Nothing was added"));
            Assert.That(Directory.Exists(Path.Combine(root, "nowhere")), Is.False);
            Assert.That(service.Config.Folders,                          Has.Count.EqualTo(2));

        }

        [Test]
        public async Task Sync_BringsFilesBothWays_AndStatusSaysHow()
        {

            await a.WriteAsync("/home/there.txt", "from there");

            var local = await SetUp();

            File.WriteAllText(Path.Combine(local, "here.txt"), "from here");

            var synced = await Type("sync");

            Assert.That(synced,                                         Does.Contain("Docs: 1 down, 1 up"));
            Assert.That(File.ReadAllText(Path.Combine(local, "there.txt")), Is.EqualTo("from there"));
            Assert.That(await a.ReadAsync("/home/here.txt"),            Is.EqualTo("from here"));

            await a.Replicator.SettleAsync();
            await Type("sync");

            Assert.That(await Type("sync", "Docs"),                     Does.Contain("Docs: nothing to do"));
            Assert.That(await Type("sync", "Nope"),                     Does.Contain("There is no folder 'Nope'"));

            var status = await Type("status");

            Assert.Multiple(() => {
                Assert.That(status, Does.Contain("Login:   alice"));
                Assert.That(status, Does.Contain($"* {a.Base}"));
                Assert.That(status, Does.Contain($"1. {local}  <->  /home  [ready]"));
                Assert.That(status, Does.Contain("last synced"));
                Assert.That(status, Does.Contain("Autostart: off"));
            });

        }

        [Test]
        public async Task TheOtherServers_AreLearned_AndTakeOverWhenTheFirstIsDown()
        {

            var local = await SetUp();

            await Type("sync");

            Assert.That(service.Config.Servers.Select(server => server.Url), Is.EqualTo(new[] { a.Base, b.Base }));
            Assert.That(service.Config.Servers[1].Learned,                   Is.True);
            Assert.That(ClientConfig.Load(settings.ClientFilePath).Servers.Count, Is.EqualTo(2), "kept, for a start while a is down");
            Assert.That(await Type("server", "list"),                        Does.Contain("(named by a server)"));

            await a.WriteAsync("/home/before.txt", "before");
            await TestServer.SyncAllAsync(a, b);
            await a.StopServerAsync();

            File.WriteAllText(Path.Combine(local, "while-a-is-down.txt"), "to b");

            var synced = await Type("sync");

            Assert.That(synced,                                          Does.Contain("- with ").And.Contain(b.Base.ToString()));
            Assert.That(File.ReadAllText(Path.Combine(local, "before.txt")), Is.EqualTo("before"));
            Assert.That(await b.ReadAsync("/home/while-a-is-down.txt"),  Is.EqualTo("to b"));

            var status = await Type("status");

            Assert.That(status, Does.Contain($"* {b.Base}"));
            Assert.That(status, Does.Contain($"{a.Base}").And.Contain("down"));

            // b asked first from now on - the order is kept.
            Assert.That(await Type("server", "first", "2"),              Does.Contain("is asked first now"));
            Assert.That(ClientConfig.Load(settings.ClientFilePath).Servers[0].Url, Is.EqualTo(b.Base));

            Assert.That(await Type("server", "remove", a.Base.ToString()), Does.Contain("no server of this client any more"));
            Assert.That(service.Config.Servers.Count,                      Is.EqualTo(1));

        }

        [Test]
        public async Task Pause_LeavesAFolderAlone_UntilResume_AlsoAfterARestart()
        {

            var local = await SetUp();

            await Type("sync");

            Assert.That(await Type("pause", "1"),        Does.Contain("is paused"));
            Assert.That(await Type("pause", "Docs"),     Does.Contain("was paused already"));
            Assert.That(await Type("sync", "Docs"),      Does.Contain("is paused: 'resume Docs' first"));
            Assert.That(await Type("status"),            Does.Contain("[paused]"));

            File.WriteAllText(Path.Combine(local, "while-paused.txt"), "waits");

            Assert.That(await Type("sync"),              Does.Contain("no folder that is not paused"));
            Assert.That(await a.ReadAsync("/home/while-paused.txt"), Is.Null);
            Assert.That(ClientConfig.Load(settings.ClientFilePath).Folders[0].Paused, Is.True);

            Assert.That(await Type("resume"),            Does.Contain("is synced again"));
            Assert.That(await Type("sync"),              Does.Contain("1 up"));
            Assert.That(await a.ReadAsync("/home/while-paused.txt"), Is.EqualTo("waits"));

        }

        [Test]
        public async Task Conflicts_AreListed_AndARemovedFolder_IsBegunAnew()
        {

            var local = await SetUp();

            await a.WriteAsync("/home/both.txt", "first");
            await Type("sync");
            await a.Replicator.SettleAsync();
            await Type("sync");

            Assert.That(await Type("conflicts"), Is.EqualTo("No conflict copies."));

            await a.WriteAsync("/home/both.txt", "changed there");
            File.WriteAllText(Path.Combine(local, "both.txt"), "changed here");
            File.SetLastWriteTimeUtc(Path.Combine(local, "both.txt"), DateTime.UtcNow.AddMinutes(1));

            Assert.That(await Type("sync"), Does.Contain("1 conflict(s)"));

            var conflicts = await Type("conflicts", "Docs");

            Assert.That(conflicts, Does.Contain("1 conflict copy"));
            Assert.That(conflicts, Does.Contain("both.sync-conflict-"));
            Assert.That(File.ReadAllText(Path.Combine(local, "both.txt")), Is.EqualTo("changed there"));

            var removed = await Type("folder", "remove", "Docs");

            Assert.That(removed,                                                      Does.Contain("is not synced any more"));
            Assert.That(Directory.Exists(Path.Combine(local, SyncFolder.StateDirectoryName)), Is.False, "begun anew when added again");
            Assert.That(File.Exists(Path.Combine(local, "both.txt")),                 Is.True, "its files stay");
            Assert.That(await Type("folder"),                                         Does.Contain("No folder yet"));

            // Removed here while it was not synced: not taken for removed there.
            File.Delete(Path.Combine(local, "both.txt"));

            await Type("folder", "add", local);
            await Type("sync");

            Assert.That(await a.ReadAsync("/home/both.txt"),                 Is.EqualTo("changed there"));
            Assert.That(File.ReadAllText(Path.Combine(local, "both.txt")),   Is.EqualTo("changed there"));

        }

        [Test]
        public async Task Autostart_IsTurnedOnAndOff_AtThePrompt()
        {

            Assert.That(await Type("autostart"),          Does.Contain("does not start at sign-in"));

            var on = await Type("autostart", "on");

            Assert.That(on,                                Does.Contain("starts at every sign-in"));
            Assert.That(on,                                Does.Contain("MimirSyncClientCLI --background"));
            Assert.That(cli.Autostart.IsOn,                Is.True);
            Assert.That(await Type("status"),              Does.Contain("Autostart: on"));

            Assert.That(await Type("autostart", "off"),   Does.Contain("not start at sign-in any more"));
            Assert.That(cli.Autostart.IsOn,                Is.False);

        }

        [Test]
        public async Task Tab_CompletesCommandsAndFolders()
        {

            await SetUp("Photos");

            var completed = await cli.Suggest([ "fol" ]);
            var folders   = await cli.Suggest([ "pause" ]);

            Assert.That(completed.Select(suggestion => suggestion.Suggestion), Does.Contain("folder"));
            Assert.That(folders.Select(suggestion => suggestion.Suggestion),   Does.Contain("pause Photos").And.Contain("pause 1"));

        }

        [Test]
        public async Task Log_ChangesWhatTheConsoleShows()
        {

            Assert.That(await Type("log"),           Does.Contain("shows no log"));
            Assert.That(await Type("log", "debug"),  Does.Contain("from debug up now"));
            Assert.That(logger.MinimumLevel,         Is.EqualTo(LogLevel.Debug));
            Assert.That(await Type("log", "loud"),   Does.Contain("is no level"));

            logger.MinimumLevel = null;

        }

    }

}
