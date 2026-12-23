"""Checks for the isolated Unity Linux player data directory."""

from pathlib import Path

# Games recorded from committed files, so that a capture never depends on another site.
GAMES = Path(__file__).resolve().parent / "games"
CUSTOM_GAME = "Arcmage@www.cardgamesimulator.com"
BUNDLED = frozenset(name + "@www.cardgamesimulator.com"
                    for name in ("Standard Playing Cards", "Mahjong", "Dominoes"))


def check_installed(config, role, game=""):
    # Unity on Linux stores each application under the company and product names.
    games = Path(config) / "unity3d" / "Finol Digital LLC" / "Card Game Simulator" / "games"
    installed = {item.parent.name for item in games.glob("*/cgs.json") if item.is_file()}
    expected = BUNDLED | {game} if game else BUNDLED
    if installed != expected:
        raise ValueError(f"{role} profile does not contain exactly these games: {', '.join(sorted(expected))}")
