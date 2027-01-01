using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Modules.Cmdb.Application;
using Noetrum.Modules.Cmdb.Domain;
using static Noetrum.Modules.Cmdb.Api.CmdbEndpoints;

namespace Noetrum.Modules.Cmdb.Api;

internal static class AgreementEndpoints
{
    public static async Task<Ok<IReadOnlyList<SupplierDto>>> ListSuppliers(SupplierService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(cancellationToken));

    public static async Task<Results<Created<SupplierDto>, ValidationProblem, ProblemHttpResult>> CreateSupplier(
        SaveSupplierRequest request, SupplierService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.Value is { } supplier ? TypedResults.Created($"/api/v1/cmdb/suppliers/{supplier.Id}", supplier) : ToProblem<Created<SupplierDto>>(result.Error);
    }

    public static async Task<Results<Ok<SupplierDto>, ValidationProblem, ProblemHttpResult>> UpdateSupplier(
        Guid id, SaveSupplierRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, SupplierService service, CancellationToken cancellationToken) =>
        ToOk(await service.UpdateAsync(id, request, ifMatch, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> DeleteSupplier(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, SupplierService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(id, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();

    public static async Task<Results<Ok<AgreementList>, ValidationProblem, ProblemHttpResult>> List(
        AgreementKind? kind, Guid? supplierId, string? q, AgreementService service, CancellationToken cancellationToken) =>
        ToOk(await service.ListAsync(kind, supplierId, q, cancellationToken));

    public static async Task<Results<Ok<IReadOnlyList<AgreementSummary>>, NotFound>> OfItem(Guid id, AgreementService service, CancellationToken cancellationToken) =>
        await service.OfItemAsync(id, cancellationToken) is { } list ? TypedResults.Ok(list) : TypedResults.NotFound();

    public static async Task<Results<Ok<AgreementDto>, ValidationProblem, ProblemHttpResult>> Get(Guid id, AgreementService service, CancellationToken cancellationToken) =>
        ToOk(await service.GetAsync(id, cancellationToken));

    public static async Task<Results<Created<AgreementDto>, ValidationProblem, ProblemHttpResult>> Create(
        SaveAgreementRequest request, AgreementService service, CancellationToken cancellationToken)
    {
        var result = await service.CreateAsync(request, cancellationToken);
        return result.Value is { } agreement ? TypedResults.Created($"/api/v1/cmdb/agreements/{agreement.Id}", agreement) : ToProblem<Created<AgreementDto>>(result.Error);
    }

    public static async Task<Results<Ok<AgreementDto>, ValidationProblem, ProblemHttpResult>> Update(
        Guid id, SaveAgreementRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, AgreementService service, CancellationToken cancellationToken) =>
        ToOk(await service.UpdateAsync(id, request, ifMatch, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Delete(
        Guid id, [FromHeader(Name = "If-Match")] string? ifMatch, AgreementService service, CancellationToken cancellationToken) =>
        await service.DeleteAsync(id, ifMatch, cancellationToken) is { } error ? ToProblem<NoContent>(error) : TypedResults.NoContent();
}
