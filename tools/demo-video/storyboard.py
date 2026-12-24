"""Validate the edit and the limited set of UI gestures before launching Unity."""

import json
from pathlib import Path

from profiles import CUSTOM_GAME, GAMES

SOURCE = Path(__file__).with_name("storyboard.json")
SEGMENTS = ("games", "table", "decks", "explore", "create", "home")
SHOTS = ("hook", "games", "table", "friends", "decks", "create", "end")
CLICK = {"SelectPrevious", "StartGame", "Confirm", "ViewMore", "EditDeck", "Hide",
         "query", "result", "ShowDeckSaveMenu", "AttemptSaveAndHide", "ExploreCards",
         "ShowGamesManagementMenu", "name"}
TARGETS = {
    "click": CLICK,
    "move": CLICK | {"CreateNew", "Share", "hand"},
    "long": {"result", "second"},
    "double": {"result", "second"},
    "drag": {"hand"},
    "key": {"Enter"},
    "type": {"2 of", "Deuces"},
    "hold": {"menu", "table", "deck", "cards", "tools"},
}
RESULTS = {"menu", "mahjong", "dominoes", "arcmage", "dealer", "dealt", "hand", "played",
           "loader", "results", "focused", "typed", "twos", "added", "two", "save",
           "naming", "named", "saved", "selected", "tools"}


def gesture(step):
    action, target, frames, expect = step
    if target not in TARGETS.get(action, set()) or expect not in RESULTS:
        raise ValueError(f"Unsupported gesture or expectation: {step}")
    if type(frames) is not int or not 15 <= frames <= 300:
        raise ValueError(f"Invalid gesture duration: {step}")
    return {"action": action, "target": target, "frames": frames, "expect": expect}


def segment(item):
    steps = [gesture(step) for step in item["steps"]]
    count = sum(step["frames"] for step in steps)
    if not 1 <= count <= 900:
        raise ValueError("Invalid capture length")
    game = item.get("game", "")
    if game and (game != CUSTOM_GAME or not (GAMES / game / "cgs.json").is_file()):
        raise ValueError(f"Unsupported or missing game: {game}")
    browse = item.get("browse", False)
    if type(browse) is not bool or browse and not game:
        raise ValueError("Browsing needs an added game")
    return {"id": item["id"], "game": game, "browse": browse, "steps": steps, "frames": count}


def check_shot(shot, lengths):
    caption = shot["caption"]
    if not isinstance(caption, str) or not caption.strip() or len(caption) > 60 or not caption.isprintable():
        raise ValueError("Invalid caption")
    frames = 0
    for source, start, count in shot["clips"]:
        if type(start) is not int or type(count) is not int or start < 0 or count < 1:
            raise ValueError("Invalid edit interval")
        if source not in lengths or start + count > lengths[source]:
            raise ValueError(f"Clip outside capture: {source}")
        frames += count
    if not frames or frames != shot["frames"]:
        raise ValueError("Shot length mismatch")
    return frames


def load(path=SOURCE):
    data = json.loads(path.read_text(encoding="utf-8"))
    if data["schema"] != 1 or data["fps"] != 30:
        raise ValueError("Unsupported storyboard version or frame rate")
    captures = [segment(item) for item in data["captures"]]
    if tuple(item["id"] for item in captures) != SEGMENTS:
        raise ValueError("Unknown, missing or duplicate capture")
    if tuple(shot["id"] for shot in data["shots"]) != SHOTS:
        raise ValueError("Invalid shot order")
    lengths = {item["id"]: item["frames"] for item in captures}
    lengths["shared"] = 330
    total = sum(check_shot(shot, lengths) for shot in data["shots"])
    if total != 1650 or type(data["thumbnail"]) is not int or not 0 <= data["thumbnail"] < total:
        raise ValueError("Expected a 55-second edit and a thumbnail within it")
    data["captures"] = captures
    return data
