using System.IO.Abstractions.TestingHelpers;
using System.Text;
using CsCheck;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// A receiver fed whatever a peer might send — damaged messages, bytes that are not UTF-8, noise — goes on
/// receiving: it answers each message it acknowledges with an acknowledgement a peer can read, keeps the
/// connection, and captures exactly the bytes that arrived.
/// </summary>
/// <remarks>
/// In memory, because the property is about what the receiver does with a message once framed, not about the
/// wire; framing across reads is <c>MllpFrameReaderPropertyTests</c>. Validation is on, under the default target,
/// so the validator sees every input on the path it actually runs on.
/// </remarks>
public class ReceiverAdversarialInputTests
{
    #region Non-Public Data Members

    private const string CapturePath = @"C:\cap\capture.hl7";

    private const string Healthy =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01|AFTER|P|2.6|||AL|NE\rPID|1||X\rOBR|1\r";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Damaged payloads that are still one frame each: the start block and the first half of the end block are
    /// taken out, so each arrives as one message rather than as a question about framing.
    /// </summary>
    private static Gen<byte[][]> Payloads
        => Hl7Gen.AnyBytes
            .Select(bytes => bytes.Where(b => b is not 0x0B and not 0x1C).ToArray())
            .Array[1, 4];

    private static ReceiverOptions Capturing()
        => new()
        {
            Transport = new TransportOptions
            {
                Protocol = Protocol.Tcp,
                Role = TransportRole.Server,
                Port = 0,
                Framing = Framing.Mllp,
            },
            ValidateOnReceive = true,
            Standard = Hl7Standard.Default,
            Sinks = new SinkConfig { FilePath = CapturePath, FileFormat = FileFormat.RawMllp, Rotation = new CaptureRotation() },
        };

    /// <summary>
    /// Sends one framed payload and returns what the receiver said about it: the notification it raised, and the
    /// acknowledgement bytes when it sent one.
    /// </summary>
    private static async Task<(ReceivedNotification Notice, byte[]? Ack)> ExchangeAsync(
        ReceiverEndpoint endpoint, ITransportChannel channel, MllpFrameReader replies, byte[] payload)
    {
        TaskCompletionSource<ReceivedNotification> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnReceived(ReceivedNotification n)
            => received.TrySetResult(n);
        endpoint.MessageReceived += OnReceived;
        try
        {
            await channel.SendAsync(MllpCodec.Frame(payload));
            ReceivedNotification notice = await received.Task.WaitAsync(TimeSpan.FromSeconds(30));
            if (notice.Ack == AckCode.NoAck)
            {
                return (notice, null); // the sender asked for none; nothing will follow on the wire
            }

            byte[] buffer = new byte[4096];
            byte[] ack;
            while (!replies.TryRead(out ack))
            {
                int n = await channel.ReceiveAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(30));
                Assert.NotEqual(0, n); // the receiver kept the connection
                replies.Append(buffer.AsSpan(0, n));
            }

            return (notice, ack);
        }
        finally
        {
            endpoint.MessageReceived -= OnReceived;
        }
    }

    private static string Describe(byte[][] payloads)
        => string.Join(" | ", payloads.Select(Convert.ToHexString));

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public Task AReceiverAnswersAnythingAndCapturesItVerbatim()
        => Fuzz.CheckAsync(
            Payloads,
            async payloads =>
            {
                MockFileSystem fs = new();
                List<InMemoryTransport> endpoints = [];
                await using ReceiverManager manager = new(_ =>
                {
                    InMemoryTransport listener = InMemoryTransport.Listener();
                    endpoints.Add(listener);
                    return listener;
                }, codecFactory: null, fileSystem: fs);
                ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), Capturing());
                ReceiverEndpoint endpoint = manager.Get(desc.ReceiverId)!;
                ITransportChannel channel = await endpoints[0].ConnectAsync();
                MllpFrameReader replies = new();

                foreach (byte[] payload in payloads.Append(Encoding.UTF8.GetBytes(Healthy)))
                {
                    (ReceivedNotification notice, byte[]? ack) = await ExchangeAsync(endpoint, channel, replies, payload);
                    if (ack is not null)
                    {
                        // Whatever arrived, the answer is an acknowledgement a peer can read, stating the code the
                        // feed shows.
                        Assert.Equal(notice.Ack, AckParser.Parse(ack));
                    }
                }

                Assert.Equal(ReceiverStatus.Listening, endpoint.Status);
                Assert.Equal(payloads.Length + 1, endpoint.MessagesReceived);

                await manager.StopAsync(desc.ReceiverId);
                MllpFrameReader captured = new();
                captured.Append(fs.File.ReadAllBytes(CapturePath));
                List<byte[]> frames = [];
                while (captured.TryRead(out byte[] frame))
                {
                    frames.Add(frame);
                }

                // Byte for byte, including what is not UTF-8: the capture is evidence of what arrived.
                Assert.Equal([.. payloads, Encoding.UTF8.GetBytes(Healthy)], frames);
            },
            Describe,
            cases: 150);

    #endregion
}
