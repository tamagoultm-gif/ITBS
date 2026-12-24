using ITBS.Application.Abstractions;
using ITBS.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace ITBS.API.Controllers;

[ApiController]
[Produces("application/json")]
public abstract class ApiControllerBase : ControllerBase
{
    protected ICurrentUser CurrentUser => HttpContext.RequestServices.GetRequiredService<ICurrentUser>();
    protected int UserId => CurrentUser.RequireUserId();
    protected UserRole Role => CurrentUser.Role ?? throw new UnauthorizedAccessException();

    /// <summary>Renvoie un fichier en interdisant la mise en cache (données personnelles).</summary>
    protected FileContentResult PrivateFile(byte[] content, string contentType, string fileName, bool inline = false)
    {
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate, private";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        var result = File(content, contentType, inline ? null : fileName);
        if (inline) Response.Headers.ContentDisposition = $"inline; filename=\"{Uri.EscapeDataString(fileName)}\"";
        return result;
    }
}
