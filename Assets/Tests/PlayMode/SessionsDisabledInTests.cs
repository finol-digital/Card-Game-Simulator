/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */
using Cgs.Play.Sessions;
using NUnit.Framework;

namespace Tests.PlayMode
{
    /// <summary>
    /// Tests use the same data folder as the app in the Editor, so by default they neither save their tables there nor
    /// are asked to load one. Tests of sessions turn this back on for a folder that they set aside.
    /// </summary>
    [SetUpFixture]
    public class SessionsDisabledInTests
    {
        [OneTimeSetUp]
        public void DisableSessions()
        {
            GameSessionRecorder.IsDisabled = true;
        }

        [OneTimeTearDown]
        public void EnableSessions()
        {
            GameSessionRecorder.IsDisabled = false;
        }
    }
}
