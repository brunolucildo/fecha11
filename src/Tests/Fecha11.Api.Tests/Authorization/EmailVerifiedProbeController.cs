using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fecha11.Api.Tests.Authorization;

/// <summary>
/// Controller de prova só do assembly de teste (Fatia 3 da spec 0002, R7):
/// como ainda não existe nenhum endpoint de produção protegido pela policy
/// <see cref="Policies.EmailVerified"/> (login é spec 0003), esta rota serve
/// só para provar o gate de acesso de ponta a ponta. Registrada via
/// <c>WebApplicationFactory.ConfigureTestServices(...).AddApplicationPart(...)</c>
/// — nunca descoberta num host de produção, que nunca referencia o assembly
/// de teste.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class EmailVerifiedProbeController : ControllerBase
{
    [HttpGet("/api/v1/_test/email-verified-probe")]
    public IActionResult Get() => Ok();
}
