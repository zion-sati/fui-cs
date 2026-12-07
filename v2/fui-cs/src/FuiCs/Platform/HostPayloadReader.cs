using System.Buffers.Binary;
using System.Text;

namespace FuiCs;

/// <summary>
/// Reads the host's little-endian payloads: unsigned integers, doubles, and text as a 32-bit byte length and its UTF-8
/// bytes. Reading past the end throws <see cref="FormatException"/>.
/// </summary>
internal ref struct HostPayloadReader(ReadOnlySpan<byte> payload)
{
    private readonly ReadOnlySpan<byte> payload = payload;
    private int position;

    public uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

    public double ReadDouble() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    public string ReadText() => Encoding.UTF8.GetString(Take(checked((int)ReadUInt32())));

    public void SkipText() => Take(checked((int)ReadUInt32()));

    public void Skip(int bytes) => Take(bytes);

    private ReadOnlySpan<byte> Take(int bytes)
    {
        if (bytes < 0 || bytes > payload.Length - position)
        {
            throw new FormatException("The host's payload ended early.");
        }
        var slice = payload.Slice(position, bytes);
        position += bytes;
        return slice;
    }
}
