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
    /// A server with a self-signed certificate - as a fresh MimirCLI has one -
    /// over HTTPS: taken only with the SHA-256 of its certificate, and then
    /// synced with like any other.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class TlsTests
    {

        private String          root      = null!;
        private TestServer      server    = null!;
        private CLILogger       logger    = null!;
        private SyncService     service   = null!;
        private SyncClientCLI   cli       = null!;

        [SetUp]
        public async Task Start()
        {

            root      = Path.Combine(Path.GetTempPath(), "mimir-sync-cli-tests", Guid.NewGuid().ToString("N"));
            server    = await TestServer.Start("tls", root, SelfSigned: true);

            var settings = new ClientSettings { ConfigDirectory = Path.Combine(root, "config"), ConsoleLogLevel = null };

            logger    = new CLILogger(null, settings.LogDirectory);
            service   = new SyncService(settings, ClientConfig.Load(settings.ClientFilePath), new SecretStore(settings.PasswordFilePath), logger);
            cli       = new SyncClientCLI(service, Autostart.For(settings, new FakeAutostartHost(Path.Combine(root, "home")), [ "MimirSyncClientCLI" ]));

            await service.StartAsync(Watch: false);

        }

        [TearDown]
        public async Task Stop()
        {

            cli.Dispose();
            await service.DisposeAsync();
            logger.Dispose();
            await server.DisposeAsync();

            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);

        }

        private async Task<String> Type(params String[] Words)

            => String.Join("\n", await cli.Execute(Words, CancellationToken.None));


        [Test]
        public async Task ASelfSignedServer_IsTakenOnlyWithItsSha256()
        {

            var url      = server.Base.ToString();
            var refused  = await Type("server", "add", url);

            Assert.That(refused,                   Does.Contain("does not trust"));
            Assert.That(refused,                   Does.Contain(server.Fingerprint));
            Assert.That(refused,                   Does.Contain($"server add {url} {server.Fingerprint}"));
            Assert.That(service.Config.Servers,    Is.Empty);

            var wrong = await Type("server", "add", url, new String('0', 64));

            Assert.That(wrong,                     Does.Contain("another certificate than the one given"));
            Assert.That(service.Config.Servers,    Is.Empty);

            // With colons, as some banners write it.
            var pinned = String.Join(":", server.Fingerprint!.Chunk(2).Select(pair => new String(pair)).ToArray()).ToUpperInvariant();

            Assert.That(await Type("server", "add", url, pinned),       Does.Contain("is a server of this client now").And.Not.Contain("Plain HTTP"));
            Assert.That(service.Config.Servers.Single().Certificate,    Is.EqualTo(server.Fingerprint));

            Assert.That(await Type("account", TestServer.Login, TestServer.Password), Does.Contain("takes 'alice'"));

            var local = Path.Combine(root, "here", "Docs");

            await server.WriteAsync("/home/over-tls.txt", "safe");
            await Type("folder", "add", local);

            Assert.That(await Type("sync"),                                        Does.Contain("1 down"));
            Assert.That(File.ReadAllText(Path.Combine(local, "over-tls.txt")),    Is.EqualTo("safe"));

        }

    }

}
