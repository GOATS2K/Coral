#!/usr/bin/env python3
"""Makes test DJ mixes from a music folder, each with a truth file, for `coral mix-test`.

    python3 -I src/tools/mix-test/make-mixes.py <music folder> <out folder> [--count 10] [--live 2] [--seed 1]
        [--keylock rubberband|atempo]

Each mix is an MP3 (320 kb/s) of 45 to 60 minutes and a JSON file with every tune's path, start and end in the mix,
offset in the tune, tempo, key lock, and whether it counts as owned. Per mix:
- 12 to 20 tunes. Tempos from -6 % to +6 % (live mixes: +-10 %). Half with key lock (ffmpeg's rubberband filter
  when ffmpeg has it, else atempo; --keylock picks one), half with the pitch that goes with the tempo (asetrate).
- Blends of 8 to 32 s. The incoming tune has its bass cut during the blend.
- Some tunes are cut short (50 to 80 s). 3 tunes are marked not owned: mix-test leaves them out of the search.
- The seed makes the same mixes again.
Needs ffmpeg and ffprobe.
"""
import argparse
import json
import os
import random
import subprocess
import sys
import tempfile

RATE = 44100
AUDIO = (".flac", ".mp3", ".m4a", ".ogg", ".opus", ".wav")


def duration(path):
    out = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", path],
                         capture_output=True, text=True, check=True).stdout.strip()
    return float(out)


def library(folder):
    tracks = []
    for root, _, files in os.walk(folder):
        for name in sorted(files):
            if name.lower().endswith(AUDIO):
                path = os.path.join(root, name)
                try:
                    length = duration(path)
                except (subprocess.CalledProcessError, ValueError):
                    continue
                # Long enough to play and short enough to be a tune (Coral analyses 60 s to 15 min)
                if 150 <= length <= 900:
                    tracks.append((path, length))
    return sorted(tracks)


def has_rubberband():
    filters = subprocess.run(["ffmpeg", "-hide_banner", "-filters"], capture_output=True, text=True).stdout
    return any(line.split()[1:2] == ["rubberband"] for line in filters.splitlines() if line.strip())


def render(tune, blend_in, blend_out, out_path, keylock):
    """One tune as it sounds in the mix, at the mix's rate: cut, tempo, fades, and the bass cut while it comes in."""
    source_length = tune["source_length"]
    s = tune["tempo"]
    filters = [f"atrim=start={tune['offset']:.3f}:duration={source_length:.3f}", "asetpts=PTS-STARTPTS",
               f"aresample={RATE}", "aformat=channel_layouts=stereo"]
    if tune["keylock"]:
        # Rubber Band's settings for music: its default (crisp transients) smears the bass of drum & bass
        filters.append(f"rubberband=tempo={s:.5f}:transients=smooth:window=long" if keylock == "rubberband"
                       else f"atempo={s:.5f}")
    else:
        filters += [f"asetrate={RATE * s:.3f}", f"aresample={RATE}"]
    length = source_length / s
    if blend_in > 0:
        filters += [f"afade=t=in:st=0:d={blend_in:.3f}:curve=qsin",
                    f"highpass=f=250:enable='lt(t,{blend_in * 0.75:.3f})'"]
    if blend_out > 0:
        filters.append(f"afade=t=out:st={length - blend_out:.3f}:d={blend_out:.3f}:curve=qsin")
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", tune["path"], "-af", ",".join(filters),
                    "-c:a", "pcm_s16le", out_path], check=True)
    return length


def make_mix(index, tracks, out_folder, live, rng, keylock):
    limit = 0.10 if live else 0.06
    target = rng.uniform(45, 60) * 60
    picks = rng.sample(tracks, min(len(tracks), 20))
    tunes = []
    for path, length in picks:
        short = rng.random() < 0.15
        offset = 0.0 if rng.random() < 0.6 else rng.uniform(0, 0.3 * length)
        play = rng.uniform(50, 80) if short else rng.uniform(150, 260)
        play = min(play, length - offset - 1)
        tunes.append({"path": path, "offset": round(offset, 3), "source_length": play,
                      "tempo": round(1 + rng.uniform(-limit, limit), 4), "keylock": rng.random() < 0.5})
    blends = [rng.uniform(8, 32) for _ in tunes]

    with tempfile.TemporaryDirectory() as scratch:
        inputs, starts, cursor, used = [], [], 0.0, []
        for i, tune in enumerate(tunes):
            blend_in = blends[i - 1] if i > 0 else 0
            blend_out = blends[i] if i < len(tunes) - 1 else 4
            wav = os.path.join(scratch, f"{i:02}.wav")
            length = render(tune, blend_in, blend_out, wav, keylock)
            start = max(0.0, cursor - blend_in)
            tune["start"], tune["end"] = round(start, 3), round(start + length, 3)
            inputs.append(wav)
            starts.append(start)
            used.append(tune)
            cursor = start + length
            if cursor >= target and len(used) >= 12:
                break
        tunes = used
        for tune in rng.sample(tunes, 3):
            tune["owned"] = False
        for tune in tunes:
            tune.setdefault("owned", True)
            del tune["source_length"]

        name = f"mix-{index:02}{'-live' if live else ''}"
        graph = "".join(f"[{i}:a]adelay={int(s * 1000)}:all=1[d{i}];" for i, s in enumerate(starts))
        graph += "".join(f"[d{i}]" for i in range(len(inputs)))
        graph += f"amix=inputs={len(inputs)}:normalize=0:dropout_transition=0,alimiter=limit=0.9[out]"
        command = ["ffmpeg", "-v", "error", "-y"]
        for wav in inputs:
            command += ["-i", wav]
        command += ["-filter_complex", graph, "-map", "[out]", "-c:a", "libmp3lame", "-b:a", "320k",
                    os.path.join(out_folder, name + ".mp3")]
        subprocess.run(command, check=True)

    truth = {"mix": name + ".mp3", "duration": round(cursor, 3), "live": live, "keylock": keylock, "tunes": tunes}
    with open(os.path.join(out_folder, name + ".json"), "w") as f:
        json.dump(truth, f, indent=2)
    print(f"{name}: {len(tunes)} tunes, {cursor / 60:.1f} min", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("music")
    parser.add_argument("out")
    parser.add_argument("--count", type=int, default=10, help="mixes in all")
    parser.add_argument("--live", type=int, default=2, help="of them live (tempos up to 10 %%)")
    parser.add_argument("--seed", type=int, default=1)
    parser.add_argument("--keylock", choices=["rubberband", "atempo"], help="the key lock's time stretch")
    args = parser.parse_args()
    keylock = args.keylock or ("rubberband" if has_rubberband() else "atempo")

    os.makedirs(args.out, exist_ok=True)
    tracks = library(args.music)
    if len(tracks) < 20:
        sys.exit(f"Found {len(tracks)} tunes of 150 s to 15 min in {args.music}; a mix needs 20.")
    rng = random.Random(args.seed)
    for i in range(1, args.count + 1):
        make_mix(i, tracks, args.out, i > args.count - args.live, rng, keylock)


if __name__ == "__main__":
    main()
