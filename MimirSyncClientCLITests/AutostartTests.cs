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

using System.Xml.Linq;

#endregion

namespace org.GraphDefined.Vanaheimr.Mimir.SyncClient.CLI.Tests
{

    /// <summary>
    /// The start at sign-in on each system - written into a home directory
    /// of the test's own, and a registry and processes that only say what
    /// would have been done. Nothing of this user's is touched.
    /// </summary>
    [TestFixture]
    public class AutostartTests
    {

        private String             root     = null!;
        private FakeAutostartHost  host     = null!;
        private String[]           command  = null!;

        [SetUp]
        public void MakeHome()
        {
            root     = Path.Combine(Path.GetTempPath(), "mimir-sync-cli-tests", Guid.NewGuid().ToString("N"));
            host     = new FakeAutostartHost(Path.Combine(root, "home"));
            command  = [ "/opt/mimir sync/MimirSyncClientCLI", "--background", "--config", "/home/al%ce/my config" ];
        }

        [TearDown]
        public void RemoveHome()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }


        [Test]
        public void Windows_IsAValueOfTheRunKey()
        {

            var autostart = new WindowsAutostart([ @"C:\Program Files\Mimir\MimirSyncClientCLI.exe", "--background", "--config", @"D:\Sync\config" ], host);

            Assert.That(autostart.IsOn, Is.False);

            autostart.TurnOn();

            Assert.That(autostart.IsOn, Is.True);
            Assert.That(host.RunValues[Configuration.AutostartName],
                        Is.EqualTo(@"""C:\Program Files\Mimir\MimirSyncClientCLI.exe"" --background --config D:\Sync\config"));

            Assert.That(autostart.StartNow(), Is.True);
            Assert.That(host.Started.Single(), Does.StartWith(@"C:\Program Files\Mimir\MimirSyncClientCLI.exe --background"));

            Assert.That(autostart.TurnOff().Single(), Does.Contain("not start at sign-in any more"));
            Assert.That(autostart.IsOn,               Is.False);
            Assert.That(autostart.TurnOff().Single(), Does.Contain("did not start"));

        }

        [Test]
        public void Linux_IsASystemdUserUnit()
        {

            var autostart = new SystemdAutostart(command, host);

            Assert.That(autostart.IsOn,       Is.False);
            Assert.That(autostart.StartNow(), Is.False, "nothing to start without the unit");

            var said = autostart.TurnOn();
            var unit = File.ReadAllText(autostart.UnitPath);

            Assert.Multiple(() => {
                Assert.That(said.Single(),       Does.Contain(".config/systemd/user/" + Configuration.SystemdUnitName).Or.Contain(@".config\systemd\user\" + Configuration.SystemdUnitName));
                Assert.That(unit,                Does.Contain(@"ExecStart=""/opt/mimir sync/MimirSyncClientCLI"" --background --config ""/home/al%%ce/my config"""));
                Assert.That(unit,                Does.Contain("Restart=on-failure"));
                Assert.That(unit,                Does.Contain("WantedBy=default.target"));
                Assert.That(host.Ran,            Is.EqualTo(new[] { "systemctl --user daemon-reload", $"systemctl --user enable {Configuration.SystemdUnitName}" }));
            });

            Assert.That(autostart.StartNow(), Is.True);
            Assert.That(host.Ran.Last(),      Is.EqualTo($"systemctl --user start {Configuration.SystemdUnitName}"));

            autostart.TurnOff();

            Assert.That(File.Exists(autostart.UnitPath), Is.False);
            Assert.That(host.Ran,                        Does.Contain($"systemctl --user disable {Configuration.SystemdUnitName}"));

        }

        [Test]
        public void Linux_WithoutUserSystemd_SaysSo()
        {

            host.ExitCode = 1;

            var said = new SystemdAutostart(command, host).TurnOn();

            Assert.That(said.Last(), Does.Contain("could not enable it"));

        }

        [Test]
        public void MacOS_IsALaunchdAgent()
        {

            var autostart = new LaunchdAutostart([ .. command, "<&>" ], host);

            autostart.TurnOn();

            var plist      = XDocument.Load(autostart.PlistPath);
            var arguments  = plist.Descendants("array").Single().Elements("string").Select(element => element.Value).ToArray();

            Assert.Multiple(() => {
                Assert.That(autostart.PlistPath,   Does.EndWith(Configuration.LaunchdLabel + ".plist"));
                Assert.That(arguments,             Is.EqualTo((String[]) [ .. command, "<&>" ]), "every word as it is, the XML escaped");
                Assert.That(plist.ToString(),      Does.Contain("RunAtLoad"));
                Assert.That(plist.ToString(),      Does.Contain("SuccessfulExit"));
                Assert.That(host.Ran.Single(),     Is.EqualTo($"launchctl load -w {autostart.PlistPath}"));
            });

            Assert.That(autostart.StartNow(), Is.True);
            Assert.That(host.Ran.Last(),      Is.EqualTo($"launchctl start {Configuration.LaunchdLabel}"));

            autostart.TurnOff();

            Assert.That(autostart.IsOn, Is.False);

        }

        [Test]
        public void TheCommand_IsThisProgram_InTheBackground_WithItsConfiguration()
        {

            var started = Autostart.CommandFor(Path.Combine(root, "config"));

            Assert.That(started[0],          Is.EqualTo(Environment.ProcessPath));
            Assert.That(started.Skip(started.Count - 3), Is.EqualTo(new[] { "--background", "--config", Path.Combine(root, "config") }));

        }

    }

}
