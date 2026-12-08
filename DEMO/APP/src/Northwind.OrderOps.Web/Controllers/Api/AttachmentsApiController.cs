using Microsoft.AspNetCore.Mvc;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Controllers.Api;

[ApiController]
[Route("api/attachments")]
[IgnoreAntiforgeryToken]
public sealed class AttachmentsApiController(AttachmentService attachments, FeatureGate features) : ControllerBase
{
    private const string BaseUrl = "/api/attachments";

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AttachmentResponse>>> List(CancellationToken cancellationToken)
    {
        var items = await attachments.ListAsync(cancellationToken);
        return Ok(items.Select(info => AttachmentResponse.From(info, BaseUrl)).ToList());
    }

    /// <summary>Multipart upload, form field <c>file</c>. Accepts pdf, png and jpg up to the configured size.</summary>
    [HttpPost]
    [RequestSizeLimit(AttachmentService.RequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentService.RequestLimitBytes)]
    public async Task<IActionResult> Upload(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { ["file"] = ["Send the file in a multipart form field named 'file'."] }));
        }

        await using var stream = file.OpenReadStream();
        var result = await attachments.UploadAsync(file.FileName, stream, features.Persona.Id, cancellationToken);
        if (!result.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(result.Errors.ToDictionary(pair => pair.Key, pair => pair.Value)));
        }

        var body = AttachmentResponse.From(result.Value, BaseUrl);
        return Created(body.Url, body);
    }

    [HttpGet("{name}")]
    public async Task<IActionResult> Download(string name, CancellationToken cancellationToken)
    {
        var content = await attachments.OpenAsync(name, cancellationToken);
        if (content is null)
        {
            return NotFound(new ProblemDetails { Title = "Attachment not found", Detail = $"No attachment is named '{name}'.", Status = StatusCodes.Status404NotFound });
        }

        Response.RegisterForDisposeAsync(content);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content.Content, content.Info.ContentType, content.Info.OriginalName ?? content.Info.Name);
    }
}
