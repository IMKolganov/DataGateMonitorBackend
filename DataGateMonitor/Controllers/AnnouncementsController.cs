using System.Security.Claims;
using DataGateMonitor.Services.Announcements;
using DataGateMonitor.Services.Api;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Responses.Dto;
using DataGateMonitor.SharedModels.Responses;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DataGateMonitor.Controllers;

[ApiController]
[Route("api/announcements")]
[Authorize]
public class AnnouncementsController(IAnnouncementService announcementService) : ControllerBase
{
    /// <summary>Latest announcements, newest first. Available to every signed-in user.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<GetAnnouncementsResponse>>> GetLatest(
        [FromQuery] GetAnnouncementsRequest request,
        CancellationToken cancellationToken)
    {
        int? readerId = HttpUserContext.TryGetUserId(User, out var userId) ? userId : null;
        var data = await announcementService.GetLatestAsync(request.Limit, readerId, HttpUserContext.IsAdmin(User),
            cancellationToken);
        return Ok(ApiResponse<GetAnnouncementsResponse>.SuccessResponse(data));
    }

    /// <summary>Marks announcements as read for the signed-in user. Safe to repeat; unknown ids are ignored.</summary>
    [HttpPost("read")]
    public async Task<ActionResult<ApiResponse<bool>>> MarkRead(
        [FromBody] MarkAnnouncementsReadRequest request,
        CancellationToken cancellationToken)
    {
        if (!HttpUserContext.TryGetUserId(User, out var userId))
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<bool>.ErrorResponse("Read marks require a user token."));

        if (request.Ids.Count > MarkAnnouncementsReadRequest.MaxIds)
            return BadRequest(ApiResponse<bool>.ErrorResponse(
                $"At most {MarkAnnouncementsReadRequest.MaxIds} ids per request."));

        await announcementService.MarkReadAsync(userId, request.Ids, cancellationToken);
        return Ok(ApiResponse<bool>.SuccessResponse(true));
    }

    /// <summary>Publishes an announcement to all users.</summary>
    [HttpPost]
    [Authorize(Roles = "Admin,App")]
    public async Task<ActionResult<ApiResponse<AnnouncementDto>>> Create(
        [FromBody] CreateAnnouncementRequest request,
        CancellationToken cancellationToken)
    {
        int? createdBy = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            ? userId
            : null;

        try
        {
            var dto = await announcementService.CreateAsync(request, createdBy, cancellationToken);
            return Ok(ApiResponse<AnnouncementDto>.SuccessResponse(dto));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(ApiResponse<AnnouncementDto>.ErrorResponse(ex.Message));
        }
    }

    /// <summary>Withdraws an announcement.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Roles = "Admin,App")]
    public async Task<ActionResult<ApiResponse<bool>>> Delete(
        [FromRoute] int id,
        CancellationToken cancellationToken)
    {
        if (!await announcementService.DeleteAsync(id, cancellationToken))
            return NotFound(ApiResponse<bool>.ErrorResponse("Announcement not found."));

        return Ok(ApiResponse<bool>.SuccessResponse(true));
    }
}
