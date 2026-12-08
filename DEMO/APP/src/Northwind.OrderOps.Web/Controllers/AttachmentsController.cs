using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Northwind.OrderOps.Web.Configuration;
using Northwind.OrderOps.Web.Features;
using Northwind.OrderOps.Web.Models;
using Northwind.OrderOps.Web.Services;

namespace Northwind.OrderOps.Web.Controllers;

[Route("attachments")]
public sealed class AttachmentsController(
    AttachmentService attachments,
    OrderService orders,
    FeatureGate features,
    IOptionsMonitor<OrderOpsOptions> options) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(new AttachmentsViewModel(await attachments.ListAsync(cancellationToken), options.CurrentValue.MaxUploadBytes, new Dictionary<string, string[]>()));

    [HttpPost("upload")]
    [RequestSizeLimit(AttachmentService.RequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentService.RequestLimitBytes)]
    public async Task<IActionResult> Upload(IFormFile? file, CancellationToken cancellationToken)
    {
        ServiceResult<AttachmentInfo> result;
        if (file is null)
        {
            result = ServiceResult<AttachmentInfo>.Failure("file", "Choose a file to upload.");
        }
        else
        {
            await using var stream = file.OpenReadStream();
            result = await attachments.UploadAsync(file.FileName, stream, features.Persona.Id, cancellationToken);
        }

        if (result.Succeeded)
        {
            return RedirectToAction(nameof(Preview), new { name = result.Value.Name, uploaded = true });
        }

        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View("Index", new AttachmentsViewModel(await attachments.ListAsync(cancellationToken), options.CurrentValue.MaxUploadBytes, result.Errors));
    }

    [HttpGet("{name}")]
    public async Task<IActionResult> Preview(string name, bool uploaded, CancellationToken cancellationToken)
    {
        await using var content = await attachments.OpenAsync(name, cancellationToken);
        if (content is null)
        {
            return NotFound();
        }

        var linked = (await orders.ListAsync(cancellationToken: cancellationToken))
            .Where(order => string.Equals(order.AttachmentFile, content.Info.Name, StringComparison.OrdinalIgnoreCase))
            .ToList();

        return View(new AttachmentPreviewViewModel(content.Info, linked, uploaded));
    }

    /// <summary>The bytes for the preview page: shown in the browser, never executed as anything but the stored type.</summary>
    [HttpGet("{name}/content")]
    public Task<IActionResult> Content(string name, CancellationToken cancellationToken) => SendAsync(name, download: false, cancellationToken);

    [HttpGet("{name}/download")]
    public Task<IActionResult> Download(string name, CancellationToken cancellationToken) => SendAsync(name, download: true, cancellationToken);

    private async Task<IActionResult> SendAsync(string name, bool download, CancellationToken cancellationToken)
    {
        var content = await attachments.OpenAsync(name, cancellationToken);
        if (content is null)
        {
            return NotFound();
        }

        Response.RegisterForDisposeAsync(content);
        Response.Headers.XContentTypeOptions = "nosniff";
        return download
            ? File(content.Content, content.Info.ContentType, content.Info.OriginalName ?? content.Info.Name)
            : File(content.Content, content.Info.ContentType);
    }
}
