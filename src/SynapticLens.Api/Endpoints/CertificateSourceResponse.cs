using SynapticLens.Core.Net;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// The certificates this platform can offer, and what kind of thing they were read from.
/// </summary>
/// <remarks>
/// It reports the source and not only the items, because a bare list cannot express the state a picker most
/// needs to explain. An empty list means three different things — nothing is installed, this platform reads a
/// directory that is empty, or the request failed — and a bare list makes the first two look identical. A client
/// distinguishes them from <see cref="Kind"/> and <see cref="Location"/>, and the third from the request itself
/// failing.
/// <para>
/// No prose, for the reason <c>ProfileCatalogueResponse</c> gives: wording composed here could only ever be
/// English, so <see cref="Kind"/> is a discriminator the renderer names from its own catalogue.
/// <see cref="Location"/> is a path rather than a sentence, and is data.
/// </para>
/// </remarks>
/// <param name="Kind">What the source reads — the OS store, or a directory of files.</param>
/// <param name="Location">
/// The directory a file-based source reads, or null where there is no path worth showing. This is what lets an
/// empty picker say where to put a certificate instead of simply offering nothing.
/// </param>
/// <param name="Certificates">
/// Every certificate the source can offer. Each carries both the id this source selects on and the
/// certificate's own thumbprint, which are the same string only for the OS store.
/// </param>
public sealed record CertificateSourceResponse(
    CertificateSourceKind Kind,
    string? Location,
    IReadOnlyList<CertificateInfo> Certificates);
