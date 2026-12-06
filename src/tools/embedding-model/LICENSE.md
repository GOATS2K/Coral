# Coral embedding model: licence and attribution

`discogs-track-embeddings-effnet-coral-1.onnx`, published at <https://cdn.nectarine.sh/models/>, is a modified version of
**discogs_track_embeddings-effnet-bs64-1** by the Music Technology Group, Universitat Pompeu Fabra
(Pablo Alonso, 2022): <https://essentia.upf.edu/models/feature-extractors/discogs-effnet/>.

Copyright Universitat Pompeu Fabra. Licensed under
[CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/), as is this modified version
(source: <https://essentia.upf.edu/models/LICENSE>). It may not be used commercially; MTG offers a proprietary
licence on request.

Changes, made by `build_model.py` in this directory: the model's output is its 1280-dim flatten layer instead of
the 512-dim similarity head, and its batch size is dynamic instead of 64. The weights are unchanged.

Alonso-Jiménez, P., Serra, X., & Bogdanov, D. (2022). Music Representation Learning Based on Editorial Metadata
from Discogs. International Society for Music Information Retrieval Conference (ISMIR).
