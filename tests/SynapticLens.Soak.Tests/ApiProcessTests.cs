using System.Diagnostics;
using SynapticLens.Soak.Tests.Common;

namespace SynapticLens.Soak.Tests;

/// <summary>
/// The harness's hold on the Api it soaks. The Api stops when its standard input ends, so that input has to be the
/// harness's to hold — never the shell's, which from a non-interactive shell has ended before the soak begins.
/// </summary>
/// <remarks>
/// End to end through the real apphost, because the property is about which process owns a pipe and not about a
/// class. Every test reaps the Api through <see cref="ApiProcess.DisposeAsync"/>, which kills the whole tree.
/// </remarks>
public class ApiProcessTests
{
    #region Non-Public Data Members

    // An Api that is going to stop on an ended stdin does so within a second of its handshake. Five is what it is
    // given, and the assertion is only that it did not stop in that time — never that anything was quick.
    private static readonly TimeSpan StopWindow = TimeSpan.FromSeconds(5);

    // Generous for a loaded CI runner, and a bound rather than a wait: the stop itself takes a moment.
    private static readonly TimeSpan ExitBound = TimeSpan.FromSeconds(15);

    #endregion

    #region Non-Public Properties/Methods

    // The ProjectReference copies the apphost beside the test assembly, under the platform's file name.
    private static string Apphost()
        => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "SynapticLens.Api.exe" : "SynapticLens.Api");

    private static async Task<ApiProcess> StartUnderAnEndedStandardInputAsync()
    {
        using EndedStandardInput ended = EndedStandardInput.Install();
        return await ApiProcess.StartAsync(Apphost(), CancellationToken.None);
    }

    private static async Task<bool> ExitsWithinAsync(Process process, TimeSpan window)
    {
        try
        {
            await process.WaitForExitAsync().WaitAsync(window);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// Started with an inherited stdin that has already ended, the Api is still running after its handshake, and
    /// is gone once the harness disposes it.
    /// </summary>
    [Fact]
    public async Task TheApiOutlivesAnEndedStandardInputUntilItIsDisposed()
    {
        ApiProcess api = await StartUnderAnEndedStandardInputAsync();
        using Process watched = Process.GetProcessById(api.Process.Id);
        await using (api)
        {
            Assert.False(
                await ExitsWithinAsync(api.Process, StopWindow),
                "The Api stopped after its handshake, so it read the shell's ended stdin rather than the harness's.");
        }

        Assert.True(watched.HasExited);
    }

    /// <summary>
    /// The harness's end of the Api's stdin is what keeps it running: when that end closes, as the operating system
    /// closes it for a harness that crashed, the Api stops with success.
    /// </summary>
    [Fact]
    public async Task TheApiStopsWhenTheHarnessEndOfItsStandardInputCloses()
    {
        await using ApiProcess api = await StartUnderAnEndedStandardInputAsync();

        api.Process.StandardInput.Close();
        await api.Process.WaitForExitAsync().WaitAsync(ExitBound);

        Assert.Equal(0, api.Process.ExitCode);
    }

    #endregion
}
