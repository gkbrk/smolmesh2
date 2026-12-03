using System.Buffers.Binary;
using Smolmesh.Crypto;
using Xunit;

public class CryptoTests
{
    [Fact]
    public void GimliHashVectorsFromRust()
    {
        Assert.Equal("b0634b2c0b082aedc5c0a2fe4ee3adcfc989ec05de6f00addb04b3aaac271f67",
            Convert.ToHexString(Gimli.Hash([])).ToLowerInvariant());
        Assert.Equal("4afb3ff784c7ad6943d49cf5da79facfa7c4434e1ce44f5dd4b28f91a84d22c8",
            Convert.ToHexString(Gimli.Hash("There's plenty for the both of us, may the best Dwarf win."u8)).ToLowerInvariant());
    }

    [Fact]
    public void KeystreamChunkBoundaries()
    {
        byte[] key = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        byte[] whole = new byte[511], chunks = new byte[511];
        new GimliKeystream(key).Apply(whole);
        var stream = new GimliKeystream(key);
        stream.Apply(chunks.AsSpan(0, 1));
        stream.Apply(chunks.AsSpan(1, 16));
        stream.Apply(chunks.AsSpan(17));
        Assert.Equal(whole, chunks);
    }

    private static byte[] Sequence(int start, int length) => Enumerable.Range(start, length).Select(i => (byte)i).ToArray();

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    // From the Ascon reference implementation's LWC_AEAD_KAT_128_128.txt (github.com/ascon/ascon-c):
    // key 00.., nonce 10.., plaintext 20.., associated data 30.., expected ciphertext then tag.
    [Theory]
    [InlineData(0, 0, "4f9c278211bec9316bf68f46ee8b2ec6")]
    [InlineData(0, 1, "cccb674fe18a09a285d6ab11b35675c0")]
    [InlineData(1, 0, "e8dd576aba1cd3e6fc704de02aedb79588")]
    [InlineData(7, 9, "bf79d7476d6fb085d5803ad41635387c8c97a2094ff8ca")]
    [InlineData(8, 8, "fabe2cb1e7eba63240524bc3388725341b84c3537042dec5")]
    [InlineData(15, 17, "bf77c71b3de9f1c5b372ef273a08e8c1cfcfdc64bb8caa4433e48a1e50014a")]
    [InlineData(16, 16, "6373ebb28be97c9bac090cf399c13ef13abfc0d209e8f4844c90814d13f32c59")]
    [InlineData(17, 15, "20fd19dabc1a5cc449a621d34dac6013ef182d0b63844365aa804f51124f8f8b8d")]
    [InlineData(31, 0, "e8c3deee246cc5eae3e872313897a2bb6089aa3e15e80307970f2d1f006654609f5b9c996a223962f5b702dd53c2eb")]
    [InlineData(0, 32, "efc3e78b02ad9a80a6f0548c5b0bb5ba")]
    [InlineData(32, 32, "cb34d04660a66dbfbe9c856601f5b8aa51a499b55ac8f7fbefbc331a613ee9cdfd191750a47f211c0a15ed28173d7caa")]
    public void AsconAead128Vectors(int length, int adLength, string expected)
    {
        byte[] key = Sequence(0, 16), nonce = Sequence(0x10, 16), plaintext = Sequence(0x20, length);
        byte[] output = new byte[length + Ascon.TagSize];
        Ascon.Encrypt(key, nonce, Sequence(0x30, adLength), plaintext, output.AsSpan(0, length), output.AsSpan(length));
        Assert.Equal(expected, Hex(output));
        if (adLength != 0) return;
        // Lion's stream cipher is the ciphertext of zeros, without the tag.
        byte[] zeros = new byte[length], keystream = new byte[length];
        Ascon.Encrypt(key, nonce, default, zeros, zeros, new byte[Ascon.TagSize]);
        Ascon.XorKeystream(key, nonce, keystream);
        Assert.Equal(zeros, keystream);
    }

    // From LWC_XOF_KAT_128_512.txt: the message is 00, 01, ...
    [Theory]
    [InlineData(0, "473d5e6164f58b39dfd84aacdb8ae42ec2d91fed33388ee0d960d9b3993295c6ad77855a5d3b13fe6ad9e6098988373af7d0956d05a8f1665d2c67d1a3ad10ff")]
    [InlineData(1, "51430e0438ecdf642b393630d977625f5f337656ba58ab1e960784ac32a16e0d446405551f5469384f8ea283cf12e64fa72c426bfebaea3aa1529e2c4ab23a2f")]
    [InlineData(7, "7ae562db37212a9acd2673ecfd5b4f1c5cb2e6f64ebf00aa7f6ef8dc82c448d5fe11cd91f4368c37690d79e5de0ca8ad419e1918ce8dab2d42363e9476638a7b")]
    [InlineData(8, "8d1886f5d3ec4af8d15b44bc62b74da6ea91bc28fb82f9c34079b5ed6e38b6c951803d7dfb3c5e512a0ef5e4060062a6fd067f9c73ef9bee527411bda67fc896")]
    [InlineData(9, "db3013bfbbd132dc1d3152fd955ed48f7cbb675e9ad2a2fecf92b74c957592e0c89959e81c16fd07ead9eeb8e40359c497aa20258b43d87ec69ad0bb0993fd38")]
    [InlineData(33, "fef74b7ebd183ba1d87bf414000b29258d6a2233a2a03ed519c646b351bc008464cb725c2922e77a5e2b71f2d48e8d1ab34b45c3da91f5d46c9c3d9ae9057e02")]
    [InlineData(128, "7a3e9b27b9283b7f9ec5463888974d44ee8d270019d9cc914c55efb5659a40556e7c685f572dae31236dab27a74a7c2f661cd8ddd27fd0e4da708fd1226e992c")]
    public void AsconXof128Vectors(int length, string expected)
    {
        // Shorter outputs are prefixes, including ones that end inside a squeezed word.
        foreach (int outputLength in new[] { 64, 33, 5, 0 })
        {
            byte[] output = new byte[outputLength];
            Ascon.Xof128(Sequence(0, length), output);
            Assert.Equal(expected[..(2 * outputLength)], Hex(output));
        }
    }

    [Fact]
    public void MultiIsXofOverLengthPrefixedInputs()
    {
        foreach (int[] lengths in new int[][] { [], [0], [16, 16, 13], [1, 2, 3, 4, 5, 6, 7], [7, 0, 9, 33], [100] })
        {
            byte[][] inputs = lengths.Select((n, i) => Sequence(i * 50, n)).ToArray();
            byte[] encoded = inputs.SelectMany(x => BitConverter.GetBytes((ulong)x.Length).Concat(x)).ToArray();
            byte[] expected = new byte[16];
            Ascon.Xof128(encoded, expected);
            Assert.Equal(expected, Ascon.Multi(inputs));
        }
        // The same known answers as multi_matches_dotnet in rust/src/ascon.rs.
        byte[] key = "interop-secret"u8.ToArray();
        Assert.Equal("1c4129312f3b50523e43f1637a75da21", Hex(Ascon.Multi(new byte[0])));
        Assert.Equal("60763b5f4b203cda54101243a7d0b6b5", Hex(Ascon.Multi("ab"u8.ToArray(), "c"u8.ToArray())));
        Assert.Equal("681ed0ce65f3419e32ad77914f9ed789", Hex(Ascon.Multi(key, Sequence(0, 16), "keyfinder"u8.ToArray())));
        Assert.Equal("db21d6f5614a3139a52d406304993d4a", Hex(Ascon.Multi(key, Sequence(0, 16), Sequence(0x10, 16), "stream"u8.ToArray())));
    }

    // The same frames as stream_frames_match_dotnet in rust/src/ascon.rs, sealed in order on one
    // stream: the two implementations stay alike even when the Rust interop tests are not run.
    [Fact]
    public void AsconStreamFramesMatchRust()
    {
        (int Length, string Peek, string Frame)[] cases =
        [
            (0, "a844", "a8448c277dc2afab8be3"),
            (1, "70bb", "71bbc2caf635802e72edc8"),
            (13, "6624", "6b24ad85b6ac9af5866101d45cbecf58a150b3145bed25"),
            (14, "8a08", "840808e9489bd66c3858a13ed6a3b838b84756d301c9f6a6"),
            (15, "95b4", "9ab49b8588c96246bd21907432a592e1a437cce1ccab130e82"),
            (16, "c6fa", "d6fa5f25499e8a2ace81b0aa4d78f0d5ff0e82499fd899a9be2f"),
            (17, "6f98", "7e987ef3aead8e373326339d5fbc49fc8ada945817fbed2a78b335"),
            (30, "e577", "fb77161cb5902a53c746e0e76025c2ed37a92b9f967521c6064b48743a9c6c37b8bf29a53416a4c4"),
            (31, "d42a", "cb2ab026c30fd22bb075a5b336cac0d06110feac89ad5b02107308e259bedf9dbdf99813f98339450c"),
            (33, "ad2a", "8c2a9521c86be2b64c43914065b853b31a1b30d15d7717a8ff7184a17b0a076cbbce93447b7db857c6392a"),
        ];
        AsconStream send = new(Sequence(0, 16)), receive = new(Sequence(0, 16));
        byte[] peek = new byte[2];
        foreach (var (length, expectedPeek, expected) in cases)
        {
            receive.PeekKeystream(peek);
            Assert.Equal(expectedPeek, Hex(peek));
            byte[] frame = new byte[2 + length + AsconStream.TagSize];
            BinaryPrimitives.WriteUInt16LittleEndian(frame, (ushort)length);
            Sequence(0, length).CopyTo(frame, 2);
            send.Seal(frame.AsSpan(0, 2 + length), frame.AsSpan(2 + length));
            Assert.Equal(expected, Hex(frame));
            Assert.True(receive.Open(frame.AsSpan(0, 2 + length), frame.AsSpan(2 + length)));
            Assert.Equal(Sequence(0, length), frame[2..(2 + length)]);
        }
    }

    [Fact]
    public void LionRoundTripsAndChangesEveryPart()
    {
        byte[] key = Sequence(0, Lion.KeySize);
        foreach (int length in new[] { 17, 32, 33, 1429 })
        {
            byte[] plain = Sequence(0, length), block = Sequence(0, length);
            Lion.Encrypt(key, block);
            Assert.NotEqual(plain[..16], block[..16]);
            Assert.NotEqual(plain[16..], block[16..]);
            Lion.Decrypt(key, block);
            Assert.Equal(plain, block);
        }
    }
}
