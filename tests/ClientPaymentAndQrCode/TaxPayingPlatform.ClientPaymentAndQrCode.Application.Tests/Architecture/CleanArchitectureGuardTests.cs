using System.Reflection;
using NetArchTest.Rules;
using TaxPayingPlatform.ClientPaymentAndQrCode.Application.DTOs;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Aggregates;
using TaxPayingPlatform.ClientPaymentAndQrCode.Domain.Exceptions;
using TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure;
using Xunit;

namespace TaxPayingPlatform.ClientPaymentAndQrCode.Application.Tests.Architecture;

public sealed class CleanArchitectureGuardTests
{
    private static readonly Assembly DomainAssembly = typeof(TaxPaymentInstruction).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(TaxPaymentInstructionDto).Assembly;
    private static readonly Assembly InfrastructureAssembly =
        typeof(TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure.DependencyInjection).Assembly;

    // FF-01: Technology purity of the Domain layer
    [Fact]
    public void FF01_Domain_Should_Not_Depend_On_Outer_Layers_Or_Infrastructure_Frameworks()
    {
        TestResult result = Types.InAssembly(DomainAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "TaxPayingPlatform.ClientPaymentAndQrCode.Application",
                "TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure",
                "TaxPayingPlatform.ClientPaymentAndQrCode.Presentation",
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore",
                "System.Net.Http",
                "Confluent.Kafka",
                "System.ComponentModel.DataAnnotations",
                "System.Text.Json")
            .GetResult();

        Assert.True(
            result.IsSuccessful,
            $"FF-01 violated! Forbidden dependencies in Domain: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    // FF-02: Encapsulation of invariants (no public setters on entities, aggregates, or Value Objects)
    [Fact]
    public void FF02_Domain_Types_Should_Not_Have_Public_Property_Setters()
    {
        var propertiesWithPublicSetters = DomainAssembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && !t.IsSubclassOf(typeof(Exception)))
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Where(p => p.SetMethod is not null && p.SetMethod.IsPublic)
            .Select(p => $"{p.DeclaringType?.Name}.{p.Name}")
            .ToList();

        Assert.True(
            propertiesWithPublicSetters.Count == 0,
            $"FF-02 violated! Public setters found in Domain: {string.Join(", ", propertiesWithPublicSetters)}");
    }

    // FF-02: Domain types must not expose mutable collections (e.g. List<T>) publicly
    [Fact]
    public void FF02_Domain_Types_Should_Not_Expose_Mutable_List_Collections()
    {
        var mutableListProperties = DomainAssembly.GetTypes()
            .Where(t => t.IsClass && !t.IsAbstract && !t.IsSubclassOf(typeof(Exception)))
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Where(p => p.PropertyType.IsGenericType
                        && p.PropertyType.GetGenericTypeDefinition() == typeof(List<>))
            .Select(p => $"{p.DeclaringType?.Name}.{p.Name}")
            .ToList();

        Assert.True(
            mutableListProperties.Count == 0,
            $"FF-02 violated! Mutable List<T> properties found in Domain: {string.Join(", ", mutableListProperties)}");
    }

    // FF-02: All concrete domain exceptions inherit from DomainException and are sealed
    [Fact]
    public void FF02_Domain_Exceptions_Should_Inherit_From_DomainException_And_Be_Sealed()
    {
        TestResult result = Types.InAssembly(DomainAssembly)
            .That()
            .ResideInNamespaceMatching(@"\.Domain\.Exceptions")
            .And()
            .AreNotAbstract()
            .Should()
            .Inherit(typeof(DomainException))
            .And()
            .BeSealed()
            .GetResult();

        Assert.True(
            result.IsSuccessful,
            $"FF-02 violated! Invalid DomainException classes: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    // FF-03: Application layer dependency isolation
    [Fact]
    public void FF03_Application_Should_Not_Depend_On_Infrastructure_Presentation_Or_Frameworks()
    {
        TestResult result = Types.InAssembly(ApplicationAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "TaxPayingPlatform.ClientPaymentAndQrCode.Infrastructure",
                "TaxPayingPlatform.ClientPaymentAndQrCode.Presentation",
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore")
            .GetResult();

        Assert.True(
            result.IsSuccessful,
            $"FF-03 violated! Application layer dependency violation: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    // FF-03: CQRS handler encapsulation (internal sealed, resolved via AddApplication())
    [Fact]
    public void FF03_Application_Cqrs_Handlers_Should_Be_Internal_Sealed()
    {
        TestResult result = Types.InAssembly(ApplicationAssembly)
            .That()
            .HaveNameEndingWith("CommandHandler")
            .Or()
            .HaveNameEndingWith("QueryHandler")
            .Should()
            .NotBePublic()
            .And()
            .BeSealed()
            .GetResult();

        Assert.True(
            result.IsSuccessful,
            $"FF-03 violated! CQRS handlers must be internal sealed: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    // FF-04: Infrastructure repositories, DbContext, and all ACL types must be internal sealed
    [Fact]
    public void FF04_Infrastructure_Acl_And_Persistence_Types_Should_Be_Internal_Sealed()
    {
        TestResult result = Types.InAssembly(InfrastructureAssembly)
            .That()
            .ResideInNamespaceMatching(@"\.Infrastructure\.Acl")
            .Or()
            .HaveNameEndingWith("Repository")
            .Or()
            .HaveNameEndingWith("DbContext")
            .Should()
            .NotBePublic()
            .And()
            .BeSealed()
            .GetResult();

        Assert.True(
            result.IsSuccessful,
            $"FF-04 violated! Infrastructure/ACL types must be internal sealed: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }

    // FF-04: Foreign *_DTO structures must never leak into Domain or Application
    [Fact]
    public void FF04_Domain_And_Application_Should_Not_Leak_Foreign_Acl_Dtos()
    {
        var leakedForeignDtos = new[] { DomainAssembly, ApplicationAssembly }
            .SelectMany(a => a.GetTypes())
            .Where(t => t.Name.EndsWith("_DTO", StringComparison.Ordinal)
                        || (t.Namespace?.Contains(".Infrastructure.Acl", StringComparison.Ordinal) ?? false))
            .Select(t => t.FullName)
            .ToList();

        Assert.True(
            leakedForeignDtos.Count == 0,
            $"FF-04 violated! Foreign ACL DTOs leaked into Domain/Application: {string.Join(", ", leakedForeignDtos)}");
    }

    // FF-05: Strict isolation between microservices in TaxPayingPlatform.slnx
    [Fact]
    public void FF05_ClientPaymentAndQrCode_Should_Not_Reference_Other_Microservices_Directly()
    {
        TestResult result = Types.InAssemblies(new[] { DomainAssembly, ApplicationAssembly, InfrastructureAssembly })
            .That()
            .ResideInNamespaceStartingWith("TaxPayingPlatform.ClientPaymentAndQrCode")
            .ShouldNot()
            .HaveDependencyOnAny(
                "TaxPayingPlatform.TaxObligationManagement",
                "TaxPayingPlatform.MultichannelNotification")
            .GetResult();

        Assert.True(
            result.IsSuccessful,
            $"FF-05 violated! Cross-microservice reference detected: {string.Join(", ", result.FailingTypeNames ?? [])}");
    }
}
