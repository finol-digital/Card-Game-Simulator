/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cgs.CardGameView.Multiplayer;
using Cgs.Play.Multiplayer;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Scripting.LifecycleManagement;

namespace Tests.PlayMode
{
    /// <summary>
    /// Makes whoever adds something that players share decide whether saved sessions need it. Add it to
    /// GameSessionCapture and GameSessionRestore and then to Saved, or to NotSaved with the reason.
    /// </summary>
    [NoAutoStaticsCleanup]
    public class GameSessionCoverageTests
    {
        private static readonly HashSet<string> Saved = new()
        {
            "CgsNetPlayable._containerNetworkVariable", "CgsNetPlayable._positionNetworkVariable",
            "CgsNetPlayable._rotationNetworkVariable", "CgsNetPlayable._siblingIndexNetworkVariable",
            "Die._maxNetworkVariable", "Die._valueNetworkVariable", "Die._colorNetworkVariable",
            "Board._idNetworkVariable", "Counter._valueNetworkVariable", "Counter._colorNetworkVariable",
            "CardModel._idNetworkVariable", "CardModel._isFacedownNetworkVariable",
            "CardModel._isCardSharedNetworkVariable",
            "CardStack._nameNetworkVariable", "CardStack._cardIds", "CardStack._isDeckSharedNetworkVariable",
            "CardStack._isTopFaceupNetworkVariable",
            "CgsNetPlayer._name", "CgsNetPlayer._points", "CgsNetPlayer._currentDeck", "CgsNetPlayer._isDeckShared",
            "CgsNetPlayer._currentHand", "CgsNetPlayer._seatIndex", "CgsNetPlayer._handCards", "CgsNetPlayer._handNames"
        };

        private static readonly Dictionary<string, string> NotSaved = new()
        {
            ["CgsNetPlayable._sizeNetworkVariable"] = "Cards and boards get their size from the game",
            ["CardModel._operationNetworkVariable"] = "Only matches a request with its answer",
            ["CardStack._actionText"] = "Shown for a moment",
            ["CardStack._actionTime"] = "Shown for a moment",
            ["CardZone._typeNetworkVariable"] = "Zones are from the game",
            ["CardZone._nameNetworkVariable"] = "Zones are from the game",
            ["CardZone._facePreferenceNetworkVariable"] = "Zones are from the game",
            ["CardZone._cardActionNetworkVariable"] = "Zones are from the game",
            ["CardZone._defaultCardRotationNetworkVariable"] = "Zones are from the game",
            ["CgsNetPlayer._cardStacks"] = "Only used while the decks of a new game are loaded",
            ["CgsNetPlayer._seenHandEdits"] = "Only matches hand changes with their answers",
            ["CgsNetPlayer._placeHolder"] = "Shown only while a card is moved"
        };

        private sealed class AddedLater : Die
        {
#pragma warning disable CS0169
            private NetworkVariable<int> _addedLater;
#pragma warning restore CS0169
        }

        private static IEnumerable<string> Undecided(IEnumerable<Type> types) => types.SelectMany(type => type.GetFields(
                BindingFlags.Instance | BindingFlags.DeclaredOnly | BindingFlags.NonPublic | BindingFlags.Public))
            .Where(field => typeof(NetworkVariableBase).IsAssignableFrom(field.FieldType))
            .Select(field => field.DeclaringType!.Name + "." + field.Name)
            .Where(name => !Saved.Contains(name) && !NotSaved.ContainsKey(name));

        [Test]
        public void EverythingThatPlayersShareIsSavedOrListedAsNotSaved()
        {
            var types = typeof(CgsNetPlayer).Assembly.GetTypes().Where(type =>
                typeof(CgsNetPlayable).IsAssignableFrom(type) || typeof(CgsNetPlayer).IsAssignableFrom(type)).ToList();
            CollectionAssert.IsEmpty(Undecided(types));
            CollectionAssert.AreEqual(new[] { "AddedLater._addedLater" }, Undecided(new[] { typeof(AddedLater) }));
        }
    }
}
