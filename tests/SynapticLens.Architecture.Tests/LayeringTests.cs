using System.Reflection;
using NetArchTest.Rules;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Generator;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// Enforces the dependency direction of the solution as executable rules: the domain/library layers
/// stay framework-agnostic and never reach "up" toward the services or the API host.
/// </summary>
public class LayeringTests
{
    #region Non-Public Data Members

    private static readonly Assembly Core = typeof(TransportFactory).Assembly;
    private static readonly Assembly Hl7Core = typeof(Hl7Parser).Assembly;
    private static readonly Assembly Hl7Generator = typeof(Hl7MessageGenerator).Assembly;

    #endregion

    #region Non-Public Properties/Methods

    private static void AssertNoDependency(Assembly assembly, params string[] forbidden)
    {
        TestResult result = Types.InAssembly(assembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbidden)
            .GetResult();

        Assert.True(
            result.IsSuccessful,
            $"{assembly.GetName().Name} must not depend on [{string.Join(", ", forbidden)}]. Offenders: " +
            string.Join(", ", result.FailingTypeNames ?? Enumerable.Empty<string>()));
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void CoreDependsOnNoHigherLayer()
        => AssertNoDependency(Core, "SynapticLens.Hl7", "SynapticLens.Api");

    [Fact]
    public void Hl7CoreDependsOnNoServiceOrApi()
        => AssertNoDependency(
            Hl7Core,
            "SynapticLens.Api",
            "SynapticLens.Hl7.Analyzer",
            "SynapticLens.Hl7.Generator",
            "SynapticLens.Hl7.Simulator",
            "SynapticLens.Hl7.Receiver",
            "SynapticLens.Hl7.Worker");

    [Fact]
    public void GeneratorIsAnIndependentSiblingDomain()
        => AssertNoDependency(
            Hl7Generator,
            "SynapticLens.Api",
            "SynapticLens.Hl7.Analyzer",
            "SynapticLens.Hl7.Simulator",
            "SynapticLens.Hl7.Receiver");

    [Fact]
    public void DomainLibrariesDoNotReferenceAspNetCore()
    {
        AssertNoDependency(Hl7Core, "Microsoft.AspNetCore");
        AssertNoDependency(Hl7Generator, "Microsoft.AspNetCore");
    }

    /// <summary>
    /// Core is allowed ASP.NET Core in exactly two types, and this pins the list.
    /// </summary>
    /// <remarks>
    /// Kestrel hosts the HTTP transport's Server role. <c>HttpListener</c> cannot be given a certificate by the
    /// application (HTTPS needs one bound to the port with <c>netsh http add sslcert</c>), cannot demand a
    /// client certificate, and cannot bind port 0 — so <c>ServerCertThumbprint</c> and <c>RequireClientCert</c>
    /// were accepted and silently ignored on that transport, and it could not be tested in-process.
    /// <para>
    /// Core gets a named list rather than an exemption from the blanket rule, and that is the point: an equality
    /// assertion fails both when a third type reaches for the framework and when one of these two stops needing
    /// it, so the allowance cannot quietly spread through the protocol-agnostic layer.
    /// </para>
    /// </remarks>
    [Fact]
    public void OnlyTheHttpTransportReachesForAspNetCore()
    {
        TestResult result = Types.InAssembly(Core)
            .ShouldNot()
            .HaveDependencyOnAny("Microsoft.AspNetCore")
            .GetResult();

        // Compiler-generated async state machines are nested inside their declaring type, so the '+' is trimmed
        // to report the type a reader would recognise.
        string[] offenders = [.. (result.FailingTypeNames ?? [])
            .Select(name => name.Split('+')[0])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

        Assert.Equal(
            ["SynapticLens.Core.Net.HttpServerChannel", "SynapticLens.Core.Net.HttpTransport"],
            offenders);
    }

    #endregion
}
