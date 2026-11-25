namespace SynapticLens.Api.Tests.Common;

/// <summary>
/// A stream whose every read fails the way a broken pipe does.
/// </summary>
/// <remarks>
/// Hand-written, and the documented exception to NSubstitute first: the read the code under test makes returns a
/// <see cref="ValueTask{TResult}"/>, which NSubstitute's fluent arrange cannot express without tripping CA2012,
/// and in-source suppression is banned here.
/// </remarks>
internal sealed class BrokenPipeStream : Stream
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public override bool CanRead
        => true;

    public override bool CanSeek
        => false;

    public override bool CanWrite
        => false;

    public override long Length
        => throw new NotSupportedException();

    public override long Position
    {
        get
            => throw new NotSupportedException();
        set
            => throw new NotSupportedException();
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => ValueTask.FromException<int>(new IOException("The pipe has been ended."));

    public override int Read(byte[] buffer, int offset, int count)
        => throw new IOException("The pipe has been ended.");

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin)
        => throw new NotSupportedException();

    public override void SetLength(long value)
        => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
        => throw new NotSupportedException();

    #endregion
}
