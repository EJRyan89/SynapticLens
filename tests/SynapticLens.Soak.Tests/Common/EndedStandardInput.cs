using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SynapticLens.Soak.Tests.Common;

/// <summary>
/// This process's standard input, replaced until disposal by a pipe that has already ended — the stdin a
/// non-interactive shell hands a process, and so the one every child that does not redirect its own inherits.
/// </summary>
/// <remarks>
/// The swap is of the process-wide handle — <c>STD_INPUT_HANDLE</c> on Windows, descriptor 0 elsewhere — because
/// that is what <see cref="System.Diagnostics.Process"/> gives a child whose stdin is not redirected. A test host's
/// own stdin is whatever launched it, a console at a desk and an ended pipe on a CI runner, so a test that left it
/// alone would pass or fail by where it ran. Nothing else in this assembly starts a process or reads stdin, so the
/// swap disturbs no other test; it is still held only as long as the caller needs it.
/// </remarks>
internal sealed class EndedStandardInput : IDisposable
{
    #region Non-Public Data Members

    private const int StdInputHandle = -10;
    private const int StdInDescriptor = 0;

    private readonly SafePipeHandle _readEnd;
    private readonly nint _saved;

    #endregion

    #region Non-Public Properties/Methods

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetStdHandle(int nStdHandle, nint hHandle);

    [DllImport("libc", SetLastError = true)]
    private static extern int dup(int fd);

    [DllImport("libc", SetLastError = true)]
    private static extern int dup2(int oldfd, int newfd);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int fd);

    private EndedStandardInput(SafePipeHandle readEnd, nint saved)
    {
        _readEnd = readEnd;
        _saved = saved;
    }

    private static void Check(bool succeeded)
    {
        if (!succeeded)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Makes this process's standard input a pipe whose writer is already closed.
    /// </summary>
    /// <returns>The swap, which puts the original back when disposed.</returns>
    public static EndedStandardInput Install()
    {
        SafePipeHandle readEnd;
        using (AnonymousPipeServerStream writer = new(PipeDirection.Out, HandleInheritability.Inheritable))
        {
            // Read before the writer is disposed, which then leaves this end open: a handle once handed out is
            // the caller's to close.
            readEnd = writer.ClientSafePipeHandle;
        }

        nint raw = readEnd.DangerousGetHandle();
        if (OperatingSystem.IsWindows())
        {
            nint saved = GetStdHandle(StdInputHandle);
            Check(SetStdHandle(StdInputHandle, raw));
            return new EndedStandardInput(readEnd, saved);
        }

        int savedDescriptor = dup(StdInDescriptor);
        Check(savedDescriptor >= 0);
        Check(dup2((int)raw, StdInDescriptor) >= 0);
        return new EndedStandardInput(readEnd, savedDescriptor);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            Check(SetStdHandle(StdInputHandle, _saved));
        }
        else
        {
            Check(dup2((int)_saved, StdInDescriptor) >= 0);
            Check(close((int)_saved) == 0);
        }

        _readEnd.Dispose();
    }

    #endregion
}
