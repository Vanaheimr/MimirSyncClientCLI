/*
 * Copyright (c) 2010-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of Vanaheimr Mimir <https://www.github.com/Vanaheimr/Mimir>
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

using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.DNS;
using org.GraphDefined.Vanaheimr.Hermod.SSH;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI.Tests
{

    /// <summary>
    /// A server over SSH: 'server add ssh://...' with its host key, and the
    /// folders synced over its sync subsystem - signed in with the login's SSH
    /// key or its one-time passwords.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class SshTests
    {

        #region Set-up

        private String          root      = null!;
        private TestServer      server    = null!;
        private MimirSshServer  ssh       = null!;
        private ClientSettings  settings  = null!;
        private CLILogger       logger    = null!;
        private SyncService     service   = null!;
        private SyncClientCLI   cli       = null!;

        [SetUp]
        public async Task Start()
        {

            root      = Path.Combine(Path.GetTempPath(), "mimir-sync-cli-tests", Guid.NewGuid().ToString("N"));
            server    = await TestServer.Start("a", root);
            ssh       = await MimirSshServer.Start(new MimirSshServerOptions {
                                                       FileSystem   = server.FileSystem,
                                                       Keys         = server.Replicator.Keys,
                                                       Totp         = server.Replicator.Totp,
                                                       Replication  = server.Replicator,
                                                       HostKey      = SshHostKey.GenerateEd25519(),
                                                       Port         = 0
                                                   });
            settings  = new ClientSettings { ConfigDirectory = Path.Combine(root, "config"), ConsoleLogLevel = null };
            logger    = new CLILogger(null, settings.LogDirectory);

            await Open();

        }

        private async Task Open()
        {
            service = new SyncService(settings, ClientConfig.Load(settings.ClientFilePath), new SecretStore(settings.PasswordFilePath), logger);
            cli     = new SyncClientCLI(service, Autostart.For(settings, new FakeAutostartHost(Path.Combine(root, "home")), [ "MimirSyncClientCLI" ]));
            await service.StartAsync(Watch: false);
        }

        private async Task Close()
        {
            cli.Dispose();
            await service.DisposeAsync();
        }

        [TearDown]
        public async Task Stop()
        {

            await Close();
            logger.Dispose();
            await ssh.DisposeAsync();
            await server.DisposeAsync();

            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);

        }

        private async Task<String> Type(params String[] Words)
            => String.Join("\n", await cli.Execute(Words, CancellationToken.None));

        private String Url
            => $"ssh://127.0.0.1:{ssh.Port}";

        private String HostKey
            => SshFingerprint.Sha256(ssh.HostPublicKey.Blob);

        /// <summary>
        /// A new ed25519 key of alice's in a file, as ssh-keygen writes it, and
        /// given to her on the server.
        /// </summary>
        private String NewKey()
        {

            var key   = SshHostKey.GenerateEd25519();
            var path  = Path.Combine(root, "keys", "id_ed25519");

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, OpenSshPrivateKey.Format(key, "alice@laptop"));

            Assert.That(server.Replicator.Keys.TryAuthorize(TestServer.Login, $"ssh-ed25519 {Convert.ToBase64String(key.PublicKeyBlob)} alice@laptop", out _, out var refused), Is.True, refused);

            return path;

        }

        #endregion


        [Test]
        public async Task AServerOverSsh_IsTakenWithItsHostKey_AndNoOther()
        {

            // Without the host key: it is shown, and nothing is added.
            var shown = await Type("server", "add", Url);

            Assert.That(shown,                  Does.Contain($"shows the host key").And.Contain($"  {HostKey}"));
            Assert.That(shown,                  Does.Contain($"server add {Url}/ {HostKey}"));
            Assert.That(service.Config.Servers, Is.Empty);

            // Another one: refused.
            var other = await Type("server", "add", Url, "SHA256:" + new String('A', 43));

            Assert.That(other,                  Does.Contain("another host key than the one given"));
            Assert.That(service.Config.Servers, Is.Empty);

            Assert.That(await Type("server", "add", Url, "SHA256:nonsense"), Does.Contain("no fingerprint of a host key"));

            // The one it has.
            var added = await Type("server", "add", Url, HostKey);

            Assert.That(added,                                  Does.Contain("over the sync subsystem of its SSH"));
            Assert.That(service.Config.Servers.Single().Certificate, Is.EqualTo(HostKey));
            Assert.That(await Type("server", "list"),           Does.Contain($"host key {HostKey}"));

            // Kept, as it was said.
            await Close();
            await Open();

            Assert.That(service.Config.Servers.Single().ToSyncServer().HostKey, Is.EqualTo(HostKey));

        }

        [Test]
        public async Task TheFolders_AreSyncedOverSsh_WithTheLoginsKey()
        {

            await Type("server", "add", Url, HostKey);

            var key = NewKey();

            // The login is checked over SSH: the only server there is.
            var taken = await Type("account", TestServer.Login, "--key", key);

            Assert.That(taken, Does.Contain("takes 'alice'"));

            var local = Path.Combine(root, "here", "Docs");

            await server.WriteAsync("/home/from-the-server.txt", "came down over SSH");
            await Type("folder", "add", local);
            File.WriteAllText(Path.Combine(local, "from-here.txt"), "went up over SSH");

            var synced = await Type("sync");

            Assert.That(synced, Does.Contain("1 down").And.Contain("1 up"), synced);
            Assert.That(File.ReadAllText(Path.Combine(local, "from-the-server.txt")), Is.EqualTo("came down over SSH"));
            Assert.That(await server.ReadAsync("/home/from-here.txt"),                 Is.EqualTo("went up over SSH"));

            Assert.That(ssh.Sessions.Any(session => session.Kind == "sync" && session.Login == TestServer.Login), Is.True);
            Assert.That(await Type("server", "list"), Does.Contain($"* {Url}/"));

        }

        /// <summary>
        /// A server by its name - which Hermod's SSH client takes only with a
        /// DNS client, as it asks no resolver of the operating system. The name
        /// is known to a DNS server of this test's own alone.
        /// </summary>
        [Test]
        [CancelAfter(60_000)]
        public async Task AServerOverSsh_ByItsName_IsFoundOverDNS(CancellationToken CancellationToken)
        {

            var dns = new DNSServer(new AuthoritativeDNSRequestHandler(
                                        new InMemoryDNSZone().Add(new A(DomainName. Parse("mimir.example.test."),
                                                                        DNSQueryClasses.IN,
                                                                        TimeSpan.   FromMinutes(5),
                                                                        IPv4Address.Localhost))),
                                    new DNSServerOptions {
                                        UDPUnicastSocket    = new IPSocket(IPv4Address.Localhost, IPPort.Zero),
                                        EnableUDPMulticast  = false,
                                        EnableTCPUnicast    = false
                                    });

            try
            {

                await dns.Start();

                settings.DNS = new DNSClient(IPv4Address.Localhost,
                                             Port:           dns.ActiveUDPUnicastSocket!.Value.Port,
                                             QueryTimeout:   TimeSpan.FromSeconds(10),
                                             UseQueryCache:  false);

                await Close();
                await Open();

                var url = $"ssh://mimir.example.test:{ssh.Port}";

                // The host key asked for by the name.
                Assert.That(await Type("server", "add", url), Does.Contain("shows the host key").And.Contain($"  {HostKey}"));

                await Type("server", "add", url, HostKey);

                Assert.That(await Type("account", TestServer.Login, "--key", NewKey()), Does.Contain("takes 'alice'"));

                var local = Path.Combine(root, "here", "Docs");

                await server.WriteAsync("/home/by-name.txt", "found over DNS");
                await Type("folder", "add", local);

                var synced = await Type("sync");

                Assert.That(synced,                                            Does.Contain("1 down"), synced);
                Assert.That(File.ReadAllText(Path.Combine(local, "by-name.txt")), Is.EqualTo("found over DNS"));

            }
            finally
            {
                await dns.Stop();
            }

        }

        [Test]
        public async Task TheFolders_AreSyncedOverSsh_WithOneTimePasswords()
        {

            await Type("server", "add", Url, HostKey);

            var config = server.Replicator.Totp.Generate(TestServer.Login);

            Assert.That(await Type("account", TestServer.Login, "--totp", config.SharedSecret), Does.Contain("takes 'alice'"));

            var local = Path.Combine(root, "here", "Docs");

            await server.WriteAsync("/home/one-time.txt", "over SSH, with one-time passwords");
            await Type("folder", "add", local);

            Assert.That(await Type("sync"), Does.Contain("1 down"));
            Assert.That(File.ReadAllText(Path.Combine(local, "one-time.txt")), Is.EqualTo("over SSH, with one-time passwords"));
            Assert.That(ssh.Sessions.Single(session => session.Kind == "sync").Method, Is.EqualTo("keyboard-interactive"));

        }

        [Test]
        public async Task OverSsh_APassword_IsNeverTaken()
        {

            await Type("account", TestServer.Login, TestServer.Password);

            var added = await Type("server", "add", Url, HostKey);

            Assert.That(added, Does.Contain("never a password").And.Contain("--key"));

            var local = Path.Combine(root, "here", "Docs");

            await Type("folder", "add", local);

            var synced = await Type("sync");

            Assert.That(synced,                                  Does.Contain("never a password"), synced);
            Assert.That(ssh.Sessions.Any(),                      Is.False);
            Assert.That(await Type("server", "list"),            Does.Contain("down: over SSH, 'alice' signs in with its SSH key"));

        }

        [Test]
        public async Task AnotherKey_IsRefused_AsAWrongPasswordIs()
        {

            await Type("server", "add", Url, HostKey);

            var key = NewKey();

            Assert.That(server.Replicator.Keys.RemoveAll(TestServer.Login), Is.EqualTo(1));

            var refused = await Type("account", TestServer.Login, "--key", key);

            Assert.That(refused,                  Does.Contain("does not take 'alice'"));
            Assert.That(refused,                  Does.Contain("Nothing changed"));
            Assert.That(service.Config.Login,     Is.Null);

        }

    }

}
