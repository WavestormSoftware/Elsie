using Elsie.Web.Http2;
using Xunit;

namespace Elsie.Web.Tests;

/// <summary>
/// Regression tests for the stateful HPACK (RFC 7541) decoder. A stateless decoder resolves only
/// the static table, so a client that reuses a keep-alive connection and references dynamic-table
/// entries on the 2nd+ request loses headers (e.g. a missing content-type turned gRPC calls into
/// 415). grpc-go (grpcurl) does exactly this; these tests pin the fix.
/// </summary>
public class HpackDecoderTests
{
    [Fact]
    public void Second_request_referencing_dynamic_entry_keeps_headers()
    {
        var decoder = new HpackDecoder();

        // Request 1: literal with incremental indexing (0x40, name index 0) for content-type.
        var block1 = BuildLiteral("content-type", "application/grpc");
        Assert.Equal(("content-type", "application/grpc"), Assert.Single(decoder.Decode(block1)));

        // Request 2: indexed header field referencing the dynamic entry just inserted.
        // Static table occupies protocol indexes 1..61; the first inserted dynamic entry is
        // protocol 62 → 0x80 | 62 = 0xBE.
        Assert.Equal(("content-type", "application/grpc"), Assert.Single(decoder.Decode(new byte[] { 0xBE })));
    }

    [Fact]
    public void Dynamic_table_size_update_evicts_oldest_entries()
    {
        var decoder = new HpackDecoder();
        decoder.Decode(BuildLiteral("x-one", new string('a', 2000)));
        decoder.Decode(BuildLiteral("x-two", new string('b', 2000)));

        // Shrink below the two entries' combined size → both evicted (a reference to protocol 62
        // now throws instead of resolving).
        decoder.SetMaxDynamicTableSize(10);
        Assert.Throws<InvalidDataException>(() => decoder.Decode(new byte[] { 0xBE }));
    }

    [Fact]
    public void Oversized_entry_empties_the_dynamic_table()
    {
        var decoder = new HpackDecoder();
        decoder.Decode(BuildLiteral("x-small", "v"));
        decoder.Decode(BuildLiteral("x-huge", new string('z', 10_000)));

        // The 10k entry exceeds the default 4096 cap → table emptied, entry not added; the
        // previously inserted "x-small" entry is gone too.
        Assert.Throws<InvalidDataException>(() => decoder.Decode(new byte[] { 0xBE }));
    }

    [Fact]
    public void Literal_without_indexing_does_not_populate_dynamic_table()
    {
        var decoder = new HpackDecoder();
        // 0x00 literal-without-indexing, name index 0, then literal name + value.
        using var ms = new MemoryStream();
        ms.WriteByte(0x00);
        ms.WriteByte((byte)"x-secret".Length);
        ms.Write(System.Text.Encoding.ASCII.GetBytes("x-secret"));
        ms.WriteByte((byte)"value".Length);
        ms.Write(System.Text.Encoding.ASCII.GetBytes("value"));
        decoder.Decode(ms.ToArray());

        // Nothing was inserted → protocol 62 is still out of range.
        Assert.Throws<InvalidDataException>(() => decoder.Decode(new byte[] { 0xBE }));
    }

    private static void WriteHpackInt7(MemoryStream ms, int value)
    {
        // 7-bit prefix integer (RFC 7541 §5.1): values < 128 fit one byte, larger use
        // continuation groups of 7 bits.
        if (value < 128)
        {
            ms.WriteByte((byte)value);
            return;
        }

        ms.WriteByte(0x7F);
        value -= 127;
        while (value >= 128)
        {
            ms.WriteByte((byte)((value % 128) + 128));
            value /= 128;
        }

        ms.WriteByte((byte)value);
    }

    [Fact]
    public void Huffman_decodes_the_rfc7541_example()
    {
        // RFC 7541 C.4.1: Huffman-coded "www.example.com".
        var bytes = new byte[]
        {
            0xF1, 0xE3, 0xC2, 0xE5, 0xF2, 0x3A, 0x6B, 0xA0, 0xAB, 0x90, 0xF4, 0xFF
        };
        Assert.Equal("www.example.com", HpackHuffman.Decode(bytes));
    }

    [Fact]
    public void Huffman_rejects_invalid_padding()
    {
        // 0x00 decodes as '0' (5 bits) leaving 3 zero padding bits, which are not all ones.
        Assert.Throws<InvalidDataException>(() => HpackHuffman.Decode(new byte[] { 0x00 }));
    }

    [Fact]
    public void Huffman_rejects_the_eos_symbol()
    {
        // 32 one bits start with the 30-bit EOS code.
        Assert.Throws<InvalidDataException>(() => HpackHuffman.Decode(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }));
    }

    [Fact]
    public void Table_size_update_after_a_header_field_is_rejected()
    {
        var decoder = new HpackDecoder();
        // 0x82 = indexed :method GET, then 0x20 = dynamic table size update to 0.
        Assert.Throws<InvalidDataException>(() => decoder.Decode(new byte[] { 0x82, 0x20 }));
    }

    [Fact]
    public void Table_size_update_above_the_advertised_max_is_rejected()
    {
        var decoder = new HpackDecoder();
        // 001 prefix integer 4097: 0x3F, then 4097 - 31 = 4066 -> 0xE2, 0x1F.
        Assert.Throws<InvalidDataException>(() => decoder.Decode(new byte[] { 0x3F, 0xE2, 0x1F }));
    }

    [Fact]
    public void Truncated_and_overflowing_integers_are_rejected()
    {
        var decoder = new HpackDecoder();
        // Indexed header field with a 7-bit integer continuation that never terminates.
        Assert.Throws<InvalidDataException>(() => decoder.Decode(new byte[] { 0xFF, 0x80, 0x80, 0x80, 0x80 }));
        // Literal name length larger than the remaining block.
        Assert.Throws<InvalidDataException>(() => decoder.Decode(new byte[] { 0x00, 0x7F }));
    }

    private static byte[] BuildLiteral(string name, string value)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(0x40); // literal with incremental indexing, name index 0
        WriteHpackInt7(ms, name.Length);
        ms.Write(System.Text.Encoding.ASCII.GetBytes(name));
        WriteHpackInt7(ms, value.Length);
        ms.Write(System.Text.Encoding.ASCII.GetBytes(value));
        return ms.ToArray();
    }
}
