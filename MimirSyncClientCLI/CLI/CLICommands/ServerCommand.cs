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

using org.GraphDefined.Vanaheimr.CLI;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// The servers: one more, one less, or another one asked first.
    /// </summary>
    /// <remarks>
    /// One is enough: it names the others it replicates with, and they are
    /// learned. A server with a self-signed certificate is taken only with its
    /// SHA-256 - the one its banner shows - so that nobody else can pose as it;
    /// one over SSH only with the fingerprint of its host key.
    /// </remarks>
    public class ServerCommand(SyncClientCLI CLI) : ACLICommand<SyncClientCLI>(CLI),
                                                    ICLICommand
    {

        #region Data

        public const String CommandName = "server";

        private static readonly String[] subcommands = [ "list", "add", "remove", "first" ];

        #endregion

        #region Suggest(Arguments)

        public override IEnumerable<SuggestionResponse> Suggest(String[] Arguments)
        {

            if (Arguments.Length == 1)
                return SyncClientCLI.Is(CommandName, Arguments[0])
                           ? SyncClientCLI.CompleteNext   (CommandName, subcommands)
                           : SyncClientCLI.CompleteCommand(CommandName, Arguments[0]);

            if (!SyncClientCLI.Is(CommandName, Arguments[0]))
                return [];

            var what  = Arguments[1].ToLowerInvariant();
            var urls  = cli.Service.Config.Servers.Select(server => server.Url.ToString()).ToArray();

            if (Arguments.Length == 2)
                return what is "remove" or "first"
                           ? SyncClientCLI.CompleteNext($"{CommandName} {what}", urls)
                           : SyncClientCLI.CompleteWord(CommandName, Arguments[1], subcommands);

            if (Arguments.Length == 3 && what is "remove" or "first")
                return SyncClientCLI.CompleteWord($"{CommandName} {what}", Arguments[2], urls);

            return [];

        }

        #endregion

        #region Execute(Arguments, CancellationToken)

        public override async Task<String[]> Execute(String[]           Arguments,
                                                     CancellationToken  CancellationToken)
        {

            var service  = cli.Service;
            var what     = Arguments.Length > 1 ? Arguments[1].ToLowerInvariant() : "list";

            switch (what)
            {

                case "list" when Arguments.Length <= 2:
                {

                    var lines = service.Status().Servers.
                                        Select((server, index) => $"  {index + 1}. {(server.Current ? "*" : " ")} {server.Url}" +
                                                                  (server.Learned ? " (named by a server)" : "") +
                                                                  (service.Config.Servers.FirstOrDefault(entry => ClientConfig.SameServer(entry.Url, new Uri(server.Url)))?.Certificate is String pin
                                                                       ? server.Url.StartsWith("ssh:", StringComparison.Ordinal)
                                                                             ? $", host key {pin}"
                                                                             : $", certificate {pin}"
                                                                       : "") +
                                                                  (server.DownUntil is not null ? $" - down: {server.LastError}" : "")).
                                        ToList();

                    if (lines.Count == 0)
                        return [ "No server yet: 'server add <url>' gives one - the others it replicates with are learned from it." ];

                    return [ $"{lines.Count} server(s), asked in this order; * is the one that answered last:", .. lines ];

                }

                case "add" when Arguments.Length is 3 or 4:
                {

                    if (!ServerProbe.TryParseUrl(Arguments[2], out var url))
                        return [ $"'{Arguments[2]}' is no URL of a server: give the one the server's banner shows, e.g. https://files.example.org:8443/ - or ssh://files.example.org:8022 for its SSH." ];

                    if (url.Scheme == "ssh")
                        return await AddSshServerAsync(url, Arguments.Length == 4 ? Arguments[3] : null, CancellationToken);

                    var pin = Arguments.Length == 4
                                  ? Arguments[3].Replace(":", "").Trim().ToLowerInvariant()
                                  : null;

                    if (pin is not null && (pin.Length != 64 || !pin.All(Char.IsAsciiHexDigit)))
                        return [ $"'{Arguments[3]}' is no SHA-256: 64 hex digits, with or without colons, as the server's banner shows them." ];

                    var probe = await ServerProbe.ProbeAsync(url, TimeSpan.FromSeconds(10), CancellationToken);

                    var lines = new List<String>();

                    if (probe.Certificate is String shown && !probe.Trusted && pin is null)
                        return [
                            $"{url} shows a certificate this computer does not trust - self-signed, most likely - with the SHA-256",
                            $"  {shown}",
                             "Compare it with the one the server's banner shows. If they are alike:",
                            $"  server add {url} {shown}"
                        ];

                    if (probe.Certificate is String other && pin is not null && other != pin)
                        return [
                            $"{url} shows another certificate than the one given: its SHA-256 is",
                            $"  {other}",
                             "Nothing was added. A server that shows another certificate than its banner may not be the server."
                        ];

                    if (pin is not null && probe.Certificate is null && probe.Reached)
                        lines.Add("It answers without TLS, so the certificate given means nothing for it.");

                    if (!probe.Reached)
                        lines.Add($"{url} does not answer now ({probe.Error}) - added all the same; it is tried whenever the others are down.");

                    else if (probe.Status == 404)
                        lines.Add($"{url} answers, but not as a server for sync clients does - is it a Mimir server, at the URL its banner shows?");

                    if (url.Scheme == Uri.UriSchemeHttp)
                        lines.Add("Plain HTTP: the password and every file cross the network in the clear. Use https outside a test.");

                    var added = await service.AddServerAsync(new ServerEntry(url, pin));

                    lines.Insert(0, added
                                        ? $"{url} is a server of this client now."
                                        : $"{url} was a server already; it is kept with what was said of it now.");

                    if (service.Missing is String missing)
                        lines.Add($"Still missing: {missing}.");

                    return [ .. lines ];

                }

                case "remove" when Arguments.Length == 3:
                {

                    if (Find(Arguments[2]) is not ServerEntry server)
                        return [ $"There is no server '{Arguments[2]}'." ];

                    await service.RemoveServerAsync(server);

                    return [
                        $"{server.Url} is no server of this client any more.",
                        .. server.Learned
                               ? [ "It was named by a server, which names it again as long as it replicates with it." ]
                               : Array.Empty<String>()
                    ];

                }

                case "first" when Arguments.Length == 3:
                {

                    if (Find(Arguments[2]) is not ServerEntry server)
                        return [ $"There is no server '{Arguments[2]}'." ];

                    await service.PreferServerAsync(server);

                    return [ $"{server.Url} is asked first now; the others when it is down." ];

                }

                default:
                    return [ $"Usage: {Help()}" ];

            }

        }

        #endregion

        #region Help()

        public override String Help()

            => $"{CommandName} [list | add <url> [<certificate sha-256>] | add ssh://<host>:<port> [<host key SHA256:...>] | remove <url or number> | first <url or number>] - " +
                "the servers, asked in their order; one is enough, the others it replicates with are learned from it; over SSH, " +
                "the login signs in with its SSH key or one-time passwords";

        #endregion

        #region (private) AddSshServerAsync(Url, HostKey, CancellationToken)

        /// <summary>
        /// A server talked to over the sync subsystem of its SSH: taken only
        /// with the fingerprint of its host key - the one its banner shows.
        /// </summary>
        private async Task<String[]> AddSshServerAsync(Uri                Url,
                                                       String?            HostKey,
                                                       CancellationToken  CancellationToken)
        {

            var service  = cli.Service;
            String? pin  = null;

            if (HostKey is not null)
            {
                try
                {
                    pin = new SyncServer(Url, HostKey).HostKey;
                }
                catch (ArgumentException)
                {
                    return [ $"'{HostKey}' is no fingerprint of a host key: SHA256:... as the server's banner and ssh show it." ];
                }
            }

            var server        = new SyncServer(Url);
            var (shown, why)  = await SshSyncChannel.HostKeyOfAsync(server.Host, server.Port, TimeSpan.FromSeconds(10), CancellationToken, cli.Service.Settings.DNS);

            if (shown is not null && pin is null)
                return [
                    $"{Url} shows the host key",
                    $"  {shown}",
                     "Compare it with the one the server's banner shows. If they are alike:",
                    $"  server add {Url} {shown}"
                ];

            if (shown is not null && shown != pin)
                return [
                    $"{Url} shows another host key than the one given:",
                    $"  {shown}",
                     "Nothing was added. A server that shows another host key than its banner may not be the server."
                ];

            if (shown is null && pin is null)
                return [
                    $"{Url} does not answer now ({why}), so its host key cannot be shown.",
                    $"Nothing was added: 'server add {Url} <SHA256:...>' with the host key its banner shows takes it all the same."
                ];

            var lines = new List<String>();

            if (shown is null)
                lines.Add($"{Url} does not answer now ({why}) - added all the same; it is tried whenever the others are down.");

            if (service.Config.Login is String login && service.Config.KeyFile is null && !service.Config.Totp)
                lines.Add($"Over SSH, '{login}' signs in with its SSH key or one-time passwords, never a password: 'account {login} --key <file>' or 'account {login} --totp'. " +
                           "Until then this server is passed over.");

            var added = await service.AddServerAsync(new ServerEntry(Url, pin));

            lines.Insert(0, added
                                ? $"{Url} is a server of this client now, over the sync subsystem of its SSH."
                                : $"{Url} was a server already; it is kept with what was said of it now.");

            if (service.Missing is String missing)
                lines.Add($"Still missing: {missing}.");

            return [ .. lines ];

        }

        #endregion

        #region (private) Find(Typed)

        private ServerEntry? Find(String Typed)
        {

            var servers = cli.Service.Config.Servers;

            if (Int32.TryParse(Typed, out var number) && number >= 1 && number <= servers.Count)
                return servers[number - 1];

            return ServerProbe.TryParseUrl(Typed, out var url)
                       ? servers.FirstOrDefault(server => ClientConfig.SameServer(server.Url, url))
                       : null;

        }

        #endregion

    }

}
