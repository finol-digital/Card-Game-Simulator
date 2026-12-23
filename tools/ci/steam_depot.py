"""Stage the Steam Input pair from a verified player, outside any signed app."""
from pathlib import Path
import shutil


def stage_steam_input(depot: Path):
    if depot.name == 'StandaloneOSX':
        data = depot / 'Card Game Simulator.app' / 'Contents' / 'Resources' / 'Data'
    elif depot.name in ('StandaloneLinux64', 'StandaloneWindows', 'StandaloneWindows64'):
        data, = depot.glob('*_Data')
    else:
        raise ValueError(f'Unexpected Steam depot: {depot.name}')

    source = data / 'StreamingAssets' / 'SteamInput'
    files = [source / name for name in ('actions.vdf', 'deck.vdf')]
    for file in files:
        if not file.is_file() or not file.stat().st_size or not file.resolve().is_relative_to(depot.resolve()):
            raise ValueError(f'Invalid Steam Input asset: {file}')

    destination = depot / 'SteamInput'
    destination.mkdir()
    for file in files:
        shutil.copyfile(file, destination / file.name)
    print(f'Staged Steam Input configuration in {destination}')
