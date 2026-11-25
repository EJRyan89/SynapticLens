using SynapticLens.Core.Net;

namespace SynapticLens.Hl7.Core.Codecs;

/// <summary>
/// Reassembles MLLP frames from a byte stream delivered in arbitrary chunks: start block <c>0x0B</c>, payload, end
/// block <c>0x1C 0x0D</c>.
/// </summary>
/// <remarks>
/// A state machine over single bytes, so every byte is examined once however the stream is chunked — a frame
/// reassembled from a thousand reads costs what it would from one. It holds at most one frame's payload: bytes
/// outside a frame are discarded as they arrive rather than buffered until a frame completes, so noise from a peer
/// that never sends a start block costs nothing to hold.
/// <para>
/// <b>A start block inside an open frame starts a new frame.</b> <c>0x0B</c> cannot occur in HL7 content (the
/// escape <c>\X0B\</c> exists for it), so meeting one means the frame before it was cut off — a sender that
/// abandoned a write and began the next message. Keeping the fragment would deliver it glued to the front of a
/// good message, which is then parsed, acknowledged and captured as something the sender never sent.
/// </para>
/// <para>
/// <b>A frame is bounded.</b> A payload longer than <see cref="MaxFrameBytes"/> throws
/// <see cref="InvalidDataException"/>: without an end block in sight the only alternatives are to hold the peer's
/// bytes forever or to guess where a message ends, and a peer that sends that much without framing it is not
/// speaking MLLP. The exception ends the connection, which is what the codec's callers already do for a peer that
/// misbehaves.
/// </para>
/// </remarks>
public sealed class MllpFrameReader
{
    #region Non-Public Data Members

    private const byte Start = 0x0B;
    private const byte End1 = 0x1C;
    private const byte End2 = 0x0D;

    private readonly Queue<byte[]> _complete = new();
    private byte[] _payload;
    private int _length;
    private bool _inFrame;
    private bool _heldEnd1; // a 0x1C that may be the first half of the end block

    #endregion

    #region Non-Public Properties/Methods

    private void Keep(byte b)
    {
        if (_length == MaxFrameBytes)
        {
            throw new InvalidDataException(
                $"An MLLP frame exceeded {MaxFrameBytes} bytes without an end block; the peer is not framing its messages.");
        }

        if (_length == _payload.Length)
        {
            Array.Resize(ref _payload, (int)Math.Min((long)_payload.Length * 2, MaxFrameBytes));
        }

        _payload[_length++] = b;
    }

    private void BeginFrame()
    {
        _inFrame = true;
        _heldEnd1 = false;
        _length = 0;
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// The largest payload accepted by default: <see cref="TransportLimits.MaxMessageBytes"/>, room for an
    /// observation carrying an encapsulated document or a long waveform.
    /// </summary>
    public const int DefaultMaxFrameBytes = TransportLimits.MaxMessageBytes;

    /// <param name="maxFrameBytes">The largest payload one frame may carry.</param>
    public MllpFrameReader(int maxFrameBytes = DefaultMaxFrameBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFrameBytes, 1);
        MaxFrameBytes = maxFrameBytes;
        _payload = new byte[Math.Min(4096, maxFrameBytes)];
    }

    /// <summary>
    /// The largest payload one frame may carry.
    /// </summary>
    public int MaxFrameBytes { get; }

    /// <summary>
    /// Consumes one chunk of the stream. Frames it completes become available to <see cref="TryRead"/>, in order.
    /// </summary>
    /// <exception cref="InvalidDataException">A frame's payload passed <see cref="MaxFrameBytes"/>.</exception>
    public void Append(ReadOnlySpan<byte> chunk)
    {
        foreach (byte b in chunk)
        {
            if (b == Start)
            {
                BeginFrame(); // from outside a frame, or a resynchronisation from inside one
                continue;
            }

            if (!_inFrame)
            {
                continue; // inter-message noise
            }

            if (_heldEnd1)
            {
                _heldEnd1 = false;
                if (b == End2)
                {
                    _complete.Enqueue(_payload[.._length]);
                    _inFrame = false;
                    continue;
                }

                Keep(End1); // a lone 0x1C is payload
            }

            if (b == End1)
            {
                _heldEnd1 = true;
                continue;
            }

            Keep(b);
        }
    }

    /// <summary>
    /// Takes the next complete frame's payload, or returns false when none is complete yet.
    /// </summary>
    public bool TryRead(out byte[] payload)
        => _complete.TryDequeue(out payload!);

    #endregion
}
