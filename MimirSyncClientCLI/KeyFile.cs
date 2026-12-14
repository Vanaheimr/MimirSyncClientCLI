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

using System.Diagnostics.CodeAnalysis;

using org.GraphDefined.Vanaheimr.Hermod.SSH;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// An SSH private key in a file, as ssh-keygen writes it - what the login
    /// signs in with in place of a password.
    /// </summary>
    public sealed class KeyFile : SyncKey
    {

        #region Data

        private readonly ISshHostKey key;

        #endregion

        #region Properties

        /// <summary>
        /// Where the key is.
        /// </summary>
        public String           Path           { get; }

        /// <summary>
        /// The comment of the key - often who made it where.
        /// </summary>
        public String           Comment        { get; }

        /// <inheritdoc/>
        public override Byte[]  PublicKeyBlob  { get; }

        /// <summary>
        /// The key, as Hermod's SSH client signs in with it.
        /// </summary>
        internal ISshHostKey    SshKey
            => key;

        #endregion

        #region Constructor(s)

        private KeyFile(String       Path,
                        ISshHostKey  Key,
                        String       Comment)
        {

            this.Path           = Path;
            this.key            = Key;
            this.Comment        = Comment;
            this.PublicKeyBlob  = Key.PublicKeyBlob;

        }

        #endregion


        #region (static) NeedsPassphrase(Path)

        /// <summary>
        /// Whether the key in the file is encrypted with a passphrase.
        /// </summary>
        public static Boolean NeedsPassphrase(String Path)
        {
            try
            {
                OpenSshPrivateKey.Parse(File.ReadAllText(Path));
                return false;
            }
            catch (SshAuthenticationException)
            {
                return true;
            }
            catch
            {
                return false;
            }
        }

        #endregion

        #region (static) TryLoad(Path, Passphrase, out Key, out Problem)

        /// <summary>
        /// The key in the given file - an OpenSSH private key, ed25519, ECDSA or
        /// RSA - or why it cannot be had.
        /// </summary>
        public static Boolean TryLoad(String                            Path,
                                      String?                           Passphrase,
                                      [NotNullWhen(true)]  out KeyFile? Key,
                                      [NotNullWhen(false)] out String?  Problem)
        {

            Key      = null;
            Problem  = null;

            String text;

            try
            {
                text = File.ReadAllText(Path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Problem = $"'{Path}' cannot be read: {e.Message}";
                return false;
            }

            if (text.StartsWith("PuTTY-User-Key-File", StringComparison.Ordinal))
            {
                Problem = $"'{Path}' is a PuTTY key: PuTTYgen saves it as an OpenSSH key with Conversions - Export OpenSSH key.";
                return false;
            }

            if (text.Contains("ssh-", StringComparison.Ordinal) && !text.Contains("PRIVATE KEY", StringComparison.Ordinal))
            {
                Problem = $"'{Path}' is a public key: the private key is needed here - the same file without .pub.";
                return false;
            }

            if (!text.Contains("BEGIN OPENSSH PRIVATE KEY", StringComparison.Ordinal))
            {
                Problem = $"'{Path}' is no OpenSSH private key: 'ssh-keygen -t ed25519' makes one, 'ssh-keygen -p -f <file>' turns an older one into one.";
                return false;
            }

            try
            {

                var loaded = OpenSshPrivateKey.Parse(text, Passphrase);

                Key = new KeyFile(System.IO.Path.GetFullPath(Path), loaded.Key, loaded.Comment);
                return true;

            }
            catch (SshAuthenticationException e)
            {
                Problem = Passphrase is null
                              ? $"'{Path}' is encrypted, and needs its passphrase."
                              : $"'{Path}' could not be decrypted: {e.Message}";
                return false;
            }
            catch (Exception e)
            {
                Problem = $"'{Path}' could not be read as a key: {e.Message}";
                return false;
            }

        }

        #endregion

        #region SignAsync(Data, CancellationToken)

        /// <inheritdoc/>
        public override Task<Byte[]> SignAsync(Byte[]             Data,
                                               CancellationToken  CancellationToken)

            // rsa-sha2-512 for an RSA key, which Mimir takes - never SHA-1.
            => Task.FromResult(key.Sign(key.AlgorithmNames[0], Data));

        #endregion

    }

}
