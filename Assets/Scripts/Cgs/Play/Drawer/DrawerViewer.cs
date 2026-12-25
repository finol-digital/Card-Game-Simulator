/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using Cgs.CardGameView.Viewer;
using Cgs.Play.Multiplayer;
using FinolDigital.Cgs.Json.Unity;
using UnityEngine;

namespace Cgs.Play.Drawer
{
    public class DrawerViewer : StackViewer
    {
        public void AddCard(UnityCard card, int handIndex)
        {
            if (TryGetRow(handIndex, out _))
            {
                AddCard(card);
                return;
            }

            Debug.Log($"[DrawerViewer] Add {card.Id} to tab {handIndex}!");
            if (CgsNetManager.Instance.IsOnline && CgsNetManager.Instance.LocalPlayer != null)
                CgsNetManager.Instance.LocalPlayer.RequestHandEdit(handIndex, card.Id, -1, int.MaxValue);
            else
                PlayController.Instance.Drawer.AddLocalCard(card, handIndex);
        }
    }
}
