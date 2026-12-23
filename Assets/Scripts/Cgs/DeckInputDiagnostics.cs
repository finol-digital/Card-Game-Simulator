/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;

namespace Cgs
{
    public static class DeckInputDiagnostics
    {
        private const string Prefix = "[DeckInput]";

        public static void LogSnapshot(string stage)
        {
            var unsupported = InputSystem.GetUnsupportedDevices();
            Debug.Log($"{Prefix} {stage} Unity={Application.unityVersion} platform={Application.platform} " +
                      $"devices={InputSystem.devices.Count} gamepads={Gamepad.all.Count} " +
                      $"joysticks={Joystick.all.Count} unsupported={unsupported.Count}");
            foreach (var device in InputSystem.devices)
                LogDevice(device, "Detected");
            foreach (var description in unsupported)
                Debug.Log($"{Prefix} Unsupported {Describe(description)}");
        }

        internal static void LogDevice(InputDevice device, string change)
        {
            Debug.Log($"{Prefix} {change} id={device.deviceId} layout={device.layout} " +
                      $"type={device.GetType().Name} {Describe(device.description)}");
        }

        private static string Describe(InputDeviceDescription description)
        {
            return $"interface={description.interfaceName} class={description.deviceClass} " +
                   $"manufacturer={description.manufacturer} product={description.product} " +
                   $"capabilities={ControllerCapabilities(description.capabilities)}";
        }

        // Raw HID descriptors can be large and include serial numbers. Keep only numeric mapping hints.
        private static string ControllerCapabilities(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return "none";
            try
            {
                var source = JObject.Parse(json);
                var result = new JObject();
                foreach (var key in new[] { "vendorId", "productId", "usagePage", "usage", "inputReportSize" })
                {
                    if (source[key]?.Type == JTokenType.Integer)
                        result[key] = source[key];
                }
                return result.ToString(Formatting.None);
            }
            catch (JsonException)
            {
                return "unrecognized";
            }
        }
    }
}
