"""Checks for the isolated Unity Linux player data directory."""

from pathlib import Path


BUNDLED = frozenset(name + "@www.cardgamesimulator.com"
                    for name in ("Standard Playing Cards", "Mahjong", "Dominoes"))


def check_installed(config, role):
    # Unity on Linux stores each application under the company and product names.
    games = Path(config) / "unity3d" / "Finol Digital LLC" / "Card Game Simulator" / "games"
    installed = {item.parent.name for item in games.glob("*/cgs.json") if item.is_file()}
    if installed != BUNDLED:
        raise ValueError(f"{role} profile does not contain exactly the three bundled games")
