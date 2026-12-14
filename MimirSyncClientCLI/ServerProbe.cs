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

using System.Net.Security;
using System.Security.Cryptography;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// What a server said when it was asked whether it is there.
    /// </summary>
    /// <param name="Reached">Whether it answered at all.</param>
    /// <param name="Certificate">The SHA-256 of its TLS certificate, in hex; null over plain HTTP.</param>
    /// <param name="Trusted">Whether this computer trusts that certificate without a pin.</param>
    /// <param name="Status">The HTTP status it answered with.</param>
    /// <param name="Error">Why it did not answer.</param>
    public sealed record ProbeResult(Boolean  Reached,
                                     String?  Certificate,
                                     Boolean  Trusted,
                                     Int32?   Status,
                                     String?  Error);


    /// <summary>
    /// Whether a server is there, and which certificate it shows - before it
    /// is taken: a self-signed one is taken only with its SHA-256 given, the
    /// one the server's banner shows.
    /// </summary>
    public static class ServerProbe
    {

        #region ProbeAsync(Url, Timeout, CancellationToken)

        /// <summary>
        /// Ask the server for its servers - without a login, so that nothing
        /// but the question goes to a server that is not trusted yet.
        /// </summary>
        public static async Task<ProbeResult> ProbeAsync(Uri                Url,
                                                         TimeSpan           Timeout,
                                                         CancellationToken  CancellationToken)
        {

            String?  certificate  = null;
            var      trusted      = true;

            var handler = new SocketsHttpHandler {
                              ConnectTimeout     = Timeout,
                              AllowAutoRedirect  = false,
                              SslOptions         = new SslClientAuthenticationOptions {
                                                       RemoteCertificateValidationCallback = (_, shown, _, errors) => {
                                                           if (shown is not null)
                                                               certificate = Convert.ToHexStringLower(SHA256.HashData(shown.GetRawCertData()));
                                                           trusted = errors == SslPolicyErrors.None;
                                                           return true;
                                                       }
                                                   }
                          };

            using var client = new HttpClient(handler) { Timeout = Timeout };

            try
            {

                using var response = await client.GetAsync(new Uri(new SyncServer(Url).Url, "api/v1/sync/servers"), CancellationToken).ConfigureAwait(false);

                return new ProbeResult(true, certificate, trusted, (Int32) response.StatusCode, null);

            }
            catch (Exception e) when (e is HttpRequestException or IOException ||
                                      (e is OperationCanceledException && !CancellationToken.IsCancellationRequested))
            {
                return new ProbeResult(false, certificate, trusted, null, e is OperationCanceledException ? "no answer in time" : e.InnerException?.Message ?? e.Message);
            }

        }

        #endregion

        #region (static) TryParseUrl(Text, out Url)

        /// <summary>
        /// A server's URL from what was typed - https:// in front where nothing
        /// is; ssh://host:port for one that is talked to over SSH.
        /// </summary>
        public static Boolean TryParseUrl(String Text, out Uri Url)
        {

            Url = null!;

            var text = Text.Contains("://", StringComparison.Ordinal)
                           ? Text
                           : "https://" + Text;

            if (!Uri.TryCreate(text, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp && url.Scheme != "ssh"))
                return false;

            try
            {
                Url = new SyncServer(url).Url;
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }

        }

        #endregion

    }

}
