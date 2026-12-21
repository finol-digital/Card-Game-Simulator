"""Assemble the frame-accurate CGS edit and measure the encoded soundtrack."""

import json
import math
from pathlib import Path
import shutil
import subprocess

from record import verify_video

HERE = Path(__file__).resolve().parent
ASSETS = HERE.parents[1] / "Assets"
TRACK = HERE / "music/track.ogg"
MOVIE = "card-game-simulator-demo.mp4"
LICENSES = {"CC0-1.0": "https://creativecommons.org/publicdomain/zero/1.0/",
            "CC-BY-4.0": "https://creativecommons.org/licenses/by/4.0/"}
TARGET = "loudnorm=I=-14:TP=-1.5:LRA=11"


def ffmpeg(root, *args):
    result = subprocess.run(["ffmpeg", "-nostdin", "-hide_banner", "-nostats", *args],
                            cwd=root, capture_output=True, text=True, timeout=600)
    if result.returncode:
        raise RuntimeError(result.stderr[-2000:])
    return result.stderr


def probe(path):
    result = subprocess.check_output(["ffprobe", "-v", "error", "-show_format", "-show_streams",
                                      "-of", "json", path], timeout=90)
    return json.loads(result)


def validate_track(info, duration):
    license_id = info["license"]
    if license_id not in LICENSES or LICENSES[license_id] != info["license_url"]:
        raise ValueError("Unsupported music license")
    if info["attribution_required"] is not (license_id == "CC-BY-4.0"):
        raise ValueError("Incorrect attribution requirement")
    if not info["source"].startswith("https://") or not info["title"].strip() or not info["author"].strip():
        raise ValueError("Missing music provenance")
    if not 60 <= info["bpm"] <= 180 or not math.isfinite(duration) or duration < max(55, 55 * 120 / info["bpm"]):
        raise ValueError("Track too short or invalid tempo")


def music():
    info = json.loads(TRACK.with_name("music.json").read_text())
    validate_track(info, float(probe(TRACK)["format"]["duration"]))
    return info


def measure(root, source, filters):
    log = ffmpeg(root, "-i", source, "-vn", "-af", filters + ":print_format=json", "-f", "null", "-")
    return json.loads(log[log.rindex("{"):log.rindex("}") + 1])


def soundtrack(root, info):
    chain = (f"atempo={120 / info['bpm']},atrim=duration=55,asetpts=PTS-STARTPTS,"
             "afade=t=in:d=0.12,afade=t=out:st=53:d=2," + TARGET)
    values = measure(root, TRACK, chain)
    second = (f"{chain}:measured_I={values['input_i']}:measured_TP={values['input_tp']}"
              f":measured_LRA={values['input_lra']}:measured_thresh={values['input_thresh']}"
              f":offset={values['target_offset']}:linear=true")
    # Check the encoded samples too. A single AAC transient can clip even
    # when the integrated programme loudness and input peaks are in range.
    for coder in ("twoloop", "fast"):
        ffmpeg(root, "-y", "-i", TRACK, "-af", second, "-ar", "48000", "-ac", "2",
               "-c:a", "aac", "-aac_coder", coder, "-b:a", "192k", "music.m4a")
        if float(measure(root, "music.m4a", TARGET)["input_tp"]) <= -1:
            return
    raise ValueError("Encoded soundtrack exceeds -1 dBTP")


def validate_streams(streams, loudness, peak):
    video, = [s for s in streams if s["codec_type"] == "video"]
    audio, = [s for s in streams if s["codec_type"] == "audio"]
    if (video["codec_name"], video["width"], video["height"]) != ("h264", 1920, 1080):
        raise ValueError("Expected 1080p H.264 video")
    if video["profile"] != "High" or video["pix_fmt"] != "yuv420p" or video["r_frame_rate"] != "30/1":
        raise ValueError("Unexpected H.264 profile, pixel format or frame rate")
    if not math.isclose(float(video["duration"]), 55, abs_tol=1 / 30):
        raise ValueError("Unexpected video duration")
    if audio["codec_name"] != "aac" or audio["channels"] != 2 or not math.isclose(
            float(audio["duration"]), 55, abs_tol=1 / 30):
        raise ValueError("Expected stereo AAC covering the edit")
    if not math.isfinite(peak) or peak > -1:
        raise ValueError(f"Encoded true peak exceeds -1 dBTP or is invalid: {peak}")
    if not -15 <= loudness <= -13:
        raise ValueError(f"Encoded loudness outside target: {loudness}")


def caption(y, size=58, filename="caption.txt"):
    return (f"drawtext=fontfile=font.ttf:textfile={filename}:expansion=none:fontsize={size}:"
            f"fontcolor=white:x=(w-tw)/2:y={y}")


def clip(root, source, start, frames, index):
    shared = source == "shared"
    suffix = ".mp4" if shared else ".mkv"
    filters = f"trim=start_frame={start}:end_frame={start + frames},setpts=N/(30*TB),setsar=1"
    inputs = ["-i", source + suffix]
    if source == "home":
        inputs += ["-i", ASSETS / "Sprites and Textures/Logo.png"]
        filters += (",scale=1920:1080,drawbox=color=0x091327@0.86:t=fill[bg];[1:v]scale=1150:-1[logo];"
                    "[bg][logo]overlay=(W-w)/2:(H-h)/2-100," + caption(710, 78) + "," +
                    caption(865, 32, "version.txt") + ",fade=t=out:start_frame=78:nb_frames=12")
    elif shared:
        filters += "," + caption(900, 66)
    else:
        # Reserve space below the hand and drawer. Keep the entire app visible.
        filters += ",scale=1664:936,pad=1920:1080:128:0:color=0x101929," + caption(968)
    if index == 0:
        filters += ",fade=t=in:nb_frames=5"
    name = f"part-{index}.mp4"
    ffmpeg(root, *inputs, "-filter_complex", filters, "-an", "-frames:v", str(frames),
           "-r", "30", "-pix_fmt", "yuv420p", "-c:v", "libx264", "-profile:v", "high",
           "-preset", "veryfast", "-crf", "16", "-video_track_timescale", "90000", name)
    return "file " + name


def render(board, root, output, version):
    info = music()
    shutil.copyfile(ASSETS / "TextMesh Pro/Fonts/Exo_2/Exo2-Bold.ttf", root / "font.ttf")
    (root / "version.txt").write_text("CGS v" + version)
    soundtrack(root, info)
    parts = []
    timeline = []
    frame = 0
    for shot in board["shots"]:
        (root / "caption.txt").write_text(shot["caption"], encoding="utf-8")
        timeline.append({"id": shot["id"], "start": frame, "frames": shot["frames"], "caption": shot["caption"]})
        for source, start, count in shot["clips"]:
            parts.append(clip(root, source, start, count, len(parts)))
            frame += count
    (root / "parts.txt").write_text("\n".join(parts) + "\n")
    video = root / MOVIE
    ffmpeg(root, "-f", "concat", "-safe", "1", "-i", "parts.txt", "-i", "music.m4a",
           "-c", "copy", "-movflags", "+faststart", MOVIE)
    verify_video(video, frame)
    levels = measure(root, video, TARGET)
    loudness, peak = float(levels["input_i"]), float(levels["input_tp"])
    validate_streams(probe(video)["streams"], loudness, peak)
    (output / "diagnostics/timeline.json").write_text(json.dumps(timeline, indent=2))
    (output / "diagnostics/audio.json").write_text(json.dumps({"lufs": loudness, "true_peak_dbtp": peak}))
    video.replace(output / MOVIE)
