using PatiRota.Web.Contracts;

namespace PatiRota.Web.Infrastructure;

public sealed class ClinicExceptionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try { await next(context); }
        catch (ClinicException ex) when (!context.Response.HasStarted)
        {
            context.Response.StatusCode = ex.StatusCode;
            await Results.Problem(statusCode: ex.StatusCode, title: ex.Message).ExecuteAsync(context);
        }
    }
}
