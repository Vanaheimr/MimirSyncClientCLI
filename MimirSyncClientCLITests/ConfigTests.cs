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
    /// What is kept on this computer - client.json, the password, the lock
    /// that makes one sync per configuration - and which directories may not
    /// be folders.
    /// </summary>
    [TestFixture]
    public class ConfigTests
    {

        private String          root      = null!;
        private ClientSettings  settings  = null!;

        [SetUp]
        public void MakeRoot()
        {
            root      = Path.Combine(Path.GetTempPath(), "mimir-sync-cli-tests", Guid.NewGuid().ToString("N"));
            settings  = new ClientSettings { ConfigDirectory = Path.Combine(root, "config") };
            Directory.CreateDirectory(root);
        }

        [TearDown]
        public void RemoveRoot()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }


        [Test]
        public void ClientConfig_IsKeptAsItWasChanged()
        {

            var config = ClientConfig.Load(settings.ClientFilePath);

            Assert.That(config.Login,          Is.Null);
            Assert.That(config.Servers,        Is.Empty);
            Assert.That(File.Exists(settings.ClientFilePath), Is.False, "nothing written before anything changed");

            config.SetLogin("alice");
            config.AddServer(new ServerEntry(new Uri("https://a.example.org:8443")));
            config.AddServer(new ServerEntry(new Uri("https://b.example.org:8443/"), new String('a', 64)));
            config.AddFolder(new FolderEntry(Path.Combine(root, "Docs"), "/home/docs"));
            config.AddFolder(new FolderEntry(Path.Combine(root, "Photos"), "/team/photos"));
            config.Pause(config.Folders[1], true);
            config.PreferServer(config.Servers[1]);

            Assert.That(config.LearnServers([ new SyncServer(new Uri("https://a.example.org:8443/")),
                                              new SyncServer(new Uri("https://c.example.org:8443/"), Name: "c") ]),
                        Is.EqualTo(1), "a server known already is not learned again");

            var again = ClientConfig.Load(settings.ClientFilePath);

            Assert.Multiple(() => {
                Assert.That(again.Login,                    Is.EqualTo("alice"));
                Assert.That(again.Servers.Select(server => server.Url.Host),
                            Is.EqualTo(new[] { "b.example.org", "a.example.org", "c.example.org" }));
                Assert.That(again.Servers[0].Certificate,   Is.EqualTo(new String('a', 64)));
                Assert.That(again.Servers[2].Learned,       Is.True);
                Assert.That(again.Folders.Select(folder => folder.Remote), Is.EqualTo(new[] { "/home/docs", "/team/photos" }));
                Assert.That(again.Folders[1].Paused,        Is.True);
                Assert.That(again.Folders[0].Name,          Is.EqualTo("Docs"));
            });

            again.RemoveServer(again.Servers[1]);
            again.RemoveFolder(again.Folders[0]);

            var last = ClientConfig.Load(settings.ClientFilePath);

            Assert.That(last.Servers.Count,     Is.EqualTo(2));
            Assert.That(last.Folders.Single().Name, Is.EqualTo("Photos"));

        }

        [Test]
        public void ClientConfig_ThatIsNoJSON_IsRefused()
        {

            Directory.CreateDirectory(settings.ConfigDirectory);
            File.WriteAllText(settings.ClientFilePath, "{ not json");

            Assert.That(() => ClientConfig.Load(settings.ClientFilePath), Throws.TypeOf<InvalidDataException>().With.Message.Contains("no JSON"));

        }

        [Test]
        public void Password_IsKept_ProtectedForThisUser()
        {

            var secrets = new SecretStore(settings.PasswordFilePath);

            Assert.That(secrets.Read(), Is.Null);

            secrets.Write("a sécret with spaces");

            Assert.That(secrets.Read(), Is.EqualTo("a sécret with spaces"));

            var stored = File.ReadAllBytes(settings.PasswordFilePath);

            if (OperatingSystem.IsWindows())
                Assert.That(System.Text.Encoding.UTF8.GetString(stored), Does.Not.Contain("sécret"), "DPAPI, not the password itself");
            else
                Assert.That(File.GetUnixFileMode(settings.PasswordFilePath), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));

            secrets.Write("another");

            Assert.That(secrets.Read(),   Is.EqualTo("another"));
            Assert.That(secrets.Delete(), Is.True);
            Assert.That(secrets.Read(),   Is.Null);
            Assert.That(secrets.Delete(), Is.False);

        }

        [Test]
        public async Task OneSyncPerConfiguration_AndAStopIsAskedForWithAFile()
        {

            Assert.That(Instance.IsRunning(settings), Is.False);

            using (var first = Instance.TryAcquire(settings))
            {

                Assert.That(first,                       Is.Not.Null);
                Assert.That(Instance.IsRunning(settings), Is.True);
                Assert.That(Instance.TryAcquire(settings), Is.Null, "a second one for the same configuration");

                var other = new ClientSettings { ConfigDirectory = Path.Combine(root, "other") };

                using (var second = Instance.TryAcquire(other))
                    Assert.That(second, Is.Not.Null, "another configuration is another sync");

                var asked = first!.WaitForStopRequestAsync(CancellationToken.None);

                await Task.Delay(600);
                Assert.That(asked.IsCompleted, Is.False);

                Instance.RequestStop(settings);

                await asked.WaitAsync(TimeSpan.FromSeconds(5));

                first.WriteStatus(new StatusSnapshot(42, "background", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "alice", null, [], []));

            }

            Assert.That(Instance.IsRunning(settings),               Is.False);
            Assert.That(File.Exists(settings.StopFilePath),          Is.False, "a request seen is gone with the sync");
            Assert.That(Instance.ReadStatus(settings)!.ProcessId,    Is.EqualTo(42));
            Assert.That(await Instance.WaitUntilStoppedAsync(settings, TimeSpan.FromSeconds(1)), Is.True);

            // A request nobody saw does not stop the next one.
            Instance.RequestStop(settings);

            using var next = Instance.TryAcquire(settings);

            Assert.That(File.Exists(settings.StopFilePath), Is.False);

        }

        [Test]
        public void Folders_ThatCannotBe_AreRefused()
        {

            var config = ClientConfig.Load(null);
            var docs   = Path.Combine(root, "Docs");

            config.AddFolder(new FolderEntry(docs, "/home"));

            String? Check(String Path)
                => SyncService.CheckFolder(Path, config, settings.ConfigDirectory);

            Assert.Multiple(() => {
                Assert.That(Check(Path.GetPathRoot(root)!),                         Does.Contain("root of a drive"));
                Assert.That(Check(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), Does.Contain("home directory itself"));
                Assert.That(Check(docs),                                            Does.Contain("synced already"));
                Assert.That(Check(Path.Combine(docs, "inner")),                     Does.Contain("lies inside"));
                Assert.That(Check(root),                                            Does.Contain("holds"));
                Assert.That(Check(settings.ConfigDirectory),                        Does.Contain("configuration"));
                Assert.That(Check(Path.Combine(root, "Photos")),                    Is.Null);
                Assert.That(Check(Path.Combine(root, "Docs2")),                     Is.Null, "a name that begins alike is not inside");
            });

            File.WriteAllText(Path.Combine(root, "a-file"), "");

            Assert.That(Check(Path.Combine(root, "a-file")), Does.Contain("is a file"));

        }

    }

}
