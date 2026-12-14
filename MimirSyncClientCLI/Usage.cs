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

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI
{

    /// <summary>
    /// What -h says, and the 80 columns everything the program says before
    /// its prompt is kept to.
    /// </summary>
    public static class Usage
    {

        #region Data

        /// <summary>
        /// How wide a line may be.
        /// </summary>
        public const Int32 Width       = 80;

        /// <summary>
        /// Where the explanation of a switch begins.
        /// </summary>
        public const Int32 TextColumn  = 22;

        private static readonly String[] synopsis = [
            "[--config <dir>]",
            "[--background | --once | --status | --stop]",
            "[--verbose | --quiet | --log-level <level>]", "[--version]"
        ];

        #endregion


        #region Lines()

        /// <summary>
        /// Everything -h prints, line by line.
        /// </summary>
        public static IEnumerable<String> Lines()
        {

            foreach (var line in WrapItems(synopsis, "Usage: MimirSyncClientCLI ", new String(' ', 26)))
                yield return line;

            yield return "";
            yield return "Keeps folders of this computer alike with folders on Mimir file servers:";
            yield return "what changes here goes there, what changes there comes here - to and from";
            yield return "whichever of the servers is up. Started at a terminal, it syncs and has a";
            yield return "prompt; 'autostart on' there has it start at every sign-in, in the";
            yield return "background.";
            yield return "";

            yield return "How it runs:";
            foreach (var line in Switch("(nothing)",               "sync, with a prompt to set it up and see how it does. A sync that runs in the " +
                                                                   "background for the same configuration is stopped, and started again on 'quit'")) yield return line;
            foreach (var line in Switch("--background",            "sync without a prompt, the log into config/logs/ - as the start at sign-in " +
                                                                   "runs it. Ends quietly where another sync runs already")) yield return line;
            foreach (var line in Switch("--once",                  "one pass over every folder, then end: 0 when all went well, 1 when not")) yield return line;
            foreach (var line in Switch("--status",                "how the sync that runs - or ran last - is doing, and end")) yield return line;
            foreach (var line in Switch("--stop",                  "ask the sync that runs to stop, and end")) yield return line;
            yield return "";

            yield return "Files:";
            foreach (var line in Switch("--config <dir>",          "the login, the servers and the folders (client.json), the password, the log " +
                                                                  $"(default: {Shorter(ClientSettings.DefaultFolder("config"))})")) yield return line;
            yield return "";

            yield return "The console:";
            foreach (var line in Switch("--verbose",               "show the log from debug up")) yield return line;
            foreach (var line in Switch("--quiet",                 "show warnings and errors only")) yield return line;
            foreach (var line in Switch("--log-level <level>",    $"one of {String.Join(", ", CLILogger.Levels)} (default: info); 'log' at the " +
                                                                   "prompt changes it while it runs")) yield return line;
            foreach (var line in Switch("--version",               "what this was built from, and nothing else")) yield return line;
            foreach (var line in Switch("-h, --help",              "this")) yield return line;
            yield return "";

            yield return "At the prompt, 'help' lists what can be typed - 'server add', 'account',";
            yield return "'folder add', 'status', 'autostart on' - and Tab completes it.";

        }

        #endregion

        #region Switch(Name, Text)

        /// <summary>
        /// One switch with its explanation: beside it where there is room, and
        /// on the lines below where there is none.
        /// </summary>
        public static IEnumerable<String> Switch(String Name, String Text)
        {

            var indent = new String(' ', TextColumn);
            var first  = $"  {Name}";

            if (first.Length + 2 <= TextColumn)
                return Wrap(Text, first.PadRight(TextColumn), indent);

            return [ first, .. Wrap(Text, indent, indent) ];

        }

        #endregion

        #region Wrap(Text, First, Rest) / WrapItems(Items, First, Rest)

        /// <summary>
        /// A text broken between its words into lines of at most <see cref="Width"/>
        /// columns, the first beginning with the one prefix and the rest with the other.
        /// </summary>
        public static IEnumerable<String> Wrap(String Text, String First, String Rest)

            => WrapItems(Text.Split(' ', StringSplitOptions.RemoveEmptyEntries), First, Rest);

        /// <summary>
        /// Items broken into lines of at most <see cref="Width"/> columns,
        /// never inside one - an item too long for a line has one to itself.
        /// </summary>
        public static IEnumerable<String> WrapItems(IEnumerable<String> Items, String First, String Rest)
        {

            var line   = First;
            var empty  = true;

            foreach (var item in Items)
            {

                if (!empty && line.Length + 1 + item.Length > Width)
                {
                    yield return line;
                    line   = Rest;
                    empty  = true;
                }

                line   += empty ? item : " " + item;
                empty   = false;

            }

            yield return line;

        }

        #endregion

        #region Say(Writer, Text)

        /// <summary>
        /// A sentence on the console, kept to 80 columns.
        /// </summary>
        public static void Say(TextWriter Writer, String Text)
        {
            foreach (var line in Wrap(Text, "", ""))
                Writer.WriteLine(line);
        }

        #endregion


        #region (private static) Shorter(Path)

        /// <summary>
        /// A default folder as -h shows it: relative to where the program was
        /// started from, where it is below that.
        /// </summary>
        private static String Shorter(String Path)
        {

            var relative = System.IO.Path.GetRelativePath(Environment.CurrentDirectory, Path);

            return relative.StartsWith("..") || System.IO.Path.IsPathRooted(relative)
                       ? Path
                       : relative;

        }

        #endregion

    }

}
