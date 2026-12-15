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

using System.Net;

using org.GraphDefined.Vanaheimr.Illias;
using org.GraphDefined.Vanaheimr.Hermod;
using org.GraphDefined.Vanaheimr.Hermod.DNS;
using org.GraphDefined.Vanaheimr.Hermod.SSH;
using org.GraphDefined.Vanaheimr.Hermod.SSH.Client;
using org.GraphDefined.Vanaheimr.Hermod.WebSocket;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// The channel of the sync subsystem of a server's SSH, over Hermod's
    /// client: signed in with the login's SSH key or its one-time passwords,
    /// and only to the server whose host key was given.
    /// </summary>
    public sealed class SshSyncChannel : ISyncChannel
    {

        #region Data

        /// <summary>
        /// Hermod's SSH client asks no resolver of the operating system, and
        /// without a DNS client takes no host name but "localhost": the host
        /// names of the servers go to the DNS servers of the network
        /// configuration, with this client - one for all channels, for its
        /// cache - unless another one is given.
        /// </summary>
        private static readonly Lazy<DNSClient> dns = new (() => new DNSClient(), LazyThreadSafetyMode.ExecutionAndPublication);

        private readonly SshMessageClient      client;
        private readonly SshMessageConnection  connection;

        #endregion

        #region Constructor(s)

        private SshSyncChannel(SshMessageClient      Client,
                               SshMessageConnection  Connection)
        {
            this.client      = Client;
            this.connection  = Connection;
        }

        #endregion


        #region (static) Opener(Key, Totp, PingEvery = null, DNS = null)

        /// <summary>
        /// What opens the channels of the servers of a pool: with the key, or
        /// the one-time passwords of the secret - over SSH, a password is never
        /// taken, so that a pool of a login with a password passes SSH servers
        /// over and says why.
        /// </summary>
        /// <param name="Key">The login's SSH key, or null.</param>
        /// <param name="Totp">The secret of the login's one-time passwords, or null.</param>
        /// <param name="PingEvery">How often a channel is pinged; every 30 seconds by default.</param>
        /// <param name="DNS">Where the host names are asked for; null for the DNS servers of the network configuration.</param>
        public static SyncChannelOpener Opener(KeyFile?      Key,
                                               TOTPConfig?   Totp,
                                               TimeSpan?     PingEvery  = null,
                                               IDNSClient?   DNS        = null)

            => async (server, login, received, closed, cancellationToken) => {

                   if (Key is null && Totp is null)
                       throw new ServerFailedException(server,
                                                       $"over SSH, '{login}' signs in with its SSH key or one-time passwords, never a password - " +
                                                       $"'account {login} --key <file>' or 'account {login} --totp'");

                   if (server.HostKey is null)
                       throw new ServerFailedException(server, $"its host key is not known - 'server add {server.Url} <SHA256:...>' with the one its banner shows");

                   String? shown = null;

                   var messages = new SshMessageClient(new SshMessageClientOptions {
                                                           Host          = server.Host,
                                                           Port          = IPPort.Parse((UInt16) server.Port),
                                                           Ssh           = new SSHClientOptions {
                                                                               Username             = User_Id.Parse(login),
                                                                               DNSClient            = DNS ?? dns.Value,
                                                                               Credentials          = Key is not null ? [ Key.SshKey ] : [],
                                                                               KeyboardInteractive  = Totp is not null ? HermodTotpKeyboardInteractive.Answer(Totp) : null,
                                                                               VerifyHostKey        = blob => (shown = SshFingerprint.Sha256(blob)) == server.HostKey,
                                                                               KeepAliveInterval    = TimeSpan.FromSeconds(30)
                                                                           },
                                                           Subsystem     = ISyncChannel.Subsystem,
                                                           Subprotocols  = [ ISyncChannel.Subprotocol ],
                                                           PingEvery     = PingEvery ?? TimeSpan.FromSeconds(30)
                                                       });

                   messages.OnBinaryMessageReceived += (_, _, _, bytes, _) => received(bytes);
                   messages.OnConnectionClosed      += (_, _, _, close, _) => {
                                                           closed(close.Reason is { Length: > 0 } reason
                                                                      ? $"The SSH channel was closed: {reason}"
                                                                      : "The SSH channel was closed.");
                                                           return Task.CompletedTask;
                                                       };

                   try
                   {
                       return new SshSyncChannel(messages, await messages.ConnectAsync(cancellationToken).ConfigureAwait(false));
                   }
                   catch (Exception e)
                   {

                       await messages.DisposeAsync().ConfigureAwait(false);

                       if (shown is not null && shown != server.HostKey)
                           throw new ServerFailedException(server, $"it shows another host key than the one given: {shown} - it may not be the server", e);

                       if (e is SshAuthenticationException)
                           throw new MimirApiException(HttpStatusCode.Unauthorized, "Unauthorized", $"{server} does not take '{login}' with {(Key is not null ? $"the SSH key {Key.Fingerprint}" : "that one-time password")}.");

                       if (e is SshMessageRefusedException refused)
                           throw new ServerFailedException(server, $"its SSH has no sync for '{login}': {refused.Message}", e);

                       throw;

                   }

               };

        #endregion

        #region (static) HostKeyOfAsync(Host, Port, Timeout, CancellationToken, DNS = null)

        /// <summary>
        /// The SHA-256 fingerprint of the host key the SSH server shows - asked
        /// for and nothing more: no login goes to it. Null where it does not
        /// answer, with why.
        /// </summary>
        public static async Task<(String? HostKey, String? Error)> HostKeyOfAsync(String             Host,
                                                                                    Int32              Port,
                                                                                    TimeSpan           Timeout,
                                                                                    CancellationToken  CancellationToken,
                                                                                    IDNSClient?        DNS   = null)
        {

            String? shown = null;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken);
            timeout.CancelAfter(Timeout);

            try
            {
                await using var ssh = await SSHClient.Connect(Host,
                                                              IPPort.Parse((UInt16) Port),
                                                              new SSHClientOptions {
                                                                  Username       = User_Id.Parse("mimir-sync-probe"),
                                                                  DNSClient      = DNS ?? dns.Value,
                                                                  ConnectTimeout = Timeout,
                                                                  // Seen, and refused: nothing more goes to it.
                                                                  VerifyHostKey  = blob => {
                                                                                       shown = SshFingerprint.Sha256(blob);
                                                                                       return false;
                                                                                   }
                                                              },
                                                              timeout.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (shown is null)
            {
                return (null, e is OperationCanceledException ? "no answer in time" : e.InnerException?.Message ?? e.Message);
            }
            catch (Exception)
            {
                // Refused by the check above - as it was to be.
            }

            return (shown, null);

        }

        #endregion


        #region SendAsync(Message, CancellationToken)

        public async Task SendAsync(Byte[]             Message,
                                    CancellationToken  CancellationToken)
        {

            var status = await connection.SendBinaryMessage(Message, CancellationToken).ConfigureAwait(false);

            if (status != SentStatus.Success)
                throw new IOException($"The message was not sent: {status}.");

        }

        #endregion

        #region DisposeAsync()

        public ValueTask DisposeAsync()
            => client.DisposeAsync();

        #endregion

    }

}
