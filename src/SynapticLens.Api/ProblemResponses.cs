using Microsoft.AspNetCore.Diagnostics;
using SynapticLens.Core.Refusals;

namespace SynapticLens.Api;

/// <summary>
/// How a thrown exception becomes an RFC 9457 problem response — the three hooks the framework's own exception
/// handler and problem-details service are configured with in <c>Program.cs</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only a <see cref="RefusalException"/> speaks.</b> Its type picks the status, its
/// <see cref="RefusalException.Kind"/> and <see cref="RefusalException.Parameters"/> become the <c>kind</c> and
/// <c>params</c> extensions a renderer composes its own sentence from, and its message becomes <c>detail</c>.
/// Everything else is a 500 with no <c>detail</c> and no <c>kind</c> at all: a built-in exception's message is
/// written for whoever wrote the call, the same types are raised by genuine faults, and a renderer shows its own
/// translated fallback when there is nothing to show.
/// </para>
/// <para>
/// Configuration rather than a hand-written <c>IExceptionHandler</c>, because the framework already has a hook for
/// each decision — a status per exception, a customization per problem, and whether an exception is worth an
/// error log — and a handler would re-implement the writing the problem-details service already does.
/// </para>
/// </remarks>
internal static class ProblemResponses
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The status a thrown exception is answered with.
    /// </summary>
    internal static int StatusFor(Exception exception)
        => exception switch
        {
            NotFoundRefusal => StatusCodes.Status404NotFound,
            InvalidStateRefusal => StatusCodes.Status409Conflict,
            InvalidRequestRefusal => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status500InternalServerError,
        };

    /// <summary>
    /// Names a refusal and puts its sentence in <c>detail</c>, and leaves every other problem as it was built.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Runs for every problem the service writes, including those the framework builds itself for a body that
    /// does not bind or a missing token — which carry no exception and so get no <c>kind</c>.
    /// </para>
    /// <para>
    /// <b><c>detail</c> stays alongside the kind rather than giving way to it.</b> It is the only thing that can
    /// be shown for a kind whose reader has no sentence written for it — the generator's are exactly that today —
    /// so dropping it would make naming a failure cost the ability to report it.
    /// </para>
    /// </remarks>
    internal static void Customize(ProblemDetailsContext context)
    {
        if (context.Exception is not RefusalException refusal)
        {
            return;
        }

        context.ProblemDetails.Detail = refusal.Message;
        // The kind is written as the string the domain named, not as a FailureKind: the enum is the contract's
        // vocabulary and the two are held equal by FailureKindVocabularyTests, so parsing here would only add a
        // failure mode where a kind the test already forbids becomes a 500 instead of the refusal it is.
        context.ProblemDetails.Extensions["kind"] = refusal.Kind;
        if (refusal.Parameters.Count > 0)
        {
            context.ProblemDetails.Extensions["params"] = refusal.Parameters;
        }
    }

    /// <summary>
    /// Whether the exception handler skips its error log for <paramref name="context"/>'s exception.
    /// </summary>
    /// <remarks>
    /// A refusal is a caller asking for something that cannot be done, which is the API working. Logging it as an
    /// unhandled error would bury the faults that are.
    /// </remarks>
    internal static bool SuppressDiagnostics(ExceptionHandlerSuppressDiagnosticsContext context)
        => context.Exception is RefusalException;

    #endregion

    #region Public Interface

    #endregion
}
