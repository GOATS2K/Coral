# Coral embedding model: licence and attribution

`discogs-track-embeddings-effnet-coral-2.onnx` (and `-coral-1.onnx` before it), published at
<https://cdn.nectarine.sh/models/>, is a modified version of
**discogs_track_embeddings-effnet-bs64-1** by the Music Technology Group, Universitat Pompeu Fabra
(Pablo Alonso, 2022): <https://essentia.upf.edu/models/feature-extractors/discogs-effnet/>.

Copyright Universitat Pompeu Fabra. Licensed under
[CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/), as is this modified version
(source: <https://essentia.upf.edu/models/LICENSE>). It may not be used commercially; MTG offers a proprietary
licence on request.

Changes, made by `build_model.py` in this directory: the model's output is its 1280-dim flatten layer instead of
the 512-dim similarity head, and its batch size is dynamic instead of 64. coral-2 also drops the similarity head's
node, which nothing reads any more, and writes out the convolutions' default padding (0). The weights are unchanged.

Alonso-Jiménez, P., Serra, X., & Bogdanov, D. (2022). Music Representation Learning Based on Editorial Metadata
from Discogs. International Society for Music Information Retrieval Conference (ISMIR).

## Mood and valence/energy models

Coral's CDN (<https://cdn.nectarine.sh/models/>) also has unchanged copies of these Essentia models by the Music
Technology Group, Universitat Pompeu Fabra, from <https://essentia.upf.edu/models/>:

- `msd-musicnn-1.onnx` (MusiCNN, feature-extractors/musicnn). Coral uses `msd-musicnn-coral-1.onnx`, a modified
  version made by `build_model.py`: the default padding (0) of its convolutions and pooling is written out and its
  batch dimensions are named "batch". The weights are unchanged.
- `mood_aggressive-msd-musicnn-1.onnx`, `mood_relaxed-msd-musicnn-1.onnx`, `mood_happy-msd-musicnn-1.onnx`
  (classification-heads)
- `deam-msd-musicnn-2.onnx` (classification-heads/deam)

Copyright Universitat Pompeu Fabra. Licensed under
[CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/) (source: <https://essentia.upf.edu/models/LICENSE>).
