"""Builds Coral.Inference's test fixtures: synthetic clips plus Essentia's own outputs for them.

The clips are synthesised (licence-free and deterministic). The references come from Essentia's release build,
the implementation Coral.Inference ports, configured exactly as Coral.Essentia.Cli was and as Essentia's model
documentation shows: MonoLoader(sampleRate=16000, resampleQuality=4) and TensorflowPredictEffnetDiscogs with
output PartitionedCall:1.

Run from the repository root (Docker, Linux release wheel of essentia-tensorflow):

  docker run --rm -v "$PWD/tests/lib/Coral.Inference.Tests/Fixtures:/fixtures" python:3.11-slim \
    sh -c "pip install -q essentia-tensorflow numpy soundfile && python /fixtures/generate.py"

Writes, per clip <name>:
  <name>.flac            the clip
  <name>.pcm.f32         Essentia MonoLoader output: 16 kHz mono float32
  <name>.mel.f32         Essentia FrameCutter + TensorflowInputMusiCNN frames, [frames, 96] float32
  <name>.emb.f32         Essentia TensorflowPredictEffnetDiscogs, PartitionedCall:1, [patches, 1280] float32
and manifest.json with the shapes.
"""
import json
import os
import urllib.request

import numpy as np
import soundfile as sf
from essentia import __version__ as essentia_version
from essentia.standard import FrameCutter, MonoLoader, TensorflowInputMusiCNN, TensorflowPredictEffnetDiscogs

OUT = os.path.dirname(os.path.abspath(__file__))
MODEL_URL = "https://essentia.upf.edu/models/feature-extractors/discogs-effnet/discogs_track_embeddings-effnet-bs64-1.pb"
MODEL = "/tmp/discogs_track_embeddings-effnet-bs64-1.pb"


def note(freq, t, harmonics=6):
    return sum(np.sin(2 * np.pi * freq * k * t) / k for k in range(1, harmonics + 1))


def music(sr, seconds, seed):
    """Chords, bass, kick, snare and hats at 120 bpm; left and right differ so the downmix matters."""
    rng = np.random.default_rng(seed)
    t = np.arange(int(sr * seconds)) / sr
    left = np.zeros_like(t)
    right = np.zeros_like(t)
    chords = [(220.0, 277.18, 329.63), (196.0, 246.94, 293.66), (174.61, 220.0, 261.63), (196.0, 246.94, 311.13)]
    for bar in range(int(seconds / 2) + 1):
        start, end = bar * 2.0, min(bar * 2.0 + 2.0, seconds)
        mask = (t >= start) & (t < end)
        chord = chords[bar % len(chords)]
        pad = sum(note(f, t[mask]) for f in chord) * 0.06
        left[mask] += pad
        right[mask] += np.roll(pad, 40) * 0.8
        bass = note(chord[0] / 2, t[mask], harmonics=3) * 0.15
        left[mask] += bass
        right[mask] += bass
    for beat in np.arange(0, seconds, 0.5):
        i = int(beat * sr)
        n = int(0.25 * sr)
        tt = np.arange(min(n, len(t) - i)) / sr
        if int(beat * 2) % 2 == 0:  # kick on the beat
            kick = np.sin(2 * np.pi * (50 + 100 * np.exp(-tt * 30)) * tt) * np.exp(-tt * 12) * 0.5
            left[i:i + len(tt)] += kick
            right[i:i + len(tt)] += kick
        else:  # snare off the beat
            snare = rng.standard_normal(len(tt)) * np.exp(-tt * 25) * 0.25
            left[i:i + len(tt)] += snare * 0.9
            right[i:i + len(tt)] += snare
    hats = rng.standard_normal(len(t))
    hats = np.diff(hats, prepend=0) * (np.sin(2 * np.pi * 8 * t) > 0.6) * 0.04
    left += hats
    right += hats * 0.5
    return np.stack([left, right], axis=1)


def clips():
    stereo = music(44100, 15, seed=1)
    yield "music_stereo_44k", stereo, 44100

    t = np.arange(48000 * 10) / 48000
    vibrato = 220 * (1 + 0.01 * np.sin(2 * np.pi * 5 * t))
    phase = 2 * np.pi * np.cumsum(vibrato) / 48000
    voice = sum(np.sin(k * phase) * np.exp(-((k * 220 - 700) / 600) ** 2) for k in range(1, 20)) * 0.3
    breath = np.random.default_rng(2).standard_normal(len(t)) * 0.01
    yield "tone_mono_48k", (voice + breath)[:, None], 48000

    lead = np.zeros((22050 * 3, 2))
    yield "silent_lead_stereo_22k", np.concatenate([lead, music(22050, 9, seed=3)]), 22050


def essentia_mel(pcm):
    cutter = FrameCutter(frameSize=512, hopSize=256)
    mel = TensorflowInputMusiCNN()
    cutter_input = pcm.astype(np.float32)
    frames = []
    cutter.reset()
    while True:
        frame = cutter(cutter_input)
        if len(frame) == 0:
            break
        frames.append(mel(frame))
    return np.array(frames, dtype=np.float32)


def main():
    if not os.path.exists(MODEL):
        urllib.request.urlretrieve(MODEL_URL, MODEL)
    model = TensorflowPredictEffnetDiscogs(graphFilename=MODEL, output="PartitionedCall:1")
    manifest = {"essentia": essentia_version, "clips": {}}
    for name, audio, rate in clips():
        audio = audio / max(1.0, np.abs(audio).max() * 1.05)
        flac = os.path.join(OUT, name + ".flac")
        sf.write(flac, audio.astype(np.float32), rate, subtype="PCM_16")

        pcm = MonoLoader(filename=flac, sampleRate=16000, resampleQuality=4)()
        mel = essentia_mel(pcm)
        emb = np.asarray(model(pcm), dtype=np.float32)

        pcm.astype(np.float32).tofile(os.path.join(OUT, name + ".pcm.f32"))
        mel.tofile(os.path.join(OUT, name + ".mel.f32"))
        emb.tofile(os.path.join(OUT, name + ".emb.f32"))
        manifest["clips"][name] = {"sourceRate": rate, "channels": audio.shape[1], "samples": int(len(pcm)),
                                   "frames": int(len(mel)), "patches": int(len(emb))}
        print(name, manifest["clips"][name])

    with open(os.path.join(OUT, "manifest.json"), "w") as f:
        json.dump(manifest, f, indent=2)


if __name__ == "__main__":
    main()
