namespace SynapticLens.Hl7.Receiver.Models;

/// <summary>
/// What a capture does once it is holding as many files as it is allowed to.
/// </summary>
public enum WhenCaptureFull
{
    /// <summary>
    /// Retire the oldest file to make room — a true circular buffer.
    /// </summary>
    /// <remarks>
    /// Right for soak and long-run testing, where what happened recently is what matters and an unattended
    /// receiver must never fill the disk. The cost is explicit: the beginning of a long capture is gone, so this
    /// is the wrong mode for catching something that only happens at startup.
    /// </remarks>
    DropOldest,

    /// <summary>
    /// Stop writing and keep what is already captured.
    /// </summary>
    /// <remarks>
    /// Right when the *first* occurrence is the interesting one. The receiver goes on receiving, parsing,
    /// validating and showing messages — only the capture stops — and it reports
    /// <see cref="CaptureState.Full"/> so that is visible rather than silent.
    /// </remarks>
    StopCapturing,
}

/// <summary>
/// How a capture is bounded: when to start a new file, and how many to keep.
/// </summary>
/// <remarks>
/// Rotation is <b>off</b> unless <see cref="MaxFileBytes"/> is set, in which case the capture is the single
/// unbounded file it has always been — the existing behaviour is the no-policy path rather than a special case.
/// </remarks>
public sealed record CaptureRotation
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Start a new file once the current one reaches this many bytes. Null disables rotation entirely.
    /// </summary>
    /// <remarks>
    /// A file rolls <em>before</em> a message that would exceed this is written, never part-way through one — a
    /// capture split across two files mid-message would not re-import. The consequence is deliberate: a single
    /// message larger than this gets a file to itself, and that file exceeds the limit. Never split, never
    /// dropped.
    /// </remarks>
    public long? MaxFileBytes { get; init; }

    /// <summary>
    /// Keep at most this many capture files. Null keeps every file, rolling forever.
    /// </summary>
    /// <remarks>
    /// With no cap there is nothing to be full of, so <see cref="WhenFull"/> never applies.
    /// </remarks>
    public int? MaxFiles { get; init; }

    /// <summary>
    /// What to do once <see cref="MaxFiles"/> files exist.
    /// </summary>
    public WhenCaptureFull WhenFull { get; init; } = WhenCaptureFull.DropOldest;

    #endregion
}

/// <summary>
/// Whether a receiver is currently capturing to disk.
/// </summary>
/// <remarks>
/// Published because a capture that stops — full under <see cref="WhenCaptureFull.StopCapturing"/>, or failed —
/// would otherwise be invisible: a receiver that has quietly stopped recording looks exactly like one that is
/// recording fine. Naming the state is what makes that a reportable condition rather than a surprise found later
/// in an incomplete capture.
/// </remarks>
public enum CaptureState
{
    /// <summary>
    /// No capture file was configured.
    /// </summary>
    Off,

    /// <summary>
    /// Capturing normally.
    /// </summary>
    Writing,

    /// <summary>
    /// The file set is full and the policy is to stop, so nothing further is being written.
    /// </summary>
    Full,

    /// <summary>
    /// A capture file could not be opened or written, so nothing further is being written.
    /// </summary>
    /// <remarks>
    /// Latched, as <see cref="Full"/> is, rather than retried per message: the usual causes — a full disk, a
    /// locked file, a folder that is really a file — outlast the next message, so a retry would fail again and
    /// report again, once per message received. The reason is the receiver's <c>Failure</c>, reported once.
    /// </remarks>
    Failed,
}
