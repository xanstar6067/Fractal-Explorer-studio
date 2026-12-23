using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using FractalExplorerWPF.Models;

namespace FractalExplorerWPF.Infrastructure.Serialization;

public sealed class Lbm3DFieldConverter : JsonConverter<Lbm3DField>
{
    public override Lbm3DField Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        try
        {
            int n = root.GetProperty("Size").GetInt32();
            long step = root.GetProperty("Step").GetInt64();
            if (!Lbm3DSettings.IsSupportedSize(n)) throw new JsonException("Неизвестный размер сетки D3Q19.");
            int count = n * n * n * Lbm3DField.Directions;
            byte[] data = root.GetProperty("Data").GetBytesFromBase64();
            if (data.Length > BrotliEncoder.GetMaxCompressedLength(count * sizeof(float)))
                throw new JsonException("Слишком большой снимок D3Q19.");
            var field = new float[count];
            using var decoder = new BrotliDecoder();
            var bytes = MemoryMarshal.AsBytes(field.AsSpan());
            if (decoder.Decompress(data, bytes, out int consumed, out int written) != System.Buffers.OperationStatus.Done ||
                consumed != data.Length || written != bytes.Length)
                throw new JsonException("Неверная длина снимка D3Q19.");
            return new(n, step, field);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException)
        { throw new JsonException("Повреждено поле LBM 3D.", e); }
    }

    public override void Write(Utf8JsonWriter writer, Lbm3DField field, JsonSerializerOptions options)
    {
        using var output = new MemoryStream();
        using (var stream = new BrotliStream(output, CompressionLevel.Fastest, true))
            stream.Write(MemoryMarshal.AsBytes(field.Populations));
        writer.WriteStartObject();
        writer.WriteNumber("Size", field.Size);
        writer.WriteNumber("Step", field.Step);
        writer.WriteBase64String("Data", output.GetBuffer().AsSpan(0, (int)output.Length));
        writer.WriteEndObject();
    }
}
