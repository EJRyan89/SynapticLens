using CsCheck;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// MLLP reassembly over every way a stream can be chunked, with noise between frames and frames cut short.
/// </summary>
/// <remarks>
/// These drive <see cref="MllpFrameReader"/> directly rather than through a channel: what is under test is where a
/// frame begins and ends in a byte sequence, and choosing the chunk boundaries is the whole point — a socket would
/// choose them itself. The codec over a real stream keeps its own tests.
/// </remarks>
public class MllpFrameReaderPropertyTests
{
    #region Non-Public Data Members

    private const byte Start = 0x0B;
    private const byte End1 = 0x1C;
    private const byte End2 = 0x0D;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A payload MLLP can carry: anything but a start block, and no end block inside it. A lone 0x1C is allowed —
    /// it is only the pair that ends a frame.
    /// </summary>
    private static Gen<byte[]> Payload
        => Gen.Frequency(
                (3, Gen.Byte.Array[0, 300]),
                (1, Gen.Byte[End1, End1].Array[1, 3]),
                (1, Gen.Byte.Array[2_000, 20_000]))
            .Select(bytes =>
            {
                List<byte> kept = [];
                foreach (byte b in bytes)
                {
                    bool closesEndBlock = b == End2 && kept.Count > 0 && kept[^1] == End1;
                    if (b != Start && !closesEndBlock)
                    {
                        kept.Add(b);
                    }
                }

                // A trailing 0x1C would pair with the frame's own end block, so the payload cannot end on one.
                if (kept.Count > 0 && kept[^1] == End1)
                {
                    kept.RemoveAt(kept.Count - 1);
                }

                return kept.ToArray();
            });

    /// <summary>
    /// What a peer might send between frames: anything but a start block.
    /// </summary>
    private static Gen<byte[]> Noise
        => Gen.Frequency((3, Gen.Const(Array.Empty<byte>())), (1, Gen.Byte.Array[1, 40]))
            .Select(bytes => bytes.Where(b => b != Start).ToArray());

    private static byte[] Framed(byte[] payload)
        => [Start, .. payload, End1, End2];

    /// <summary>
    /// Feeds <paramref name="stream"/> to a reader in chunks cut at the given fractions, collecting every frame.
    /// </summary>
    private static List<byte[]> ReadAll(byte[] stream, double[] cuts, int maxFrameBytes = MllpFrameReader.DefaultMaxFrameBytes)
    {
        MllpFrameReader reader = new(maxFrameBytes);
        List<byte[]> frames = [];
        int from = 0;
        foreach (int at in cuts.Select(c => (int)(c * stream.Length)).Order().Append(stream.Length))
        {
            reader.Append(stream.AsSpan(from, at - from));
            from = at;
            while (reader.TryRead(out byte[] frame))
            {
                frames.Add(frame);
            }
        }

        return frames;
    }

    private static Gen<double[]> Cuts
        => Gen.Double[0, 1].Array[0, 12];

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void FramesAmongNoiseComeOutWholeAndInOrderHoweverTheStreamIsCut()
        => Fuzz.Check(
            Gen.Select(Gen.Select(Noise, Payload).Array[0, 6], Noise, Cuts),
            input =>
            {
                ((byte[] Noise, byte[] Payload)[] frames, byte[] trailing, double[] cuts) = input;
                byte[] stream = [.. frames.SelectMany(f => f.Noise.Concat(Framed(f.Payload))), .. trailing];

                List<byte[]> read = ReadAll(stream, cuts);

                Assert.Equal(frames.Select(f => f.Payload), read);
            },
            cases: 300);

    [Fact]
    public void AFrameCutShortByAStartBlockIsDroppedAndTheNextArrivesIntact()
        => Fuzz.Check(
            Gen.Select(Payload, Payload, Cuts),
            input =>
            {
                (byte[] abandoned, byte[] next, double[] cuts) = input;
                byte[] stream = [Start, .. abandoned, .. Framed(next)]; // the first frame never gets its end block

                Assert.Equal([next], ReadAll(stream, cuts));
            });

    [Fact]
    public void NoiseWithoutAStartBlockIsNeverHeld()
        => Fuzz.Check(
            Gen.Select(Noise.Array[1, 50], Payload, Cuts),
            input =>
            {
                (byte[][] noise, byte[] payload, double[] cuts) = input;

                // Noise far longer than the frame limit must not trip it: it is discarded as it arrives.
                byte[] stream = [.. noise.SelectMany(n => n), .. noise.SelectMany(n => n), .. Framed(payload)];

                Assert.Equal([payload], ReadAll(stream, cuts, maxFrameBytes: Math.Max(payload.Length, 1)));
            });

    [Fact]
    public void AFrameOverTheLimitIsRefusedAsInvalidData()
        => Fuzz.Check(
            Gen.Select(Payload.Where(p => p.Length > 1), Cuts),
            input =>
            {
                (byte[] payload, double[] cuts) = input;

                Assert.Throws<InvalidDataException>(() => ReadAll(Framed(payload), cuts, maxFrameBytes: payload.Length - 1));
            });

    [Fact]
    public void AFrameExactlyAtTheLimitIsAccepted()
    {
        byte[] payload = [.. Enumerable.Repeat((byte)'A', 64)];

        Assert.Equal([payload], ReadAll(Framed(payload), [0.5], maxFrameBytes: 64));
    }

    [Fact]
    public void BytesAfterAFrameAreNoiseUntilTheNextStartBlock()
    {
        // Once a frame closes, what follows is outside any frame: more than the limit of it is not held, and an end
        // block in it does not close a frame nobody opened.
        byte[] first = [.. "MSH|A"u8];
        byte[] second = [.. "MSH|B"u8];
        byte[] stream = [.. Framed(first), .. Enumerable.Repeat((byte)'x', 100), End1, End2, .. Framed(second)];

        Assert.Equal([first, second], ReadAll(stream, [0.2, 0.5, 0.8], maxFrameBytes: 16));
    }

    [Fact]
    public void TheRefusalNamesTheLimit()
    {
        InvalidDataException refusal = Assert.Throws<InvalidDataException>(
            () => ReadAll(Framed([.. Enumerable.Repeat((byte)'A', 65)]), [], maxFrameBytes: 64));

        Assert.Contains("64 bytes", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ALimitBelowOneByteIsRefused(int maxFrameBytes)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new MllpFrameReader(maxFrameBytes));

    [Fact]
    public void TheDefaultLimitIsSixteenMebibytes()
        => Assert.Equal(16 * 1024 * 1024, new MllpFrameReader().MaxFrameBytes);

    [Fact]
    public void ALone0x1CInsideAPayloadIsKept()
    {
        byte[] payload = [(byte)'A', End1, (byte)'B', End1, End1, (byte)'C'];

        Assert.Equal([payload], ReadAll(Framed(payload), [0.3, 0.6]));
    }

    #endregion
}
