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

using org.GraphDefined.Vanaheimr.Hermod.SSH;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI.Tests
{

    /// <summary>
    /// 'account &lt;login&gt; --key &lt;file&gt;': signing in with an SSH key the login
    /// has on the server, and keeping no password.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class KeyTests
    {

        #region Set-up

        private String          root      = null!;
        private TestServer      server    = null!;
        private ClientSettings  settings  = null!;
        private CLILogger       logger    = null!;
        private SyncService     service   = null!;
        private SyncClientCLI   cli       = null!;

        [SetUp]
        public async Task Start()
        {

            root      = Path.Combine(Path.GetTempPath(), "mimir-sync-cli-tests", Guid.NewGuid().ToString("N"));
            server    = await TestServer.Start("a", root);
            settings  = new ClientSettings { ConfigDirectory = Path.Combine(root, "config"), ConsoleLogLevel = null };
            logger    = new CLILogger(null, settings.LogDirectory);

            await Open();

            await Type("server", "add", server.Base.ToString());

        }

        /// <summary>
        /// The service of the configuration, as a start of the program makes it.
        /// </summary>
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
            await server.DisposeAsync();

            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);

        }

        private async Task<String> Type(params String[] Words)

            => String.Join("\n", await cli.Execute(Words, CancellationToken.None));

        /// <summary>
        /// A new ed25519 key in a file, as ssh-keygen writes it - and its public
        /// key line.
        /// </summary>
        private (String Path, String PublicKey) NewKey(String Name = "id_ed25519")
        {

            var key   = SshHostKey.GenerateEd25519();
            var path  = Path.Combine(root, "keys", Name);

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, OpenSshPrivateKey.Format(key, "alice@laptop"));

            var line  = $"ssh-ed25519 {Convert.ToBase64String(key.PublicKeyBlob)} alice@laptop";

            File.WriteAllText(path + ".pub", line);

            return (path, line);

        }

        private void Authorize(String PublicKey)
            => Assert.That(server.Replicator.Keys.TryAuthorize(TestServer.Login, PublicKey, out _, out var refused), Is.True, refused);

        #endregion


        [Test]
        public async Task AKey_TheLoginHas_SignsIn_AndNoPasswordIsKept()
        {

            var (path, publicKey) = NewKey();

            var refused = await Type("account", TestServer.Login, "--key", path);

            Assert.That(refused,                    Does.Contain("does not take 'alice' with the key SHA256:"));
            Assert.That(refused,                    Does.Contain("Nothing changed"));
            Assert.That(service.Config.Login,       Is.Null);

            Authorize(publicKey);

            var taken = await Type("account", TestServer.Login, "--key", path);

            Assert.That(taken,                      Does.Contain("takes 'alice'"));
            Assert.That(taken,                      Does.Contain("No password is kept here"));
            Assert.That(service.Secrets.Read(),     Is.Null);
            Assert.That(service.Config.KeyFile,     Is.EqualTo(Path.GetFullPath(path)));
            Assert.That(service.Key!.Fingerprint,   Does.StartWith("SHA256:"));

            var local = Path.Combine(root, "here", "Docs");

            await server.WriteAsync("/home/with-a-key.txt", "no password");
            await Type("folder", "add", local);

            Assert.That(await Type("sync"),                                         Does.Contain("1 down"));
            Assert.That(File.ReadAllText(Path.Combine(local, "with-a-key.txt")),   Is.EqualTo("no password"));
            Assert.That(await Type("status"),                                       Does.Contain($"Login:   alice, with the SSH key {service.Key.Fingerprint}"));
            Assert.That(await Type("account"),                                      Does.Contain($"signing in with the SSH key in {Path.GetFullPath(path)}"));

            // The next start of the program reads the key again.
            await Close();
            await Open();

            Assert.That(service.Missing,              Is.Null);
            Assert.That(await Type("sync"),           Does.Contain("Docs: nothing to do"));

            // A password again: the key is let go of.
            await Type("account", TestServer.Login, TestServer.Password);

            Assert.That(service.Config.KeyFile,       Is.Null);
            Assert.That(service.Key,                  Is.Null);

        }

        [Test]
        public async Task AKey_ThatIsGone_IsSaid()
        {

            var (path, publicKey) = NewKey();

            Authorize(publicKey);

            await Type("account", TestServer.Login, "--key", path);
            await Close();

            File.Delete(path);

            await Open();

            Assert.That(service.Missing,    Does.StartWith("the key of 'alice'"));
            Assert.That(service.Missing,    Does.Contain("cannot be read"));
            Assert.That(service.IsSyncing,  Is.False);

        }

        [Test]
        public async Task WhatIsNoPrivateKey_IsRefused_WithWhatToGiveInstead()
        {

            var (path, _) = NewKey();

            Assert.That(await Type("account", TestServer.Login, "--key", path + ".pub"),             Does.Contain("is a public key"));
            Assert.That(await Type("account", TestServer.Login, "--key", Path.Combine(root, "nope")), Does.Contain("There is no file"));

            File.WriteAllText(Path.Combine(root, "keys", "putty.ppk"), "PuTTY-User-Key-File-3: ssh-ed25519\n");

            Assert.That(await Type("account", TestServer.Login, "--key", Path.Combine(root, "keys", "putty.ppk")), Does.Contain("Export OpenSSH key"));
            Assert.That(service.Config.Login, Is.Null);

        }

        [Test]
        public async Task AnEncryptedKey_KeepsItsPassphrase_ProtectedLikeAPassword()
        {

            var path = Path.Combine(root, "keys", "id_encrypted");

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            if (!await Run("ssh-keygen", "-q", "-t", "ed25519", "-N", "a passphrase", "-C", "alice", "-f", path))
                Assert.Ignore("No ssh-keygen here.");

            Assert.That(KeyFile.NeedsPassphrase(path), Is.True);

            Authorize(File.ReadAllText(path + ".pub"));

            Assert.That(await Type("account", TestServer.Login, "--key", path, "wrong"), Does.Contain("could not be decrypted"));

            var taken = await Type("account", TestServer.Login, "--key", path, "a passphrase");

            Assert.That(taken,                     Does.Contain("takes 'alice'"));
            Assert.That(taken,                     Does.Contain("its passphrase is kept"));
            Assert.That(service.Secrets.Read(),    Is.EqualTo("a passphrase"));
            Assert.That(cli.Commands.OfType<AccountCommand>().Single().MayBeKept([ "account", "alice", "--key", path, "a passphrase" ]), Is.False);
            Assert.That(cli.Commands.OfType<AccountCommand>().Single().MayBeKept([ "account", "alice", "--key", path ]),                 Is.True);

            await Close();
            await Open();

            Assert.That(service.Missing, Does.StartWith("a folder"), "the key is read with the passphrase kept");

        }

        [Test]
        public async Task OneTimePasswords_OfTheSecretTheServerMade_SignIn()
        {

            Assert.That(await Type("account", TestServer.Login, "--totp", "short"),                        Does.Contain("no one-time password secret"));
            Assert.That(await Type("account", TestServer.Login, "--totp", "a-secret-nobody-made-0123456789"), Does.Contain("does not take 'alice' with one-time passwords"));
            Assert.That(service.Config.Login, Is.Null);

            var config = server.Replicator.Totp.Generate(TestServer.Login);
            var taken  = await Type("account", TestServer.Login, "--totp", config.SharedSecret);

            Assert.That(taken,                          Does.Contain("takes 'alice'"));
            Assert.That(taken,                          Does.Contain("No password is kept here"));
            Assert.That(taken,                          Does.Contain("in no history"));
            Assert.That(service.Config.Totp,            Is.True);
            Assert.That(service.Totp!.SharedSecret,     Is.EqualTo(config.SharedSecret));
            Assert.That(cli.Commands.OfType<AccountCommand>().Single().MayBeKept([ "account", "alice", "--totp", config.SharedSecret ]), Is.False);
            Assert.That(cli.Commands.OfType<AccountCommand>().Single().MayBeKept([ "account", "alice", "--totp" ]),                      Is.True);

            var local = Path.Combine(root, "here", "Docs");

            await server.WriteAsync("/home/one-time.txt", "made of a secret");
            await Type("folder", "add", local);

            Assert.That(await Type("sync"),                                       Does.Contain("1 down"));
            Assert.That(File.ReadAllText(Path.Combine(local, "one-time.txt")),   Is.EqualTo("made of a secret"));
            Assert.That(await Type("status"),                                     Does.Contain("Login:   alice, with one-time passwords"));
            Assert.That(await Type("account"),                                    Does.Contain("signing in with one-time passwords"));

            // The next start reads the secret again.
            await Close();
            await Open();

            Assert.That(service.Missing,         Is.Null);
            Assert.That(await Type("sync"),      Does.Contain("Docs: nothing to do"));

            // A new secret at the server: this one is refused.
            server.Replicator.Totp.Generate(TestServer.Login);

            Assert.That(await Type("sync"),      Does.Contain("Docs: Wrong login or one-time password."));

            // The JSON of the configuration is taken as well.
            var again = server.Replicator.Totp.Generate(TestServer.Login);

            Assert.That(await Type("account", TestServer.Login, "--totp", again.ToJSON().ToString(Newtonsoft.Json.Formatting.None)), Does.Contain("takes 'alice'"));

            // A password again: the secret is let go of.
            await Type("account", TestServer.Login, TestServer.Password);

            Assert.That(service.Config.Totp,     Is.False);
            Assert.That(service.Totp,            Is.Null);

        }

        private static async Task<Boolean> Run(String Program, params String[] Arguments)
        {
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo(Program) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
                foreach (var argument in Arguments)
                    start.ArgumentList.Add(argument);
                using var process = System.Diagnostics.Process.Start(start)!;
                process.StandardInput.Close();
                await process.WaitForExitAsync();
                return process.ExitCode == 0;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }

    }

}
