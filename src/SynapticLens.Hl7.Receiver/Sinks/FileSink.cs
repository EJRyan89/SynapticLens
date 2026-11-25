using System.IO.Abstractions;
using System.Text;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Models;

namespace SynapticLens.Hl7.Receiver.Sinks;

/// <summary>
/// Appends each received message to a capture file, optionally rolling to a new file and retiring old ones.
/// Flushes per write so a capture survives a crash.
/// </summary>
/// <remarks>
/// It takes an <see cref="IFileSystem"/> rather than a single <see cref="Stream"/>, because rotation needs it
/// to *create* files, *enumerate* siblings and *delete* the oldest — and choosing which is oldest needs file
/// metadata. That is the same reason <c>MessageLibrary</c> takes the library rather than a hand-rolled seam.
/// What a stream would offer is kept all the same: <c>MockFileSystem</c> touches no
/// disk, so the tests still assert captured bytes directly rather than writing a file and reading it back.
/// </remarks>
public sealed class FileSink : ISink
{
    #region Non-Public Data Members

    private const byte Start = 0x0B, End1 = 0x1C, End2 = 0x0D;

    private readonly IFileSystem _fileSystem;
    private readonly string _basePath;
    private readonly FileFormat _format;
    private readonly CaptureRotation _rotation;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private Stream? _current;
    private long _currentBytes;
    private int _fileNumber;

    // The lowest index not yet retired. Tracked rather than rediscovered: scanning from 1 on every roll would
    // grow without bound over exactly the long runs a bounded capture exists for — a week-long soak reaches
    // five figures of retired files, and every roll would stat all of them to find the two that are left.
    private int _oldestFileNumber = 1;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The path of capture file <paramref name="number"/>. File 1 is the base path itself.
    /// </summary>
    /// <remarks>
    /// Siblings are derived from the configured path rather than the configuration naming a folder: the folder
    /// is implied, rotation-off stays literally the single file it always was, and there is no second path
    /// concept to keep consistent. The index is zero-padded so a listing reads in a sensible order.
    /// <para>
    /// <b>Roll order is the number, never a sort of the names.</b> Ordinally <c>capture-0002.hl7</c> sorts
    /// <em>before</em> <c>capture.hl7</c>, because <c>-</c> (0x2D) precedes <c>.</c> (0x2E) — so a name sort puts
    /// the second file first and "retire the oldest" would delete the newest. <see cref="RetireOldest"/> works
    /// from a tracked index for exactly this reason; do not simplify it into a sorted directory listing.
    /// </para>
    /// </remarks>
    private string PathFor(int number)
    {
        if (number <= 1)
        {
            return _basePath;
        }

        string? folder = _fileSystem.Path.GetDirectoryName(_basePath);
        string stem = _fileSystem.Path.GetFileNameWithoutExtension(_basePath);
        string extension = _fileSystem.Path.GetExtension(_basePath);
        string name = $"{stem}-{number:D4}{extension}";
        return string.IsNullOrEmpty(folder) ? name : _fileSystem.Path.Combine(folder, name);
    }

    /// <summary>
    /// Retires the oldest files so that opening one more leaves at most <paramref name="max"/>.
    /// </summary>
    /// <remarks>
    /// A delete that fails is swallowed deliberately, and the index still advances. The file may be open in the
    /// operator's editor, or already gone; either way the receiver is still receiving, and letting a failed
    /// cleanup take the capture — or the connection — down would trade a small problem for a large one.
    /// Advancing regardless is what stops one undeletable file being retried on every roll forever.
    /// </remarks>
    private void RetireOldest(int max)
    {
        // +1 because a file is about to be opened: leaving `max` behind now would put us one over after it.
        int live = _fileNumber - _oldestFileNumber + 1;
        for (int i = 0; i < live - max + 1; i++)
        {
            try
            {
                _fileSystem.File.Delete(PathFor(_oldestFileNumber));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            _oldestFileNumber++;
        }
    }

    /// <summary>
    /// Opens the next capture file, retiring old ones per policy. False when the set is full and the policy is
    /// to stop, in which case nothing further is written.
    /// </summary>
    /// <remarks>
    /// Called only from inside <see cref="_gate"/>, so it is serialised against writes for free rather than
    /// needing a lock of its own.
    /// </remarks>
    private async Task<bool> RollAsync()
    {
        if (_current is not null)
        {
            await _current.DisposeAsync().ConfigureAwait(false);
            _current = null;
        }

        if (_rotation.MaxFiles is int max && _fileNumber >= max)
        {
            if (_rotation.WhenFull == WhenCaptureFull.StopCapturing)
            {
                State = CaptureState.Full;
                return false;
            }

            RetireOldest(max);
        }

        _fileNumber++;
        string path = PathFor(_fileNumber);

        // Create the folder the operator pointed at rather than failing because it is not there yet. Opening
        // was eager before rotation — it happened in the receiver's constructor, so a bad path failed the
        // *start* — and rolling makes it lazy, which would otherwise move that failure to the first message
        // and leave a receiver that looks started and captures nothing. Removing the failure beats moving it.
        string? folder = _fileSystem.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder) && !_fileSystem.Directory.Exists(folder))
        {
            _fileSystem.Directory.CreateDirectory(folder);
        }

        _current = _fileSystem.File.Open(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        _currentBytes = 0;
        return true;
    }

    /// <summary>
    /// Writes one encoded message, rolling first when it is due. Called only from inside <see cref="_gate"/>.
    /// </summary>
    private async Task WriteAsync(byte[] encoded, CancellationToken ct)
    {
        // Roll *before* writing rather than after exceeding, so a message is never split across two files —
        // a capture cut mid-message would not re-import. The `_currentBytes > 0` guard is what sends an
        // oversized message to a file of its own rather than to an empty one it would immediately roll out
        // of: whole and over the limit beats split or dropped.
        bool wouldExceed = _rotation.MaxFileBytes is long cap
            && _currentBytes > 0
            && _currentBytes + encoded.Length > cap;

        if ((_current is null || wouldExceed) && !await RollAsync().ConfigureAwait(false))
        {
            return;
        }

        await _current!.WriteAsync(encoded, ct).ConfigureAwait(false);
        await _current.FlushAsync(ct).ConfigureAwait(false);
        _currentBytes += encoded.Length;
    }

    /// <summary>
    /// Lets go of the open capture file once the capture has failed.
    /// </summary>
    /// <remarks>
    /// A failed sink never writes again, so keeping the handle would only hold the file locked against the
    /// operator for the rest of the receiver's life. Closing it can fail for the same reason the write did —
    /// disposing flushes what is still buffered — and that second failure is swallowed deliberately: the first
    /// one is already the report, and the handle is released either way.
    /// </remarks>
    private async Task ReleaseCurrentAsync()
    {
        if (_current is null)
        {
            return;
        }

        try
        {
            await _current.DisposeAsync().ConfigureAwait(false);
        }
        catch (IOException) { }

        _current = null;
    }

    private byte[] Encode(byte[] raw)
        => _format == FileFormat.RawMllp
            ? [Start, .. raw, End1, End2]
            : [.. raw, .. Encoding.UTF8.GetBytes("\n")];

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates a sink that appends each message to <paramref name="basePath"/>, rolling per
    /// <paramref name="rotation"/>.
    /// </summary>
    /// <param name="fileSystem">The file system to capture into.</param>
    /// <param name="basePath">The first capture file; any rolled files are named beside it.</param>
    /// <param name="format">Whether each message is MLLP-framed or written newline-delimited.</param>
    /// <param name="rotation">
    /// When to roll and how many files to keep. A default instance means no rotation — one unbounded file,
    /// which is what a capture was before rotation existed.
    /// </param>
    public FileSink(IFileSystem fileSystem, string basePath, FileFormat format, CaptureRotation rotation)
    {
        _fileSystem = fileSystem;
        _basePath = basePath;
        _format = format;
        _rotation = rotation;
    }

    /// <summary>
    /// Whether this sink is still writing, or has stopped because its file set is full or a write failed.
    /// </summary>
    /// <remarks>
    /// Both stopped states latch for the sink's life. A failure is thrown out of the one
    /// <see cref="OnMessageAsync"/> call that met it, carrying the reason; every later call returns without
    /// writing, so the failure is reported once.
    /// </remarks>
    public CaptureState State { get; private set; } = CaptureState.Writing;

    /// <inheritdoc/>
    public async Task OnMessageAsync(ParsedMessage parsed, byte[] raw, CancellationToken ct = default)
    {
        byte[] encoded = Encode(raw);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (State is CaptureState.Full or CaptureState.Failed)
            {
                return;
            }

            await WriteAsync(encoded, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Latch, then let this one exception carry the reason out. Every later message returns above without
            // touching the file system, so a failure is reported once rather than once per message received.
            State = CaptureState.Failed;
            await ReleaseCurrentAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_current is not null)
        {
            await _current.DisposeAsync().ConfigureAwait(false);
        }

        _gate.Dispose();
    }

    #endregion
}
