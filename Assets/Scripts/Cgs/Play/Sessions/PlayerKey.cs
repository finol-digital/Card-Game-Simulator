/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Cgs.Play.Sessions
{
    /// <summary>
    /// What this installation tells a host so that the host recognizes this player when they come back. It differs for
    /// every table, so hosts cannot tell that the same player was at another one.
    /// </summary>
    public static class PlayerKey
    {
        private const string PlayerPrefsSecret = "PlayerSecret";
        private const int SecretBytes = 32;

        /// <returns>The key for this table, or an empty text if the table cannot recognize anyone.</returns>
        public static string For(string tableId) => string.IsNullOrEmpty(tableId) ? string.Empty : For(Secret, tableId);

        internal static string For(string secret, string tableId)
        {
            using var sha256 = SHA256.Create();
            var hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(secret + ":" + tableId));
            return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static string Secret
        {
            get
            {
                var secret = PlayerPrefs.GetString(PlayerPrefsSecret);
                if (!string.IsNullOrEmpty(secret))
                    return secret;

                var bytes = new byte[SecretBytes];
                using (var random = RandomNumberGenerator.Create())
                    random.GetBytes(bytes);
                secret = Convert.ToBase64String(bytes);
                PlayerPrefs.SetString(PlayerPrefsSecret, secret);
                // Without this, a crash would make this player unknown to the tables that they joined
                PlayerPrefs.Save();
                return secret;
            }
        }
    }
}
