using System.Text;
using Coral.Inference;

namespace Coral.Api.EmbeddedTests;

/// <summary>
/// An ONNX model with the embedding model's input and output that takes many seconds for each call: a chain of matrix
/// multiplications (1280 × 1280, about 0.05 s each), all of values from the input, so loading prepares none of them.
/// Made here, so a test needs no download. (ONNX is protobuf; this writes the few fields it needs.)
/// </summary>
public static class SlowModel
{
    private const int Multiplications = 300;

    public static void Write(string path)
    {
        const int size = EmbeddingModel.Dimensions;
        List<byte[]> graph =
        [
            Node("Flatten", ["patches"], "flat"),
            Constant("first", $"{size}"),
            Node("MatMul", ["flat", "first"], "rows"),
            Node("Transpose", ["rows"], "columns"),
            Node("MatMul", ["columns", "rows"], "y0"),
        ];
        for (var i = 0; i < Multiplications; i++)
            graph.Add(Node("MatMul", [$"y{i}", "y0"], $"y{i + 1}"));
        graph.Add(Node("MatMul", ["rows", $"y{Multiplications}"], "embeddings"));
        graph.Add(Text(2, "slow"));
        graph.Add(Shape("first shape", EmbeddingModel.PatchSize, size));
        graph.Add(Value(11, "patches", EmbeddingModel.PatchFrames, EmbeddingModel.Bands));
        graph.Add(Value(12, "embeddings", size));
        File.WriteAllBytes(path, Join([Number(1, 8), Bytes(7, Join(graph)), Bytes(8, Number(2, 17))]));
    }

    /// <summary>A matrix filled with 1/size, of the shape the initializer "name shape" gives.</summary>
    private static byte[] Constant(string name, string size)
    {
        var value = BitConverter.GetBytes(1f / int.Parse(size));
        var tensor = Join([Number(1, 1), Number(2, 1), Bytes(9, value)]);
        var attribute = Join([Text(1, "value"), Bytes(5, tensor), Number(20, 4)]);
        return Bytes(1, Join([Text(1, $"{name} shape"), Text(2, name), Text(4, "ConstantOfShape"), Bytes(5, attribute)]));
    }

    private static byte[] Node(string op, string[] inputs, string output) =>
        Bytes(1, Join([.. inputs.Select(i => Text(1, i)), Text(2, output), Text(4, op)]));

    private static byte[] Shape(string name, params int[] dimensions) =>
        Bytes(5, Join([Number(1, dimensions.Length), Number(2, 7), Text(8, name),
            Bytes(9, dimensions.SelectMany(d => BitConverter.GetBytes((long)d)).ToArray())]));

    /// <summary>A float input or output: any batch, then the dimensions.</summary>
    private static byte[] Value(int field, string name, params int[] dimensions)
    {
        var shape = Join([Bytes(1, Text(2, "batch")), .. dimensions.Select(d => Bytes(1, Number(1, d)))]);
        return Bytes(field, Join([Text(1, name), Bytes(2, Bytes(1, Join([Number(1, 1), Bytes(2, shape)])))]));
    }

    private static byte[] Number(int field, long value) => [.. Varint(field << 3), .. Varint(value)];
    private static byte[] Text(int field, string value) => Bytes(field, Encoding.UTF8.GetBytes(value));
    private static byte[] Bytes(int field, byte[] value) => [.. Varint(field << 3 | 2), .. Varint(value.Length), .. value];
    private static byte[] Join(IEnumerable<byte[]> parts) => parts.SelectMany(p => p).ToArray();

    private static IEnumerable<byte> Varint(long value)
    {
        for (; value > 0x7F; value >>= 7) yield return (byte)(value & 0x7F | 0x80);
        yield return (byte)value;
    }
}
