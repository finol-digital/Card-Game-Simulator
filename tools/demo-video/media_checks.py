"""Check the encoded cut against the storyboard's motion windows and sound duration."""

import re
import subprocess

from compose import MOVIE, ffmpeg


def intervals(board):
    actions = {}
    for shot in board["captures"]:
        frame = 0
        windows = []
        for step in shot["steps"]:
            end = frame + step["frames"]
            if step["action"] in {"click", "double", "drag", "move"}:
                windows.append((frame, end - 5))
            frame = end
        actions[shot["id"]] = windows
    actions["shared"] = [(0, 40), (48, 94), (190, 230), (238, 284)]
    cursor = 0
    for shot in board["shots"]:
        for name, start, count in shot["clips"]:
            for left, right in actions[name]:
                a = cursor + max(0, left - start)
                b = cursor + min(count, right - start)
                if b - a >= 30:
                    yield a / 30, b / 30
            cursor += count


def check_motion(log, windows, duration):
    if "black_start:" in log:
        raise ValueError("Black footage in recording")
    start = None
    events = re.findall(r"freeze_(start|end):\s*([\d.]+)", log)
    for event, value in [*events, ("end", str(duration))]:
        if event == "start":
            start = float(value)
        elif start is not None:
            if any(min(float(value), end) - max(start, begin) >= 0.999 for begin, end in windows):
                raise ValueError(f"Frozen action starting at {start} s")
            start = None


def verify_cut(root, board):
    log = ffmpeg(root, "-i", MOVIE, "-an", "-vf",
                 "crop=1664:936:128:0,blackdetect=d=1:pix_th=0.04,freezedetect=n=-88dB:d=1", "-f", "null", "-")
    check_motion(log, list(intervals(board)), 55)
    pcm = subprocess.check_output(["ffmpeg", "-v", "error", "-i", root / MOVIE, "-vn", "-ar", "48000",
                                   "-ac", "2", "-f", "s16le", "-"], timeout=120)
    if abs(len(pcm) / (48000 * 4) - 55) > 1 / 30:
        raise ValueError("Decoded music does not cover the cut")
