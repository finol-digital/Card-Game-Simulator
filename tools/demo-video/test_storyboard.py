"""Test edit timing and the restricted action vocabulary without starting Unity."""

import json
from pathlib import Path
import tempfile
import unittest

from profiles import CUSTOM_GAME, GAMES
from record import ReplicationDrift, alignment
from storyboard import SOURCE, gesture, load


class StoryboardTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.path = self.root / "board.json"
        self.board = json.loads(SOURCE.read_text())

    def read_edit(self):
        self.path.write_text(json.dumps(self.board))
        return load(self.path)

    def test_caption_edits_need_no_player_rebuild(self):
        self.board["shots"][0]["caption"] = "It's your turn."
        board = self.read_edit()
        self.assertEqual(board["shots"][0]["caption"], "It's your turn.")
        self.assertEqual(sum(shot["frames"] for shot in board["shots"]), 1650)

    def test_invalid_gestures_and_external_actions(self):
        for action, target, frames, expected in [
            ("click", "Share", 22, "tools"), ("click", "CreateNew", 26, "tools"),
            ("click", "Delete", 25, "tools"), ("click", "EditDeck", 2, "loader"),
            ("move", "Share", 18, "unknown"), ("run", "query", 31, "focused")
        ]:
            with self.subTest(target=target), self.assertRaises(ValueError):
                gesture([action, target, frames, expected])

    def test_only_the_saved_custom_game(self):
        games = {item["id"]: item["game"] for item in load()["captures"]}
        self.assertEqual({key for key, game in games.items() if game}, {"games", "explore", "create"})
        self.assertEqual([item["id"] for item in load()["captures"] if item["browse"]], ["games"])
        for game in ("Arcmage@example.com", "../music"):
            self.board["captures"][3]["game"] = game
            with self.assertRaisesRegex(ValueError, "game"):
                self.read_edit()

    def test_browsing_needs_a_game(self):
        self.board["captures"][3].update(game="", browse=True)
        with self.assertRaisesRegex(ValueError, "Browsing"):
            self.read_edit()

    def test_saved_game_is_complete_and_offline(self):
        root = GAMES / CUSTOM_GAME
        rules = json.loads((root / "cgs.json").read_text(encoding="utf-8"))
        self.assertEqual(rules["autoUpdate"], -1)
        self.assertFalse({"allCardsUrl", "allSetsUrl", "allDecksUrl", "cardImageUrl"} & rules.keys())
        cards = json.loads((root / "AllCards.json").read_text(encoding="utf-8"))
        images = {f"{card['serie']['id']}/{card['guid']}.jpg" for card in cards}
        self.assertEqual(images, {path.relative_to(root / "sets").as_posix() for path in root.glob("sets/*/*")})
        # The package credits one artist.
        self.assertEqual({card["artist"] for card in cards}, {"Santiago Iborra"})

    def test_bad_thumbnail(self):
        self.board["thumbnail"] = 1650
        with self.assertRaisesRegex(ValueError, "thumbnail"):
            self.read_edit()

    def test_missing_clip_and_overrun(self):
        for clip in (["unlisted", 0, 75], ["shared", 300, 75], ["shared", -1, 75]):
            self.board["shots"][0]["clips"][0] = clip
            with self.assertRaises(ValueError):
                self.read_edit()

    def test_host_response_must_fit_same_trim(self):
        for role, frame in (("host", 102), ("guest", 100)):
            (self.root / f"{role}.drop").write_text(f"4\ntwo\n{frame}")
            (self.root / f"{role}.flip").write_text(str(frame + 90))
        (self.root / "response").write_text("jack")
        (self.root / "host.response").write_text("5\njack\n290")
        response = self.root / "guest.response"
        response.write_text("5\njack\n293")
        self.assertEqual(alignment(self.root, exchange=True), (0, 0))
        response.write_text("5\njack\n305")
        with self.assertRaises(ReplicationDrift):
            alignment(self.root, exchange=True)
        response.write_text("6\njack\n293")
        with self.assertRaisesRegex(ValueError, "identity"):
            alignment(self.root, exchange=True)
