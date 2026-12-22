/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Collections.Generic;
using System.Reflection;
using Cgs;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;

namespace Tests.PlayMode
{
    public class DeckInputDiagnosticsTests
    {
        [Test]
        public void LayoutMigrationWaitsForStableUnboundControllerAndOffersOnce()
        {
            var samples = new Queue<bool?>(new bool?[] { null, false, false, false });
            var migration = new DeckLayoutMigration(() => samples.Dequeue());
            Assert.IsFalse(migration.ShouldOffer(0, 0));
            Assert.IsFalse(migration.ShouldOffer(1, 1));
            Assert.IsFalse(migration.ShouldOffer(1, 5));
            Assert.IsFalse(migration.ShouldOffer(1, 6));
            Assert.IsFalse(migration.ShouldOffer(1, 8));
            Assert.IsFalse(migration.ShouldOffer(0, 9));
            Assert.IsFalse(migration.ShouldOffer(2, 10));
            Assert.IsFalse(migration.ShouldOffer(2, 15));
            Assert.IsFalse(migration.ShouldOffer(2, 16));
            Assert.IsTrue(migration.ShouldOffer(2, 17));
            Assert.IsFalse(migration.ShouldOffer(2, 30));
            Assert.IsEmpty(samples);
        }

        [Test]
        public void LayoutMigrationLeavesMappedControlsAloneEvenWhenInitiallyUnbound()
        {
            var samples = new Queue<bool?>(new bool?[] { false, true });
            var migration = new DeckLayoutMigration(() => samples.Dequeue());
            Assert.IsFalse(migration.ShouldOffer(1, 0));
            Assert.IsFalse(migration.ShouldOffer(1, 5));
            Assert.IsFalse(migration.ShouldOffer(1, 7));
            Assert.IsFalse(migration.ShouldOffer(1, 30));
            Assert.IsEmpty(samples);
        }

        [Test]
        public void DeckLogsOneInitialSnapshotAndTracksNonGamepadConnections()
        {
            ResetInputState();
            var messages = new List<string>();
            void Capture(string message, string trace, LogType type)
            {
                if (message.StartsWith("[DeckInput]", System.StringComparison.Ordinal))
                    messages.Add(message);
            }

            Application.logMessageReceived += Capture;
            Joystick joystick = null;
            try
            {
                joystick = InputSystem.AddDevice<Joystick>();
                Assert.IsEmpty(messages);
                ActiveInputDevice.EnableSteamDeck();
                ActiveInputDevice.EnableSteamDeck();
                Assert.AreEqual(1, messages.FindAll(line => line.Contains("Deck detected")).Count);
                StringAssert.Contains($"gamepads={Gamepad.all.Count} joysticks={Joystick.all.Count} unsupported=",
                    messages[0]);
                Assert.IsTrue(messages.Exists(line => line.Contains($"Detected id={joystick.deviceId} layout=Joystick")));
                InputSystem.RemoveDevice(joystick);
                Assert.IsTrue(messages.Exists(line => line.Contains($"Removed id={joystick.deviceId}")));

                joystick = InputSystem.AddDevice<Joystick>();
                Assert.IsTrue(messages.Exists(line => line.Contains($"Added id={joystick.deviceId} layout=Joystick")));
            }
            finally
            {
                Application.logMessageReceived -= Capture;
                if (joystick != null && joystick.added)
                    InputSystem.RemoveDevice(joystick);
                ResetInputState();
            }
        }

        private static void ResetInputState()
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            typeof(ActiveInputDevice).GetMethod("Reset", flags).Invoke(null, null);
            typeof(ActiveInputDevice).GetMethod("Initialize", flags).Invoke(null, null);
        }

        [TestCase("{\"vendorId\":10462,\"serialNumber\":\"private\"}", "{\"vendorId\":10462}")]
        [TestCase("invalid", "unrecognized")]
        public void DescriptionsLimitCapabilitiesAndOmitSerialNumbers(string capabilities, string expected)
        {
            var description = new InputDeviceDescription
            {
                interfaceName = "HID", product = "Controller", serial = "private", capabilities = capabilities
            };
            var method = typeof(DeckInputDiagnostics).GetMethod("Describe", BindingFlags.Static | BindingFlags.NonPublic);
            var text = (string)method.Invoke(null, new object[] { description });
            StringAssert.Contains("interface=HID", text);
            StringAssert.Contains("product=Controller capabilities=" + expected, text);
            StringAssert.DoesNotContain("private", text);
        }
    }
}
