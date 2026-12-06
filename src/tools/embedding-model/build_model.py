"""Builds Coral's embedding model from the Essentia project's published ONNX file.

Upstream's discogs_track_embeddings-effnet-bs64-1.onnx outputs only the 512-dim similarity head and fixes the
batch at 64. Coral stores the 1280-dim flatten layer (Essentia's output PartitionedCall:1) and runs batches of
any size, so this script makes exactly two changes:
  1. the output becomes PartitionedCall/PartitionedCall/flatten/Reshape:0 (1280 floats per patch);
  2. the input's batch dimension becomes dynamic.
Weights and every other node are untouched. Its correctness against Essentia is checked by Coral.Inference.Tests.

  uv run --with onnx --with onnxruntime python src/tools/embedding-model/build_model.py <output.onnx>

The result is published at https://cdn.nectarine.sh/models/ under the upstream licence (CC BY-NC-SA 4.0); see
LICENSE.md. Never overwrite a published file: a changed model gets a new name (…-coral-2.onnx) and a new pinned hash.
"""
import hashlib
import sys
import urllib.request

import numpy as np
import onnx
import onnxruntime as ort

UPSTREAM = "https://essentia.upf.edu/models/feature-extractors/discogs-effnet/discogs_track_embeddings-effnet-bs64-1.onnx"
FLATTEN = "PartitionedCall/PartitionedCall/flatten/Reshape:0"


def main(output):
    data = urllib.request.urlopen(UPSTREAM).read()
    print(f"upstream sha256 {hashlib.sha256(data).hexdigest()} ({len(data)} bytes)")
    model = onnx.load_from_string(data)

    del model.graph.output[:]
    model.graph.output.append(onnx.helper.make_tensor_value_info(FLATTEN, onnx.TensorProto.FLOAT, ["batch", 1280]))
    model.graph.input[0].type.tensor_type.shape.dim[0].dim_param = "batch"
    onnx.checker.check_model(model)
    onnx.save(model, output)

    session = ort.InferenceSession(output, providers=["CPUExecutionProvider"])
    for batch in (1, 5, 16):
        shape = session.run(None, {"melspectrogram": np.zeros((batch, 128, 96), np.float32)})[0].shape
        assert shape == (batch, 1280), shape

    with open(output, "rb") as f:
        print(f"coral sha256 {hashlib.sha256(f.read()).hexdigest()} -> {output}")


if __name__ == "__main__":
    main(sys.argv[1])
