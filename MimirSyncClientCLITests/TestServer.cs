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

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

using org.GraphDefined.Vanaheimr.Hermod;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI.Tests
{

    /// <summary>
    /// A real Mimir server in this process, with the replication of Phase 11
    /// that the feed of the sync clients is made of: its own directories, its
    /// own journal, a port the system picks, plain HTTP. The login alice is
    /// on it where it is seeded.
    /// </summary>
    internal sealed class TestServer : IAsyncDisposable
    {

        #region Data

        public const String Login     = "alice";
        public const String Password  = "alices-password";
        public const String Secret    = "a-secret-the-two-servers-share-0123456789";

        public required String             Name;
        public required String             Root;
        public required Accounts           Accounts;
        public required VirtualFileSystem  FileSystem;
        public required ReplicationLog     Log;
        public required Peers              Peers;
        public required Replicator         Replicator;
        public required MimirServer        Server;
        public          X509Certificate2?  Certificate;
        public          Boolean            Stopped;

        #endregion

        #region Properties

        public Uri Base
            => new ($"{(Certificate is not null ? "https" : "http")}://localhost:{Server.Port}/");

        /// <summary>
        /// The SHA-256 of its certificate, as MimirCLI's banner shows it.
        /// </summary>
        public String? Fingerprint
            => Certificate is not null
                   ? Convert.ToHexStringLower(SHA256.HashData(Certificate.RawData))
                   : null;

        public FileSystemView View
            => FileSystem.For(Accounts.Find(Login)!);

        #endregion


        #region (static) Start(Name, Base, Seed)

        public static async Task<TestServer> Start(String   Name,
                                                   String   Base,
                                                   Boolean  Seed        = true,
                                                   Boolean  SelfSigned  = false)
        {

            var certificate = SelfSigned ? CreateSelfSigned() : null;

            var root      = Path.Combine(Base, "servers", Name);
            var frontend  = Path.Combine(root, "frontend");

            Directory.CreateDirectory(frontend);
            File.WriteAllText(Path.Combine(frontend, "index.html"), "<!DOCTYPE html><title>{{ServerName}}</title>");

            var accounts  = new Accounts(null);

            if (Seed)
                accounts.Add(Login, Password, [ "family" ]);

            var mounts     = new MountTable(null);

            var fileSystem = new VirtualFileSystem(accounts,
                                                   mounts,
                                                   login => new LocalStorage(Path.Combine(root, "homes", login), CreateRoot: true),
                                                   mount => new LocalStorage(mount.Directory));

            var sshKeys    = new SshKeys(Path.Combine(root, "ssh"));
            var shares     = new Shares(null);
            var log        = new ReplicationLog(Path.Combine(root, "replication"));
            var peers      = new Peers(null);
            var replicator = new Replicator(fileSystem, sshKeys, shares, log, peers, Totp: new TotpSecrets(Path.Combine(root, "totp"))) {
                                 PollWait  = TimeSpan.FromSeconds(5),
                                 RetryMin  = TimeSpan.FromMilliseconds(200)
                             };

            var server     = await MimirServer.Start(new MimirServerOptions {
                                                         FileSystem         = fileSystem,
                                                         ListenAddress      = IPvXAddress.Localhost,
                                                         Port               = 0,
                                                         Shares             = shares,
                                                         Replication        = replicator,
                                                         FrontendDirectory  = frontend,
                                                         Certificate        = certificate
                                                     });

            await replicator.ScanAsync();

            return new TestServer {
                       Name        = Name,
                       Root        = root,
                       Accounts    = accounts,
                       FileSystem  = fileSystem,
                       Log         = log,
                       Peers       = peers,
                       Replicator  = replicator,
                       Server      = server,
                       Certificate = certificate
                   };

        }

        /// <summary>
        /// A self-signed certificate for localhost, as a fresh MimirCLI makes one.
        /// </summary>
        private static X509Certificate2 CreateSelfSigned()
        {

            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

            var request = new CertificateRequest("CN=localhost, O=Vanaheimr Mimir (self-signed)", key, HashAlgorithmName.SHA256);

            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([ new Oid("1.3.6.1.5.5.7.3.1") ], false));

            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName("localhost");
            names.AddIpAddress(System.Net.IPAddress.Loopback);
            names.AddIpAddress(System.Net.IPAddress.IPv6Loopback);
            request.CertificateExtensions.Add(names.Build());

            using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));

            // Through PKCS#12, so that Windows' TLS has a key it can use.
            return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), null);

        }

        #endregion

        #region (static) Pair(A, B) / SyncAllAsync(Servers)

        /// <summary>
        /// Two servers that replicate with each other.
        /// </summary>
        public static void Pair(TestServer A, TestServer B)
        {
            A.Peers.Add(B.Name, B.Base, Secret, null);
            B.Peers.Add(A.Name, A.Base, Secret, null);
        }

        /// <summary>
        /// The servers alike once more: each asks the others, twice round.
        /// </summary>
        public static async Task SyncAllAsync(params TestServer[] Servers)
        {

            var up = Servers.Where(server => !server.Stopped).ToArray();

            foreach (var server in up)
                await server.Replicator.SettleAsync();

            for (var round = 0; round < 2; round++)
                foreach (var server in up)
                    await server.Replicator.SyncAsync();

        }

        #endregion


        #region WriteAsync(Path, Text) / ReadAsync(Path)

        /// <summary>
        /// A file of alice's written on this server, its directories made.
        /// </summary>
        public async Task WriteAsync(String  Path,
                                     String  Text)
        {

            var view = View;

            for (var parent = VirtualPath.Parse(Path).Parent; parent.Depth > 1; parent = parent.Parent)
            {
                try
                {
                    await view.StatAsync(parent);
                    break;
                }
                catch (VirtualFileSystemException e) when (e.Error == VirtualFileSystemError.NotFound)
                {
                    await view.CreateDirectoryAsync(parent);
                }
            }

            await view.WriteAsync(VirtualPath.Parse(Path), new MemoryStream(Encoding.UTF8.GetBytes(Text)), Overwrite: true);
            await Replicator.SettleAsync();

        }

        /// <summary>
        /// A file of alice's as this server has it; null where it has none.
        /// </summary>
        public async Task<String?> ReadAsync(String Path)
        {
            try
            {
                await using var stream = await View.OpenReadAsync(VirtualPath.Parse(Path));
                return await new StreamReader(stream).ReadToEndAsync();
            }
            catch (VirtualFileSystemException e) when (e.Error == VirtualFileSystemError.NotFound)
            {
                return null;
            }
        }

        #endregion

        #region StopServerAsync()

        /// <summary>
        /// The server gone from the network; its journal stays, as a server
        /// that went down has it.
        /// </summary>
        public async Task StopServerAsync()
        {
            await Server.DisposeAsync();
            Stopped = true;
        }

        #endregion


        #region DisposeAsync()

        public async ValueTask DisposeAsync()
        {

            await Replicator.DisposeAsync();

            if (!Stopped)
                await Server.DisposeAsync();

            Log.Dispose();

        }

        #endregion

    }


    /// <summary>
    /// Instead of this user's registry, home directory and processes: what
    /// the start at sign-in would have done.
    /// </summary>
    internal sealed class FakeAutostartHost(String Home) : IAutostartHost
    {

        public Dictionary<String, String>  RunValues  { get; } = [];
        public List<String>                Ran        { get; } = [];
        public List<String>                Started    { get; } = [];
        public Int32                       ExitCode   { get; set; }

        public String Home { get; } = Home;

        public String? GetRunValue(String Name)
            => RunValues.GetValueOrDefault(Name);

        public void SetRunValue(String Name, String Value)
            => RunValues[Name] = Value;

        public void DeleteRunValue(String Name)
            => RunValues.Remove(Name);

        public (Int32 ExitCode, String Output) Run(String Program, params String[] Arguments)
        {
            Ran.Add($"{Program} {String.Join(" ", Arguments)}");
            return (ExitCode, ExitCode == 0 ? "" : "it failed");
        }

        public void Start(String Program, IReadOnlyList<String> Arguments)
            => Started.Add($"{Program} {String.Join(" ", Arguments)}");

    }


    /// <summary>
    /// What the tests have alike.
    /// </summary>
    internal static class Wait
    {

        /// <summary>
        /// Until the condition holds - or the test fails after 20 seconds.
        /// </summary>
        public static Task Until(Func<Boolean> Condition)
            => Until(() => Task.FromResult(Condition()));

        public static async Task Until(Func<Task<Boolean>> Condition)
        {

            var until = DateTime.UtcNow.AddSeconds(20);

            while (!await Condition())
            {

                if (DateTime.UtcNow > until)
                    Assert.Fail("It did not happen in time.");

                await Task.Delay(100);

            }

        }

    }

}
