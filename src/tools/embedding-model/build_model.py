"""Builds Coral's embedding model and MusiCNN from the Essentia project's published ONNX files.

  uv run --with onnx --with onnxruntime python src/tools/embedding-model/build_model.py <output folder>

Writes discogs-track-embeddings-effnet-coral-2.onnx and msd-musicnn-coral-1.onnx.

EffNet. Upstream's discogs_track_embeddings-effnet-bs64-1.onnx outputs only the 512-dim similarity head and fixes
the batch at 64. Coral stores the 1280-dim flatten layer (Essentia's output PartitionedCall:1) and runs batches of
any size:
  1. the output becomes PartitionedCall/PartitionedCall/flatten/Reshape:0 (1280 floats per patch);
  2. the input's batch dimension becomes dynamic ("batch").
coral-1 stopped there. coral-2 also makes the graph one that ONNX Runtime's CoreML provider can compile:
  3. nodes whose results nothing reads are removed (the similarity head's Gemm, left behind by step 1);
  4. every Conv without padding attributes gets its default written out: pads = 0.

MusiCNN. Upstream's msd-musicnn-1.onnx gets steps 3 and 4 (Conv and MaxPool), and its batch dimensions, named
unk__155 to unk__157 by the converter, are all named "batch" (CoreML runs it at a fixed batch, set by that name).

Weights and every other node are untouched, and the script checks that each file gives upstream's outputs on the
CPU. Correctness against Essentia is checked by Coral.Inference.Tests.

The results are published at https://cdn.nectarine.sh/models/ under the upstream licence (CC BY-NC-SA 4.0); see
LICENSE.md. Never overwrite a published file: a changed model gets a new name and a new pinned hash.
"""
import hashlib
import os
import sys
import urllib.request

import numpy as np
import onnx
import onnxruntime as ort

MODELS = "https://essentia.upf.edu/models/"
EFFNET_UPSTREAM = MODELS + "feature-extractors/discogs-effnet/discogs_track_embeddings-effnet-bs64-1.onnx"
MUSICNN_UPSTREAM = MODELS + "feature-extractors/musicnn/msd-musicnn-1.onnx"
FLATTEN = "PartitionedCall/PartitionedCall/flatten/Reshape:0"


def download(url):
    data = urllib.request.urlopen(url).read()
    print(f"upstream {url.rsplit('/', 1)[1]} sha256 {hashlib.sha256(data).hexdigest()} ({len(data)} bytes)")
    return data


def remove_unused_nodes(graph):
    """Drops nodes whose outputs neither a graph output nor another node reads, and initializers nothing reads."""
    while True:
        read = {name for node in graph.node for name in node.input} | {o.name for o in graph.output}
        unused = [node for node in graph.node if not any(o in read for o in node.output)]
        if not unused:
            break
        for node in unused:
            print(f"  removed {node.op_type} {node.name}")
            graph.node.remove(node)
    read = {name for node in graph.node for name in node.input}
    for initializer in [i for i in graph.initializer if i.name not in read]:
        graph.initializer.remove(initializer)


def write_default_pads(graph, op_types):
    """CoreML's ML Program needs a pad on every convolution and pooling; ONNX lets it default to 0."""
    count = 0
    for node in graph.node:
        if node.op_type in op_types and not any(a.name in ("pads", "auto_pad") for a in node.attribute):
            kernel = next(a for a in node.attribute if a.name == "kernel_shape").ints
            node.attribute.append(onnx.helper.make_attribute("pads", [0] * (2 * len(kernel))))
            count += 1
    print(f"  wrote pads = 0 on {count} {'/'.join(op_types)} nodes")


def same_outputs(before, after, frames, outputs):
    """Both files give the same outputs on the CPU, for batches of a few sizes."""
    a = ort.InferenceSession(before, providers=["CPUExecutionProvider"])
    b = ort.InferenceSession(after, providers=["CPUExecutionProvider"])
    rng = np.random.default_rng(0)
    for batch in (1, 5, 16):
        x = rng.uniform(0, 4, (batch, frames, 96)).astype(np.float32)
        for name, width in outputs:
            ya = a.run([name], {a.get_inputs()[0].name: x})[0]
            yb = b.run([name], {b.get_inputs()[0].name: x})[0]
            assert yb.shape == (batch, width), yb.shape
            assert np.array_equal(ya, yb), f"{name}: max difference {np.abs(ya - yb).max()}"


def save(model, path):
    onnx.checker.check_model(model)
    onnx.save(model, path)
    with open(path, "rb") as f:
        print(f"coral sha256 {hashlib.sha256(f.read()).hexdigest()} -> {path}")


def build_effnet(folder):
    model = onnx.load_from_string(download(EFFNET_UPSTREAM))
    del model.graph.output[:]
    model.graph.output.append(onnx.helper.make_tensor_value_info(FLATTEN, onnx.TensorProto.FLOAT, ["batch", 1280]))
    model.graph.input[0].type.tensor_type.shape.dim[0].dim_param = "batch"
    reference = os.path.join(folder, "effnet-steps-1-2.onnx")
    onnx.save(model, reference)

    remove_unused_nodes(model.graph)
    write_default_pads(model.graph, ("Conv",))
    path = os.path.join(folder, "discogs-track-embeddings-effnet-coral-2.onnx")
    save(model, path)
    same_outputs(reference, path, 128, [(FLATTEN, 1280)])
    os.remove(reference)


def build_musicnn(folder):
    data = download(MUSICNN_UPSTREAM)
    reference = os.path.join(folder, "msd-musicnn-upstream.onnx")
    with open(reference, "wb") as f:
        f.write(data)
    model = onnx.load_from_string(data)

    remove_unused_nodes(model.graph)
    write_default_pads(model.graph, ("Conv", "MaxPool"))
    for value in list(model.graph.input) + list(model.graph.output):
        value.type.tensor_type.shape.dim[0].dim_param = "batch"
    path = os.path.join(folder, "msd-musicnn-coral-1.onnx")
    save(model, path)
    same_outputs(reference, path, 187, [("embeddings", 200), ("activations", 50)])
    os.remove(reference)


if __name__ == "__main__":
    os.makedirs(sys.argv[1], exist_ok=True)
    build_effnet(sys.argv[1])
    build_musicnn(sys.argv[1])
