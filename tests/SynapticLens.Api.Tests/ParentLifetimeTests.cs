using System.IO.Pipes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SynapticLens.Api.Tests.Common;

namespace SynapticLens.Api.Tests;

/// <summary>
/// The watch that stops the API when the process that spawned it goes away: what ends it, and what does not.
/// </summary>
/// <remarks>
/// Run against a real operating-system pipe, because the property that matters is that the end of a pipe reads as
/// zero — a memory stream would prove the loop, and not that closing the writer is what a parent's death looks
/// like from this side. <c>ParentDeathProcessTests</c> covers the same thing through the real apphost.
/// </remarks>
public class ParentLifetimeTests
{
    #region Non-Public Data Members

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    #endregion

    #region Non-Public Properties/Methods

    // The pipe's name is short on purpose; do not make it more descriptive. Off Windows, .NET implements a named pipe
    // as a Unix domain socket at $TMPDIR/CoreFxPipe_<name>, and macOS caps that path at 104 characters. A Mac's
    // per-user TMPDIR is about 49 characters, so a long name makes the server stream's constructor throw before the
    // test reaches the behaviour it is about — and only on a Mac, because Linux's /tmp leaves room for anything.
    // PipeNameFitsTheSocketPathLimitUnderAMacTmpdir holds it there on every platform.
    private static string NewPipeName()
        => $"sl-plt-{Guid.NewGuid().ToString("N")[..16]}";

    // A named pipe, because an anonymous one cannot be handed to a reader in the same process without the writer
    // keeping a copy of the read handle alive. The reader sees the end of the stream when the writer closes, which
    // is the property under test.
    private static async Task<(NamedPipeServerStream Writer, NamedPipeClientStream Reader)> OpenPipeAsync()
    {
        string name = NewPipeName();
        NamedPipeServerStream writer = new(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        NamedPipeClientStream reader = new(".", name, PipeDirection.In, PipeOptions.Asynchronous);
        await Task.WhenAll(writer.WaitForConnectionAsync(), reader.ConnectAsync()).WaitAsync(Bound);
        return (writer, reader);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// The writer closing is the parent going away, and it asks the host to stop — once.
    /// </summary>
    [Fact]
    public async Task ClosingTheWriterStopsTheHostOnce()
    {
        (NamedPipeServerStream writer, NamedPipeClientStream reader) = await OpenPipeAsync();
        using NamedPipeClientStream input = reader;
        IHostApplicationLifetime lifetime = Substitute.For<IHostApplicationLifetime>();
        Task watch = ParentLifetime.StopWhenInputEndsAsync(input, lifetime, NullLogger.Instance);

        await writer.DisposeAsync();
        await watch.WaitAsync(Bound);

        lifetime.Received(1).StopApplication();
    }

    /// <summary>
    /// Bytes from the parent are discarded and are not an instruction to stop: only the end of the stream means
    /// anything.
    /// </summary>
    /// <remarks>
    /// The absence of a stop is asserted after a short wait, because there is nothing to wait <i>for</i>; the stop
    /// that must still arrive once the writer closes is what shows the loop was alive and reading throughout.
    /// </remarks>
    [Fact]
    public async Task BytesWrittenBeforeTheCloseAreDiscardedRatherThanTreatedAsAStop()
    {
        (NamedPipeServerStream writer, NamedPipeClientStream reader) = await OpenPipeAsync();
        using NamedPipeClientStream input = reader;
        IHostApplicationLifetime lifetime = Substitute.For<IHostApplicationLifetime>();
        Task watch = ParentLifetime.StopWhenInputEndsAsync(input, lifetime, NullLogger.Instance);

        await writer.WriteAsync(new byte[1024]);
        await writer.FlushAsync();
        await Task.WhenAny(watch, Task.Delay(TimeSpan.FromMilliseconds(300)));

        Assert.False(watch.IsCompleted);
        lifetime.DidNotReceive().StopApplication();

        await writer.DisposeAsync();
        await watch.WaitAsync(Bound);

        lifetime.Received(1).StopApplication();
    }

    /// <summary>
    /// A pipe whose other side has gone surfaces as an <see cref="IOException"/> on some platforms, and reads as
    /// the same end.
    /// </summary>
    [Fact]
    public async Task AReadThatThrowsAnIoExceptionAlsoStopsTheHost()
    {
        IHostApplicationLifetime lifetime = Substitute.For<IHostApplicationLifetime>();

        await ParentLifetime.StopWhenInputEndsAsync(new BrokenPipeStream(), lifetime, NullLogger.Instance)
            .WaitAsync(Bound);

        lifetime.Received(1).StopApplication();
    }

    /// <summary>
    /// The pipe the other tests open fits macOS's 104-character socket path under a Mac's per-user TMPDIR, with
    /// room to spare.
    /// </summary>
    /// <remarks>
    /// Asserted against the Mac's path shape rather than this machine's TMPDIR, so that a name grown too long fails
    /// on Linux CI too, where <c>/tmp</c> would otherwise hide it.
    /// </remarks>
    [Fact]
    public void PipeNameFitsTheSocketPathLimitUnderAMacTmpdir()
    {
        string socketPath = "/var/folders/xx/xxxxxxxxxxxxxxxxxxxxxxxxxxxxxx/T/CoreFxPipe_" + NewPipeName();

        Assert.True(socketPath.Length <= 90, $"'{socketPath}' is {socketPath.Length} characters.");
    }

    #endregion
}
