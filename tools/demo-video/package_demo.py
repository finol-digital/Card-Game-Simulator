"""Build a manual publication package only after reviewing the encoded timeline."""

import json
import re
import subprocess

from compose import MOVIE, ffmpeg, music, probe

TITLE = "Card Game Simulator Demo"
SUMMARY = ("Choose a card game, build a deck and play with friends at a shared virtual table. "
           "Create and share your own games, too.")


def description(version, info):
    return (f"{TITLE}\n\n{SUMMARY}\nPlay free at https://cgs.gg\n\nRecorded with CGS v{version}.\n\n"
            f"Music: {info['title']} by {info['author']}\n{info['source']}\n"
            f"{info['license']} {info['license_url']}\n"
            "Edited for duration, tempo, fades and loudness.\n\n"
            "Arcmage cards: art by Santiago Iborra, from WTactics and https://arcmage.org\n"
            "CC-BY-SA-4.0 https://creativecommons.org/licenses/by-sa/4.0/\n"
            "Arcmage logo: https://arcmage.org\n"
            "CC-BY-ND-4.0 https://creativecommons.org/licenses/by-nd/4.0/\n")


def images(root, frame, poster):
    ffmpeg(root, "-i", MOVIE, "-vf", f"select=eq(n\\,{frame}),scale=1280:720", "-frames:v", "1", "thumbnail.png")
    subprocess.run(["cwebp", "-quiet", "-q", "88", "thumbnail.png", "-o", poster], cwd=root,
                   check=True, timeout=45)
    ffmpeg(root, "-i", MOVIE, "-vf", "select=not(mod(n-15\\,90)),scale=384:216,tile=4x5:nb_frames=19",
           "-frames:v", "1", "contact-sheet.png")


def package(root, board, version, sha):
    if not re.fullmatch(r"\d+(?:\.\d+){1,3}", version, re.ASCII) or not re.fullmatch("[a-f0-9]{40}", sha):
        raise ValueError("Invalid recording provenance")
    info = music()
    poster = f"demo-poster-v{version}.webp"
    images(root, board["thumbnail"], poster)
    duration = float(probe(root / MOVIE)["format"]["duration"])
    metadata = {"title": TITLE, "description": SUMMARY, "youtube_id": "REPLACE_YOUTUBE_ID",
                "upload_date": "REPLACE_UPLOAD_DATE", "duration": f"PT{duration:g}S",
                "poster": "/assets/img/" + poster, "poster_width": 1280, "poster_height": 720}
    template = "".join(f"{key}: {json.dumps(value)}\n" for key, value in metadata.items())
    (root / "demo-video.yml").write_text(template)
    (root / "youtube-description.txt").write_text(description(version, info), encoding="utf-8")
    provenance = {"version": version, "sha": sha, "seconds": duration, "music": info,
                  "thumbnail_frame": board["thumbnail"], "shots": board["shots"]}
    (root / "provenance.json").write_text(json.dumps(provenance, indent=2))
