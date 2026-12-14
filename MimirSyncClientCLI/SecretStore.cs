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

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// The password of the login, kept so that a start at sign-in can sync
    /// without anybody to type it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// On Windows it is protected with DPAPI for the Windows user: the file is
    /// of no use to anybody else, nor on another computer. Elsewhere it is a
    /// file only its user may read or write (0600), as ~/.netrc and the keys
    /// in ~/.ssh are - whoever is root, or that user, can read it.
    /// </para>
    /// <para>
    /// It is the password the login signs in with in the browser too: Mimir
    /// has no passwords for a single device yet. Change it on the server, and
    /// 'account' here again.
    /// </para>
    /// </remarks>
    /// <param name="FilePath">The file.</param>
    public sealed class SecretStore(String FilePath)
    {

        #region Properties

        /// <summary>
        /// The file.
        /// </summary>
        public String   FilePath    { get; } = FilePath;

        /// <summary>
        /// How it is protected, in words.
        /// </summary>
        public static String Protection
            => OperatingSystem.IsWindows()
                   ? "protected with DPAPI for this Windows user"
                   : "readable by this user only (0600)";

        #endregion


        #region Read()

        /// <summary>
        /// The password; null where none is kept, or it cannot be read here -
        /// kept by another Windows user, or on another computer.
        /// </summary>
        public String? Read()
        {

            if (!File.Exists(FilePath))
                return null;

            var bytes = File.ReadAllBytes(FilePath);

            if (!OperatingSystem.IsWindows())
                return Encoding.UTF8.GetString(bytes);

            try
            {
                return Encoding.UTF8.GetString(Dpapi(bytes, Protect: false));
            }
            catch (CryptographicException)
            {
                return null;
            }

        }

        #endregion

        #region Write(Password)

        /// <summary>
        /// Keep the given password, instead of the one before.
        /// </summary>
        public void Write(String Password)
        {

            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

            var bytes      = Encoding.UTF8.GetBytes(Password);
            var temporary  = FilePath + ".tmp";

            if (OperatingSystem.IsWindows())
                File.WriteAllBytes(temporary, Dpapi(bytes, Protect: true));

            else
            {

                File.Delete(temporary);

                // Made readable for this user alone - not made, then narrowed.
                using var file = new FileStream(temporary, new FileStreamOptions {
                                                               Mode             = FileMode.CreateNew,
                                                               Access           = FileAccess.Write,
                                                               UnixCreateMode   = UnixFileMode.UserRead | UnixFileMode.UserWrite
                                                           });

                file.Write(bytes);

            }

            File.Move(temporary, FilePath, overwrite: true);

        }

        #endregion

        #region Delete()

        /// <summary>
        /// Keep no password any more; whether one was kept.
        /// </summary>
        public Boolean Delete()
        {

            if (!File.Exists(FilePath))
                return false;

            File.Delete(FilePath);

            return true;

        }

        #endregion


        #region (private static) Dpapi(Data, Protect)

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public Int32   Size;
            public IntPtr  Data;
        }

        private const Int32 CRYPTPROTECT_UI_FORBIDDEN = 0x1;

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern Boolean CryptProtectData(ref DataBlob  DataIn,
                                                       String?       Description,
                                                       IntPtr        Entropy,
                                                       IntPtr        Reserved,
                                                       IntPtr        Prompt,
                                                       Int32         Flags,
                                                       ref DataBlob  DataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern Boolean CryptUnprotectData(ref DataBlob  DataIn,
                                                         IntPtr        Description,
                                                         IntPtr        Entropy,
                                                         IntPtr        Reserved,
                                                         IntPtr        Prompt,
                                                         Int32         Flags,
                                                         ref DataBlob  DataOut);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr Memory);

        /// <summary>
        /// The data protected for this Windows user, or what was protected so
        /// read again.
        /// </summary>
        [SupportedOSPlatform("windows")]
        private static Byte[] Dpapi(Byte[]   Data,
                                    Boolean  Protect)
        {

            var pinned = GCHandle.Alloc(Data, GCHandleType.Pinned);

            try
            {

                var input   = new DataBlob { Size = Data.Length, Data = pinned.AddrOfPinnedObject() };
                var output  = new DataBlob();

                var done    = Protect
                                  ? CryptProtectData  (ref input, "MimirSyncClient", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output)
                                  : CryptUnprotectData(ref input, IntPtr.Zero,       IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output);

                if (!done)
                    throw new CryptographicException(Marshal.GetLastPInvokeError());

                try
                {

                    var result = new Byte[output.Size];

                    Marshal.Copy(output.Data, result, 0, output.Size);

                    return result;

                }
                finally
                {
                    LocalFree(output.Data);
                }

            }
            finally
            {
                pinned.Free();
            }

        }

        #endregion

    }

}
