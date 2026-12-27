using EtsyMarketPlace.Application.Features.FastCreatorDrafts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EtsyMarketPlace.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/fast-creator/drafts")]
public sealed class FastCreatorDraftsController(FastCreatorDraftService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<FastCreatorDraftSummary>>> GetSummaries(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await service.GetSummariesAsync(cancellationToken));
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpGet("{draftId}")]
    public async Task<ActionResult<FastCreatorDraftDetail>> Get(string draftId, CancellationToken cancellationToken)
    {
        try
        {
            var draft = await service.GetAsync(draftId, cancellationToken);
            return draft is null ? NotFound() : Ok(draft);
        }
        catch (FastCreatorDraftValidationException exception)
        {
            return BadRequest(new ProblemDetails { Status = StatusCodes.Status400BadRequest, Detail = exception.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpPut("{draftId}")]
    [RequestSizeLimit(120_000_000)]
    public async Task<ActionResult<FastCreatorDraftSummary>> Save(
        string draftId,
        [FromBody] SaveFastCreatorDraftRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await service.SaveAsync(draftId, request, cancellationToken));
        }
        catch (FastCreatorDraftValidationException exception)
        {
            return BadRequest(new ProblemDetails { Status = StatusCodes.Status400BadRequest, Detail = exception.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpDelete("{draftId}")]
    public async Task<IActionResult> Delete(string draftId, CancellationToken cancellationToken)
    {
        try
        {
            return await service.DeleteAsync(draftId, cancellationToken) ? NoContent() : NotFound();
        }
        catch (FastCreatorDraftValidationException exception)
        {
            return BadRequest(new ProblemDetails { Status = StatusCodes.Status400BadRequest, Detail = exception.Message });
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }
}
